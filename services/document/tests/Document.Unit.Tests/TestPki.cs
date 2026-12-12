using System.Net;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Gddd.Document.Infrastructure.Signatures;

namespace Gddd.Document.Tests;

/// <summary>
/// Hạ tầng khoá công khai sinh tại chỗ cho kiểm thử đơn vị: một CA gốc, chứng thư người ký có CRL
/// Distribution Point trỏ tới địa chỉ giả, CRL dựng bằng <see cref="CertificateRevocationListBuilder"/>.
/// Không phải chứng thư của tổ chức thật.
/// </summary>
internal sealed class TestPki : IDisposable
{
    public const string CrlUrl = "http://crl.kiem-thu.invalid/root.crl";

    private readonly RSA _rootKey = RSA.Create(2048);
    private readonly HashSet<BigInteger> _revoked = [];

    public TestPki(string name = "CA KIEM THU")
    {
        var request = new CertificateRequest($"CN={name}", _rootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        Root = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddYears(-2), DateTimeOffset.UtcNow.AddYears(10));
    }

    public X509Certificate2 Root { get; }

    public bool CrlUnavailable { get; set; }

    public string RootPem => Root.ExportCertificatePem();

    /// <summary>Cấp chứng thư người ký (có khoá bí mật).</summary>
    public X509Certificate2 Issue(string subject, DateTimeOffset? notAfter = null, X509KeyUsageFlags usage = X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation, bool withCrl = true)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={subject}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(usage, true));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(Root, true, false));
        if (withCrl)
        {
            request.CertificateExtensions.Add(CertificateRevocationListBuilder.BuildCrlDistributionPointExtension([CrlUrl]));
        }

        var serial = RandomNumberGenerator.GetBytes(12);
        serial[0] &= 0x7F;
        var notBefore = DateTimeOffset.UtcNow.AddYears(-1);
        using var issued = request.Create(Root, notBefore, notAfter ?? DateTimeOffset.UtcNow.AddYears(1), serial);
        return issued.CopyWithPrivateKey(key);
    }

    public void Revoke(X509Certificate2 certificate) =>
        _revoked.Add(new BigInteger(certificate.SerialNumberBytes.Span, isUnsigned: true, isBigEndian: true));

    public byte[] Crl()
    {
        var builder = new CertificateRevocationListBuilder();
        foreach (var serial in _revoked)
        {
            builder.AddEntry(serial.ToByteArray(isUnsigned: true, isBigEndian: true), DateTimeOffset.UtcNow.AddDays(-30), X509RevocationReason.KeyCompromise);
        }

        return builder.Build(Root, BigInteger.One, DateTimeOffset.UtcNow.AddDays(1), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1, DateTimeOffset.UtcNow.AddMinutes(-1));
    }

    /// <summary>Trả CRL cho đúng địa chỉ, mọi địa chỉ khác lỗi.</summary>
    public HttpMessageHandler Handler() => new CrlHandler(this);

    public void Dispose()
    {
        Root.Dispose();
        _rootKey.Dispose();
    }

    private sealed class CrlHandler(TestPki pki) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (pki.CrlUnavailable || request.RequestUri?.ToString() != CrlUrl)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(pki.Crl()) });
        }
    }
}

/// <summary>Dịch vụ ký tại chỗ: khoá nằm trong tiến trình kiểm thử.</summary>
internal sealed class LocalSigner(X509Certificate2 certificate) : IRemoteSigner
{
    public int Calls { get; private set; }

    public Task<SigningCertificate> GetCertificateAsync(string keyId, CancellationToken cancellationToken) =>
        Task.FromResult(new SigningCertificate(X509CertificateLoader.LoadCertificate(certificate.RawData), []));

    public Task<byte[]> SignSha256Async(string keyId, byte[] hash, CancellationToken cancellationToken)
    {
        Calls++;
        using var key = certificate.GetRSAPrivateKey()!;
        return Task.FromResult(key.SignHash(hash, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }
}
