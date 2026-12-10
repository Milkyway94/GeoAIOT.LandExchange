using System.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace Gddd.Observability;

/// <summary>
/// Che dữ liệu cá nhân trong bản ghi nhật ký trước khi tới exporter. Phải đăng ký trước exporter
/// (AddGdddObservability làm việc này) vì OpenTelemetry chạy processor theo thứ tự đăng ký.
/// </summary>
public sealed class PiiRedactingLogProcessor : BaseProcessor<LogRecord>
{
    /// <inheritdoc />
    public override void OnEnd(LogRecord data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.FormattedMessage is not null)
        {
            data.FormattedMessage = PiiRedactor.Redact(data.FormattedMessage);
        }

        if (data.Body is not null)
        {
            data.Body = PiiRedactor.Redact(data.Body);
        }

        if (data.Attributes is { Count: > 0 } attributes)
        {
            var redacted = new List<KeyValuePair<string, object?>>(attributes.Count);
            foreach (var (key, value) in attributes)
            {
                // {OriginalFormat} là mẫu câu, không chứa giá trị; vẫn che phòng khi ai đó nội suy chuỗi.
                redacted.Add(new(key, PiiRedactor.RedactAttribute(key, value)));
            }

            data.Attributes = redacted;
        }

        if (data.Exception is { } exception)
        {
            // Không sửa được thông điệp của ngoại lệ, nên bỏ ngoại lệ gốc và ghi lại bản đã che.
            var attributesWithException = new List<KeyValuePair<string, object?>>(data.Attributes ?? [])
            {
                new("exception.type", exception.GetType().FullName),
                new("exception.message", PiiRedactor.Redact(exception.Message)),
                new("exception.stacktrace", PiiRedactor.Redact(exception.ToString())),
            };
            data.Attributes = attributesWithException;
            data.Exception = null;
        }

        base.OnEnd(data);
    }
}

/// <summary>Che dữ liệu cá nhân trong thẻ và tên của span trước khi tới exporter.</summary>
public sealed class PiiRedactingActivityProcessor : BaseProcessor<Activity>
{
    /// <inheritdoc />
    public override void OnEnd(Activity data)
    {
        ArgumentNullException.ThrowIfNull(data);
        data.DisplayName = PiiRedactor.Redact(data.DisplayName);
        foreach (var (key, value) in data.TagObjects.ToArray())
        {
            var redacted = PiiRedactor.RedactAttribute(key, value);
            if (!Equals(redacted, value))
            {
                data.SetTag(key, redacted);
            }
        }

        base.OnEnd(data);
    }
}
