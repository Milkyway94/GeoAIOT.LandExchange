using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Time;
using Transaction.Domain;
using Microsoft.Extensions.Caching.Distributed;

namespace Transaction.Api.Endpoints;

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

    /// <summary><c>{"data": [...], "meta": PageMeta}</c>.</summary>
    public static IResult Page(JsonArray items, int page, int pageSize, int total) =>
        new JsonResult(new JsonObject
        {
            ["data"] = items,
            ["meta"] = new JsonObject
            {
                ["page"] = page,
                ["page_size"] = pageSize,
                ["total_items"] = total,
                ["total_pages"] = total == 0 ? 0 : (total + pageSize - 1) / pageSize,
            },
        }, StatusCodes.Status200OK, null);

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

    /// <summary>
    /// Header If-Match: "&lt;version&gt;" (docs/04 mục 1.8). Thiếu thì VALIDATION_FAILED issue <c>required</c>; có mà không
    /// đọc được số version thì VALIDATION_FAILED issue <c>invalid_format</c> (docs/04 QT-VD1, task T2.C13).
    /// </summary>
    public static int IfMatch(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        var raw = http.Request.Headers.IfMatch.ToString().Trim();
        if (raw.Length == 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("If-Match", "required")]);
        }

        if (raw.StartsWith("W/", StringComparison.Ordinal))
        {
            raw = raw[2..];
        }

        return int.TryParse(raw.Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out var v)
            ? v
            : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("If-Match", "invalid_format")]);
    }

    /// <summary>ETag "&lt;version&gt;" (docs/04 mục 1.8).</summary>
    public static string ETag(int version) => version.ToString(CultureInfo.InvariantCulture);

    /// <summary>Thời điểm theo giờ Việt Nam, RFC 3339.</summary>
    public static string? Time(DateTimeOffset? value) => value is { } v ? VietnamTime.ToDisplayRfc3339(v) : null;

    /// <summary>Ngày yyyy-MM-dd.</summary>
    public static string? Day(DateOnly? value) => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Mảng chuỗi JSON.</summary>
    public static JsonArray Array(IEnumerable<string> values) => new([.. values.Select(v => (JsonNode?)JsonValue.Create(v))]);

    /// <summary>Phản hồi phân trang kèm meta.scope_filtered và meta.facets khi có.</summary>
    public static IResult Page(Transaction.Application.PageResult result, int page, int pageSize)
    {
        ArgumentNullException.ThrowIfNull(result);
        var meta = new JsonObject
        {
            ["page"] = page,
            ["page_size"] = pageSize,
            ["total_items"] = result.Total,
            ["total_pages"] = result.Total == 0 ? 0 : (result.Total + pageSize - 1) / pageSize,
        };
        if (result.ScopeFiltered)
        {
            meta["scope_filtered"] = true;
        }

        if (result.Facets is not null)
        {
            meta["facets"] = result.Facets;
        }

        foreach (var (key, value) in result.ExtraMeta ?? [])
        {
            meta[key] = value?.DeepClone();
        }

        return new JsonResult(new JsonObject { ["data"] = new JsonArray([.. result.Items]), ["meta"] = meta }, StatusCodes.Status200OK, null);
    }

    /// <summary>Vỏ tuỳ ý (data và meta).</summary>
    public static IResult Envelope(JsonNode data, JsonObject meta, string? etagVersion = null) =>
        new JsonResult(new JsonObject { ["data"] = data, ["meta"] = meta }, StatusCodes.Status200OK, etagVersion);

    /// <summary>QT-MD5: meta.ignored_fields liệt kê trường chỉ đọc client gửi lên đã bị bỏ qua (mảng rỗng khi không có).</summary>
    public static JsonObject IgnoredFieldsMeta(JsonObject body, IEnumerable<string> readOnlyFields)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(readOnlyFields);
        return new JsonObject { ["ignored_fields"] = Array(readOnlyFields.Where(body.ContainsKey)) };
    }

    /// <summary>Tham số truy vấn lặp lại hoặc phân tách bằng dấu phẩy.</summary>
    public static IReadOnlyList<string> QueryList(HttpContext http, string name)
    {
        ArgumentNullException.ThrowIfNull(http);
        return [.. http.Request.Query[name].SelectMany(v => (v ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))];
    }

    /// <summary>Danh sách enum trong truy vấn.</summary>
    public static IReadOnlyList<TEnum> QueryEnums<TEnum>(HttpContext http, string name)
        where TEnum : struct, Enum =>
        [.. QueryList(http, name).Select(s => EnumText.TryParse<TEnum>(s, out var e) ? e : throw Invalid(name))];

    /// <summary>Chuỗi trong truy vấn.</summary>
    public static string? QueryStr(HttpContext http, string name)
    {
        ArgumentNullException.ThrowIfNull(http);
        var v = http.Request.Query[name].ToString();
        return v.Length == 0 ? null : v;
    }

    /// <summary>Boolean trong truy vấn.</summary>
    public static bool? QueryBool(HttpContext http, string name) =>
        QueryStr(http, name) is { } s ? (bool.TryParse(s, out var b) ? b : throw Invalid(name)) : null;

    /// <summary>Số nguyên 64 bit trong truy vấn.</summary>
    public static long? QueryLong(HttpContext http, string name) =>
        QueryStr(http, name) is { } s ? (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v >= 0 ? v : throw Invalid(name)) : null;

    /// <summary>Số thập phân trong truy vấn.</summary>
    public static decimal? QueryDecimal(HttpContext http, string name) =>
        QueryStr(http, name) is { } s ? (decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && v >= 0 ? v : throw Invalid(name)) : null;

    /// <summary>Ngày yyyy-MM-dd trong truy vấn.</summary>
    public static DateOnly? QueryDate(HttpContext http, string name) =>
        QueryStr(http, name) is { } s
            ? (DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : throw Invalid(name))
            : null;

    /// <summary>Số trong thân (decimal).</summary>
    public static decimal? Dec(JsonObject body, string name) => body[name] switch
    {
        null => null,
        JsonValue v when v.TryGetValue<decimal>(out var d) => d,
        _ => throw Invalid(name),
    };

    /// <summary>Số nguyên 64 bit trong thân.</summary>
    public static long? Long(JsonObject body, string name) => body[name] switch
    {
        null => null,
        JsonValue v when v.TryGetValue<long>(out var d) => d,
        JsonValue v when v.TryGetValue<decimal>(out var m) && m == decimal.Truncate(m) => (long)m,
        _ => throw Invalid(name),
    };

    /// <summary>Header If-Match nếu có.</summary>
    public static int? IfMatchOptional(HttpContext http) =>
        http.Request.Headers.IfMatch.Count == 0 ? null : IfMatch(http);

    /// <summary>Trường bắt buộc kiểu chuỗi.</summary>
    public static string RequiredStr(JsonObject body, string name) =>
        Str(body, name) is { Length: > 0 } s ? s : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(name, "required")]);

    /// <summary>
    /// Thân đóng (additionalProperties: false trong hợp đồng): trường ngoài <paramref name="allowed"/> trả VALIDATION_FAILED
    /// (400) với issue unknown_field.
    /// </summary>
    public static void RequireOnly(JsonObject body, params string[] allowed)
    {
        ArgumentNullException.ThrowIfNull(body);
        var unknown = body.Select(p => p.Key).Where(k => !allowed.Contains(k, StringComparer.Ordinal)).ToList();
        if (unknown.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [.. unknown.Select(k => new ErrorDetail(k, "unknown_field"))]);
        }
    }

    /// <summary>Lỗi trường sai.</summary>
    public static GdddException Invalid(string name) => new(ErrorCodes.ValidationFailed, details: [new ErrorDetail(name, "invalid")]);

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
/// Idempotency-Key (docs/04 mục 1.6): lưu băm thân yêu cầu và phản hồi 24 giờ; cùng khoá khác thân trả
/// IDEMPOTENCY_KEY_REUSED. Khoá gắn với người gọi để hai người không đụng khoá của nhau.
/// CẦN CHỐT: T2.6-IDEMPOTENCY-STORE — bộ nhớ đệm phân tán là Redis khi chạy nhiều bản; hiện dùng bộ nhớ trong tiến trình.
/// </summary>
internal sealed class IdempotencyGuard(IDistributedCache cache)
{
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

