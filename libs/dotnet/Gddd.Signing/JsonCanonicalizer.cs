using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gddd.Signing;

/// <summary>
/// Dạng chuẩn JSON theo RFC 8785 (JSON Canonicalization Scheme, JCS), docs/09 mục 9.4a: khoá đối tượng sắp
/// theo đơn vị mã UTF-16, không khoảng trắng, số theo Number.prototype.toString của ECMAScript, chuỗi theo
/// JSON.stringify, kết quả mã hoá UTF-8. Số được đọc thành IEEE 754 double như RFC 8785 mục 3.2.2.3 (I-JSON).
/// Đầu vào ngoài I-JSON (khoá trùng, nửa cặp thay thế lẻ, số không hữu hạn, JSON sai cú pháp) bị từ chối bằng
/// <see cref="ArgumentException"/>; bản Go <c>libs/go/jcs</c> từ chối cùng tập đầu vào.
/// </summary>
public static class JsonCanonicalizer
{
    /// <summary>Nhãn phiên bản cách tuần tự hoá (docs/09 mục 9.4a, cột "Lưu").</summary>
    public const string Version = "jcs-v1";

    /// <summary>Độ sâu lồng tối đa của mảng, đối tượng; bằng mặc định của <see cref="JsonDocument"/> và bản Go.</summary>
    public const int MaxDepth = 64;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly JsonDocumentOptions ParseOptions = new() { MaxDepth = MaxDepth };

    /// <summary>Dạng chuẩn của văn bản JSON mã hoá UTF-8.</summary>
    /// <exception cref="ArgumentException">Văn bản không phải JSON hợp lệ hoặc nằm ngoài I-JSON.</exception>
    public static byte[] Canonicalize(ReadOnlyMemory<byte> utf8Json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(utf8Json, ParseOptions);
        }
        catch (JsonException ex)
        {
            throw new ArgumentException("Văn bản JSON không hợp lệ.", nameof(utf8Json), ex);
        }

