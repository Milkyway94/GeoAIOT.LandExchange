using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Transaction.Application;

namespace Transaction.Infrastructure.Messaging;

/// <summary>
/// Tiêu thụ gddd.domain.restriction qua <see cref="RestrictionEventProcessor"/>: restriction.created (tạm dừng hồ sơ mở)
/// và restriction.released (đặt lại in_case cho thửa còn hồ sơ mở, QT-R8).
/// </summary>
public sealed class RestrictionEventsConsumer(
    RestrictionEventProcessor handler,
    IOptions<ConsumerOptions> options,
    IOptions<Gddd.Outbox.OutboxOptions> outboxOptions,
    ILogger<RestrictionEventsConsumer> logger) : KafkaEventConsumer(options, outboxOptions, logger)
{
    /// <inheritdoc />
    protected override string Topic => "gddd.domain.restriction";

    /// <inheritdoc />
    protected override string GroupSuffix => "restriction";

    /// <inheritdoc />
    protected override Task HandleAsync(ReceivedEvent received, CancellationToken cancellationToken) =>
        handler.HandleAsync(received, cancellationToken);
}

/// <summary>
/// Xử lý sự kiện của topic gddd.domain.restriction. Khử trùng theo event_id (QT-E1): sự kiện đã xử lý xong thì bỏ qua;
/// đánh dấu chỉ sau khi xử lý thành công, lỗi thì bộ tiêu thụ thử lại.
/// </summary>
public sealed class RestrictionEventProcessor(IServiceScopeFactory scopeFactory, ProcessedEvents processed)
{
    /// <summary>Tên tiến trình nền.</summary>
    public const string ProcessName = "restriction-consumer";

    /// <summary>Xử lý một sự kiện; trả true khi đã chạy bộ xử lý (không phải trùng, không phải sự kiện bỏ qua).</summary>
    public async Task<bool> HandleAsync(ReceivedEvent received, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(received);
        if (received.EventVersion != 1 || received.EventName is not ("restriction.created" or "restriction.released"))
        {
            return false;
        }

        var p = received.Payload;
        if (!TryGuid(p, "parcel_id", out var parcelId) || !TryGuid(p, "restriction_id", out var restrictionId))
        {
            return false;
        }

        if (await processed.SeenAsync(GroupKey, received.EventId, cancellationToken))
        {
            return false;
        }

        await using (var scope = SystemScopes.Create(scopeFactory, ProcessName, received.RequestId))
        {
            var commands = scope.ServiceProvider.GetRequiredService<SystemCaseCommands>();
            if (received.EventName == "restriction.created")
            {
                await commands.OnRestrictionCreatedAsync(parcelId, restrictionId, Str(p, "restriction_type"), Str(p, "impact"), cancellationToken);
            }
            else
            {
                await commands.OnRestrictionReleasedAsync(parcelId, cancellationToken);
            }
        }

        await processed.MarkAsync(GroupKey, received.EventId, cancellationToken);
        return true;
    }

    private const string GroupKey = "restriction";

    internal static bool TryGuid(JsonElement e, string name, out Guid value)
    {
        value = Guid.Empty;
        return e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && Guid.TryParse(v.GetString(), out value);
    }

    internal static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
}

/// <summary>
/// Tập event_id đã xử lý, giữ 24 giờ (QT-E1). CẦN CHỐT: T2.6-IDEMPOTENCY-STORE — bộ nhớ đệm phân tán là Redis khi chạy
/// nhiều bản; hiện là bộ nhớ trong tiến trình (AddDistributedMemoryCache).
/// </summary>
public sealed class ProcessedEvents(IDistributedCache cache)
{
    /// <summary>Thời gian giữ event_id (QT-E1).</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    private static readonly byte[] Marker = [1];

    /// <summary>event_id đã xử lý trong nhóm <paramref name="group"/>.</summary>
    public async Task<bool> SeenAsync(string group, Guid eventId, CancellationToken cancellationToken) =>
        await cache.GetAsync(Key(group, eventId), cancellationToken) is not null;

    /// <summary>Đánh dấu đã xử lý.</summary>
    public Task MarkAsync(string group, Guid eventId, CancellationToken cancellationToken) =>
        cache.SetAsync(Key(group, eventId), Marker, new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = Retention }, cancellationToken);

    private static string Key(string group, Guid eventId) => "gddd.transaction.event." + group + "." + eventId.ToString("N");
}

/// <summary>Tiêu thụ gddd.domain.parcel: parcel.locked (docs/04 mục 4.2: case tiêu thụ). Tạm dừng hồ sơ mở, lý do data_mismatch.</summary>
public sealed class ParcelLockedConsumer(
    IServiceScopeFactory scopeFactory,
    IOptions<ConsumerOptions> options,
    IOptions<Gddd.Outbox.OutboxOptions> outboxOptions,
    ILogger<ParcelLockedConsumer> logger) : KafkaEventConsumer(options, outboxOptions, logger)
{
    /// <summary>Tên tiến trình nền.</summary>
    public const string ProcessName = "parcel-locked-consumer";

    /// <inheritdoc />
    protected override string Topic => "gddd.domain.parcel";

    /// <inheritdoc />
    protected override string GroupSuffix => "parcel-locked";

    /// <inheritdoc />
    protected override async Task HandleAsync(ReceivedEvent received, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(received);
        if (received.EventName != "parcel.locked" || received.EventVersion != 1
            || !RestrictionEventProcessor.TryGuid(received.Payload, "parcel_id", out var parcelId))
        {
            return;
        }

        await using var scope = SystemScopes.Create(scopeFactory, ProcessName, received.RequestId);
        await scope.ServiceProvider.GetRequiredService<SystemCaseCommands>().OnParcelLockedAsync(parcelId, cancellationToken);
    }
}

/// <summary>Job hẹn giờ: trả lại hồ sơ quá hạn bổ sung (returned), đánh dấu quá hạn xử lý.</summary>
public sealed partial class CaseTimersService(IServiceScopeFactory scopeFactory, IOptions<CaseOptions> options, IOptions<ConsumerOptions> consumers, ILogger<CaseTimersService> logger) : BackgroundService
{
    /// <summary>Tên tiến trình nền.</summary>
    public const string ProcessName = "case-timers";

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!consumers.Value.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(options.Value.TimerInterval);
        do
        {
            try
            {
                await using var scope = SystemScopes.Create(scopeFactory, ProcessName);
                var commands = scope.ServiceProvider.GetRequiredService<SystemCaseCommands>();
                await commands.ExpireSupplementsAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex, "expire_supplements");
            }

            try
            {
                await using var scope = SystemScopes.Create(scopeFactory, ProcessName);
                await scope.ServiceProvider.GetRequiredService<SystemCaseCommands>().MarkSlaBreachesAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex, "sla_breach");
            }

            try
            {
                // BR-042: quá hạn giữ cọc chỉ cảnh báo (overdue), không tự giải ngân, không tự hoàn trả.
                await using var scope = SystemScopes.Create(scopeFactory, ProcessName);
                await scope.ServiceProvider.GetRequiredService<EscrowCommands>().MarkOverdueAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex, "escrow_overdue");
            }

            try
            {
                // complaint.due_soon: còn 3 ngày tới hạn trả lời (task T4.5).
                await using var scope = SystemScopes.Create(scopeFactory, ProcessName);
                await scope.ServiceProvider.GetRequiredService<ComplaintCommands>().EmitDueSoonAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex, "complaint_due_soon");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Job {Job} lỗi; chạy lại ở chu kỳ sau")]
    private static partial void LogFailed(ILogger logger, Exception exception, string job);
}
