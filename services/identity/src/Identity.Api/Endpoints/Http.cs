using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Time;
using Identity.Domain;
using Microsoft.Extensions.Caching.Distributed;

namespace Identity.Api.Endpoints;

/// <summary>Vỏ phản hồi và đọc thân yêu cầu (docs/04 mục 1.4, 1.5). Dùng JsonNode, không phản chiếu kiểu.</summary>
internal static class Http
{
    /// <summary>Cỡ trang mặc định.</summary>
    public const int DefaultPageSize = 20;

    /// <summary>Cỡ trang tối đa.</summary>
    public const int MaxPageSize = 100;

    /// <summary><c>{"data": ...}</c>.</summary>
    public static IResult Data(JsonNode? data, int status = StatusCodes.Status200OK, string? etagVersion = null) =>
        new JsonResult(new JsonObject { ["data"] = data }, status, etagVersion);

    /// <summary><c>{"data": [...], "meta": PageMeta}</c>; <paramref name="extraMeta"/> thêm trường vào meta.</summary>
    public static IResult Page(JsonArray items, int page, int pageSize, int total, JsonObject? extraMeta = null)
    {
        var meta = new JsonObject
        {
            ["page"] = page,
            ["page_size"] = pageSize,
            ["total_items"] = total,
            ["total_pages"] = total == 0 ? 0 : (total + pageSize - 1) / pageSize,
        };
        if (extraMeta is not null)
        {
            foreach (var (key, value) in extraMeta)
            {
                meta[key] = value?.DeepClone();
            }
        }

        return new JsonResult(new JsonObject { ["data"] = items, ["meta"] = meta }, StatusCodes.Status200OK, null);
    }

