using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using Gddd.Errors;
using Microsoft.Extensions.Options;

namespace Gddd.Document.Infrastructure.Signatures;

/// <summary>Dịch vụ cấp dấu thời gian RFC 3161 (docs/05 mục 5.17).</summary>
public interface ITimestampAuthority
{
    /// <summary>
    /// Dấu thời gian cho giá trị chữ ký của <paramref name="signer"/> (thuộc tính id-aa-signatureTimeStampToken).
    /// Đã kiểm nonce, mã băm, chữ ký TSA và chuỗi chứng thư TSA. TSA không phản hồi hoặc trả dấu sai:
    /// INTEGRATION_UNAVAILABLE.
    /// </summary>
    Task<TimestampResult> TimestampAsync(SignerInfo signer, CancellationToken cancellationToken);
}

/// <summary>Dấu thời gian và chứng thư TSA đã ký nó (gắn vào tập chứng thư của chữ ký PAdES).</summary>
/// <param name="Token">Dấu thời gian.</param>
/// <param name="TsaCertificate">Chứng thư ký của TSA.</param>
public sealed record TimestampResult(Rfc3161TimestampToken Token, X509Certificate2 TsaCertificate);

/// <summary>
/// Gọi TSA qua HTTP (RFC 3161 mục 3.4: thân application/timestamp-query). Máy phát triển: giả lập
/// infra/mocks/tsa (<c>POST /tsa</c>). CẦN CHỐT: docs/05 mục 5.17 — nhà cung cấp TSA thật.
/// </summary>
public sealed class TimestampAuthorityClient(HttpClient http, IOptions<SignatureOptions> options) : ITimestampAuthority
{
    private const int NonceLength = 16;

    private readonly Lazy<X509Certificate2Collection> _anchors = new(() => options.Value.LoadTrustAnchors());
    private readonly Lazy<X509Certificate2Collection> _tsaCertificates = new(() => options.Value.LoadTsaCertificates());

    /// <inheritdoc />
    public async Task<TimestampResult> TimestampAsync(SignerInfo signer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(signer);
        var url = options.Value.TsaUrl ?? throw new InvalidOperationException("Thiếu Signatures:TsaUrl.");
        var request = Rfc3161TimestampRequest.CreateFromSignerInfo(
            signer, HashAlgorithmName.SHA256, requestSignerCertificates: false, nonce: RandomNumberGenerator.GetBytes(NonceLength));

        byte[] body;
        try
        {
            using var content = new ByteArrayContent(request.Encode());
            content.Headers.ContentType = new MediaTypeHeaderValue("application/timestamp-query");
            using var response = await http.PostAsync(url, content, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new GdddException(ErrorCodes.IntegrationUnavailable, "Dịch vụ cấp dấu thời gian không phản hồi.");
            }

            body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Không gọi được dịch vụ cấp dấu thời gian.", innerException: ex);
        }

        try
        {
            // ProcessResponse kiểm trạng thái PKI, nonce, mã băm và thuật toán khớp yêu cầu.
            var token = request.ProcessResponse(body, out _);
            if (!token.VerifySignatureForSignerInfo(signer, out var tsaCertificate, _tsaCertificates.Value)
                || tsaCertificate is null || !IsTrusted(tsaCertificate, token))
            {
                throw new GdddException(ErrorCodes.IntegrationUnavailable, "Dấu thời gian không kiểm được tới gốc tin cậy.");
            }

            return new TimestampResult(token, tsaCertificate);
        }
        catch (CryptographicException ex)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Dịch vụ cấp dấu thời gian trả dấu không hợp lệ.", innerException: ex);
        }
    }

    private bool IsTrusted(X509Certificate2 tsaCertificate, Rfc3161TimestampToken token)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.AddRange(_anchors.Value);
        chain.ChainPolicy.ExtraStore.AddRange(_tsaCertificates.Value);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationTime = token.TokenInfo.Timestamp.UtcDateTime;
        chain.ChainPolicy.DisableCertificateDownloads = true;
        return chain.Build(tsaCertificate);
    }
}
