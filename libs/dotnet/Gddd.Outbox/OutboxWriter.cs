using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using Gddd.Time;
using Microsoft.EntityFrameworkCore;

namespace Gddd.Outbox;

/// <summary>
/// Ghi sự kiện vào outbox_event qua chính <see cref="DbContext"/> của nghiệp vụ, nên dòng outbox nằm
/// trong cùng giao dịch cơ sở dữ liệu với thay đổi nghiệp vụ: cùng lần <c>SaveChanges</c>, hoặc cùng
/// <c>Database.BeginTransaction()</c> nếu service mở giao dịch tường minh. Giao dịch huỷ thì sự kiện
/// cũng không còn.
/// </summary>
public static partial class OutboxWriter
{
    /// <summary>Thêm một sự kiện vào outbox với payload dạng <see cref="JsonObject"/>.</summary>
    /// <param name="dbContext">DbContext của service, đã gọi <see cref="OutboxModelBuilderExtensions.ConfigureOutbox"/>.</param>
    /// <param name="eventName">Tên sự kiện thuộc catalog.yaml; event_version và aggregate_type lấy từ catalog.</param>
    /// <param name="aggregateId">Khoá bản ghi gốc.</param>
    /// <param name="actor">Tác nhân.</param>
    /// <param name="requestId">X-Request-Id; null khi sự kiện do tác vụ nền sinh ra.</param>
    /// <param name="occurredAt">Thời điểm nghiệp vụ xảy ra.</param>
    /// <param name="payload">Nội dung sự kiện.</param>
    /// <param name="eventId">Mã sự kiện; mặc định UUID v7.</param>
    public static OutboxMessage Enqueue(
        DbContext dbContext,
        string eventName,
        string aggregateId,
        EventActor actor,
        string? requestId,
        DateTimeOffset occurredAt,
        JsonObject payload,
        Guid? eventId = null)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentException.ThrowIfNullOrWhiteSpace(aggregateId);

        var definition = EventCatalog.Get(eventName);
        EnsurePartitionKey(definition, payload);

        var message = new OutboxMessage(
            eventId ?? Guid.CreateVersion7(),
            definition,
            aggregateId,
            VietnamTime.TruncateToMicroseconds(VietnamTime.ToStorage(occurredAt)),
            actor,
            string.IsNullOrWhiteSpace(requestId) ? null : requestId,
            CurrentTraceParent(),
            payload.ToJsonString());
        dbContext.Set<OutboxMessage>().Add(message);
        return message;
    }

    /// <summary>Thêm một sự kiện với payload kiểu mạnh, tuần tự hoá bằng <see cref="JsonTypeInfo{T}"/> sinh sẵn (NativeAOT).</summary>
    public static OutboxMessage Enqueue<TPayload>(
        DbContext dbContext,
        string eventName,
        string aggregateId,
        EventActor actor,
        string? requestId,
        DateTimeOffset occurredAt,
        TPayload payload,
        JsonTypeInfo<TPayload> payloadTypeInfo,
        Guid? eventId = null)
    {
        ArgumentNullException.ThrowIfNull(payloadTypeInfo);
        var node = JsonSerializer.SerializeToNode(payload, payloadTypeInfo) as JsonObject
            ?? throw new ArgumentException("Payload sự kiện phải là đối tượng JSON.", nameof(payload));
        return Enqueue(dbContext, eventName, aggregateId, actor, requestId, occurredAt, node, eventId);
    }

    /// <summary>
    /// traceparent W3C của <see cref="Activity.Current"/> lúc ghi dòng (docs/03 mục 10.9). Null khi không có
    /// hoạt động, hoạt động không theo định dạng W3C, hoặc giá trị không khớp <c>chk_outbox_traceparent</c>
    /// (để một mã truy vết lạ không làm hỏng giao dịch nghiệp vụ).
    /// </summary>
    public static string? CurrentTraceParent()
    {
        var activity = Activity.Current;
        if (activity is null || activity.IdFormat != ActivityIdFormat.W3C || activity.Id is not { } id)
        {
            return null;
        }

        return TraceParentPattern().IsMatch(id) ? id : null;
    }

    [GeneratedRegex("^[0-9a-f]{2}-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}(-.*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex TraceParentPattern();

    /// <summary>Định dạng chuẩn của aggregate_id khoá uuid: 36 ký tự chữ thường (EV-06).</summary>
    public static string FormatAggregateId(Guid id) => id.ToString("D");

    private static void EnsurePartitionKey(EventDefinition definition, JsonObject payload)
    {
        if (!definition.PartitionKey.StartsWith(EventCatalog.PayloadKeyPrefix, StringComparison.Ordinal))
        {
            return;
        }

        var field = definition.PartitionKey[EventCatalog.PayloadKeyPrefix.Length..];
        if (!payload.TryGetPropertyValue(field, out var value) || value is null
            || value.GetValueKind() is not (JsonValueKind.String or JsonValueKind.Number)
            || string.IsNullOrWhiteSpace(value.ToString()))
        {
            throw new ArgumentException(
                $"Payload của {definition.Name} thiếu khoá phân vùng '{field}' (catalog.yaml: {definition.PartitionKey}).",
                nameof(payload));
        }
    }
}
