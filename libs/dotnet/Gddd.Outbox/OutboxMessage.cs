namespace Gddd.Outbox;

/// <summary>
/// Một dòng của bảng outbox_event (docs/03 mục 10.9, có ở mọi schema phát sự kiện). Tên cột đúng
/// migration trong db/&lt;schema&gt;/migrations. Không có cột, cờ hay trạng thái nào bỏ qua việc phát.
/// </summary>
public sealed class OutboxMessage
{
    // Cho EF Core dựng thực thể khi đọc.
    private OutboxMessage()
    {
        EventName = string.Empty;
        AggregateType = string.Empty;
        AggregateId = string.Empty;
        ActorKind = string.Empty;
        ActorLabel = string.Empty;
        Payload = "{}";
    }

    internal OutboxMessage(
        Guid id,
        EventDefinition definition,
        string aggregateId,
        DateTimeOffset occurredAt,
        EventActor actor,
        string? requestId,
        string? traceParent,
        string payloadJson)
    {
        Id = id;
        EventName = definition.Name;
        EventVersion = checked((short)definition.Version);
        AggregateType = definition.AggregateType;
        AggregateId = aggregateId;
        OccurredAt = occurredAt;
        ActorKind = actor.KindText;
        ActorId = actor.Id;
        ActorLabel = actor.Label;
        RequestId = requestId;
        TraceParent = traceParent;
        Payload = payloadJson;
    }

    /// <summary>id = event_id của vỏ.</summary>
    public Guid Id { get; private set; }

    /// <summary>event_name.</summary>
    public string EventName { get; private set; }

    /// <summary>event_version (smallint).</summary>
    public short EventVersion { get; private set; }

    /// <summary>aggregate_type.</summary>
    public string AggregateType { get; private set; }

    /// <summary>aggregate_id (text, EV-06).</summary>
    public string AggregateId { get; private set; }

    /// <summary>occurred_at (timestamptz).</summary>
    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>actor_kind.</summary>
    public string ActorKind { get; private set; }

    /// <summary>actor_id.</summary>
    public Guid? ActorId { get; private set; }

    /// <summary>actor_label.</summary>
    public string ActorLabel { get; private set; }

    /// <summary>request_id.</summary>
    public string? RequestId { get; private set; }

    /// <summary>
    /// traceparent: ngữ cảnh truy vết W3C của yêu cầu gốc, ghi lúc ghi dòng (docs/03 mục 10.9); bộ phát
    /// đặt lại nguyên giá trị này vào header Kafka. Null khi tác vụ nền không có ngữ cảnh.
    /// </summary>
    public string? TraceParent { get; private set; }

    /// <summary>payload (jsonb), dạng chuỗi JSON.</summary>
    public string Payload { get; private set; }

    /// <summary>published_at; null nghĩa là chưa phát.</summary>
    public DateTimeOffset? PublishedAt { get; private set; }

    /// <summary>publish_attempts (smallint).</summary>
    public short PublishAttempts { get; private set; }

    /// <summary>last_error.</summary>
    public string? LastError { get; private set; }

    /// <summary>created_at; cơ sở dữ liệu đặt mặc định now().</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    internal void MarkPublished(DateTimeOffset at)
    {
        PublishedAt = at.ToUniversalTime();
        PublishAttempts = PublishAttempts == short.MaxValue ? short.MaxValue : (short)(PublishAttempts + 1);
        LastError = null;
    }

    internal void MarkFailed(string error)
    {
        PublishAttempts = PublishAttempts == short.MaxValue ? short.MaxValue : (short)(PublishAttempts + 1);
        LastError = error.Length > OutboxDefaults.MaxErrorLength ? error[..OutboxDefaults.MaxErrorLength] : error;
    }
}

/// <summary>Hằng số kỹ thuật của outbox.</summary>
public static class OutboxDefaults
{
    /// <summary>Tên bảng (giống nhau ở mọi schema).</summary>
    public const string TableName = "outbox_event";

    /// <summary>Độ dài tối đa của last_error ghi lại.</summary>
    public const int MaxErrorLength = 2000;
}
