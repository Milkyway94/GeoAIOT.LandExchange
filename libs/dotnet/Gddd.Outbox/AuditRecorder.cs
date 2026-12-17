using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Gddd.Outbox;

/// <summary>
/// Ghi bản ghi kiểm toán qua outbox: sự kiện audit.entry_recorded nằm trong cùng giao dịch với hành
/// động (docs/13 mục 13.2, NT-4, AC-053). Giao dịch nghiệp vụ huỷ thì bản ghi kiểm toán cũng huỷ;
/// ghi kiểm toán lỗi thì hành động không được cam kết.
/// Không có tham số, cờ hay nhánh nào bỏ qua việc ghi kiểm toán hoặc hạ cách ghi mốc (ràng buộc 6).
/// </summary>
public static partial class AuditRecorder
{
    /// <summary>
    /// Loại bản ghi luôn ghi mốc ngay: đúng tập tối thiểu mà trigger guard_system_setting giữ cho khoá
    /// system_setting anchor_immediate (nguồn duy nhất: migration mới nhất của db/transaction định nghĩa hàm đó,
    /// hiện V011__anchor_immediate_privacy_mandatory.sql; kiểm bằng kiem-tra-ghi-moc-tuc-thoi.py). Gồm duyệt, từ chối,
    /// sửa dữ liệu pháp lý, thêm hạn chế quyền (restriction_add, T2.18) và quyết định về yêu cầu của chủ thể dữ liệu
    /// (privacy_request_decision, T4.C1; docs/09 mục 9.6, docs/04 QT-LG4b). Không cấu hình bớt được.
    /// </summary>
    public static IReadOnlySet<LedgerRecordType> MandatoryImmediateTypes { get; } = new HashSet<LedgerRecordType>
    {
        LedgerRecordType.CaseApproval,
        LedgerRecordType.CaseRejection,
        LedgerRecordType.LegalDataChange,
        LedgerRecordType.RestrictionAdd,
        LedgerRecordType.PrivacyRequestDecision,
    };

    /// <summary>Ghi một bản ghi kiểm toán vào outbox của <paramref name="dbContext"/>.</summary>
    /// <param name="dbContext">DbContext nghiệp vụ, cùng giao dịch với hành động.</param>
    /// <param name="entry">Bản ghi kiểm toán.</param>
    /// <param name="actor">Tác nhân.</param>
    /// <param name="requestId">X-Request-Id.</param>
    /// <param name="occurredAt">Thời điểm hành động.</param>
    /// <param name="additionalImmediateTypes">
    /// Loại bản ghi ghi mốc ngay ngoài các loại bắt buộc ở MandatoryImmediateTypes, đọc từ system_setting anchor_immediate.
    /// Chỉ thêm được, không bớt được.
    /// </param>
    /// <param name="auditId">
    /// Mã bản ghi kiểm toán do bên gọi cấp trước, khi bản ghi ghi mốc phải dùng chính mã này làm record_id (ví dụ
    /// <see cref="LedgerRecordType.SyncErrorResolution"/> theo docs/09 mục 9.6). Vắng thì sinh mới.
    /// </param>
    /// <returns>Mã bản ghi kiểm toán (blockchain-service dùng làm audit_log.id).</returns>
    public static Guid Record(
        DbContext dbContext,
        AuditEntry entry,
        EventActor actor,
        string? requestId,
        DateTimeOffset occurredAt,
        IReadOnlySet<LedgerRecordType>? additionalImmediateTypes = null,
        Guid? auditId = null)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(actor);
        if (auditId == Guid.Empty)
        {
            throw new ArgumentException("audit_id không được rỗng.", nameof(auditId));
        }

        Validate(entry);

        var resolvedAuditId = auditId ?? Guid.CreateVersion7();
        if (entry.LedgerRecord is { RecordType: LedgerRecordType.SyncErrorResolution } record && record.RecordId != resolvedAuditId)
        {
            // docs/09 mục 9.6: record_id của sync_error_resolution là id dòng nhật ký kiểm toán quyết định
            // (aggregate_id của sự kiện audit.entry_recorded), cũng là resolution_audit_log_id gửi integration-gateway.
            throw new ArgumentException("record_id của sync_error_resolution phải bằng audit_id của bản ghi kiểm toán.", nameof(entry));
        }

