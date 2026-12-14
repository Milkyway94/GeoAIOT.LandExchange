using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Gddd.Document.Infrastructure.Signatures;

/// <summary>
/// Tải và đọc CRL (RFC 5280 mục 5) làm phương án dự phòng khi OCSP không phản hồi (docs/05 mục 5.16).
/// Kiểm tên bên phát hành và chữ ký CRL bằng khoá CA phát hành chứng thư.
/// </summary>
public sealed class CrlClient(HttpClient http)
{
    /// <summary>Tra trạng thái <paramref name="certificate"/> trong CRL tại <paramref name="url"/>.</summary>
    public async Task<RevocationAnswer> QueryAsync(Uri url, X509Certificate2 certificate, X509Certificate2 issuer, CancellationToken cancellationToken)
    {
        byte[] der;
        try
        {
            using var response = await http.GetAsync(url, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new RevocationSourceException($"CRL trả HTTP {(int)response.StatusCode}.");
            }

            der = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new RevocationSourceException("Không tải được CRL.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new RevocationSourceException("Tải CRL quá thời hạn chờ.", ex);
        }

        try
        {
            return Parse(der, certificate, issuer);
        }
        catch (Exception ex) when (ex is AsnContentException or CryptographicException or FormatException)
        {
            throw new RevocationSourceException("CRL sai định dạng.", ex);
        }
    }

    /// <summary>Đọc và kiểm CRL DER.</summary>
    internal static RevocationAnswer Parse(byte[] der, X509Certificate2 certificate, X509Certificate2 issuer)
    {
        var list = new AsnReader(der, AsnEncodingRules.DER).ReadSequence();
        var tbsRaw = list.ReadEncodedValue().ToArray();
        var algorithm = Asn1Support.ReadAlgorithm(list);
        var signature = list.ReadBitString(out _);
        if (!Asn1Support.VerifySignature(issuer, algorithm, tbsRaw, signature))
        {
            throw new RevocationSourceException("Chữ ký CRL không hợp lệ.");
        }

        var tbs = new AsnReader(tbsRaw, AsnEncodingRules.DER).ReadSequence();
        if (tbs.PeekTag().HasSameClassAndValue(Asn1Tag.Integer))
        {
            tbs.ReadInteger(); // version
        }

        Asn1Support.ReadAlgorithm(tbs);
        var issuerName = tbs.ReadEncodedValue();
        if (!issuerName.Span.SequenceEqual(issuer.SubjectName.RawData))
        {
            throw new RevocationSourceException("CRL không do CA phát hành chứng thư ký.");
        }

        var thisUpdate = Asn1Support.ReadTime(tbs);
        DateTimeOffset? nextUpdate = Asn1Support.NextIsTime(tbs) ? Asn1Support.ReadTime(tbs) : null;
        var serial = Asn1Support.Serial(certificate);
        if (tbs.HasData && tbs.PeekTag().HasSameClassAndValue(Asn1Tag.Sequence))
        {
            var revoked = tbs.ReadSequence();
            while (revoked.HasData)
            {
                var entry = revoked.ReadSequence();
                var entrySerial = entry.ReadInteger();
                var revokedAt = Asn1Support.ReadTime(entry);
                if (entrySerial == serial)
                {
                    return new RevocationAnswer(RevocationState.Revoked, revokedAt, thisUpdate, nextUpdate, der);
                }
            }
        }

        return new RevocationAnswer(RevocationState.Good, null, thisUpdate, nextUpdate, der);
    }
}
