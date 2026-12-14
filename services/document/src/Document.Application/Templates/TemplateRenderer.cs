using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Gddd.Errors;

namespace Gddd.Document.Application.Templates;

/// <summary>
/// Thế biến <c>{{ten_bien}}</c> của biểu mẫu bằng dữ liệu mẫu (xem trước, docs/04 mục 3.19). Giá trị được mã hoá HTML
/// trước khi chèn, nên dữ liệu mẫu không đưa được thẻ ngoài danh sách cho phép vào kết quả (docs/09 mục 9.11). Biến chỉ
/// nhận giá trị chuỗi, số hoặc đúng/sai; giá trị khác (đối tượng, mảng, null) coi như thiếu.
/// </summary>
public static partial class TemplateRenderer
{
    /// <summary>Kết xuất; thiếu giá trị thì VALIDATION_FAILED, mỗi biến thiếu một phần tử details.</summary>
    public static string Render(string body, IReadOnlyCollection<string> placeholders, JsonObject sampleData)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(placeholders);
        ArgumentNullException.ThrowIfNull(sampleData);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var missing = new List<ErrorDetail>();
        foreach (var name in placeholders)
        {
            if (ValueOf(sampleData, name) is { } value)
            {
                values[name] = WebUtility.HtmlEncode(value);
            }
            else
            {
                missing.Add(new ErrorDetail("sample_data." + name, "required"));
            }
        }

        if (missing.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: missing);
        }

        return Placeholder().Replace(body, m => values.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);
    }

    private static string? ValueOf(JsonObject data, string name)
    {
        if (!data.TryGetPropertyValue(name, out var node) || node is not JsonValue value)
        {
            return null;
        }

        return value.GetValueKind() switch
        {
            JsonValueKind.String => value.GetValue<string>(),
            JsonValueKind.Number => value.ToJsonString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
    }

    [GeneratedRegex(@"\{\{\s*([a-z][a-z0-9_]{0,62})\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();
}