    /// <summary>Tham số truy vấn dạng danh sách phân tách bằng dấu phẩy (style form, explode false); trống là null.</summary>
    public static IReadOnlyList<string>? QueryList(HttpContext http, string name)
    {
        ArgumentNullException.ThrowIfNull(http);
        var raw = string.Join(',', http.Request.Query[name].ToArray());
        if (raw.Length == 0)
        {
            return null;
        }

        var items = raw.Split(',', StringSplitOptions.TrimEntries);
        return items.Any(i => i.Length == 0)
            ? throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(name, "invalid")])
            : items.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>Tham số truy vấn chuỗi; trống là null.</summary>
    public static string? QueryString(HttpContext http, string name)
    {
        ArgumentNullException.ThrowIfNull(http);
        var raw = http.Request.Query[name].ToString();
        return raw.Length == 0 ? null : raw;
    }

    /// <summary>Tham số truy vấn UUID; sai định dạng trả VALIDATION_FAILED.</summary>
    public static Guid? QueryUuid(HttpContext http, string name) =>
        QueryString(http, name) is { } raw
            ? Guid.TryParse(raw, out var id) ? id : throw Invalid(name)
            : null;

    /// <summary>Tham số truy vấn boolean (true, false).</summary>
    public static bool? QueryBool(HttpContext http, string name) => QueryString(http, name) switch
    {
        null => null,
        "true" => true,
        "false" => false,
        _ => throw Invalid(name),
    };

    /// <summary>Tham số page, page_size (common.yaml).</summary>
    public static (int Page, int PageSize) Paging(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        var page = ParseInt(http, "page", 1);
        var size = ParseInt(http, "page_size", DefaultPageSize);
        if (page < 1 || size < 1 || size > MaxPageSize)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(page < 1 ? "page" : "page_size", "out_of_range")]);
        }

        return (page, size);
    }

    /// <summary>Thân JSON là một đối tượng; rỗng hoặc sai cú pháp trả VALIDATION_FAILED.</summary>
    public static async Task<JsonObject> BodyAsync(HttpContext http, bool allowEmpty = false)
    {
        ArgumentNullException.ThrowIfNull(http);
        try
        {
            if (allowEmpty && http.Request.ContentLength is 0 or null && !http.Request.Headers.ContainsKey("Transfer-Encoding"))
            {
                return [];
            }

            var node = await JsonNode.ParseAsync(http.Request.Body, cancellationToken: http.RequestAborted).ConfigureAwait(false);
            return node as JsonObject ?? throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "must_be_object")]);
        }
        catch (JsonException ex)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "invalid_json")], innerException: ex);
        }
    }

    /// <summary>
    /// Thân yêu cầu chỉ có các trường <paramref name="allowed"/> (lược đồ có additionalProperties: false trong
    /// contracts/openapi). Trường lạ trả VALIDATION_FAILED, mỗi trường một chi tiết "unknown_field".
    /// </summary>
    public static JsonObject Only(JsonObject body, params string[] allowed)
    {
        ArgumentNullException.ThrowIfNull(body);
        var unknown = body.Select(p => p.Key).Where(k => !allowed.Contains(k, StringComparer.Ordinal)).ToList();
        return unknown.Count == 0
            ? body
            : throw new GdddException(ErrorCodes.ValidationFailed, details: [.. unknown.Select(k => new ErrorDetail(k, "unknown_field"))]);
    }

    /// <summary>Chuỗi; sai kiểu trả VALIDATION_FAILED.</summary>
    public static string? Str(JsonObject body, string name) => body[name] switch
    {
        null => null,
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        _ => throw Invalid(name),
    };

    /// <summary>UUID.</summary>
    public static Guid? Uuid(JsonObject body, string name) =>
        Str(body, name) is { } s ? (Guid.TryParse(s, out var g) ? g : throw Invalid(name)) : null;

    /// <summary>Boolean.</summary>
    public static bool? Bool(JsonObject body, string name) => body[name] switch
    {
        null => null,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        _ => throw Invalid(name),
    };

    /// <summary>Ngày yyyy-MM-dd.</summary>
    public static DateOnly? Date(JsonObject body, string name) =>
        Str(body, name) is { } s
            ? (DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : throw Invalid(name))
            : null;

    /// <summary>Mảng chuỗi.</summary>
    public static IReadOnlyList<string>? Strings(JsonObject body, string name) => body[name] switch
    {
        null => null,
        JsonArray a => a.Select(n => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : throw Invalid(name)).ToList(),
        _ => throw Invalid(name),
    };

    /// <summary>Mảng enum dạng snake_case.</summary>
    public static IReadOnlyList<TEnum>? Enums<TEnum>(JsonObject body, string name)
        where TEnum : struct, Enum =>
        Strings(body, name)?.Select(s => EnumText.TryParse<TEnum>(s, out var e) ? e : throw Invalid(name)).ToList();

    /// <summary>Enum dạng snake_case.</summary>
    public static TEnum? Enum<TEnum>(string? text, string name)
        where TEnum : struct, Enum =>
        text is null ? null : EnumText.TryParse<TEnum>(text, out var e) ? e : throw Invalid(name);

    /// <summary>Header If-Match: "&lt;version&gt;" (docs/04 mục 1.8). Thiếu thì VALIDATION_FAILED.</summary>
    public static int IfMatch(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        var raw = http.Request.Headers.IfMatch.ToString().Trim();
        if (raw.StartsWith("W/", StringComparison.Ordinal))
        {
            raw = raw[2..];
        }

        return int.TryParse(raw.Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out var v)
            ? v
            : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("If-Match", "required")]);
    }

    /// <summary>Thời điểm theo giờ Việt Nam, RFC 3339.</summary>
    public static string? Time(DateTimeOffset? value) => value is { } v ? VietnamTime.ToDisplayRfc3339(v) : null;

    /// <summary>Ngày yyyy-MM-dd.</summary>
    public static string? Day(DateOnly? value) => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Mảng chuỗi JSON.</summary>
    public static JsonArray Array(IEnumerable<string> values) => new([.. values.Select(v => (JsonNode?)JsonValue.Create(v))]);

    private static GdddException Invalid(string name) => new(ErrorCodes.ValidationFailed, details: [new ErrorDetail(name, "invalid")]);

    private static int ParseInt(HttpContext http, string name, int fallback)
    {
        var raw = http.Request.Query[name].ToString();
        if (raw.Length == 0)
        {
            return fallback;
        }

        return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var v)
            ? v
            : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(name, "invalid")]);
    }

    private sealed class JsonResult(JsonObject body, int status, string? etagVersion) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.StatusCode = status;
            httpContext.Response.ContentType = "application/json; charset=utf-8";
            if (etagVersion is not null)
            {
                httpContext.Response.Headers.ETag = $"\"{etagVersion}\"";
            }

            await httpContext.Response.WriteAsync(body.ToJsonString(), httpContext.RequestAborted).ConfigureAwait(false);
        }
    }
}

