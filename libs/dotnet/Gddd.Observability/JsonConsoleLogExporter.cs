using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace Gddd.Observability;

/// <summary>
/// Ghi mỗi bản ghi nhật ký thành một dòng JSON ra stdout (task T2.18, V2 G5: <c>docker logs</c> của service .NET
/// không có nhật ký ứng dụng vì chỉ có exporter OTLP). Đăng ký sau <see cref="PiiRedactingLogProcessor"/> nên
/// nội dung đã che; phạm vi (scope) chưa qua bộ che ở processor nên che tại đây. Không ghi token: thuộc tính tên
/// nhạy cảm bị che toàn bộ, chuỗi dạng JWT trong câu bị che theo mẫu (<see cref="PiiRedactor"/>).
/// </summary>
public sealed class JsonConsoleLogExporter : BaseExporter<LogRecord>
{
    private const string OriginalFormatKey = "{OriginalFormat}";

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        // Giữ nguyên chữ tiếng Việt có dấu trong nhật ký; JSON vẫn hợp lệ.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly TextWriter _output;
    private readonly string _serviceName;
    private readonly Lock _gate = new();

    /// <summary>Tạo exporter ghi ra <paramref name="output"/> (mặc định stdout).</summary>
    public JsonConsoleLogExporter(string serviceName, TextWriter? output = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        _serviceName = serviceName;
        _output = output ?? Console.Out;
    }

    /// <inheritdoc />
    public override ExportResult Export(in Batch<LogRecord> batch)
    {
        foreach (var record in batch)
        {
            var line = Format(record);
            lock (_gate)
            {
                _output.WriteLine(line);
                _output.Flush();
            }
        }

        return ExportResult.Success;
    }

    private string Format(LogRecord record)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, WriterOptions))
        {
            json.WriteStartObject();
            json.WriteString("time", record.Timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            json.WriteString("level", LevelName(record.LogLevel));
            json.WriteString("service", _serviceName);
            json.WriteString("category", record.CategoryName);
            if (record.EventId.Id != 0)
            {
                json.WriteNumber("event_id", record.EventId.Id);
            }

            json.WriteString("message", PiiRedactor.Redact(record.FormattedMessage ?? record.Body));
            if (record.TraceId != default)
            {
                json.WriteString("trace_id", record.TraceId.ToHexString());
                json.WriteString("span_id", record.SpanId.ToHexString());
            }

            WriteAttributes(json, record);
            WriteScopes(json, record);
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteAttributes(Utf8JsonWriter json, LogRecord record)
    {
        if (record.Attributes is not { Count: > 0 } attributes)
        {
            return;
        }

        json.WriteStartObject("attributes");
        foreach (var (key, value) in attributes)
        {
            if (key == OriginalFormatKey)
            {
                continue;
            }

            WriteValue(json, key, PiiRedactor.RedactAttribute(key, value));
        }

        json.WriteEndObject();
    }

    private static void WriteScopes(Utf8JsonWriter json, LogRecord record)
    {
        var values = new List<KeyValuePair<string, object?>>();
        record.ForEachScope(
            static (scope, list) =>
            {
                foreach (var (key, value) in scope)
                {
                    if (key != OriginalFormatKey)
                    {
                        list.Add(new(key, PiiRedactor.RedactAttribute(key, value)));
                    }
                }
            },
            values);
        if (values.Count == 0)
        {
            return;
        }

        json.WriteStartObject("scopes");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key, value) in values)
        {
            // Phạm vi lồng nhau có thể lặp khoá; giữ giá trị trong cùng (gần bản ghi nhất) là giá trị cuối.
            if (seen.Add(key))
            {
                WriteValue(json, key, values.Last(v => v.Key == key).Value);
            }
        }

        json.WriteEndObject();
    }

    private static void WriteValue(Utf8JsonWriter json, string key, object? value)
    {
        switch (value)
        {
            case null:
                json.WriteNull(key);
                break;
            case bool b:
                json.WriteBoolean(key, b);
                break;
            case int or long or short or byte or decimal or double or float:
                json.WritePropertyName(key);
                json.WriteRawValue(Convert.ToString(value, CultureInfo.InvariantCulture)!, skipInputValidation: false);
                break;
            default:
                json.WriteString(key, PiiRedactor.Redact(Convert.ToString(value, CultureInfo.InvariantCulture)));
                break;
        }
    }

    private static string LevelName(LogLevel level) => level switch
    {
        LogLevel.Trace => "trace",
        LogLevel.Debug => "debug",
        LogLevel.Information => "info",
        LogLevel.Warning => "warn",
        LogLevel.Error => "error",
        LogLevel.Critical => "critical",
        _ => "none",
    };
}
