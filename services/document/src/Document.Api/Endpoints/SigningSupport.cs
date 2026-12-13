using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Document.Application.Signing;
using Gddd.Errors;
using Gddd.Signing;
using Gddd.Time;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Extensions.Caching.Distributed;

namespace Gddd.Document.Api.Endpoints;

/// <summary>
/// Idempotency-Key (docs/04 mục 1.6) cho POST /signing-requests, /admin/signing-requests, /admin/signer-bindings:
/// lưu băm thân yêu cầu và phản hồi 24 giờ; cùng khoá cùng thân trả đúng phản hồi lần đầu (200, Idempotent-Replay);
/// đang xử lý trả 409 CONFLICT_DUPLICATE kèm Retry-After: 2; khác thân trả IDEMPOTENCY_KEY_REUSED. Khoá gắn với
/// người gọi. CẦN CHỐT: T2.6-IDEMPOTENCY-STORE — bộ nhớ đệm phân tán là Redis khi chạy nhiều bản; hiện là bộ nhớ trong
/// tiến trình (AddDistributedMemoryCache).
/// </summary>
internal sealed class IdempotencyGuard(IDistributedCache cache, TimeProvider time)
{
    /// <summary>Thời hạn giữ khoá (docs/04 mục 1.6: 24 giờ).</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    private const string Processing = "processing";
    private const string Completed = "completed";

    /// <summary>Header Idempotency-Key, tối đa 64 ký tự. Thiếu thì IDEMPOTENCY_KEY_REQUIRED.</summary>
    public static string RequireKey(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        var key = http.Request.Headers["Idempotency-Key"].ToString();
        if (key.Length == 0)
        {
            throw new GdddException(ErrorCodes.IdempotencyKeyRequired);
        }

        return key.Length > 64 ? throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("Idempotency-Key", "max_length")]) : key;
    }

    /// <summary>
    /// Bắt đầu xử lý: null khi khoá mới (đã đặt dấu đang xử lý); ngược lại là phản hồi phát lại hoặc 409.
    /// </summary>
    public async Task<IResult?> BeginAsync(HttpContext http, string scope, string key, byte[] body)
    {
        var cacheKey = CacheKey(scope, key);
        var hash = Convert.ToHexString(SHA256.HashData(body));
        var stored = await cache.GetStringAsync(cacheKey, http.RequestAborted).ConfigureAwait(false);
        if (stored is null)
        {
            await SetAsync(http, cacheKey, new JsonObject { ["state"] = Processing, ["body_hash"] = hash }).ConfigureAwait(false);
            return null;
        }

        var record = JsonNode.Parse(stored)!.AsObject();
        if (record["body_hash"]!.GetValue<string>() != hash)
        {
            throw new GdddException(ErrorCodes.IdempotencyKeyReused);
        }

        if (record["state"]!.GetValue<string>() == Processing)
        {
            http.Response.Headers.RetryAfter = "2";
            var error = ErrorResponses.Create(ErrorCodes.ConflictDuplicate, http.TraceIdentifier, time.GetUtcNow());
            return Results.Json(error, ErrorJsonContext.Default.ErrorResponse, statusCode: StatusCodes.Status409Conflict);
        }

        http.Response.Headers["Idempotent-Replay"] = "true";
        return Results.Content(record["data"]!.GetValue<string>(), "application/json; charset=utf-8", statusCode: StatusCodes.Status200OK);
    }

    /// <summary>Lưu phản hồi đã trả.</summary>
    public Task CompleteAsync(HttpContext http, string scope, string key, byte[] body, string responseJson) =>
        SetAsync(http, CacheKey(scope, key), new JsonObject
        {
            ["state"] = Completed,
            ["body_hash"] = Convert.ToHexString(SHA256.HashData(body)),
            ["data"] = responseJson,
        });

    /// <summary>Bỏ dấu đang xử lý khi lần xử lý lỗi (client thử lại được với cùng khoá).</summary>
    public Task AbortAsync(string scope, string key) => cache.RemoveAsync(CacheKey(scope, key), CancellationToken.None);

    private Task SetAsync(HttpContext http, string cacheKey, JsonObject record) =>
        cache.SetStringAsync(cacheKey, record.ToJsonString(), new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = Retention }, http.RequestAborted);

    private static string CacheKey(string scope, string key) => $"document:idempotency:{scope}:{key}";
}