/// <summary>
/// Idempotency-Key cho các thao tác tạo tài khoản và đặt lại (docs/04 mục 1.6). Lưu băm thân yêu cầu và phản hồi đã
/// bỏ mật khẩu tạm (QT-AU23: không lưu dạng rõ ở đâu): bản phát lại không có one_time_password, có thêm
/// one_time_password_redelivered: false (docs/04 mục 1.6, ngoại lệ T2.C2). CẦN CHỐT: T2.2-AUTH-STATE-STORE — bộ
/// nhớ đệm phân tán là Redis khi chạy nhiều bản.
/// </summary>
internal sealed class IdempotencyGuard(IDistributedCache cache)
{
    /// <summary>Trường bí mật dùng một lần, không lưu cùng khoá chống lặp.</summary>
    public static readonly string[] OneTimePasswordFields = ["one_time_password"];

    /// <summary>Thời hạn giữ khoá (docs/04 mục 1.6: 24 giờ).</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    /// <summary>Header Idempotency-Key, tối đa 64 ký tự. Thiếu thì IDEMPOTENCY_KEY_REQUIRED.</summary>
    public static string RequireKey(HttpContext http)
    {
        var key = http.Request.Headers["Idempotency-Key"].ToString();
        if (key.Length == 0)
        {
            throw new GdddException(ErrorCodes.IdempotencyKeyRequired);
        }

        return key.Length > 64 ? throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("Idempotency-Key", "max_length")]) : key;
    }

    /// <summary>Phát lại phản hồi đã lưu; null khi khoá chưa dùng. Khoá dùng với thân khác trả IDEMPOTENCY_KEY_REUSED.</summary>
    public async Task<IResult?> ReplayAsync(HttpContext http, string scope, string key, JsonObject body, int status = StatusCodes.Status200OK)
    {
        var stored = await cache.GetStringAsync(CacheKey(scope, key), http.RequestAborted).ConfigureAwait(false);
        if (stored is null)
        {
            return null;
        }

        var record = JsonNode.Parse(stored)!.AsObject();
        if (record["body_hash"]!.GetValue<string>() != Hash(body))
        {
            throw new GdddException(ErrorCodes.IdempotencyKeyReused);
        }

        http.Response.Headers["Idempotent-Replay"] = "true";
        return Http.Data(record["data"]?.DeepClone(), status);
    }

    /// <summary>Lưu kết quả (đã bỏ trường bí mật).</summary>
    public Task StoreAsync(HttpContext http, string scope, string key, JsonObject body, JsonObject data, params string[] secretFields)
    {
        var copy = data.DeepClone().AsObject();
        foreach (var field in secretFields)
        {
            copy.Remove(field);
        }

        if (secretFields.Contains("one_time_password", StringComparer.Ordinal))
        {
            copy["one_time_password_redelivered"] = false;
        }

        var record = new JsonObject { ["body_hash"] = Hash(body), ["data"] = copy };
        return cache.SetStringAsync(CacheKey(scope, key), record.ToJsonString(), new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = Retention }, http.RequestAborted);
    }

    private static string CacheKey(string scope, string key) => $"identity:idempotency:{scope}:{key}";

    private static string Hash(JsonObject body) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body.ToJsonString())));
}
