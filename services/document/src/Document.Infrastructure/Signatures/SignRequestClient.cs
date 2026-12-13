using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Gddd.Document.Application.Signing;
using Gddd.Errors;
using Microsoft.Extensions.Options;

namespace Gddd.Document.Infrastructure.Signatures;

/// <summary>
/// Đầu nối yêu cầu ký có xác nhận của người ký (docs/05 mục 5.16, thêm ở T2.C11; đề xuất phía sàn, CẦN CHỐT: CC-169 —
/// giao diện của nhà cung cấp thật): <c>POST /ca/v1/sign-requests</c>, <c>GET /ca/v1/sign-requests/{request_id}</c>,
/// <c>POST /ca/v1/sign-requests/{request_id}/cancel</c>. Chỉ gửi mã băm, không gửi thân yêu cầu. Máy phát triển và
/// Compose trỏ <c>Signatures:RemoteSigningUrl</c> tới infra/mocks/ca, bên duy nhất tự xác nhận (QT-SR8).
/// </summary>
public sealed class SignRequestClient(HttpClient http, IOptions<SignatureOptions> options) : IRemoteSigningProvider
{
    /// <summary>Thuật toán băm gửi nhà cung cấp.</summary>
    public const string HashAlgorithm = "SHA-256";

    /// <inheritdoc />
    public string ProviderCode => options.Value.RemoteSigningProviderCode;

    /// <inheritdoc />
    public async Task<ProviderSignRequest?> CreateAsync(
        string signerRef, ReadOnlyMemory<byte> digest, string displayText, TimeSpan expiresIn, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signerRef);
        var payload = new SignRequestCreate(
            signerRef, HashAlgorithm, Convert.ToBase64String(digest.Span), displayText, (int)Math.Ceiling(expiresIn.TotalSeconds));
        using var request = new HttpRequestMessage(HttpMethod.Post, Url("ca/v1/sign-requests"))
        {
            Content = JsonContent.Create(payload, SignRequestJsonContext.Default.SignRequestCreate),
        };
        Authorize(request);
        var body = await SendAsync(request, SignRequestJsonContext.Default.SignRequestCreated, allowNotFound: true, cancellationToken);
        if (body is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(body.RequestId) || body.ExpiresAt is not { } expiresAt)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Nhà cung cấp ký số trả lời mời ký không hợp lệ.");
        }

        return new ProviderSignRequest(body.RequestId, expiresAt);
    }

    /// <inheritdoc />
    public async Task<ProviderSignStatus> GetAsync(string requestRef, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestRef);
        using var request = new HttpRequestMessage(HttpMethod.Get, Url("ca/v1/sign-requests/" + Uri.EscapeDataString(requestRef)));
        Authorize(request);
        var body = await SendAsync(request, SignRequestJsonContext.Default.SignRequestState, allowNotFound: false, cancellationToken)
            ?? throw new GdddException(ErrorCodes.IntegrationUnavailable);
        if (string.IsNullOrWhiteSpace(body.Status))
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Nhà cung cấp ký số trả trạng thái rỗng.");
        }

        return new ProviderSignStatus(body.Status, body.SignatureId, body.Reason);
    }

    /// <inheritdoc />
    public async Task CancelAsync(string requestRef, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestRef);
        using var request = new HttpRequestMessage(HttpMethod.Post, Url("ca/v1/sign-requests/" + Uri.EscapeDataString(requestRef) + "/cancel"));
        Authorize(request);
        try
        {
            // Tuỳ chọn (docs/05 mục 5.16): nhà cung cấp không hỗ trợ thì bỏ qua, không đổi kết quả phía sàn.
            (await http.SendAsync(request, cancellationToken)).Dispose();
        }
        catch (HttpRequestException ex)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Không gọi được dịch vụ ký số.", innerException: ex);
        }
    }

    private async Task<T?> SendAsync<T>(
        HttpRequestMessage request, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo, bool allowNotFound, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            if (allowNotFound && response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new GdddException(ErrorCodes.IntegrationUnavailable, "Dịch vụ ký số không thực hiện được yêu cầu.");
            }

            return await response.Content.ReadFromJsonAsync(typeInfo, cancellationToken)
                ?? throw new GdddException(ErrorCodes.IntegrationUnavailable);
        }
        catch (HttpRequestException ex)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Không gọi được dịch vụ ký số.", innerException: ex);
        }
        catch (System.Text.Json.JsonException ex)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Dịch vụ ký số trả dữ liệu không hợp lệ.", innerException: ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Dịch vụ ký số không phản hồi kịp.", innerException: ex);
        }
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
}

internal sealed record SignRequestCreate(
    [property: JsonPropertyName("signer_ref")] string SignerRef,
    [property: JsonPropertyName("hash_algorithm")] string HashAlgorithm,
    [property: JsonPropertyName("hash")] string Hash,
    [property: JsonPropertyName("display_text")] string DisplayText,
    [property: JsonPropertyName("expires_in_seconds")] int ExpiresInSeconds);

internal sealed record SignRequestCreated(
    [property: JsonPropertyName("request_id")] string? RequestId,
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("expires_at")] DateTimeOffset? ExpiresAt);

internal sealed record SignRequestState(
    [property: JsonPropertyName("request_id")] string? RequestId,
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("signature_id")] string? SignatureId,
    [property: JsonPropertyName("reason")] string? Reason);

[JsonSerializable(typeof(SignRequestCreate))]
[JsonSerializable(typeof(SignRequestCreated))]
[JsonSerializable(typeof(SignRequestState))]
internal sealed partial class SignRequestJsonContext : JsonSerializerContext;
