using Gddd.Errors;

namespace Gddd.Document.Domain;

/// <summary>Mốc bắt đầu tính thời hạn lưu trữ (enum Postgres document.retention_start_event).</summary>
public enum RetentionStartEvent
{
    /// <summary>case_completed: ngày hoàn tất hồ sơ.</summary>
    CaseCompleted,

    /// <summary>decision_issued: ngày ra quyết định.</summary>
    DecisionIssued,

    /// <summary>fiscal_year_end: ngày kết thúc năm.</summary>
    FiscalYearEnd,

    /// <summary>record_created: ngày tạo bản ghi.</summary>
    RecordCreated,
}

/// <summary>Hành động khi hết thời hạn (enum Postgres document.retention_expiry_action).</summary>
public enum RetentionExpiryAction
{
    /// <summary>archive: chuyển sang lưu trữ, không tiêu huỷ.</summary>
    Archive,

    /// <summary>review: chờ xét.</summary>
    Review,

    /// <summary>destroy: đề nghị tiêu huỷ.</summary>
    Destroy,
}

/// <summary>Trạng thái một mục đến hạn (enum Postgres document.retention_due_status).</summary>
public enum RetentionDueStatus
{
    /// <summary>due: đã tính thời hạn, chờ xét khi đến hạn.</summary>
    Due,

    /// <summary>confirmed: lãnh đạo đã xác nhận tiêu huỷ, tệp chưa xoá xong.</summary>
    Confirmed,

    /// <summary>destroyed: đã tiêu huỷ tệp.</summary>
    Destroyed,

    /// <summary>on_hold: giữ lại vì lý do pháp lý (legal_hold).</summary>
    OnHold,
}

