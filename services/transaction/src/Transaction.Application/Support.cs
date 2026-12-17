using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Gddd.Errors;
using Gddd.Time;

namespace Transaction.Application;

/// <summary>Dựng lỗi theo Gddd.Errors (docs/04 mục 1.5).</summary>
public static class Errors
{
    /// <summary>Chi tiết lỗi kèm giá trị chuỗi.</summary>
    public static ErrorDetail Detail(string field, string issue, string? value = null) =>
        new(field, issue, value is null ? null : JsonSerializer.SerializeToElement(value, SupportJsonContext.Default.String));

    /// <summary>VALIDATION_FAILED cho một trường.</summary>
    public static GdddException Validation(string field, string issue) =>
        new(ErrorCodes.ValidationFailed, details: [Detail(field, issue)]);

    /// <summary>NOT_FOUND.</summary>
    public static GdddException NotFound() => new(ErrorCodes.NotFound);

    /// <summary>details[].issue của QT-AC10a: mã lý do từ chối không có trong danh mục.</summary>
    public const string RejectReasonUnknown = "unknown";

    /// <summary>details[].issue của QT-AC10a: mã lý do từ chối có nhưng đã ngừng dùng (reject_reason.is_active = false).</summary>
    public const string RejectReasonInactive = "inactive";

    /// <summary>422 CASE_REJECT_REASON_REQUIRED kèm details trường reject_reason_code (QT-AC10a).</summary>
    public static GdddException RejectReason(string issue, Exception? innerException = null) =>
        new(ErrorCodes.CaseRejectReasonRequired, details: [Detail("reject_reason_code", issue)], innerException: innerException);

    /// <summary>CASE_INVALID_TRANSITION cho thao tác không đổi trạng thái nhưng không nhận ở trạng thái hiện tại.</summary>
    public static GdddException ActionNotAllowedInState(Domain.CaseState current) =>
        new(ErrorCodes.CaseInvalidTransition, details: [Detail("state", "current", Domain.EnumText.Of(current))]);

    /// <summary>CASE_INVALID_TRANSITION kèm trạng thái hiện tại.</summary>
    public static GdddException InvalidTransition(Domain.CaseState from, Domain.CaseState to) =>
        new(ErrorCodes.CaseInvalidTransition, details:
        [
            Detail("state", "current", Domain.EnumText.Of(from)),
            Detail("target_state", "not_allowed", Domain.EnumText.Of(to)),
        ]);
}

/// <summary>Định dạng giá trị JSON theo docs/04 mục 1.4.</summary>
public static class Json
{
    /// <summary>Thời điểm theo giờ Việt Nam, RFC 3339; null giữ null.</summary>
    public static JsonNode? Time(DateTimeOffset? value) => value is { } v ? JsonValue.Create(VietnamTime.ToDisplayRfc3339(v)) : null;

    /// <summary>Ngày yyyy-MM-dd.</summary>
    public static JsonNode? Day(DateOnly? value) => value is { } d ? JsonValue.Create(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) : null;

    /// <summary>Tiền đồng (numeric(18,0)) thành số nguyên.</summary>
    public static JsonNode? Money(decimal? value) => value is { } v ? JsonValue.Create((long)v) : null;

    /// <summary>Số thập phân.</summary>
    public static JsonNode? Number(decimal? value) => value is { } v ? JsonValue.Create(v) : null;

    /// <summary>Chuỗi hoặc null.</summary>
    public static JsonNode? Text(string? value) => value is null ? null : JsonValue.Create(value);

    /// <summary>UUID hoặc null.</summary>
    public static JsonNode? Id(Guid? value) => value is { } g ? JsonValue.Create(g.ToString("D")) : null;

    /// <summary>Mảng chuỗi.</summary>
    public static JsonArray Strings(IEnumerable<string> values) => new([.. values.Select(v => (JsonNode?)JsonValue.Create(v))]);

    /// <summary>Đọc jsonb dạng đối tượng; sai dạng thì đối tượng rỗng.</summary>
    public static JsonObject ParseObject(string? json)
    {
        try
        {
            return json is null ? [] : JsonNode.Parse(json) as JsonObject ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>
/// Băm SHA-256 của bản tuần tự hoá chuẩn (khoá sắp theo thứ tự byte, không khoảng trắng) của bản ghi quyết định
/// (docs/09 mục 9.6: record_hash). Cách tuần tự hoá giống land-parcel-service, không được đổi.
/// </summary>
public static class RecordHash
{
    /// <summary>Phiên bản cách tuần tự hoá.</summary>
    public const int CanonicalizationVersion = 1;

    /// <summary>sha256 hex chữ thường.</summary>
    public static string Of(JsonObject value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical(value))));
    }

    /// <summary>Bản tuần tự hoá chuẩn.</summary>
    public static string Canonical(JsonNode? node)
    {
        var builder = new StringBuilder();
        Write(builder, node);
        return builder.ToString();
    }

    private static void Write(StringBuilder builder, JsonNode? node)
    {
        switch (node)
        {
            case null:
                builder.Append("null");
                break;
            case JsonObject obj:
                builder.Append('{');
                var first = true;
                foreach (var (key, value) in obj.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    if (!first)
                    {
                        builder.Append(',');
                    }

                    first = false;
                    builder.Append(JsonSerializer.Serialize(key, SupportJsonContext.Default.String)).Append(':');
                    Write(builder, value);
                }

                builder.Append('}');
                break;
            case JsonArray array:
                builder.Append('[');
                for (var i = 0; i < array.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(',');
                    }

                    Write(builder, array[i]);
                }

                builder.Append(']');
                break;
            default:
                builder.Append(node.ToJsonString());
                break;
        }
    }
}

/// <summary>Bộ tuần tự hoá sinh sẵn (NativeAOT).</summary>
[JsonSerializable(typeof(string))]
internal sealed partial class SupportJsonContext : JsonSerializerContext;
