namespace Gddd.Outbox;

/// <summary>Một sự kiện trong danh mục contracts/events/catalog.yaml.</summary>
/// <param name="Name">Tên sự kiện (event_name).</param>
/// <param name="Version">Phiên bản schema (event_version).</param>
/// <param name="AggregateType">Loại bản ghi gốc (aggregate_type).</param>
/// <param name="KafkaTopic">Topic Kafka.</param>
/// <param name="PartitionKey">Đường dẫn khoá phân vùng: <c>payload.&lt;trường&gt;</c> hoặc <c>envelope.aggregate_id</c>.</param>
public sealed record EventDefinition(string Name, int Version, string AggregateType, string KafkaTopic, string PartitionKey);

/// <summary>
/// Danh mục sự kiện, chép từ contracts/events/catalog.yaml (catalog_version 2, 55 sự kiện; bốn sự kiện kết quả liên thông thêm ở T3.C1, case.party_linked thêm ở T3.C2, privacy_request.due_soon và .overdue thêm ở T4.C0, periodic_report.overdue thêm ở T4.C2).
/// Kiểm thử EventCatalogTests đọc catalog.yaml và so từng dòng; hợp đồng đổi mà bảng này không đổi
/// thì kiểm thử thất bại. Không thêm sự kiện ở đây trước khi catalog.yaml có sự kiện đó.
/// </summary>
public static class EventCatalog
{
    /// <summary>catalog_version của catalog.yaml mà bảng này khớp.</summary>
    public const int CatalogVersion = 2;

    /// <summary>Chín service phát hoặc tiêu thụ sự kiện (khoá <c>services</c> của catalog.yaml).</summary>
    public static IReadOnlySet<string> Services { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "identity-service",
        "land-parcel-service",
        "transaction-service",
        "pricing-service",
        "blockchain-service",
        "notification-service",
        "reporting-service",
        "document-service",
        "integration-gateway",
    };

    /// <summary>Tên sự kiện mang bản ghi kiểm toán.</summary>
    public const string AuditEntryRecorded = "audit.entry_recorded";

    /// <summary>Tiền tố đường dẫn khoá phân vùng lấy từ payload.</summary>
    public const string PayloadKeyPrefix = "payload.";

    /// <summary>Khoá phân vùng là aggregate_id của vỏ.</summary>
    public const string EnvelopeAggregateIdKey = "envelope.aggregate_id";