        using (document)
        {
            return Canonicalize(document.RootElement);
        }
    }

    /// <summary>Dạng chuẩn của một nút JSON (null là literal <c>null</c>).</summary>
    /// <exception cref="ArgumentException">Nút chứa giá trị ngoài I-JSON.</exception>
    public static byte[] Canonicalize(JsonNode? node)
    {
        // Utf8JsonWriter thay nửa cặp thay thế lẻ bằng U+FFFD một cách im lặng: kiểm trước để từ chối như đường văn bản.
        RejectIllFormedStrings(node);
        var raw = new ArrayBufferWriter<byte>();
        try
        {
            using var writer = new Utf8JsonWriter(raw);
            if (node is null)
            {
                writer.WriteNullValue();
            }
            else
            {
                node.WriteTo(writer);
            }
        }
        catch (InvalidOperationException ex)
        {
            throw new ArgumentException("Nút JSON không tuần tự hoá được.", nameof(node), ex);
        }

        return Canonicalize(raw.WrittenMemory);
    }

    /// <summary>Dạng chuẩn của một phần tử JSON.</summary>
    /// <exception cref="ArgumentException">Phần tử chứa giá trị ngoài I-JSON.</exception>
    public static byte[] Canonicalize(JsonElement element)
    {
        var builder = new StringBuilder();
        try
        {
            Write(builder, element);
        }
        catch (InvalidOperationException ex)
        {
            // GetString với nửa cặp thay thế lẻ dạng \uD800 (RFC 8785 mục 3.2.2.2 coi là lỗi).
            throw new ArgumentException("Chuỗi JSON chứa nửa cặp thay thế lẻ.", nameof(element), ex);
        }
        catch (FormatException ex)
        {
            // GetDouble với số vượt miền double (ví dụ 1e400).
            throw new ArgumentException("Số JSON không biểu diễn được bằng IEEE 754 double.", nameof(element), ex);
        }

        try
        {
            return StrictUtf8.GetBytes(builder.ToString());
        }
        catch (EncoderFallbackException ex)
        {
            throw new ArgumentException("Chuỗi JSON chứa nửa cặp thay thế lẻ.", nameof(element), ex);
        }
    }

    /// <summary>Number::toString của ECMAScript (ECMA-262 mục 6.1.6.1.20) cho số hữu hạn.</summary>
    /// <exception cref="ArgumentException">NaN hoặc vô cực.</exception>
    public static string FormatNumber(double value)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentException("RFC 8785 không cho NaN, Infinity.", nameof(value));
        }

        if (value == 0)
        {
            return "0";
        }

        if (value < 0)
        {
            return "-" + FormatNumber(-value);
        }

        // "R" của .NET Core 3.0 trở đi cho chữ số ngắn nhất khứ hồi được, cùng tập chữ số ECMAScript dùng.
        var (digits, n) = Decompose(value.ToString("R", CultureInfo.InvariantCulture));
        var k = digits.Length;
        if (k <= n && n <= 21)
        {
            return digits + new string('0', n - k);
        }

        if (0 < n && n <= 21)
        {
            return digits[..n] + "." + digits[n..];
        }

        if (-6 < n && n <= 0)
        {
            return "0." + new string('0', -n) + digits;
        }

        var exponent = n - 1;
        var mantissa = k == 1 ? digits : digits[..1] + "." + digits[1..];
        return mantissa + "e" + (exponent >= 0 ? "+" : "-") + Math.Abs(exponent).ToString(CultureInfo.InvariantCulture);
    }

    private static void RejectIllFormedStrings(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (name, value) in obj)
                {
                    RequireWellFormed(name);
                    RejectIllFormedStrings(value);
                }

                break;
            case JsonArray array:
                foreach (var item in array)
                {
                    RejectIllFormedStrings(item);
                }

                break;
            case JsonValue value when value.TryGetValue<string>(out var text):
                RequireWellFormed(text);
                break;
            default:
                break;
        }
    }

    private static void RequireWellFormed(string text)
    {
        try
        {
            _ = StrictUtf8.GetByteCount(text);
        }
        catch (EncoderFallbackException ex)
        {
            throw new ArgumentException("Chuỗi JSON chứa nửa cặp thay thế lẻ.", nameof(text), ex);
        }
    }

    private static void Write(StringBuilder output, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                WriteObject(output, element);
                break;
            case JsonValueKind.Array:
                output.Append('[');
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    if (index++ > 0)
                    {
                        output.Append(',');
                    }

                    Write(output, item);
                }

                output.Append(']');
                break;
            case JsonValueKind.String:
                WriteString(output, element.GetString()!);
                break;
            case JsonValueKind.Number:
                output.Append(FormatNumber(element.GetDouble()));
                break;
            case JsonValueKind.True:
                output.Append("true");
                break;
            case JsonValueKind.False:
                output.Append("false");
                break;
            case JsonValueKind.Null:
                output.Append("null");
                break;
            default:
                throw new ArgumentException("Phần tử JSON không hợp lệ.", nameof(element));
        }
    }

    private static void WriteObject(StringBuilder output, JsonElement element)
    {
        var properties = element.EnumerateObject().Select(p => (Name: p.Name, p.Value)).ToList();
        // StringComparer.Ordinal so sánh theo đơn vị mã UTF-16, đúng RFC 8785 mục 3.2.3.
        properties.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        output.Append('{');
        for (var i = 0; i < properties.Count; i++)
        {
            if (i > 0)
            {
                if (string.Equals(properties[i - 1].Name, properties[i].Name, StringComparison.Ordinal))
                {
                    // I-JSON (RFC 7493 mục 2.3): tên thành viên không được trùng.
                    throw new ArgumentException("Đối tượng JSON có khoá trùng.", nameof(element));
                }

                output.Append(',');
            }

            WriteString(output, properties[i].Name);
            output.Append(':');
            Write(output, properties[i].Value);
        }

        output.Append('}');
    }

    private static void WriteString(StringBuilder output, string value)
    {
        output.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"':
                    output.Append("\\\"");
                    break;
                case '\\':
                    output.Append("\\\\");
                    break;
                case '\b':
                    output.Append("\\b");
                    break;
                case '\f':
                    output.Append("\\f");
                    break;
                case '\n':
                    output.Append("\\n");
                    break;
                case '\r':
                    output.Append("\\r");
                    break;
                case '\t':
                    output.Append("\\t");
                    break;
                default:
                    if (c < 0x20)
                    {
                        output.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        output.Append(c);
                    }

                    break;
            }
        }

        output.Append('"');
    }

    // Tách chuỗi "R" (ví dụ "123.45", "1E+21", "1.5E-07") thành chữ số có nghĩa và vị trí dấu thập phân n:
    // giá trị = 0.d1d2...dk × 10^n.
    private static (string Digits, int N) Decompose(string text)
    {
        var e = text.IndexOfAny(['E', 'e']);
        var mantissa = e < 0 ? text : text[..e];
        var exponent = e < 0 ? 0 : int.Parse(text[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var dot = mantissa.IndexOf('.', StringComparison.Ordinal);
        var integer = dot < 0 ? mantissa : mantissa[..dot];
        var fraction = dot < 0 ? string.Empty : mantissa[(dot + 1)..];
        var digits = integer + fraction;
        var n = integer.Length + exponent;
        var leading = digits.Length - digits.TrimStart('0').Length;
        digits = digits[leading..].TrimEnd('0');
        return (digits, n - leading);
    }
}
