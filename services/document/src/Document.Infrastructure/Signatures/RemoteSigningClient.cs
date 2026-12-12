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

/// <summary>
/// Gọi dịch vụ ký từ xa theo giao diện của giả lập infra/mocks/ca (GET /ca/v1/keys/{key_id},
/// POST /ca/v1/signatures). CẦN CHỐT: docs/05 mục 5.16 — hình thức ký và giao diện của nhà cung cấp thật.
/// </summary>
public sealed class RemoteSigningClient(HttpClient http, IOptions<SignatureOptions> options) : IRemoteSigner
{
    /// <inheritdoc />
    public async Task<SigningCertificate> GetCertificateAsync(string keyId, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Url("ca/v1/keys/" + Uri.EscapeDataString(keyId)));
        Authorize(request);
        var body = await SendAsync<KeyResponse>(request, cancellationToken);
        var certificate = X509Certificate2.CreateFromPem(body.CertificatePem);
        var chain = new X509Certificate2Collection();
        foreach (var pem in body.ChainPem)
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

[JsonSerializable(typeof(SignRequest))]
[JsonSerializable(typeof(SignResponse))]
[JsonSerializable(typeof(KeyResponse))]
internal sealed partial class SignatureJsonContext : JsonSerializerContext;
