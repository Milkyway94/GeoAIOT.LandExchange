using System.Formats.Asn1;
using System.Net;
using System.Net.Http.Headers;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

namespace Gddd.Document.Integration.Tests;

/// <summary>
/// TSA RFC 3161 tối giản chạy trong tiến trình kiểm thử, chứng thư có EKU id-kp-timeStamping đánh dấu critical
/// đúng RFC 3161 mục 2.3. Dùng thay giả lập infra/mocks/tsa cho luồng ký PAdES B-T vì chứng thư của giả lập
/// đó để EKU không critical, bị Rfc3161TimestampToken của .NET từ chối (xem báo cáo T2.5b).
/// Khoá, chứng thư là GIẢ LẬP.
/// </summary>
internal sealed class LocalTsa : IDisposable
{
    private const string OidTstInfo = "1.2.840.113549.1.9.16.1.4";
    private const string OidSigningCertificateV2 = "1.2.840.113549.1.9.16.2.47";
    private const string OidTimeStamping = "1.3.6.1.5.5.7.3.8";
    private const string Policy = "2.25.329800735698586629295641978511506172918";

    private readonly RSA _rootKey = RSA.Create(2048);
    private readonly RSA _tsaKey = RSA.Create(2048);
    private long _serial;

    public LocalTsa()
    {
        var root = new CertificateRequest("CN=TSA KIEM THU - GOC, O=GIA LAP", _rootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        root.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        root.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        Root = root.CreateSelfSigned(DateTimeOffset.UtcNow.AddYears(-1), DateTimeOffset.UtcNow.AddYears(5));

        var tsa = new CertificateRequest("CN=TSA KIEM THU, O=GIA LAP", _tsaKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        tsa.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        tsa.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        tsa.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(OidTimeStamping)], critical: true));
        using var issued = tsa.Create(Root, DateTimeOffset.UtcNow.AddMonths(-1), DateTimeOffset.UtcNow.AddYears(2), [1, 2, 3, 4]);
        Certificate = issued.CopyWithPrivateKey(_tsaKey);
    }

    public X509Certificate2 Root { get; }

    public X509Certificate2 Certificate { get; }

    public int Issued => (int)Interlocked.Read(ref _serial);

    /// <summary>Bộ xử lý HTTP mới cho mỗi lần IHttpClientFactory dựng (factory tự huỷ bộ xử lý cũ).</summary>
    public HttpMessageHandler CreateHandler() => new Forwarder(this);

    private async Task<HttpResponseMessage> HandleAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
        if (!Rfc3161TimestampRequest.TryDecode(body, out var tsq, out _))
        {
            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        }

        var content = new ByteArrayContent(Respond(tsq));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/timestamp-reply");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private byte[] Respond(Rfc3161TimestampRequest tsq)
    {
        var tst = new AsnWriter(AsnEncodingRules.DER);
        using (tst.PushSequence())
        {
            tst.WriteInteger(1);
            tst.WriteObjectIdentifier(Policy);
            using (tst.PushSequence())
            {
                using (tst.PushSequence())
                {
                    tst.WriteObjectIdentifier(tsq.HashAlgorithmId.Value!);
                }

                tst.WriteOctetString(tsq.GetMessageHash().Span);
            }

            tst.WriteInteger(new BigInteger(Interlocked.Increment(ref _serial)));
            tst.WriteGeneralizedTime(DateTimeOffset.UtcNow.AddTicks(-(DateTimeOffset.UtcNow.Ticks % TimeSpan.TicksPerSecond)), omitFractionalSeconds: true);
            if (tsq.GetNonce() is { } nonce)
            {
                tst.WriteInteger(nonce.Span);
            }
        }

        var cms = new SignedCms(new ContentInfo(new Oid(OidTstInfo), tst.Encode()));
        var signer = new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber, Certificate)
        {
            DigestAlgorithm = new Oid("2.16.840.1.101.3.4.2.1"),
            IncludeOption = tsq.RequestSignerCertificate ? X509IncludeOption.EndCertOnly : X509IncludeOption.None,
        };
        signer.SignedAttributes.Add(new AsnEncodedData(OidSigningCertificateV2, SigningCertificateV2(Certificate)));
        cms.ComputeSignature(signer, silent: true);

        var resp = new AsnWriter(AsnEncodingRules.DER);
        using (resp.PushSequence())
        {
            using (resp.PushSequence())
            {
                resp.WriteInteger(0);
            }

            resp.WriteEncodedValue(cms.Encode());
        }

        return resp.Encode();
    }

    private static byte[] SigningCertificateV2(X509Certificate2 certificate)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        using (writer.PushSequence())
        using (writer.PushSequence())
        {
            writer.WriteOctetString(SHA256.HashData(certificate.RawData));
        }

        return writer.Encode();
    }

    public void Dispose()
    {
        _rootKey.Dispose();
        _tsaKey.Dispose();
        Root.Dispose();
        Certificate.Dispose();
    }

    private sealed class Forwarder(LocalTsa tsa) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            tsa.HandleAsync(request, cancellationToken);
    }
}
