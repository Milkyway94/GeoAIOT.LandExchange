using System.Text.Json;
using Confluent.Kafka;
using Gddd.Observability;
using LandParcel.Application.Commands;
using LandParcel.Infrastructure.Search;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LandParcel.Infrastructure.Messaging;

/// <summary>Cấu hình tiêu thụ Kafka của land-parcel-service.</summary>
public sealed class ConsumerOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Consumers";

    /// <summary>Danh sách broker; trống thì dùng Gddd:Outbox:BootstrapServers.</summary>
    public string BootstrapServers { get; set; } = string.Empty;

    /// <summary>group.id.</summary>
    public string GroupId { get; set; } = "land-parcel-service";

    /// <summary>Chạy bộ tiêu thụ. Tắt chỉ dùng cho kiểm thử gọi thẳng bộ xử lý; không liên quan ghi mốc.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Khoảng chờ trước khi thử lại một thông điệp xử lý lỗi.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(5);
}

/// <summary>Một sự kiện đã đọc vỏ (contracts/events/common/envelope.v1.schema.json).</summary>
/// <param name="EventId">event_id.</param>
/// <param name="EventName">event_name.</param>
/// <param name="EventVersion">event_version.</param>
/// <param name="RequestId">request_id.</param>
/// <param name="Payload">payload.</param>
public sealed record ReceivedEvent(Guid EventId, string EventName, int EventVersion, string? RequestId, JsonElement Payload)
{
    /// <summary>actor.kind của vỏ (officer, citizen, system, unknown); null khi vắng.</summary>
    public string? ActorKind { get; init; }

    /// <summary>actor.id của vỏ (officer.id hoặc citizen.id); null với system, unknown.</summary>
    public Guid? ActorId { get; init; }

