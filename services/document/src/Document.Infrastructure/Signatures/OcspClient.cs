using System.Formats.Asn1;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Gddd.Document.Infrastructure.Signatures;

/// <summary>Trạng thái một chứng thư theo nguồn thu hồi.</summary>
public enum RevocationState
{
    /// <summary>Chưa bị thu hồi.</summary>
    Good,

    /// <summary>Đã bị thu hồi.</summary>
    Revoked,

    /// <summary>Nguồn không biết chứng thư này.</summary>
    Unknown,
}

/// <summary>Kết quả tra một nguồn thu hồi.</summary>
/// <param name="State">Trạng thái.</param>
/// <param name="RevokedAt">Thời điểm thu hồi.</param>
/// <param name="ThisUpdate">thisUpdate.</param>
/// <param name="NextUpdate">nextUpdate.</param>
/// <param name="Evidence">Phản hồi nguyên dạng (OCSP DER, hoặc CRL DER) làm bằng chứng.</param>
public sealed record RevocationAnswer(RevocationState State, DateTimeOffset? RevokedAt, DateTimeOffset ThisUpdate, DateTimeOffset? NextUpdate, byte[] Evidence);

/// <summary>Nguồn thu hồi không dùng được (mạng, định dạng, chữ ký, nonce).</summary>
public sealed class RevocationSourceException : Exception
{
    /// <summary>Tạo lỗi.</summary>
    public RevocationSourceException(string message, Exception? innerException = null) : base(message, innerException)
    {
    }

    /// <summary>Không dùng.</summary>
    public RevocationSourceException() : base("Nguồn thu hồi không dùng được.")
    {
    }

    /// <summary>Không dùng.</summary>
    public RevocationSourceException(string message) : base(message)
    {
    }
}

/// <summary>
/// Client OCSP (RFC 6960): CertID băm SHA-256, có nonce (RFC 8954) và kiểm nonce khớp, kiểm chữ ký phản hồi
/// bằng khoá CA phát hành hoặc chứng thư uỷ quyền có EKU OCSPSigning do chính CA đó cấp.
/// </summary>
public sealed class OcspClient(HttpClient http)
{
    private const string OidNonce = "1.3.6.1.5.5.7.48.1.2";
    private const string OidBasicResponse = "1.3.6.1.5.5.7.48.1.1";