/// <summary>Giá trị text của enum thời hạn lưu trữ, đúng chính tả Postgres.</summary>
public static class RetentionText
{
    /// <summary>retention_due_status.</summary>
    public static string ToText(RetentionDueStatus value) => value switch
    {
        RetentionDueStatus.Due => "due",
        RetentionDueStatus.Confirmed => "confirmed",
        RetentionDueStatus.Destroyed => "destroyed",
        RetentionDueStatus.OnHold => "on_hold",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    /// <summary>retention_start_event.</summary>
    public static string ToText(RetentionStartEvent value) => value switch
    {
        RetentionStartEvent.CaseCompleted => "case_completed",
        RetentionStartEvent.DecisionIssued => "decision_issued",
        RetentionStartEvent.FiscalYearEnd => "fiscal_year_end",
        RetentionStartEvent.RecordCreated => "record_created",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    /// <summary>retention_expiry_action.</summary>
    public static string ToText(RetentionExpiryAction value) => value switch
    {
        RetentionExpiryAction.Archive => "archive",
        RetentionExpiryAction.Review => "review",
        RetentionExpiryAction.Destroy => "destroy",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
}

/// <summary>Nội dung sửa một dòng danh mục thời hạn lưu trữ (thân PUT /admin/retention-policies/{code}).</summary>
/// <param name="DocumentGroup">document_group.</param>
/// <param name="RetentionMonths">retention_months; null khi lưu vĩnh viễn.</param>
/// <param name="IsPermanent">is_permanent.</param>
/// <param name="LegalBasis">legal_basis, không rỗng.</param>
/// <param name="EffectiveFrom">effective_from.</param>
public sealed record RetentionPolicyRevision(
    string? DocumentGroup,
    int? RetentionMonths,
    bool IsPermanent,
    string? LegalBasis,
    DateOnly EffectiveFrom);

/// <summary>
/// Một dòng danh mục thời hạn lưu trữ (document.retention_policy, docs/03 mục 10.14). Thời hạn là dữ liệu, không
/// viết cứng trong mã (docs/10 mục 10.5). CẦN CHỐT: QT-RT6 — số tháng cụ thể từng nhóm do Sở trả lời; service không
/// nạp dòng nào thay.
/// </summary>
public sealed class RetentionPolicy
{
    /// <summary>Độ dài tối đa của căn cứ pháp lý và tên nhóm.</summary>
    public const int MaxTextLength = 2000;

    private RetentionPolicy()
    {
        Code = string.Empty;
        Name = string.Empty;
        DocumentGroup = string.Empty;
        LegalBasis = string.Empty;
    }

    /// <summary>code.</summary>
    public string Code { get; private set; }

    /// <summary>name.</summary>
    public string Name { get; private set; }

    /// <summary>document_group.</summary>
    public string DocumentGroup { get; private set; }

    /// <summary>retention_months; null khi lưu vĩnh viễn.</summary>
    public int? RetentionMonths { get; private set; }

    /// <summary>is_permanent.</summary>
    public bool IsPermanent { get; private set; }

    /// <summary>start_event.</summary>
    public RetentionStartEvent StartEvent { get; private set; }

    /// <summary>action_on_expiry.</summary>
    public RetentionExpiryAction ActionOnExpiry { get; private set; }

    /// <summary>legal_basis.</summary>
    public string LegalBasis { get; private set; }

    /// <summary>effective_from.</summary>
    public DateOnly EffectiveFrom { get; private set; }

    /// <summary>effective_to.</summary>
    public DateOnly? EffectiveTo { get; private set; }

    /// <summary>updated_by.</summary>
    public Guid? UpdatedBy { get; private set; }

    /// <summary>version (khoá lạc quan).</summary>
    public int Version { get; private set; }

    /// <summary>
    /// Dòng này cho phép tiêu huỷ khi hết hạn: không lưu vĩnh viễn và hành động không phải chuyển lưu trữ
    /// (chk_rp_permanent_action: vĩnh viễn thì chỉ archive).
    /// </summary>
    public bool AllowsDestruction => !IsPermanent && ActionOnExpiry != RetentionExpiryAction.Archive;

    /// <summary>
    /// Dòng áp cho mục phát sinh ngày <paramref name="startDate"/> (QT-RT5: chỉ mục phát sinh từ effective_from,
    /// trước effective_to).
    /// </summary>
    public bool AppliesTo(DateOnly startDate) => startDate >= EffectiveFrom && (EffectiveTo is null || startDate < EffectiveTo);

    /// <summary>Ngày hết hạn của mục bắt đầu tính từ <paramref name="startDate"/>; null khi lưu vĩnh viễn.</summary>
    public DateOnly? ExpiryFor(DateOnly startDate) =>
        IsPermanent || RetentionMonths is not { } months ? null : startDate.AddMonths(months);

    /// <summary>Tạo một dòng (chỉ dùng trong kiểm thử và nạp dữ liệu; hợp đồng không có đường tạo).</summary>
    public static RetentionPolicy Create(
        string code,
        string name,
        string documentGroup,
        int? retentionMonths,
        bool isPermanent,
        RetentionStartEvent startEvent,
        RetentionExpiryAction actionOnExpiry,
        string legalBasis,
        DateOnly effectiveFrom)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        var policy = new RetentionPolicy
        {
            Code = code,
            Name = name,
            StartEvent = startEvent,
            ActionOnExpiry = actionOnExpiry,
            Version = 1,
        };
        policy.Apply(new RetentionPolicyRevision(documentGroup, retentionMonths, isPermanent, legalBasis, effectiveFrom));
        return policy;
    }

    /// <summary>
    /// Sửa dòng danh mục (QT-RT5, docs/09 mục 9.11). Căn cứ pháp lý không rỗng; effective_from không lùi về trước
    /// hôm nay (sửa danh mục không áp ngược cho mục đã phát sinh; mục đã tính giữ nguyên thời hạn trong
    /// retention_due_item). Chuyển sang lưu vĩnh viễn thì hành động khi hết hạn là archive.
    /// </summary>
    public void Revise(RetentionPolicyRevision revision, Guid officerId, DateOnly today, int expectedVersion)
    {
        ArgumentNullException.ThrowIfNull(revision);
        if (expectedVersion != Version)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion);
        }

        if (revision.EffectiveFrom < today)
        {
            throw Invalid("effective_from", "retroactive");
        }

        if (EffectiveTo is { } to && to <= revision.EffectiveFrom)
        {
            throw Invalid("effective_from", "after_effective_to");
        }

        Apply(revision);
        UpdatedBy = officerId;
        Version++;
    }