    /// <summary>Đọc vỏ sự kiện; null khi thông điệp không đúng vỏ.</summary>
    public static ReceivedEvent? Parse(ReadOnlySpan<byte> value)
    {
        try
        {
            using var doc = JsonDocument.Parse(value.ToArray());
            var root = doc.RootElement;
            if (!Guid.TryParse(root.GetProperty("event_id").GetString(), out var id))
            {
                return null;
            }

            var requestId = root.TryGetProperty("request_id", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
            string? actorKind = null;
            Guid? actorId = null;
            if (root.TryGetProperty("actor", out var a) && a.ValueKind == JsonValueKind.Object)
            {
                actorKind = a.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
                actorId = a.TryGetProperty("id", out var ai) && ai.ValueKind == JsonValueKind.String && Guid.TryParse(ai.GetString(), out var g) ? g : null;
            }

            return new ReceivedEvent(id, root.GetProperty("event_name").GetString() ?? string.Empty,
                root.GetProperty("event_version").GetInt32(), requestId, root.GetProperty("payload").Clone())
            {
                ActorKind = actorKind,
                ActorId = actorId,
            };
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}

/// <summary>
/// Bộ tiêu thụ Kafka chung: xác nhận offset chỉ sau khi xử lý xong; lỗi thì thử lại cùng thông điệp,
/// không bỏ qua (sự kiện lệch dữ liệu không được mất). Thông điệp sai vỏ thì ghi nhật ký rồi bỏ qua.
/// </summary>
public abstract partial class KafkaEventConsumer(
    IOptions<ConsumerOptions> options,
    IOptions<Gddd.Outbox.OutboxOptions> outboxOptions,
    ILogger logger) : BackgroundService
{
    /// <summary>Cấu hình tiêu thụ.</summary>
    protected ConsumerOptions Options => options.Value;

    /// <summary>Topic theo contracts/events/catalog.yaml.</summary>
    protected abstract string Topic { get; }

    /// <summary>Hậu tố group.id: mỗi bộ tiêu thụ một nhóm riêng, offset không phụ thuộc nhau.</summary>
    protected abstract string GroupSuffix { get; }

    /// <summary>Xử lý một sự kiện.</summary>
    protected abstract Task HandleAsync(ReceivedEvent received, CancellationToken cancellationToken);

    /// <inheritdoc />
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        options.Value.Enabled ? Task.Run(() => RunAsync(stoppingToken), stoppingToken) : Task.CompletedTask;

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        var bootstrap = string.IsNullOrWhiteSpace(options.Value.BootstrapServers) ? outboxOptions.Value.BootstrapServers : options.Value.BootstrapServers;
        var config = new ConsumerConfig
        {
            BootstrapServers = bootstrap,
            GroupId = options.Value.GroupId + "." + GroupSuffix,
            EnableAutoCommit = false,
            AutoOffsetReset = AutoOffsetReset.Earliest,
        };
        using var consumer = new ConsumerBuilder<string, byte[]>(config).Build();
        consumer.Subscribe(Topic);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                ConsumeResult<string, byte[]>? result;
                try
                {
                    result = consumer.Consume(stoppingToken);
                }
                catch (ConsumeException ex)
                {
                    LogConsumeError(logger, Topic, ex.Error.Reason);
                    await Task.Delay(options.Value.RetryDelay, stoppingToken);
                    continue;
                }

                if (result?.Message is null)
                {
                    continue;
                }

                await ProcessWithRetryAsync(result, stoppingToken);
                consumer.Commit(result);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            consumer.Close();
        }
    }

    private async Task ProcessWithRetryAsync(ConsumeResult<string, byte[]> result, CancellationToken stoppingToken)
    {
        var received = ReceivedEvent.Parse(result.Message.Value);
        if (received is null)
        {
            LogMalformed(logger, Topic, result.Offset.Value);
            return;
        }

        while (true)
        {
            try
            {
                if (received.RequestId is { Length: > 0 } rid && RequestId.IsAcceptable(rid))
                {
                    RequestId.SetCurrent(rid);
                }

                await HandleAsync(received, stoppingToken);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogHandleFailed(logger, ex, received.EventId, received.EventName);
                await Task.Delay(options.Value.RetryDelay, stoppingToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Lỗi đọc Kafka topic {Topic}: {Reason}")]
    private static partial void LogConsumeError(ILogger logger, string topic, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Bỏ qua thông điệp sai vỏ sự kiện ở {Topic}, offset {Offset}")]
    private static partial void LogMalformed(ILogger logger, string topic, long offset);

    [LoggerMessage(Level = LogLevel.Error, Message = "Xử lý sự kiện {EventId} ({EventName}) lỗi; thử lại")]
    private static partial void LogHandleFailed(ILogger logger, Exception exception, Guid eventId, string eventName);
}

/// <summary>
/// Tiêu thụ gddd.domain.sync của integration-gateway: sync.error_queued (khoá thửa) và sync.error_resolved
/// (hệ quả quyết định của cán bộ, QT-I6). Phạm vi xử lý là tiến trình nền (app.actor_kind = system).
/// </summary>
public sealed partial class SyncErrorConsumer(
    IServiceScopeFactory scopeFactory,
    IOptions<ConsumerOptions> options,
    IOptions<Gddd.Outbox.OutboxOptions> outboxOptions,
    ILogger<SyncErrorConsumer> logger) : KafkaEventConsumer(options, outboxOptions, logger)
{
    /// <summary>Tên tiến trình nền.</summary>
    public const string ProcessName = "sync-error-consumer";

    /// <inheritdoc />
    protected override string Topic => "gddd.domain.sync";

    /// <inheritdoc />
    protected override string GroupSuffix => "sync-error";

    /// <inheritdoc />
    protected override async Task HandleAsync(ReceivedEvent received, CancellationToken cancellationToken)
    {
        if (received.EventName == "sync.error_resolved" && received.EventVersion == 1)
        {
            if (ParseSyncErrorResolved(received) is not { } resolved)
            {
                LogMalformedResolved(logger, received.EventId);
                return;
            }

            await using var resolvedScope = SystemScopes.Create(scopeFactory, ProcessName, received.RequestId);
            await resolvedScope.ServiceProvider.GetRequiredService<SyncResolutionCommands>().HandleAsync(resolved, cancellationToken);
            return;
        }

        if (received.EventName != "sync.error_queued" || received.EventVersion != 1)
        {
            return;
        }

        var evt = ParseSyncErrorQueued(received);
        if (evt is null)
        {
            return;
        }

        await using var scope = SystemScopes.Create(scopeFactory, ProcessName, received.RequestId);
        await scope.ServiceProvider.GetRequiredService<ParcelCommands>().HandleSyncErrorQueuedAsync(evt, cancellationToken);
    }

    /// <summary>Đọc payload sync.error_queued v1; null khi thiếu trường bắt buộc.</summary>
    public static SyncErrorQueuedEvent? ParseSyncErrorQueued(ReceivedEvent received)
    {
        ArgumentNullException.ThrowIfNull(received);
        var p = received.Payload;
        if (!p.TryGetProperty("sync_error_id", out var se) || !Guid.TryParse(se.GetString(), out var syncErrorId)
            || !p.TryGetProperty("error_code", out var ec) || ec.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        Guid? parcelId = p.TryGetProperty("parcel_id", out var pid) && pid.ValueKind == JsonValueKind.String && Guid.TryParse(pid.GetString(), out var g)
            ? g : null;
        var count = p.TryGetProperty("occurrence_count", out var oc) && oc.TryGetInt32(out var n) ? n : 1;
        return new SyncErrorQueuedEvent(received.EventId, received.RequestId, syncErrorId, ec.GetString()!, parcelId, count);
    }

    /// <summary>Đọc payload sync.error_resolved v1; null khi thiếu trường bắt buộc hoặc sai kiểu.</summary>
    public static SyncErrorResolvedEvent? ParseSyncErrorResolved(ReceivedEvent received)
    {
        ArgumentNullException.ThrowIfNull(received);
        var p = received.Payload;
        if (p.ValueKind != JsonValueKind.Object
            || !p.TryGetProperty("sync_error_id", out var se) || se.ValueKind != JsonValueKind.String || !Guid.TryParse(se.GetString(), out var syncErrorId)
            || !p.TryGetProperty("resolution_action", out var ra) || ra.ValueKind != JsonValueKind.String
            || !SyncResolutionCommands.Actions.Contains(ra.GetString()!)
            || !p.TryGetProperty("unlock_parcel", out var ul) || ul.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || !NullableString(p, "parcel_id", out var parcelText) || !NullableString(p, "ilis_parcel_id", out var ilis)
            || !NullableString(p, "admin_unit_code", out var unit))
        {
            return null;
        }

        Guid? parcelId = null;
        if (parcelText is not null)
        {
            if (!Guid.TryParse(parcelText, out var g))
            {
                return null;
            }

            parcelId = g;
        }

        var decidedBy = received.ActorKind == "officer" ? received.ActorId : null;
        return new SyncErrorResolvedEvent(received.EventId, received.RequestId, decidedBy, syncErrorId, parcelId, ilis, ra.GetString()!, unit, ul.GetBoolean());
    }

    // Trường bắt buộc có mặt, kiểu chuỗi hoặc null.
    private static bool NullableString(JsonElement e, string name, out string? value)
    {
        value = null;
        if (!e.TryGetProperty(name, out var v))
        {
            return false;
        }

        if (v.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (v.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = v.GetString();
        return true;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Bỏ qua sync.error_resolved {EventId}: payload sai lược đồ")]
    private static partial void LogMalformedResolved(ILogger logger, Guid eventId);
}

/// <summary>
/// Tiêu thụ gddd.domain.parcel (sự kiện của chính service, phát qua outbox) để ghi lại chỉ mục công khai
/// của thửa vừa đổi, và định kỳ dựng lại toàn bộ chỉ mục từ PostgreSQL.
/// </summary>
public sealed partial class PublicIndexConsumer(
    PublicParcelIndexer indexer,
    IOptions<ElasticsearchOptions> esOptions,
    IOptions<ConsumerOptions> options,
    IOptions<Gddd.Outbox.OutboxOptions> outboxOptions,
    ILogger<PublicIndexConsumer> logger) : KafkaEventConsumer(options, outboxOptions, logger)
{
    /// <inheritdoc />
    protected override string Topic => "gddd.domain.parcel";

    /// <inheritdoc />
    protected override string GroupSuffix => "public-index";

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Options.Enabled)
        {
            return;
        }

        var consumerTask = base.ExecuteAsync(stoppingToken);
        using var timer = new PeriodicTimer(esOptions.Value.FullReindexInterval);
        do
        {
            try
            {
                await indexer.ReindexAllAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogReindexFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));

        await consumerTask;
    }

    /// <inheritdoc />
    protected override async Task HandleAsync(ReceivedEvent received, CancellationToken cancellationToken)
    {
        if (received.Payload.TryGetProperty("parcel_id", out var pid) && Guid.TryParse(pid.GetString(), out var parcelId))
        {
            await indexer.ReindexParcelAsync(parcelId, cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Dựng lại chỉ mục công khai lỗi; thử lại ở chu kỳ sau")]
    private static partial void LogReindexFailed(ILogger logger, Exception exception);
}
