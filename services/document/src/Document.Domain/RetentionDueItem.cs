using Gddd.Errors;

namespace Gddd.Document.Domain;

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

    /// <summary>legal_hold_set_at.</summary>
    public DateTimeOffset? LegalHoldSetAt { get; private set; }

    /// <summary>legal_hold_released_by.</summary>
    public Guid? LegalHoldReleasedBy { get; private set; }

    /// <summary>legal_hold_released_at.</summary>
    public DateTimeOffset? LegalHoldReleasedAt { get; private set; }

    /// <summary>legal_hold_release_reason (V007).</summary>
    public string? LegalHoldReleaseReason { get; private set; }

    /// <summary>legal_hold_id (V007): cờ mức hồ sơ đang hoặc đã giữ mục này.</summary>
    public Guid? LegalHoldId { get; private set; }

    /// <summary>policy_version (V007): phiên bản danh mục đã dùng để tính hạn (QT-RT5a).</summary>
    public int? PolicyVersion { get; private set; }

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
    /// Lập một mục (đề nghị) cho <paramref name="targetId"/> theo <paramref name="policy"/>, ghi phiên bản danh mục đã
    /// dùng (QT-RT5a). Dòng lưu vĩnh viễn không lập mục (không có ngày hết hạn). Hồ sơ đang có cờ giữ lại
    /// (<paramref name="activeHold"/>) thì mục vào thẳng on_hold (QT-RT9).
    /// </summary>
    public static RetentionDueItem Propose(
        RetentionPolicy policy,
        string targetType,
        Guid targetId,
        string targetLabel,
        string? adminUnitCode,
        DateOnly startedAt,
        RetentionLegalHold? activeHold = null)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetType);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetLabel);
        var expiry = policy.ExpiryFor(startedAt)
            ?? throw new InvalidOperationException("Dòng lưu vĩnh viễn không lập mục đến hạn.");
        var item = new RetentionDueItem
        {
            Id = Guid.CreateVersion7(),
            PolicyCode = policy.Code,
            PolicyVersion = policy.Version,
            TargetType = targetType,
            TargetId = targetId,
            TargetLabel = targetLabel,
            AdminUnitCode = string.IsNullOrWhiteSpace(adminUnitCode) ? null : adminUnitCode,
            RetentionStartedAt = startedAt,
            RetentionExpiredAt = expiry,
            Status = RetentionDueStatus.Due,
            Version = 1,
        };
        if (activeHold is { IsActive: true })
        {
            item.Hold(activeHold);
        }

        return item;
    }

    /// <summary>
    /// Cờ mức hồ sơ giữ mục (QT-RT9): chỉ mục đang <c>due</c> chuyển on_hold; mục đã xác nhận hay đã tiêu huỷ không
    /// đổi (CSDL chặn xác nhận khi có cờ). Trả true khi có thay đổi.
    /// </summary>
    public bool PlaceOnHold(RetentionLegalHold hold)
    {
        ArgumentNullException.ThrowIfNull(hold);
        if (Status != RetentionDueStatus.Due || !hold.IsActive)
        {
            return false;
        }

        Hold(hold);
        Version++;
        return true;
    }

    /// <summary>
    /// Gỡ cờ mức hồ sơ (QT-RT9): mục đang on_hold vì đúng cờ này trở lại <c>due</c>, ghi người gỡ, lúc gỡ, lý do;
    /// không tự tiêu huỷ (QT-RT1). Trả true khi có thay đổi.
    /// </summary>
    public bool ReleaseHold(RetentionLegalHold hold)
    {
        ArgumentNullException.ThrowIfNull(hold);
        if (Status != RetentionDueStatus.OnHold || LegalHoldId != hold.Id || hold.IsActive)
        {
            return false;
        }

        Status = RetentionDueStatus.Due;
        LegalHold = false;
        LegalHoldReleasedBy = hold.ReleasedByOfficerId;
        LegalHoldReleasedAt = hold.ReleasedAt;
        LegalHoldReleaseReason = hold.ReleaseReason;
        Version++;
        return true;
    }

    private void Hold(RetentionLegalHold hold)
    {
        Status = RetentionDueStatus.OnHold;
        LegalHold = true;
        LegalHoldId = hold.Id;
        LegalHoldReason = hold.Reason;
        LegalHoldSetBy = hold.SetByOfficerId;
        LegalHoldSetAt = hold.SetAt;
        LegalHoldReleasedBy = null;
        LegalHoldReleasedAt = null;
        LegalHoldReleaseReason = null;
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
            throw Refused("already_decided");
        }

        if (RetentionExpiredAt > today)
        {
            throw Refused("not_due");
        }

        if (!string.Equals(policy.Code, PolicyCode, StringComparison.Ordinal) || !policy.AllowsDestruction)
        {
            throw Refused("destruction_not_allowed");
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

    // QT-RT10: details[0].field = target.
    private static GdddException Refused(string issue) =>
        new(ErrorCodes.CaseInvalidTransition, details: [new ErrorDetail("target", issue)]);
}