    private static readonly EventDefinition[] Definitions =
    [
        new("case.created", 1, "transaction_case", "gddd.domain.case", "payload.case_id"),
        new("case.submitted", 1, "transaction_case", "gddd.domain.case", "payload.case_id"),
        new("case.state_changed", 1, "transaction_case", "gddd.domain.case", "payload.case_id"),
        new("case.assigned", 1, "transaction_case", "gddd.domain.case", "payload.case_id"),
        new("case.party_linked", 1, "transaction_case", "gddd.domain.case", "payload.case_id"),
        new("case.sla_breached", 1, "transaction_case", "gddd.domain.case", "payload.case_id"),
        new("case.supplement_requested", 1, "transaction_case", "gddd.domain.case", "payload.case_id"),
        new("case.supplement_expired", 1, "transaction_case", "gddd.domain.case", "payload.case_id"),
        new("case.suspended", 1, "transaction_case", "gddd.domain.case", "payload.case_id"),
        new("case.rejected", 1, "transaction_case", "gddd.domain.case", "payload.case_id"),
        new("case.risk_flagged", 1, "transaction_case", "gddd.domain.case", "payload.case_id"),
        new("case.completed", 1, "transaction_case", "gddd.domain.case", "payload.case_id"),
        new("listing.published", 1, "listing", "gddd.domain.listing", "payload.listing_id"),
        new("listing.price_changed", 1, "listing", "gddd.domain.listing", "payload.listing_id"),
        new("listing.delisted", 1, "listing", "gddd.domain.listing", "payload.listing_id"),
        new("parcel.synced", 1, "land_parcel", "gddd.domain.parcel", "payload.parcel_id"),
        new("parcel.locked", 1, "land_parcel", "gddd.domain.parcel", "payload.parcel_id"),
        new("parcel.unlocked", 1, "land_parcel", "gddd.domain.parcel", "payload.parcel_id"),
        new("parcel.trade_status_changed", 1, "land_parcel", "gddd.domain.parcel", "payload.parcel_id"),
        new("restriction.created", 1, "parcel_restriction", "gddd.domain.restriction", "payload.restriction_id"),
        new("restriction.expiring", 1, "parcel_restriction", "gddd.domain.restriction", "payload.restriction_id"),
        new("restriction.released", 1, "parcel_restriction", "gddd.domain.restriction", "payload.restriction_id"),
        new("payment.order_created", 1, "payment_order", "gddd.domain.payment", "payload.payment_order_id"),
        new("payment.settled", 1, "payment_order", "gddd.domain.payment", "payload.payment_order_id"),
        new("payment.failed", 1, "payment_transaction", "gddd.domain.payment", "payload.payment_transaction_id"),
        new("payment.reconciliation_mismatch", 1, "treasury_reconciliation", "gddd.domain.payment", "payload.reconciliation_id"),
        new("escrow.deposited", 1, "escrow_deposit", "gddd.domain.escrow", "payload.escrow_deposit_id"),
        new("escrow.overdue", 1, "escrow_deposit", "gddd.domain.escrow", "payload.escrow_deposit_id"),
        new("escrow.released", 1, "escrow_deposit", "gddd.domain.escrow", "payload.escrow_deposit_id"),
        new("escrow.refunded", 1, "escrow_deposit", "gddd.domain.escrow", "payload.escrow_deposit_id"),
        new("escrow.disputed", 1, "escrow_deposit", "gddd.domain.escrow", "payload.escrow_deposit_id"),
        new("complaint.submitted", 1, "complaint", "gddd.domain.complaint", "payload.complaint_id"),
        new("complaint.answered", 1, "complaint", "gddd.domain.complaint", "payload.complaint_id"),
        new("complaint.due_soon", 1, "complaint", "gddd.domain.complaint", "payload.complaint_id"),
        new("privacy_request.due_soon", 1, "data_subject_request", "gddd.domain.privacy_request", "payload.request_id"),
        new("privacy_request.overdue", 1, "data_subject_request", "gddd.domain.privacy_request", "payload.request_id"),
        new("periodic_report.overdue", 1, "periodic_report", "gddd.domain.periodic_report", "payload.periodic_report_id"),
        new("sync.started", 1, "sync_job", "gddd.domain.sync", "payload.sync_job_id"),
        new("sync.completed", 1, "sync_job", "gddd.domain.sync", "payload.sync_job_id"),
        new("sync.failed", 1, "sync_job", "gddd.domain.sync", "payload.sync_job_id"),
        new("sync.error_queued", 1, "sync_error_queue", "gddd.domain.sync", "payload.sync_error_id"),
        new("sync.error_resolved", 1, "sync_error_queue", "gddd.domain.sync", "payload.sync_error_id"),
        new("ilis.parcel_snapshot_synced", 1, "ilis_parcel", "gddd.domain.ilis", "payload.ilis_parcel_id"),
        new("integration.degraded", 1, "integration_endpoint", "gddd.domain.integration", "payload.endpoint_code"),
        new("audit.entry_recorded", 1, "audit_log", "gddd.domain.audit", "envelope.aggregate_id"),
        new("audit.anchor_confirmed", 1, "blockchain_anchor", "gddd.domain.audit", "payload.anchor_id"),
        new("audit.anchor_failed", 1, "blockchain_anchor", "gddd.domain.audit", "payload.anchor_id"),
        new("audit.ledger_primary_changed", 1, "system_setting_history", "gddd.domain.audit", "envelope.aggregate_id"),
        new("security.alert_raised", 2, "audit_log", "gddd.domain.security", "payload.alert_code"),
        new("security.session_revoked", 1, "officer_session", "gddd.domain.security", "payload.officer_id"),
        new("setting.changed", 1, "system_setting_history", "gddd.domain.setting", "payload.setting_key"),
        new("payment.gateway_result_received", 1, "integration_webhook_receipt", "gddd.domain.payment", "payload.order_code"),
        new("treasury.statement_entry_received", 1, "integration_webhook_receipt", "gddd.domain.treasury", "payload.treasury_ref"),
        new("notary.result_received", 1, "integration_webhook_receipt", "gddd.domain.notary", "payload.case_code"),
        new("tax.notice_received", 1, "tax_declaration_tracking", "gddd.domain.tax", "payload.case_code"),
    ];

    private static readonly Dictionary<string, EventDefinition> ByName =
        Definitions.ToDictionary(d => d.Name, StringComparer.Ordinal);

    /// <summary>Mọi sự kiện.</summary>
    public static IReadOnlyList<EventDefinition> All => Definitions;

    /// <summary>Tra một sự kiện; ném lỗi nếu tên không có trong catalog.yaml.</summary>
    public static EventDefinition Get(string eventName)
    {
        ArgumentNullException.ThrowIfNull(eventName);
        return ByName.TryGetValue(eventName, out var definition)
            ? definition
            : throw new ArgumentException($"Sự kiện '{eventName}' không có trong contracts/events/catalog.yaml.", nameof(eventName));
    }
}