    private void Apply(RetentionPolicyRevision revision)
    {
        var group = revision.DocumentGroup?.Trim();
        if (string.IsNullOrEmpty(group))
        {
            throw Invalid("document_group", "required");
        }

        var basis = revision.LegalBasis?.Trim();
        if (string.IsNullOrEmpty(basis))
        {
            throw Invalid("legal_basis", "required");
        }

        if (basis.Length > MaxTextLength || group.Length > MaxTextLength)
        {
            throw Invalid(basis.Length > MaxTextLength ? "legal_basis" : "document_group", "max_length");
        }

        if (revision.IsPermanent && revision.RetentionMonths is not null)
        {
            throw Invalid("retention_months", "must_be_null_when_permanent");
        }

        if (!revision.IsPermanent && revision.RetentionMonths is not > 0)
        {
            throw Invalid("retention_months", revision.RetentionMonths is null ? "required" : "out_of_range");
        }

        DocumentGroup = group;
        LegalBasis = basis;
        IsPermanent = revision.IsPermanent;
        RetentionMonths = revision.RetentionMonths;
        EffectiveFrom = revision.EffectiveFrom;
        if (IsPermanent)
        {
            // Tài liệu lưu vĩnh viễn không bao giờ chuyển sang hành động tiêu huỷ (chk_rp_permanent_action).
            ActionOnExpiry = RetentionExpiryAction.Archive;
        }
    }

    private static GdddException Invalid(string field, string issue) =>
        new(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, issue)]);
}

/// <summary>
/// Một mục đã tính thời hạn lưu trữ (document.retention_due_item, docs/03 mục 10.15). Hệ thống không bao giờ tự tiêu
/// huỷ (QT-RT1): tiến trình nền chỉ lập mục (đề nghị), lãnh đạo đơn vị xác nhận, rồi mới xoá tệp. Cờ giữ lại vì lý do
/// pháp lý (legal_hold) có mức ưu tiên cao hơn mọi chính sách thời hạn (docs/09 mục 9.11).
/// </summary>
public sealed class RetentionDueItem
{
    /// <summary>Loại đối tượng document-service tự quản tệp và tiêu huỷ được (chk_rdi_target_type).</summary>
    public const string CaseDocumentTarget = "case_document";

    /// <summary>Độ dài tối đa của lý do và số văn bản.</summary>
    public const int MaxTextLength = 2000;

    private RetentionDueItem()
    {
        PolicyCode = string.Empty;
        TargetType = string.Empty;
        TargetLabel = string.Empty;
    }

    /// <summary>id.</summary>
    public Guid Id { get; private set; }

    /// <summary>policy_code.</summary>
    public string PolicyCode { get; private set; }

    /// <summary>target_type.</summary>
    public string TargetType { get; private set; }

    /// <summary>target_id.</summary>
    public Guid TargetId { get; private set; }

    /// <summary>target_label: mã tham chiếu (mã hồ sơ, loại giấy tờ), không chứa dữ liệu cá nhân.</summary>
    public string TargetLabel { get; private set; }

    /// <summary>admin_unit_code.</summary>
    public string? AdminUnitCode { get; private set; }

    /// <summary>registry_branch_id.</summary>
    public Guid? RegistryBranchId { get; private set; }

    /// <summary>retention_started_at.</summary>
    public DateOnly RetentionStartedAt { get; private set; }

    /// <summary>retention_expired_at.</summary>
    public DateOnly RetentionExpiredAt { get; private set; }

    /// <summary>status.</summary>
    public RetentionDueStatus Status { get; private set; }

    /// <summary>legal_hold.</summary>
    public bool LegalHold { get; private set; }

    /// <summary>legal_hold_reason.</summary>
    public string? LegalHoldReason { get; private set; }

    /// <summary>legal_hold_set_by.</summary>
    public Guid? LegalHoldSetBy { get; private set; }

    /// <summary>legal_hold_released_by.</summary>
    public Guid? LegalHoldReleasedBy { get; private set; }

    /// <summary>confirmed_by_officer_id.</summary>
    public Guid? ConfirmedByOfficerId { get; private set; }

    /// <summary>confirmed_at.</summary>
    public DateTimeOffset? ConfirmedAt { get; private set; }

    /// <summary>decision_document_no.</summary>
    public string? DecisionDocumentNo { get; private set; }

