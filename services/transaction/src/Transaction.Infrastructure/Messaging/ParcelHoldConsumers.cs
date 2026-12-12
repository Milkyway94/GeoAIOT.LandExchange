using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Transaction.Application;
using Transaction.Domain;

namespace Transaction.Infrastructure.Messaging;

/// <summary>
/// Giữ thửa theo hồ sơ (QT-R8, LandParcelService.SetParcelCaseHold). Đường bền: chuyển trạng thái hồ sơ ghi
/// case.state_changed vào outbox_event trong cùng giao dịch CSDL; relay đẩy lên gddd.domain.case; bộ tiêu thụ này (nhóm
/// riêng) gọi land-parcel-service ngoài giao dịch, lỗi thì <see cref="EventRetry"/> thử lại và không xác nhận offset.
/// Không cần bảng việc chờ mới; transaction-service đã là bên tiêu thụ case.state_changed trong catalog.yaml.
/// </summary>
public sealed class CaseHoldEventProcessor(IServiceScopeFactory scopeFactory, ProcessedEvents processed)
{
    /// <summary>Tên tiến trình nền.</summary>
    public const string ProcessName = "parcel-hold-sync";

    private const string GroupKey = "parcel-hold";

    /// <summary>
    /// Sự kiện kéo theo việc đồng bộ giữ thửa: rời draft (nộp; draft sang cancelled không giữ thửa) hoặc tới trạng thái
    /// cuối. CẦN CHỐT: T2.6b-DRAFT-HOLD — hồ sơ nháp không giữ thửa.
    /// </summary>
    public static bool Triggers(string fromState, string toState)
    {
        if (fromState == EnumText.Of(CaseState.Draft))
        {
            return toState != EnumText.Of(CaseState.Cancelled);
        }

        return EnumText.TryParse<CaseState>(toState, out var to) && CaseStateMachine.IsTerminal(to);
    }

    /// <summary>Xử lý một sự kiện; trả true khi đã gọi đồng bộ. Lỗi gọi land-parcel-service thì ném ra (bên gọi thử lại).</summary>
    public async Task<bool> HandleAsync(ReceivedEvent received, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(received);
        if (received.EventName != "case.state_changed" || received.EventVersion != 1
            || !RestrictionEventProcessor.TryGuid(received.Payload, "case_id", out var caseId)
            || !Triggers(RestrictionEventProcessor.Str(received.Payload, "from_state"), RestrictionEventProcessor.Str(received.Payload, "to_state")))
        {
            return false;
        }

        if (await processed.SeenAsync(GroupKey, received.EventId, cancellationToken))
        {
            return false;
        }

        await using (var scope = SystemScopes.Create(scopeFactory, ProcessName, received.RequestId))
        {
            await scope.ServiceProvider.GetRequiredService<SystemCaseCommands>().SyncParcelHoldForCaseAsync(caseId, cancellationToken);
        }

        await processed.MarkAsync(GroupKey, received.EventId, cancellationToken);
        return true;
    }
}

/// <summary>Tiêu thụ gddd.domain.case (case.state_changed) cho <see cref="CaseHoldEventProcessor"/>.</summary>
public sealed class CaseHoldConsumer(
    CaseHoldEventProcessor handler,
    IOptions<ConsumerOptions> options,
    IOptions<Gddd.Outbox.OutboxOptions> outboxOptions,
    ILogger<CaseHoldConsumer> logger) : KafkaEventConsumer(options, outboxOptions, logger)
{
    /// <inheritdoc />
    protected override string Topic => "gddd.domain.case";

    /// <inheritdoc />
    protected override string GroupSuffix => "parcel-hold";

    /// <inheritdoc />
    protected override Task HandleAsync(ReceivedEvent received, CancellationToken cancellationToken) =>
        handler.HandleAsync(received, cancellationToken);
}

/// <summary>
/// parcel.trade_status_changed (QT-R8): transaction-service không có bản sao trade_status cần cập nhật (đọc trực tiếp
/// land-parcel-service khi tạo và nộp hồ sơ). Chỉ tự chữa lệch cờ giữ thửa qua
/// <see cref="SystemCaseCommands.ReconcileParcelHoldAsync"/>. Gọi lặp vô hại nên không cần khử trùng.
/// </summary>
public sealed class ParcelTradeStatusProcessor(IServiceScopeFactory scopeFactory)
{
    /// <summary>Tên tiến trình nền.</summary>
    public const string ProcessName = "parcel-trade-status-consumer";

    /// <summary>Trả true khi đã gọi land-parcel-service.</summary>
    public async Task<bool> HandleAsync(ReceivedEvent received, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(received);
        if (received.EventName != "parcel.trade_status_changed" || received.EventVersion != 1
            || !RestrictionEventProcessor.TryGuid(received.Payload, "parcel_id", out var parcelId)
            || !EnumText.TryParse<ParcelTradeStatus>(RestrictionEventProcessor.Str(received.Payload, "to_status"), out var toStatus))
        {
            return false;
        }

        await using var scope = SystemScopes.Create(scopeFactory, ProcessName, received.RequestId);
        return await scope.ServiceProvider.GetRequiredService<SystemCaseCommands>().ReconcileParcelHoldAsync(parcelId, toStatus, cancellationToken);
    }
}

/// <summary>Tiêu thụ gddd.domain.parcel (parcel.trade_status_changed) cho <see cref="ParcelTradeStatusProcessor"/>.</summary>
public sealed class ParcelTradeStatusConsumer(
    ParcelTradeStatusProcessor handler,
    IOptions<ConsumerOptions> options,
    IOptions<Gddd.Outbox.OutboxOptions> outboxOptions,
    ILogger<ParcelTradeStatusConsumer> logger) : KafkaEventConsumer(options, outboxOptions, logger)
{
    /// <inheritdoc />
    protected override string Topic => "gddd.domain.parcel";

    /// <inheritdoc />
    protected override string GroupSuffix => "parcel-trade-status";

    /// <inheritdoc />
    protected override Task HandleAsync(ReceivedEvent received, CancellationToken cancellationToken) =>
        handler.HandleAsync(received, cancellationToken);
}
