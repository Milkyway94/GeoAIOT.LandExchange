using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LandParcel.Application;

/// <summary>
/// Băm sha256 hex chữ thường của bản tuần tự hoá chuẩn (khoá sắp xếp theo thứ tự byte, không khoảng
/// trắng) cho ledger_record.record_hash. Đề xuất của service: chưa có quy ước tuần tự hoá chuẩn chung
/// trong contracts/events (ghi ở báo cáo T1.6).
/// </summary>
public static class RecordHash
{
    /// <summary>Băm một đối tượng JSON.</summary>
    public static string Of(JsonObject value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var canonical = Canonical(value);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    /// <summary>Chuỗi JSON chuẩn.</summary>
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
                    builder.Append(JsonSerializer.Serialize(key, RecordHashJsonContext.Default.String)).Append(':');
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

/// <summary>Bộ tuần tự hoá sinh sẵn cho khoá chuỗi.</summary>
[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal sealed partial class RecordHashJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
