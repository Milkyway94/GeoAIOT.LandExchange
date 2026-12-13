using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LandParcel.Application;

/// <summary>
/// Tuần tự hoá JSON dạng chuẩn theo RFC 8785 (JSON Canonicalization Scheme, JCS), dùng cho dữ liệu ký số
/// (docs/09 mục 9.4a): khoá đối tượng sắp theo đơn vị mã UTF-16, không khoảng trắng, chuỗi thoát tối thiểu
/// như JSON.stringify của ECMAScript, số theo Number.prototype.toString của ECMAScript, mã hoá UTF-8.
/// Hiện thực tối thiểu trên <see cref="JsonNode"/> (không có thư viện JCS trong danh sách gói của service,
/// và hiện thực phải chạy được dưới NativeAOT); kiểm bằng bộ vector của RFC 8785 ở kiểm thử đơn vị.
/// </summary>
public static class JsonCanonicalizer
{
    /// <summary>Ghi chú phiên bản cách tuần tự hoá lưu kèm chữ ký (docs/09 mục 9.4a, dòng "Lưu").</summary>
    public const string Version = "jcs-v1";

    // ECMAScript chuyển sang dạng mũ khi số mũ thập phân n (giá trị = 0.d1d2... × 10^n) vượt 21 hoặc nhỏ hơn -5.
    private const int MaxPlainExponent = 21;
    private const int MinPlainExponent = -5;

    /// <summary>Chuỗi JCS của <paramref name="node"/>; <c>null</c> là literal null.</summary>
    /// <exception cref="ArgumentException">Số không hữu hạn hoặc chuỗi có nửa cặp thay thế lẻ (không phải I-JSON).</exception>
    public static string Serialize(JsonNode? node)
    {
        var builder = new StringBuilder();
        Write(node, builder);
        return builder.ToString();
    }

    /// <summary>Chuỗi byte UTF-8 của dạng JCS.</summary>
    public static byte[] SerializeUtf8(JsonNode? node) => Encoding.UTF8.GetBytes(Serialize(node));

    /// <summary>Dạng chuỗi của một số IEEE 754 theo Number.prototype.toString của ECMAScript (RFC 8785 mục 3.2.2.3).</summary>
    public static string FormatNumber(double value)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentException("JCS không nhận NaN hay vô cực.", nameof(value));
        }

        if (value == 0)
        {
            return "0"; // cả -0
        }

        // "R" của .NET (từ .NET Core 3.0) cho chuỗi chữ số ngắn nhất khôi phục đúng giá trị, như ECMAScript.
        var text = Math.Abs(value).ToString("R", CultureInfo.InvariantCulture);
        var (digits, n) = Decompose(text);
        var k = digits.Length;
        var result = new StringBuilder(32);
        if (value < 0)
        {
            result.Append('-');
        }

        if (k <= n && n <= MaxPlainExponent)
        {
            result.Append(digits).Append('0', n - k);
        }
        else if (n > 0 && n <= MaxPlainExponent)
        {
            result.Append(digits, 0, n).Append('.').Append(digits, n, k - n);
        }
        else if (n > MinPlainExponent - 1 && n <= 0)
        {
            result.Append("0.").Append('0', -n).Append(digits);
        }
        else
        {
            var exponent = n - 1;
            result.Append(digits[0]);
            if (k > 1)
            {
                result.Append('.').Append(digits, 1, k - 1);
            }

            result.Append('e').Append(exponent < 0 ? '-' : '+').Append(Math.Abs(exponent).ToString(CultureInfo.InvariantCulture));
        }

        return result.ToString();
    }

    // Tách chuỗi "R" (vd "1.5E-07", "123.45", "1E+21") thành dãy chữ số có nghĩa và n với giá trị = 0.digits × 10^n.
    private static (string Digits, int N) Decompose(string text)
    {
        var e = text.IndexOfAny(['E', 'e']);
        var mantissa = e < 0 ? text : text[..e];
        var exponent = e < 0 ? 0 : int.Parse(text[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var dot = mantissa.IndexOf('.', StringComparison.Ordinal);
        var integerPart = dot < 0 ? mantissa : mantissa[..dot];
        var fractionPart = dot < 0 ? string.Empty : mantissa[(dot + 1)..];
        var digits = integerPart + fractionPart;
        var point = integerPart.Length + exponent;
        var leading = 0;
        while (leading < digits.Length - 1 && digits[leading] == '0')
        {
            leading++;
        }

        digits = digits[leading..].TrimEnd('0');
        return (digits.Length == 0 ? "0" : digits, point - leading);
    }

    private static void Write(JsonNode? node, StringBuilder builder)
    {
        switch (node)
        {
            case null:
                builder.Append("null");
                break;
            case JsonObject obj:
                WriteObject(obj, builder);
                break;
            case JsonArray array:
                builder.Append('[');
                for (var i = 0; i < array.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(',');
                    }

                    Write(array[i], builder);
                }

                builder.Append(']');
                break;
            case JsonValue value:
                WriteValue(value, builder);
                break;
            default:
                throw new ArgumentException("Nút JSON không hỗ trợ.", nameof(node));
        }
    }

    private static void WriteObject(JsonObject obj, StringBuilder builder)
    {
        // RFC 8785 mục 3.2.3: so theo đơn vị mã UTF-16, không theo văn hoá; string.CompareOrdinal đúng như vậy.
        var names = obj.Select(p => p.Key).ToList();
        names.Sort(string.CompareOrdinal);
        builder.Append('{');
        for (var i = 0; i < names.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(',');
            }

            WriteString(names[i], builder);
            builder.Append(':');
            Write(obj[names[i]], builder);
        }

        builder.Append('}');
    }

    private static void WriteValue(JsonValue value, StringBuilder builder)
    {
        switch (value.GetValueKind())
        {
            case JsonValueKind.String:
                WriteString(value.GetValue<string>(), builder);
                break;
            case JsonValueKind.Number:
                // Văn bản JSON của số (giữ nguyên chữ số nguồn) đọc lại thành double IEEE 754 như ECMAScript.
                var number = double.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture);
                builder.Append(FormatNumber(number));
                break;
            case JsonValueKind.True:
                builder.Append("true");
                break;
            case JsonValueKind.False:
                builder.Append("false");
                break;
            case JsonValueKind.Null:
                builder.Append("null");
                break;
            default:
                throw new ArgumentException("Giá trị JSON không hỗ trợ.", nameof(value));
        }
    }

    private static void WriteString(string text, StringBuilder builder)
    {
        builder.Append('"');
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            switch (c)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\f':
                    builder.Append("\\f");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (c < 0x20)
                    {
                        builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    {
                        builder.Append(c).Append(text[++i]);
                    }
                    else if (char.IsSurrogate(c))
                    {
                        throw new ArgumentException("Chuỗi có nửa cặp thay thế UTF-16 lẻ, không phải I-JSON (RFC 8785 mục 3.2.2.2).", nameof(text));
                    }
                    else
                    {
                        builder.Append(c);
                    }

                    break;
            }
        }

        builder.Append('"');
    }
}
