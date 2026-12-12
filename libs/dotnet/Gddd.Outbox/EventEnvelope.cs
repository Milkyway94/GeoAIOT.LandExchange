using System.Text;
using System.Text.Json;
using Gddd.Time;

namespace Gddd.Outbox;

/// <summary>Một thông điệp sẵn sàng đẩy lên Kafka.</summary>
/// <param name="EventId">event_id, cũng là header để bên tiêu thụ khử trùng (QT-E1).</param>
/// <param name="Topic">Topic theo catalog.yaml.</param>
/// <param name="Key">Khoá phân vùng theo catalog.yaml.</param>
/// <param name="Value">Vỏ sự kiện JSON (UTF-8) khớp envelope.v1.schema.json.</param>
/// <param name="Headers">Header Kafka.</param>
public sealed record OutboundEvent(
    Guid EventId,
    string Topic,
    string Key,
    ReadOnlyMemory<byte> Value,
    IReadOnlyDictionary<string, string> Headers);

/// <summary>Dựng vỏ sự kiện (contracts/events/common/envelope.v1.schema.json) từ một dòng outbox.</summary>
public static class EventEnvelope
{
    /// <summary>Header Kafka mang event_id.</summary>
    public const string EventIdHeader = "event_id";

    /// <summary>Header Kafka mang event_name.</summary>
    public const string EventNameHeader = "event_name";

    /// <summary>Header Kafka mang event_version.</summary>
    public const string EventVersionHeader = "event_version";

    /// <summary>Header Kafka mang request_id (mã truy vết, docs/10 mục giám sát).</summary>
    public const string RequestIdHeader = "request_id";

    /// <summary>Header Kafka mang ngữ cảnh truy vết W3C của yêu cầu gốc (cột outbox_event.traceparent).</summary>
    public const string TraceParentHeader = "traceparent";

    /// <summary>Tuần tự hoá vỏ sự kiện thành JSON UTF-8. Thứ tự và tên trường đúng envelope.v1.</summary>
    public static byte[] Serialize(OutboxMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("event_id", message.Id.ToString("D"));
            writer.WriteString("event_name", message.EventName);
            writer.WriteNumber("event_version", message.EventVersion);
            writer.WriteString("occurred_at", VietnamTime.ToUtcRfc3339(message.OccurredAt));
            writer.WriteString("aggregate_type", message.AggregateType);
            writer.WriteString("aggregate_id", message.AggregateId);
            writer.WriteStartObject("actor");
            writer.WriteString("kind", message.ActorKind);
            if (message.ActorId is { } actorId)
            {
                writer.WriteString("id", actorId.ToString("D"));
            }
            else
            {
                writer.WriteNull("id");
            }

            writer.WriteString("label", message.ActorLabel);
            writer.WriteEndObject();
            if (message.RequestId is null)
            {
                writer.WriteNull("request_id");
            }
            else
            {
                writer.WriteString("request_id", message.RequestId);
            }

            writer.WritePropertyName("payload");
            writer.WriteRawValue(message.Payload, skipInputValidation: false);
            writer.WriteEndObject();
        }

        return buffer.ToArray();
    }

    /// <summary>Khoá phân vùng theo catalog.yaml: <c>payload.&lt;trường&gt;</c> hoặc <c>envelope.aggregate_id</c>.</summary>
    public static string PartitionKey(OutboxMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var definition = EventCatalog.Get(message.EventName);
        if (definition.PartitionKey == EventCatalog.EnvelopeAggregateIdKey)
        {
            return message.AggregateId;
        }

        var field = definition.PartitionKey[EventCatalog.PayloadKeyPrefix.Length..];
        using var document = JsonDocument.Parse(message.Payload);
        if (!document.RootElement.TryGetProperty(field, out var value))
        {
            throw new InvalidOperationException($"Sự kiện {message.Id} thiếu khoá phân vùng {definition.PartitionKey}.");
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
    }

    /// <summary>
    /// Dựng thông điệp Kafka từ một dòng outbox. Header <see cref="TraceParentHeader"/> lấy từ cột đã lưu
    /// lúc ghi dòng, không lấy hoạt động lúc phát: chuỗi truy vết nối yêu cầu gốc với bên tiêu thụ.
    /// </summary>
    public static OutboundEvent ToOutbound(OutboxMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var definition = EventCatalog.Get(message.EventName);
        var headers = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [EventIdHeader] = message.Id.ToString("D"),
            [EventNameHeader] = message.EventName,
            [EventVersionHeader] = message.EventVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        if (message.RequestId is not null)
        {
            headers[RequestIdHeader] = message.RequestId;
        }

        if (!string.IsNullOrEmpty(message.TraceParent))
        {
            headers[TraceParentHeader] = message.TraceParent;
        }

        return new OutboundEvent(message.Id, definition.KafkaTopic, PartitionKey(message), Serialize(message), headers);
    }

    /// <summary>Mã hoá UTF-8 một giá trị header.</summary>
    internal static byte[] HeaderBytes(string value) => Encoding.UTF8.GetBytes(value);
}