        var payload = BuildPayload(entry, ResolveAnchorMode(entry.LedgerRecord, additionalImmediateTypes));
        OutboxWriter.Enqueue(
            dbContext,
            EventCatalog.AuditEntryRecorded,
            OutboxWriter.FormatAggregateId(resolvedAuditId),
            actor,
            requestId,
            occurredAt,
            payload);
        return resolvedAuditId;
    }

    /// <summary>Cách ghi mốc: immediate với các loại bắt buộc ở MandatoryImmediateTypes và loại bổ sung, còn lại batch.</summary>
    public static AnchorMode ResolveAnchorMode(LedgerRecord? ledgerRecord, IReadOnlySet<LedgerRecordType>? additionalImmediateTypes = null)
    {
        if (ledgerRecord is null)
        {
            return AnchorMode.Batch;
        }

        return MandatoryImmediateTypes.Contains(ledgerRecord.RecordType)
            || (additionalImmediateTypes?.Contains(ledgerRecord.RecordType) ?? false)
            ? AnchorMode.Immediate
            : AnchorMode.Batch;
    }

    private static void Validate(AuditEntry entry)
    {
        if (entry.ActionCode is null || !ActionCodePattern().IsMatch(entry.ActionCode))
        {
            throw new ArgumentException("action_code phải có dạng miền.việc, ví dụ case.approve.", nameof(entry));
        }

        if (string.IsNullOrWhiteSpace(entry.ActionLabel))
        {
            throw new ArgumentException("action_label không được rỗng.", nameof(entry));
        }

        if (entry.TargetType is not null && !LedgerRecord.SnakeIdentifier().IsMatch(entry.TargetType))
        {
            throw new ArgumentException("target_type phải là tên bảng snake_case.", nameof(entry));
        }

        if (entry.Category == AuditCategory.CaseDecision && entry.LedgerRecord is null)
        {
            // Schema audit.entry_recorded chặn ledger_record null khi category = case_decision.
            throw new ArgumentException("Quyết định trên hồ sơ bắt buộc có bản ghi ghi mốc (ledger_record).", nameof(entry));
        }

        if (entry.SourceService is not null && !EventCatalog.Services.Contains(entry.SourceService))
        {
            throw new ArgumentException("source_service phải là tên một service trong contracts/events/catalog.yaml.", nameof(entry));
        }

        if (entry.LedgerRecord is { RecordType: LedgerRecordType.CaseApproval or LedgerRecordType.CaseRejection }
            && entry.Category != AuditCategory.CaseDecision)
        {
            throw new ArgumentException("Duyệt và từ chối hồ sơ phải ghi với category case_decision.", nameof(entry));
        }
    }

    private static JsonObject BuildPayload(AuditEntry entry, AnchorMode anchorMode)
    {
        JsonNode? ledger = null;
        if (entry.LedgerRecord is { } record)
        {
            ledger = new JsonObject
            {
                ["record_type"] = ToText(record.RecordType),
                ["record_id"] = record.RecordId.ToString("D"),
                ["source_table"] = record.SourceTable,
                ["record_hash"] = record.RecordHash,
            };
        }

        var payload = new JsonObject
        {
            ["category"] = ToText(entry.Category),
            ["action_code"] = entry.ActionCode,
            ["action_label"] = entry.ActionLabel,
            ["actor_role_code"] = NullIfBlank(entry.ActorRoleCode),
            ["target_type"] = entry.TargetType,
            ["target_id"] = entry.TargetId?.ToString("D"),
            ["target_label"] = NullIfBlank(entry.TargetLabel),
            ["result"] = ToText(entry.Result),
            ["admin_unit_code"] = NullIfBlank(entry.AdminUnitCode),
            ["client_ip"] = entry.ClientIp?.ToString(),
            ["user_agent"] = entry.UserAgent,
            ["session_id"] = NullIfBlank(entry.SessionId),
            ["details"] = entry.Details?.DeepClone() ?? new JsonObject(),
            ["is_sensitive"] = entry.IsSensitive,
            ["anchor_mode"] = anchorMode == AnchorMode.Immediate ? "immediate" : "batch",
            ["ledger_record"] = ledger,
        };

        // Schema v1 không cho null ở source_service: vắng thì bỏ hẳn trường.
        if (entry.SourceService is not null)
        {
            payload["source_service"] = entry.SourceService;
        }

        return payload;
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>Giá trị enum audit_action_category.</summary>
    public static string ToText(AuditCategory value) => value switch
    {
        AuditCategory.Auth => "auth",
        AuditCategory.CaseDecision => "case_decision",
        AuditCategory.DataEdit => "data_edit",
        AuditCategory.Export => "export",
        AuditCategory.ConfigChange => "config_change",
        AuditCategory.PermissionChange => "permission_change",
        AuditCategory.Integration => "integration",
        AuditCategory.DataAccess => "data_access",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    /// <summary>Giá trị enum audit_result.</summary>
    public static string ToText(AuditResult value) => value switch
    {
        AuditResult.Success => "success",
        AuditResult.Failure => "failure",
        AuditResult.NeedsReview => "needs_review",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    /// <summary>Giá trị enum ledger_record_type.</summary>
    public static string ToText(LedgerRecordType value) => value switch
    {
        LedgerRecordType.CaseApproval => "case_approval",
        LedgerRecordType.CaseRejection => "case_rejection",
        LedgerRecordType.CaseStepChange => "case_step_change",
        LedgerRecordType.LegalDataChange => "legal_data_change",
        LedgerRecordType.RestrictionAdd => "restriction_add",
        LedgerRecordType.RestrictionRemove => "restriction_remove",
        LedgerRecordType.SyncErrorResolution => "sync_error_resolution",
        LedgerRecordType.RetentionDestruction => "retention_destruction",
        LedgerRecordType.PeriodicReportFinalize => "periodic_report_finalize",
        LedgerRecordType.PrivacyRequestDecision => "privacy_request_decision",
        LedgerRecordType.RetentionLegalHold => "retention_legal_hold",
        LedgerRecordType.SettingChange => "setting_change",
        LedgerRecordType.ComplaintResponse => "complaint_response",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    [GeneratedRegex(@"^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)+$", RegexOptions.CultureInvariant)]
    private static partial Regex ActionCodePattern();
}
