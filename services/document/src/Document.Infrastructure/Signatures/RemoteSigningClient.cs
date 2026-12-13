using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Serialization;
using Gddd.Errors;
using Microsoft.Extensions.Options;

namespace Gddd.Document.Infrastructure.Signatures;

/// <summary>Chứng thư của một khoá ký: chứng thư cuối và các CA trung gian.</summary>
/// <param name="Certificate">Chứng thư của người ký.</param>
/// <param name="Chain">CA trung gian (không gồm gốc).</param>
public sealed record SigningCertificate(X509Certificate2 Certificate, X509Certificate2Collection Chain);

/// <summary>Dịch vụ ký số giữ khoá bí mật (khoá không bao giờ rời HSM hay dịch vụ ký từ xa).</summary>
public interface IRemoteSigner
{
    /// <summary>Chứng thư của khoá.</summary>
    Task<SigningCertificate> GetCertificateAsync(string keyId, CancellationToken cancellationToken);

    /// <summary>Ký giá trị băm SHA-256 bằng RSASSA-PKCS1-v1_5.</summary>
    Task<byte[]> SignSha256Async(string keyId, byte[] hash, CancellationToken cancellationToken);
}

/// <summary>Bản ghi một chữ ký đã tạo ở dịch vụ ký từ xa.</summary>
/// <param name="SignatureId">Mã chữ ký.</param>
/// <param name="KeyId">Hồ sơ khoá đã ký.</param>
/// <param name="Hash">Giá trị băm SHA-256 đã ký.</param>
/// <param name="Signature">Giá trị chữ ký.</param>
/// <param name="Signer">Chứng thư ký và chuỗi.</param>
/// <param name="SignedAt">Thời điểm ký theo dịch vụ ký (không phải dấu thời gian tin cậy).</param>
public sealed record RemoteSignatureRecord(
    string SignatureId, string KeyId, byte[] Hash, byte[] Signature, SigningCertificate Signer, DateTimeOffset? SignedAt);

/// <summary>Tra chữ ký đã tạo ở dịch vụ ký từ xa theo signature_id (VerifySignature, QT-R7).</summary>
public interface IRemoteSignatureRegistry
{
    /// <summary>Bản ghi chữ ký; null khi dịch vụ ký không biết mã này.</summary>
    Task<RemoteSignatureRecord?> FindAsync(string signatureId, CancellationToken cancellationToken);
}