    /// <summary>destruction_reason.</summary>
    public string? DestructionReason { get; private set; }

    /// <summary>destroyed_at.</summary>
    public DateTimeOffset? DestroyedAt { get; private set; }

    /// <summary>version (khoá lạc quan).</summary>
    public int Version { get; private set; }

    /// <summary>
    /// Lập một mục (đề nghị) cho <paramref name="targetId"/> theo <paramref name="policy"/>. Dòng lưu vĩnh viễn không
    /// lập mục (không có ngày hết hạn).
    /// </summary>
    public static RetentionDueItem Propose(
        RetentionPolicy policy, string targetType, Guid targetId, string targetLabel, string? adminUnitCode, DateOnly startedAt)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetType);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetLabel);
        var expiry = policy.ExpiryFor(startedAt)
            ?? throw new InvalidOperationException("Dòng lưu vĩnh viễn không lập mục đến hạn.");
        return new RetentionDueItem
        {
            Id = Guid.CreateVersion7(),
            PolicyCode = policy.Code,
            TargetType = targetType,
            TargetId = targetId,
            TargetLabel = targetLabel,
            AdminUnitCode = string.IsNullOrWhiteSpace(adminUnitCode) ? null : adminUnitCode,
            RetentionStartedAt = startedAt,
            RetentionExpiredAt = expiry,
            Status = RetentionDueStatus.Due,
            Version = 1,
        };
    }

    /// <summary>
    /// Lãnh đạo đơn vị xác nhận tiêu huỷ (QT-RT2). Chặn: đang giữ lại vì lý do pháp lý, chưa đến hạn, đã xác nhận,
    /// dòng danh mục không cho tiêu huỷ (lưu vĩnh viễn, chuyển lưu trữ), người xác nhận là người vừa gỡ cờ giữ lại
    /// (tách người: người gỡ giữ lại không tự tiêu huỷ). Lớp lệnh kiểm thêm nghĩa vụ giữ của đối tượng (hồ sơ còn xử lý).
    /// </summary>
    public void ConfirmDestruction(
        RetentionPolicy policy, Guid officerId, string? decisionDocumentNo, string? reason, DateOnly today, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var decision = RequiredText(decisionDocumentNo, "decision_document_no");
        var why = RequiredText(reason, "reason");
        if (officerId == Guid.Empty)
        {
            throw new GdddException(ErrorCodes.AuthRequired);
        }

        if (LegalHold || Status == RetentionDueStatus.OnHold)
        {
            throw Refused("legal_hold");
        }

        if (Status != RetentionDueStatus.Due)
        {
            throw Refused("already_" + RetentionText.ToText(Status));
        }

        if (RetentionExpiredAt > today)
        {
            throw Refused("not_due");
        }

        if (!string.Equals(policy.Code, PolicyCode, StringComparison.Ordinal) || !policy.AllowsDestruction)
        {
            throw Refused("policy_forbids_destruction");
        }

        if (LegalHoldReleasedBy == officerId)
        {
            throw new GdddException(ErrorCodes.PermissionDenied, "Người gỡ cờ giữ lại không tự xác nhận tiêu huỷ.",
                details: [new ErrorDetail("confirmed_by", "same_as_legal_hold_releaser")]);
        }

        Status = RetentionDueStatus.Confirmed;
        ConfirmedByOfficerId = officerId;
        ConfirmedAt = now;
        DecisionDocumentNo = decision;
        DestructionReason = why;
        Version++;
    }

    /// <summary>Đã xoá xong tệp của mục đã xác nhận.</summary>
    public void MarkDestroyed(DateTimeOffset now)
    {
        if (Status != RetentionDueStatus.Confirmed || LegalHold)
        {
            throw new InvalidOperationException("Chỉ tiêu huỷ mục đã xác nhận và không bị giữ lại.");
        }

        Status = RetentionDueStatus.Destroyed;
        DestroyedAt = now;
        Version++;
    }

    private static string RequiredText(string? value, string field)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, "required")]);
        }

        return trimmed.Length > MaxTextLength
            ? throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, "max_length")])
            : trimmed;
    }

    private static GdddException Refused(string issue) =>
        new(ErrorCodes.CaseInvalidTransition, details: [new ErrorDetail("status", issue)]);
}
