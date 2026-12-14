using System.Globalization;
using System.Text.Json;
using Gddd.Errors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Transaction.Application;
using Transaction.Domain;

namespace Transaction.Infrastructure.Messaging;

/// <summary>
/// Xử lý bốn sự kiện kết quả liên thông do integration-gateway phát (task T3.C1) và việc gửi hồ sơ sang công chứng, thuế khi
/// hồ sơ đổi trạng thái. Khử trùng theo event_id (QT-E1) cộng kiểm nghiệp vụ trong lệnh (provider_txn_ref, treasury_ref,
/// số hợp đồng công chứng, số thông báo thuế) nên sự kiện lặp không ghi hai lần. Lỗi nghiệp vụ (không tìm thấy, sai trạng
/// thái, thiếu dữ liệu) ghi nhật ký rồi đánh dấu đã xử lý; lỗi hạ tầng ném ra để bộ tiêu thụ thử lại.
/// </summary>
public sealed partial class IntegrationEventProcessor(IServiceScopeFactory scopeFactory, ProcessedEvents processed, ILogger<IntegrationEventProcessor> logger)
{
    /// <summary>Tên tiến trình nền.</summary>
    public const string ProcessName = "integration-result-consumer";

    private const string GroupKey = "integration-result";

    private static readonly string[] BusinessErrors =
    [
        ErrorCodes.NotFound, ErrorCodes.CaseInvalidTransition, ErrorCodes.ValidationFailed, ErrorCodes.PaymentAmountMismatch,
    ];

    /// <summary>Xử lý một sự kiện; trả true khi đã chạy bộ xử lý.</summary>
    public async Task<bool> HandleAsync(ReceivedEvent received, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(received);
        if (received.EventVersion != 1 || !Handles(received))
        {
            return false;
        }

        if (await processed.SeenAsync(GroupKey, received.EventId, cancellationToken))
        {
            return false;
        }

        await using (var scope = SystemScopes.Create(scopeFactory, ProcessName, received.RequestId))
        {
            try
            {
                await DispatchAsync(scope.ServiceProvider, received, cancellationToken);
            }
            catch (GdddException ex) when (BusinessErrors.Contains(ex.Code))
            {
                LogBusinessError(logger, received.EventName, received.EventId, ex.Code);
            }
        }

        await processed.MarkAsync(GroupKey, received.EventId, cancellationToken);
        return true;
    }

    private static bool Handles(ReceivedEvent e) => e.EventName switch
    {
        "payment.gateway_result_received" or "treasury.statement_entry_received" or "notary.result_received" or "tax.notice_received" => true,
        "case.state_changed" => CaseTrigger(e.Payload) is not null,
        _ => false,
    };

    private static Task DispatchAsync(IServiceProvider sp, ReceivedEvent e, CancellationToken ct) => e.EventName switch
    {
        "payment.gateway_result_received" => sp.GetRequiredService<PaymentCommands>().RecordGatewayResultAsync(GatewayResult(e.Payload), ct),
        "treasury.statement_entry_received" => sp.GetRequiredService<ReconciliationService>().ReconcileEntryAsync(StatementLine(e.Payload), ct),
        "notary.result_received" => sp.GetRequiredService<IntegrationResultCommands>().RecordNotaryResultAsync(
            RestrictionEventProcessor.Str(e.Payload, "case_code"), Notarization(e.Payload), ct),
        "tax.notice_received" => TaxNoticeAsync(sp, e.Payload, ct),
        _ => CaseStateAsync(sp, e.Payload, ct),
    };

    /// <summary>Việc cần làm khi hồ sơ đổi trạng thái: gửi công chứng, nộp tờ khai thuế; null khi không có việc.</summary>
    public static string? CaseTrigger(JsonElement payload)
    {
        if (!EnumText.TryParse<CaseState>(RestrictionEventProcessor.Str(payload, "to_state"), out var to))
        {
            return null;
        }

        return to switch
        {
            CaseState.DepositHeld or CaseState.Published => "notary",
            CaseState.ContractSigning => "tax",
            _ => null,
        };
    }