/// <summary>
/// Gọi dịch vụ ký từ xa theo giao diện của giả lập infra/mocks/ca (GET /ca/v1/keys/{key_id},
/// POST /ca/v1/signatures). CẦN CHỐT: docs/05 mục 5.16 — hình thức ký và giao diện của nhà cung cấp thật.
/// </summary>
/// <para>
/// Tra chữ ký theo mã (<c>GET /ca/v1/signatures/{signature_id}</c>, docs/05 mục 5.16): giả lập CA có từ T2.12,
/// POST /ca/v1/signatures trả signature_id. Giá trị băm được ký là SHA-256 của dạng chuẩn JCS (docs/09 mục 9.4a,
/// <see cref="Gddd.Signing.SignedAction"/>).
/// </para>
public sealed class RemoteSigningClient(HttpClient http, IOptions<SignatureOptions> options) : IRemoteSigner, IRemoteSignatureRegistry
{
    /// <inheritdoc />
    public async Task<RemoteSignatureRecord?> FindAsync(string signatureId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signatureId);
        using var request = new HttpRequestMessage(HttpMethod.Get, Url("ca/v1/signatures/" + Uri.EscapeDataString(signatureId)));
        Authorize(request);
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new GdddException(ErrorCodes.IntegrationUnavailable, "Dịch vụ ký số không trả được bản ghi chữ ký.");
            }

            var body = await response.Content.ReadFromJsonAsync(SignatureJsonContext.Default.SignatureRecordResponse, cancellationToken)
                ?? throw new GdddException(ErrorCodes.IntegrationUnavailable);
            if (!string.Equals(body.HashAlgorithm, "SHA-256", StringComparison.Ordinal))
            {
                throw new GdddException(ErrorCodes.IntegrationUnavailable, "Dịch vụ ký số trả thuật toán băm không hỗ trợ.");
            }

            return new RemoteSignatureRecord(
                body.SignatureId,
                body.KeyId,
                Convert.FromBase64String(body.Hash),
                Convert.FromBase64String(body.Signature),
                ToSigningCertificate(body.CertificatePem, body.ChainPem),
                body.SignedAt);
        }
        catch (HttpRequestException ex)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Không gọi được dịch vụ ký số.", innerException: ex);
        }
        catch (FormatException ex)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Dịch vụ ký số trả dữ liệu không hợp lệ.", innerException: ex);
        }
    }

    /// <inheritdoc />
    public async Task<SigningCertificate> GetCertificateAsync(string keyId, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Url("ca/v1/keys/" + Uri.EscapeDataString(keyId)));
        Authorize(request);
        var body = await SendAsync<KeyResponse>(request, cancellationToken);
        return ToSigningCertificate(body.CertificatePem, body.ChainPem);
    }

    /// <summary>
    /// Chứng thư của tài khoản ký <paramref name="signerRef"/> (provider_signer_ref, QT-SB3) qua
    /// <c>GET /ca/v1/signers/{signer_ref}</c> (đường của giả lập CA từ T2.20, đề xuất; docs/05 mục 5.16 chưa ghi — CẦN
    /// CHỐT: CC-169); null khi nhà cung cấp không có (404). Lỗi khác, không gọi được, dữ liệu sai: INTEGRATION_UNAVAILABLE.
    /// </summary>
    public async Task<SigningCertificate?> FindCertificateAsync(string signerRef, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signerRef);
        using var request = new HttpRequestMessage(HttpMethod.Get, Url("ca/v1/signers/" + Uri.EscapeDataString(signerRef)));
        Authorize(request);
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new GdddException(ErrorCodes.IntegrationUnavailable, "Dịch vụ ký số không trả được chứng thư.");
            }

            var body = await response.Content.ReadFromJsonAsync(SignatureJsonContext.Default.KeyResponse, cancellationToken)
                ?? throw new GdddException(ErrorCodes.IntegrationUnavailable);
            return ToSigningCertificate(body.CertificatePem, body.ChainPem);
        }
        catch (HttpRequestException ex)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Không gọi được dịch vụ ký số.", innerException: ex);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or System.Security.Cryptography.CryptographicException or ArgumentException)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Dịch vụ ký số trả chứng thư không hợp lệ.", innerException: ex);
        }
    }

    private static SigningCertificate ToSigningCertificate(string certificatePem, string[] chainPem)
    {
        var certificate = X509Certificate2.CreateFromPem(certificatePem);
        var chain = new X509Certificate2Collection();
        foreach (var pem in chainPem)
        {
            chain.ImportFromPem(pem);
        }

        foreach (var c in chain.Cast<X509Certificate2>().Where(c => c.Thumbprint == certificate.Thumbprint).ToList())
        {
            chain.Remove(c);
        }

        return new SigningCertificate(certificate, chain);
    }

    /// <inheritdoc />
    public async Task<byte[]> SignSha256Async(string keyId, byte[] hash, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Url("ca/v1/signatures"))
        {
            Content = JsonContent.Create(new SignRequest(keyId, "SHA-256", Convert.ToBase64String(hash)), SignatureJsonContext.Default.SignRequest),
        };
        Authorize(request);
        var body = await SendAsync<SignResponse>(request, cancellationToken);
        return Convert.FromBase64String(body.Signature);
    }

    private Uri Url(string relative)
    {
        var baseUrl = options.Value.RemoteSigningUrl ?? throw new InvalidOperationException("Thiếu Signatures:RemoteSigningUrl.");
        return new Uri(baseUrl.ToString().TrimEnd('/') + "/" + relative);
    }

    private void Authorize(HttpRequestMessage request)
    {
        if (!string.IsNullOrEmpty(options.Value.RemoteSigningToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.RemoteSigningToken);
        }
    }

    private async Task<T> SendAsync<T>(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new GdddException(ErrorCodes.IntegrationUnavailable, "Dịch vụ ký số không thực hiện được yêu cầu.");
            }

            var typeInfo = (System.Text.Json.Serialization.Metadata.JsonTypeInfo<T>)SignatureJsonContext.Default.GetTypeInfo(typeof(T))!;
            return await response.Content.ReadFromJsonAsync(typeInfo, cancellationToken)
                ?? throw new GdddException(ErrorCodes.IntegrationUnavailable);
        }
        catch (HttpRequestException ex)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Không gọi được dịch vụ ký số.", innerException: ex);
        }
    }
}

internal sealed record SignRequest(
    [property: JsonPropertyName("key_id")] string KeyId,
    [property: JsonPropertyName("hash_algorithm")] string HashAlgorithm,
    [property: JsonPropertyName("hash")] string Hash);

internal sealed record SignResponse(
    [property: JsonPropertyName("signature")] string Signature,
    [property: JsonPropertyName("certificate_pem")] string CertificatePem);

internal sealed record KeyResponse(
    [property: JsonPropertyName("key_id")] string KeyId,
    [property: JsonPropertyName("certificate_pem")] string CertificatePem,
    [property: JsonPropertyName("chain_pem")] string[] ChainPem);

internal sealed record SignatureRecordResponse(
    [property: JsonPropertyName("signature_id")] string SignatureId,
    [property: JsonPropertyName("key_id")] string KeyId,
    [property: JsonPropertyName("hash_algorithm")] string HashAlgorithm,
    [property: JsonPropertyName("hash")] string Hash,
    [property: JsonPropertyName("signature")] string Signature,
    [property: JsonPropertyName("certificate_pem")] string CertificatePem,
    [property: JsonPropertyName("chain_pem")] string[] ChainPem,
    [property: JsonPropertyName("signed_at")] DateTimeOffset? SignedAt);

[JsonSerializable(typeof(SignatureRecordResponse))]
[JsonSerializable(typeof(SignRequest))]
[JsonSerializable(typeof(SignResponse))]
[JsonSerializable(typeof(KeyResponse))]
internal sealed partial class SignatureJsonContext : JsonSerializerContext;