/// <summary>
/// Đổi <see cref="SignerCertificateNotRegisteredException"/> sang thân lỗi chuẩn mục 1.4 (422
/// SIGNER_CERTIFICATE_NOT_REGISTERED). Cục bộ vì Gddd.Errors chưa có mã này (task platform-infra đang thêm); có
/// rồi thì bỏ lớp này và ném GdddException.
/// </summary>
internal sealed class SignerCertificateErrorHandler(TimeProvider time) : IExceptionHandler
{
    /// <inheritdoc />
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not SignerCertificateNotRegisteredException error)
        {
            return false;
        }

        var response = new ErrorResponse(new ErrorBody
        {
            Code = SignerCertificateNotRegisteredException.Code,
            Message = SignerCertificateNotRegisteredException.DefaultMessage,
            Details = error.Details.Count > 0 ? error.Details : null,
            RequestId = httpContext.TraceIdentifier,
            OccurredAt = VietnamTime.ToDisplayRfc3339(time.GetUtcNow()),
            DocUrl = ErrorResponses.DocUrlPrefix + SignerCertificateNotRegisteredException.Code,
        });
        httpContext.Response.StatusCode = SignerCertificateNotRegisteredException.HttpStatus;
        await httpContext.Response.WriteAsJsonAsync(response, ErrorJsonContext.Default.ErrorResponse, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return true;
    }
}

/// <summary>Đọc và kiểm dạng thân yêu cầu JSON của nhóm đường ký số (hợp đồng additionalProperties: false).</summary>
internal static partial class SigningJson
{
    /// <summary>Giới hạn thân yêu cầu của các đường ký số (đối tượng được ký là thân thao tác nghiệp vụ, không có tệp).</summary>
    public const int MaxBodyBytes = 1024 * 1024;

    /// <summary>Đọc nguyên văn thân yêu cầu.</summary>
    public static async Task<byte[]> ReadRawAsync(HttpContext http)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await http.Request.Body.ReadAsync(chunk, http.RequestAborted).ConfigureAwait(false)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxBodyBytes)
            {
                throw Invalid("body", "too_large");
            }
        }

        return buffer.ToArray();
    }

    /// <summary>Đối tượng JSON I-JSON (khoá không trùng, số trong miền double); sai thì VALIDATION_FAILED.</summary>
    public static JsonObject ParseObject(byte[] raw)
    {
        try
        {
            _ = JsonCanonicalizer.Canonicalize(raw);
            return JsonNode.Parse(raw) as JsonObject ?? throw Invalid("body", "not_object");
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or InvalidOperationException)
        {
            throw Invalid("body", "invalid_json");
        }
    }

    /// <summary>Trường ngoài <paramref name="allowed"/>: VALIDATION_FAILED unknown_field.</summary>
    public static void RequireOnly(JsonObject body, string prefix, params string[] allowed)
    {
        var unknown = body.Select(p => p.Key).Where(k => !allowed.Contains(k, StringComparer.Ordinal)).ToList();
        if (unknown.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [.. unknown.Select(k => new ErrorDetail(prefix + k, "unknown_field"))]);
        }
    }

    /// <summary>Chuỗi bắt buộc dài 1..<paramref name="max"/> (sau khi bỏ khoảng trắng hai đầu vẫn khác rỗng).</summary>
    public static string RequiredString(JsonObject body, string name, string field, int max)
    {
        var value = OptionalString(body, name, field, max);
        return value ?? throw Invalid(field, "required");
    }

    /// <summary>Chuỗi tuỳ chọn; có mặt thì phải là chuỗi dài 1..<paramref name="max"/>.</summary>
    public static string? OptionalString(JsonObject body, string name, string field, int max)
    {
        if (!body.TryGetPropertyValue(name, out var node) || node is null)
        {
            return null;
        }

        if (node is not JsonValue v || !v.TryGetValue<string>(out var s))
        {
            throw Invalid(field, "invalid_type");
        }

        if (string.IsNullOrWhiteSpace(s))
        {
            throw Invalid(field, "required");
        }

        return s.Length > max ? throw Invalid(field, "max_length") : s;
    }

    /// <summary>UUID tuỳ chọn.</summary>
    public static Guid? OptionalUuid(JsonObject body, string name, string field) =>
        OptionalString(body, name, field, 64) is { } s
            ? Guid.TryParse(s, CultureInfo.InvariantCulture, out var id) && id != Guid.Empty ? id : throw Invalid(field, "invalid_uuid")
            : null;

    /// <summary>Mã thao tác dạng <c>miền.việc</c> (SignedObjectInput.action_code).</summary>
    public static bool IsActionCode(string value) => ActionCodePattern().IsMatch(value);

    /// <summary>Lỗi một trường.</summary>
    public static GdddException Invalid(string field, string issue) =>
        new(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, issue)]);

    /// <summary>
    /// If-Match dạng <c>"3"</c>, <c>W/"3"</c> hoặc <c>3</c>; thiếu hoặc sai: VALIDATION_FAILED trên header If-Match
    /// (docs/09 mục 9.4a).
    /// </summary>
    public static int IfMatch(HttpContext http)
    {
        var raw = http.Request.Headers.IfMatch.ToString();
        try
        {
            return SignedAction.NormalizeTargetVersion(raw) is { } version
                && int.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : throw Invalid("If-Match", "required");
        }
        catch (ArgumentException)
        {
            throw Invalid("If-Match", "invalid_value");
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)+$", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex ActionCodePattern();
}