    private static async Task CaseStateAsync(IServiceProvider sp, JsonElement p, CancellationToken ct)
    {
        if (!RestrictionEventProcessor.TryGuid(p, "case_id", out var caseId)
            || !EnumText.TryParse<CaseState>(RestrictionEventProcessor.Str(p, "to_state"), out var to))
        {
            return;
        }

        var commands = sp.GetRequiredService<IntegrationResultCommands>();
        if (CaseTrigger(p) == "tax")
        {
            await commands.SubmitTaxDeclarationAsync(caseId, ct);
        }
        else
        {
            await commands.SubmitNotaryDossierAsync(caseId, to, ct);
        }
    }

    private static async Task TaxNoticeAsync(IServiceProvider sp, JsonElement p, CancellationToken ct)
    {
        if (!RestrictionEventProcessor.TryGuid(p, "case_id", out var caseId))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("case_id", "invalid")]);
        }

        if (RestrictionEventProcessor.Str(p, "outcome") == "rejected")
        {
            await sp.GetRequiredService<IntegrationResultCommands>().RecordTaxRejectionAsync(caseId, NullableStr(p, "reject_reason"), ct);
            return;
        }

        var lines = new List<TaxNoticeLine>();
        foreach (var item in p.GetProperty("items").EnumerateArray())
        {
            lines.Add(new TaxNoticeLine(
                Enum<FeeType>(item, "fee_type"), Enum<FeePayerRole>(item, "payer_role"), item.GetProperty("amount_vnd").GetInt64(),
                NullableStr(item, "rate_desc"), NullableStr(item, "budget_sub_item"), NullableStr(item, "waive_reason")));
        }

        var notice = new TaxNotice(RestrictionEventProcessor.Str(p, "tax_notice_no"), Time(p, "determined_at") ?? Time(p, "result_at")!.Value, Time(p, "due_at"), lines);
        await sp.GetRequiredService<CaseStepCommands>().RecordTaxNoticeAsync(caseId, notice, ct);
    }

    /// <summary>payment.gateway_result_received → kết quả cổng (chữ ký webhook đã kiểm ở integration-gateway).</summary>
    public static GatewayPaymentResult GatewayResult(JsonElement p)
    {
        var status = RestrictionEventProcessor.Str(p, "gateway_status");
        return new GatewayPaymentResult(
            RestrictionEventProcessor.Str(p, "provider_txn_ref"), RestrictionEventProcessor.Str(p, "order_code"), p.GetProperty("amount_vnd").GetInt64(),
            status, Time(p, "paid_at"), NullableStr(p, "channel"), NullableStr(p, "receipt_no"), true, p.GetRawText(),
            status == "succeeded" ? null : "gateway_" + status, status == "succeeded" ? null : "Cổng thanh toán báo giao dịch không thành công.");
    }

    /// <summary>treasury.statement_entry_received → một dòng sao kê.</summary>
    public static TreasuryStatementLine StatementLine(JsonElement p) => new(
        RestrictionEventProcessor.Str(p, "treasury_ref"), NullableStr(p, "account_no"), RestrictionEventProcessor.Str(p, "direction"),
        p.GetProperty("amount_vnd").GetInt64(), NullableStr(p, "memo"),
        DateOnly.ParseExact(RestrictionEventProcessor.Str(p, "value_date"), "yyyy-MM-dd", CultureInfo.InvariantCulture),
        Time(p, "occurred_at") ?? Time(p, "received_at")!.Value);

    /// <summary>notary.result_received → kết quả công chứng.</summary>
    public static NotarizationResult Notarization(JsonElement p) => new(
        RestrictionEventProcessor.Str(p, "outcome") == "notarized", NullableStr(p, "contract_no"), Time(p, "notarized_at"),
        RestrictionEventProcessor.Str(p, "notary_office"), null, NullableStr(p, "refusal_reason"));

    private static string? NullableStr(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    private static DateTimeOffset? Time(JsonElement e, string name) =>
        NullableStr(e, name) is { } s ? DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind) : null;

    private static T Enum<T>(JsonElement e, string name)
        where T : struct, System.Enum =>
        EnumText.TryParse<T>(RestrictionEventProcessor.Str(e, name), out var v)
            ? v
            : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(name, "invalid")]);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Bỏ qua sự kiện {EventName} {EventId}: lỗi nghiệp vụ {Code}")]
    private static partial void LogBusinessError(ILogger logger, string eventName, Guid eventId, string code);
}

