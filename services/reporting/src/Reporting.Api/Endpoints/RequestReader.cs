using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Gddd.Errors;
using Gddd.Reporting.Application;

namespace Gddd.Reporting.Api.Endpoints;

/// <summary>Kiểu JSON trả về (System.Text.Json sinh sẵn, không phản chiếu).</summary>
[JsonSerializable(typeof(JsonObject))]
[JsonSerializable(typeof(JsonNode))]
internal sealed partial class ReportingJsonContext : JsonSerializerContext;

/// <summary>
/// Đọc tham số truy vấn, header và thân yêu cầu. Sai định dạng là 400 VALIDATION_FAILED kèm tên trường (docs/04 mục
/// 1.5), không để khung mặc định trả lỗi không theo hợp đồng.
/// </summary>
internal static class RequestReader
{
    /// <summary>Kích thước thân tối đa (thân của các endpoint này nhỏ).</summary>
    public const int MaxBodyBytes = 64 * 1024;

    public static string? Text(HttpContext http, string name) =>
        http.Request.Query.TryGetValue(name, out var v) && v.Count > 0 && !string.IsNullOrWhiteSpace(v[0]) ? v[0]!.Trim() : null;

    public static DateOnly? Date(HttpContext http, string name)
    {
        var text = Text(http, name);
        if (text is null)
        {
            return null;
        }

        return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw Invalid(name);
    }

    public static int Int(HttpContext http, string name, int defaultValue, int min, int max)
    {
        var text = Text(http, name);
        if (text is null)
        {
            return defaultValue;
        }

        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max
            ? value
            : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(name, "out_of_range")]);
    }

    public static Guid? Uuid(HttpContext http, string name)
    {
        var text = Text(http, name);
        return text is null ? null : Guid.TryParse(text, out var id) ? id : throw Invalid(name);
    }

    /// <summary>Tham số lặp (<c>case_type=a&amp;case_type=b</c>) hoặc phân tách dấu phẩy.</summary>
    public static List<string> Many(HttpContext http, string name) =>
        http.Request.Query.TryGetValue(name, out var values)
            ? [.. values.SelectMany(v => (v ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))]
            : [];

    public static PageRequest Page(HttpContext http) =>
        new(Int(http, "page", 1, 1, int.MaxValue / PageRequest.MaxPageSize), Int(http, "page_size", PageRequest.DefaultPageSize, 1, PageRequest.MaxPageSize));

    public static string? Header(HttpContext http, string name) =>
        http.Request.Headers.TryGetValue(name, out var v) && !string.IsNullOrWhiteSpace(v.ToString()) ? v.ToString() : null;

    /// <summary>Thân JSON dạng object; thiếu hoặc sai là 400.</summary>
    public static async Task<JsonObject> BodyAsync(HttpContext http)
    {
        if (http.Request.ContentLength is > MaxBodyBytes)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "too_large")]);
        }

        try
        {
            using var buffer = new MemoryStream();
            await http.Request.Body.CopyToAsync(buffer, http.RequestAborted);
            if (buffer.Length > MaxBodyBytes)
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "too_large")]);
            }

            return buffer.Length == 0
                ? throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "required")])
                : JsonNode.Parse(buffer.ToArray()) as JsonObject
                    ?? throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "invalid_json")]);
        }
        catch (JsonException ex)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "invalid_json")], innerException: ex);
        }
    }

    public static string? String(JsonObject body, string name, bool required = false)
    {
        var node = body[name];
        if (node is null)
        {
            return required ? throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(name, "required")]) : null;
        }

        return node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : throw Invalid(name);
    }

    public static bool? Bool(JsonObject body, string name) => body[name] switch
    {
        null => null,
        JsonValue v when v.GetValueKind() is JsonValueKind.True or JsonValueKind.False => v.GetValue<bool>(),
        _ => throw Invalid(name),
    };

    public static int? Integer(JsonObject body, string name) => body[name] switch
    {
        null => null,
        JsonValue v when v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<int>(out var i) => i,
        _ => throw Invalid(name),
    };

    public static decimal? Decimal(JsonObject body, string name) => body[name] switch
    {
        null => null,
        JsonValue v when v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<decimal>(out var d) => d,
        _ => throw Invalid(name),
    };

    public static GdddException Invalid(string name) => new(ErrorCodes.ValidationFailed, details: [new ErrorDetail(name, "invalid_value")]);
}