    /// <summary>
    /// Header Idempotency-Key tuỳ chọn (docs/04 mục 1.6 "Nhận tuỳ chọn", QT-RC1, task T2.C13): không có thì null, có thì
    /// kiểm như <see cref="RequireKey"/>.
    /// </summary>
    public static string? OptionalKey(HttpContext http) =>
        http.Request.Headers["Idempotency-Key"].ToString().Length == 0 ? null : RequireKey(http);

    /// <summary>Phát lại phản hồi đã lưu; null khi khoá chưa dùng. Khoá dùng với thân khác trả IDEMPOTENCY_KEY_REUSED.</summary>
    public async Task<IResult?> ReplayAsync(HttpContext http, string scope, string key, JsonObject body)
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
        return Http.Data(record["data"]?.DeepClone());
    }

    /// <summary>Lưu kết quả (đã bỏ trường bí mật).</summary>
    public Task StoreAsync(HttpContext http, string scope, string key, JsonObject body, JsonObject data, params string[] secretFields)
    {
        var copy = data.DeepClone().AsObject();
        foreach (var field in secretFields)
        {
            copy.Remove(field);
        }

        var record = new JsonObject { ["body_hash"] = Hash(body), ["data"] = copy };
        return cache.SetStringAsync(CacheKey(scope, key), record.ToJsonString(), new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = Retention }, http.RequestAborted);
    }

    private static string CacheKey(string scope, string key) => $"transaction:idempotency:{scope}:{key}";

    private static string Hash(JsonObject body) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body.ToJsonString())));
}