    /// <summary>Tra trạng thái <paramref name="certificate"/> do <paramref name="issuer"/> cấp.</summary>
    public async Task<RevocationAnswer> QueryAsync(Uri url, X509Certificate2 certificate, X509Certificate2 issuer, bool requireNonce, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        ArgumentNullException.ThrowIfNull(issuer);
        var nonce = RandomNumberGenerator.GetBytes(32);
        var request = BuildRequest(certificate, issuer, nonce);
        byte[] body;
        try
        {
            using var content = new ByteArrayContent(request);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/ocsp-request");
            using var response = await http.PostAsync(url, content, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new RevocationSourceException($"OCSP trả HTTP {(int)response.StatusCode}.");
            }

            body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new RevocationSourceException("Không gọi được OCSP.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new RevocationSourceException("OCSP quá thời hạn chờ.", ex);
        }

        try
        {
            return Parse(body, certificate, issuer, requireNonce ? NonceExtensionValue(nonce) : null);
        }
        catch (Exception ex) when (ex is AsnContentException or CryptographicException or FormatException)
        {
            throw new RevocationSourceException("Phản hồi OCSP sai định dạng.", ex);
        }
    }

    /// <summary>Dựng OCSPRequest DER.</summary>
    internal static byte[] BuildRequest(X509Certificate2 certificate, X509Certificate2 issuer, byte[] nonce)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            using (writer.PushSequence())
            {
                using (writer.PushSequence())
                {
                    using (writer.PushSequence())
                    {
                        WriteCertId(writer, certificate, issuer);
                    }
                }

                using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 2, true)))
                using (writer.PushSequence())
                using (writer.PushSequence())
                {
                    writer.WriteObjectIdentifier(OidNonce);
                    writer.WriteOctetString(NonceExtensionValue(nonce));
                }
            }
        }

        return writer.Encode();
    }

    private static byte[] NonceExtensionValue(byte[] nonce)
    {
        var inner = new AsnWriter(AsnEncodingRules.DER);
        inner.WriteOctetString(nonce);
        return inner.Encode();
    }

    private static void WriteCertId(AsnWriter writer, X509Certificate2 certificate, X509Certificate2 issuer)
    {
        using (writer.PushSequence())
        {
            using (writer.PushSequence())
            {
                writer.WriteObjectIdentifier(Asn1Support.OidSha256);
            }

            writer.WriteOctetString(SHA256.HashData(issuer.SubjectName.RawData));
            writer.WriteOctetString(IssuerKeyHash(issuer));
            writer.WriteInteger(Asn1Support.Serial(certificate));
        }
    }

    private static byte[] IssuerKeyHash(X509Certificate2 issuer) => SHA256.HashData(issuer.PublicKey.EncodedKeyValue.RawData);

    /// <summary>Đọc và kiểm OCSPResponse.</summary>
    internal static RevocationAnswer Parse(byte[] der, X509Certificate2 certificate, X509Certificate2 issuer, byte[]? expectedNonce)
    {
        var outer = new AsnReader(der, AsnEncodingRules.DER).ReadSequence();
        var status = outer.ReadEnumeratedValue<OcspResponseStatus>();
        if (status != OcspResponseStatus.Successful)
        {
            throw new RevocationSourceException($"OCSP trả trạng thái {status}.");
        }

        var responseBytes = outer.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0, true)).ReadSequence();
        if (responseBytes.ReadObjectIdentifier() != OidBasicResponse)
        {
            throw new RevocationSourceException("Phản hồi OCSP không phải id-pkix-ocsp-basic.");
        }

        var basic = new AsnReader(responseBytes.ReadOctetString(), AsnEncodingRules.DER).ReadSequence();
        var tbsRaw = basic.ReadEncodedValue().ToArray();
        var algorithm = Asn1Support.ReadAlgorithm(basic);
        var signature = basic.ReadBitString(out _);
        var certs = new List<X509Certificate2>();
        if (basic.HasData)
        {
            var list = basic.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0, true)).ReadSequence();
            while (list.HasData)
            {
                certs.Add(X509CertificateLoader.LoadCertificate(list.ReadEncodedValue().Span));
            }
        }

        try
        {
            var responder = ResolveResponder(issuer, certs);
            if (!Asn1Support.VerifySignature(responder, algorithm, tbsRaw, signature))
            {
                throw new RevocationSourceException("Chữ ký của phản hồi OCSP không hợp lệ.");
            }

            return ReadResponseData(tbsRaw, certificate, issuer, expectedNonce, der);
        }
        finally
        {
            foreach (var c in certs)
            {
                c.Dispose();
            }
        }
    }

    private static X509Certificate2 ResolveResponder(X509Certificate2 issuer, List<X509Certificate2> certs)
    {
        foreach (var candidate in certs)
        {
            if (candidate.RawDataMemory.Span.SequenceEqual(issuer.RawDataMemory.Span))
            {
                return issuer;
            }

            var delegated = candidate.Extensions.OfType<X509EnhancedKeyUsageExtension>()
                .Any(e => e.EnhancedKeyUsages.Cast<Oid>().Any(o => o.Value == Asn1Support.OidOcspSigning));
            if (delegated && candidate.IssuerName.RawData.AsSpan().SequenceEqual(issuer.SubjectName.RawData) && SignedBy(candidate, issuer))
            {
                return candidate;
            }
        }

        return issuer;
    }

    /// <summary>Chứng thư <paramref name="certificate"/> có chữ ký của <paramref name="issuer"/> không.</summary>
    internal static bool SignedBy(X509Certificate2 certificate, X509Certificate2 issuer)
    {
        var reader = new AsnReader(certificate.RawData, AsnEncodingRules.DER).ReadSequence();
        var tbs = reader.ReadEncodedValue();
        var algorithm = Asn1Support.ReadAlgorithm(reader);
        var signature = reader.ReadBitString(out _);
        return Asn1Support.VerifySignature(issuer, algorithm, tbs.Span, signature);
    }

    private static RevocationAnswer ReadResponseData(byte[] tbsRaw, X509Certificate2 certificate, X509Certificate2 issuer, byte[]? expectedNonce, byte[] evidence)
    {
        var data = new AsnReader(tbsRaw, AsnEncodingRules.DER).ReadSequence();
        if (data.PeekTag().HasSameClassAndValue(new Asn1Tag(TagClass.ContextSpecific, 0)))
        {
            data.ReadEncodedValue(); // version
        }

        data.ReadEncodedValue(); // responderID
        data.ReadGeneralizedTime(); // producedAt
        var responses = data.ReadSequence();
        byte[]? nonce = null;
        if (data.HasData)
        {
            nonce = FindNonce(data.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 1, true)).ReadSequence());
        }

        var serial = Asn1Support.Serial(certificate);
        var keyHash = IssuerKeyHash(issuer);
        while (responses.HasData)
        {
            var single = responses.ReadSequence();
            var certId = single.ReadSequence();
            Asn1Support.ReadAlgorithm(certId);
            certId.ReadOctetString();
            var responseKeyHash = certId.ReadOctetString();
            var responseSerial = certId.ReadInteger();
            if (responseSerial != serial || !responseKeyHash.AsSpan().SequenceEqual(keyHash))
            {
                continue;
            }

            var (answer, singleNonce) = ReadSingle(single, evidence);
            // RFC 8954 đặt nonce ở responseExtensions; một số responder (gồm x/crypto/ocsp của giả lập) đặt ở
            // singleExtensions của đúng chứng thư được hỏi. Nhận cả hai, nhưng giá trị phải khớp yêu cầu.
            var received = nonce ?? singleNonce;
            if (expectedNonce is not null && (received is null || !received.AsSpan().SequenceEqual(expectedNonce)))
            {
                throw new RevocationSourceException("Nonce của phản hồi OCSP không khớp yêu cầu.");
            }

            return answer;
        }

        throw new RevocationSourceException("Phản hồi OCSP không có chứng thư đã hỏi.");
    }

    private static (RevocationAnswer Answer, byte[]? Nonce) ReadSingle(AsnReader single, byte[] evidence)
    {
        var tag = single.PeekTag();
        RevocationState state;
        DateTimeOffset? revokedAt = null;
        if (tag.TagClass == TagClass.ContextSpecific && tag.TagValue == 0)
        {
            state = RevocationState.Good;
            single.ReadEncodedValue();
        }
        else if (tag.TagClass == TagClass.ContextSpecific && tag.TagValue == 1)
        {
            state = RevocationState.Revoked;
            var revoked = single.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 1, true));
            revokedAt = revoked.ReadGeneralizedTime();
        }
        else
        {
            state = RevocationState.Unknown;
            single.ReadEncodedValue();
        }

        var thisUpdate = single.ReadGeneralizedTime();
        DateTimeOffset? nextUpdate = null;
        if (single.HasData && single.PeekTag().HasSameClassAndValue(new Asn1Tag(TagClass.ContextSpecific, 0, true)))
        {
            nextUpdate = single.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0, true)).ReadGeneralizedTime();
        }

        byte[]? nonce = null;
        if (single.HasData && single.PeekTag().HasSameClassAndValue(new Asn1Tag(TagClass.ContextSpecific, 1, true)))
        {
            nonce = FindNonce(single.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 1, true)).ReadSequence());
        }

        return (new RevocationAnswer(state, revokedAt, thisUpdate, nextUpdate, evidence), nonce);
    }

    private static byte[]? FindNonce(AsnReader extensions)
    {
        while (extensions.HasData)
        {
            var extension = extensions.ReadSequence();
            var oid = extension.ReadObjectIdentifier();
            if (extension.PeekTag().HasSameClassAndValue(Asn1Tag.Boolean))
            {
                extension.ReadBoolean();
            }

            var value = extension.ReadOctetString();
            if (oid == OidNonce)
            {
                return value;
            }
        }

        return null;
    }

    private enum OcspResponseStatus
    {
        Successful = 0,
        MalformedRequest = 1,
        InternalError = 2,
        TryLater = 3,
        SigRequired = 5,
        Unauthorized = 6,
    }
}
