using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Transaction.Application;

namespace Transaction.Infrastructure.Messaging;

/// <summary>
/// Tiêu thụ gddd.domain.restriction: restriction.created. Tự tìm hồ sơ mở theo parcel_id (không dựa
/// affected_case_ids, vì land-parcel-service không đọc được hồ sơ) và chuyển suspended; không hoàn cọc (QD-COC-01).
/// </summary>
public sealed class RestrictionCreatedConsumer(
    IServiceScopeFactory scopeFactory,
    IOptions<ConsumerOptions> options,
    IOptions<Gddd.Outbox.OutboxOptions> outboxOptions,
    ILogger<RestrictionCreatedConsumer> logger) : KafkaEventConsumer(options, outboxOptions, logger)
{
    /// <summary>Tên tiến trình nền.</summary>
    public const string ProcessName = "restriction-consumer";

    /// <inheritdoc />
    protected override string Topic => "gddd.domain.restriction";

    /// <inheritdoc />
    protected override string GroupSuffix => "restriction";

    /// <inheritdoc />
    protected override async Task HandleAsync(ReceivedEvent received, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(received);
        if (received.EventName != "restriction.created" || received.EventVersion != 1)
        {
            return;
        }

        var p = received.Payload;
        if (!TryGuid(p, "parcel_id", out var parcelId) || !TryGuid(p, "restriction_id", out var restrictionId))
        {
            return;
        }

        await using var scope = SystemScopes.Create(scopeFactory, ProcessName, received.RequestId);
        await scope.ServiceProvider.GetRequiredService<SystemCaseCommands>().OnRestrictionCreatedAsync(
            parcelId, restrictionId, Str(p, "restriction_type"), Str(p, "impact"), cancellationToken);
    }

    internal static bool TryGuid(JsonElement e, string name, out Guid value)
    {
        value = Guid.Empty;
        return e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && Guid.TryParse(v.GetString(), out value);
    }

    internal static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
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
            || !RestrictionCreatedConsumer.TryGuid(received.Payload, "parcel_id", out var parcelId))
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
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Job {Job} lỗi; chạy lại ở chu kỳ sau")]
    private static partial void LogFailed(ILogger logger, Exception exception, string job);
}