/// <summary>Bộ tiêu thụ một topic cho <see cref="IntegrationEventProcessor"/>.</summary>
public abstract class IntegrationTopicConsumer(
    IntegrationEventProcessor handler,
    IOptions<ConsumerOptions> options,
    IOptions<Gddd.Outbox.OutboxOptions> outboxOptions,
    ILogger logger) : KafkaEventConsumer(options, outboxOptions, logger)
{
    /// <inheritdoc />
    protected override Task HandleAsync(ReceivedEvent received, CancellationToken cancellationToken) =>
        handler.HandleAsync(received, cancellationToken);
}

/// <summary>gddd.domain.payment (payment.gateway_result_received).</summary>
public sealed class PaymentResultConsumer(IntegrationEventProcessor handler, IOptions<ConsumerOptions> options, IOptions<Gddd.Outbox.OutboxOptions> outboxOptions, ILogger<PaymentResultConsumer> logger)
    : IntegrationTopicConsumer(handler, options, outboxOptions, logger)
{
    /// <inheritdoc />
    protected override string Topic => "gddd.domain.payment";

    /// <inheritdoc />
    protected override string GroupSuffix => "payment-result";
}

/// <summary>gddd.domain.treasury (treasury.statement_entry_received).</summary>
public sealed class TreasuryEntryConsumer(IntegrationEventProcessor handler, IOptions<ConsumerOptions> options, IOptions<Gddd.Outbox.OutboxOptions> outboxOptions, ILogger<TreasuryEntryConsumer> logger)
    : IntegrationTopicConsumer(handler, options, outboxOptions, logger)
{
    /// <inheritdoc />
    protected override string Topic => "gddd.domain.treasury";

    /// <inheritdoc />
    protected override string GroupSuffix => "treasury-entry";
}

/// <summary>gddd.domain.notary (notary.result_received).</summary>
public sealed class NotaryResultConsumer(IntegrationEventProcessor handler, IOptions<ConsumerOptions> options, IOptions<Gddd.Outbox.OutboxOptions> outboxOptions, ILogger<NotaryResultConsumer> logger)
    : IntegrationTopicConsumer(handler, options, outboxOptions, logger)
{
    /// <inheritdoc />
    protected override string Topic => "gddd.domain.notary";

    /// <inheritdoc />
    protected override string GroupSuffix => "notary-result";
}

/// <summary>gddd.domain.tax (tax.notice_received).</summary>
public sealed class TaxNoticeConsumer(IntegrationEventProcessor handler, IOptions<ConsumerOptions> options, IOptions<Gddd.Outbox.OutboxOptions> outboxOptions, ILogger<TaxNoticeConsumer> logger)
    : IntegrationTopicConsumer(handler, options, outboxOptions, logger)
{
    /// <inheritdoc />
    protected override string Topic => "gddd.domain.tax";

    /// <inheritdoc />
    protected override string GroupSuffix => "tax-notice";
}

/// <summary>gddd.domain.case (case.state_changed) cho việc gửi công chứng, thuế (CẦN CHỐT: CC-203, CC-17).</summary>
public sealed class CaseIntegrationConsumer(IntegrationEventProcessor handler, IOptions<ConsumerOptions> options, IOptions<Gddd.Outbox.OutboxOptions> outboxOptions, ILogger<CaseIntegrationConsumer> logger)
    : IntegrationTopicConsumer(handler, options, outboxOptions, logger)
{
    /// <inheritdoc />
    protected override string Topic => "gddd.domain.case";

    /// <inheritdoc />
    protected override string GroupSuffix => "integration-submit";
}
