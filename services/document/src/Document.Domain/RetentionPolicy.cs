using System.Text.RegularExpressions;
using Gddd.Errors;

namespace Gddd.Document.Domain;

/// <summary>
/// Thân ghi một dòng danh mục thời hạn (RetentionPolicyWrite của hợp đồng, task T4.C1, QT-RT6a): POST tạo, PUT thay
/// toàn bộ dòng.
/// </summary>
/// <param name="Name">name.</param>
/// <param name="DocumentGroup">document_group.</param>
/// <param name="RetentionMonths">retention_months; null khi lưu vĩnh viễn.</param>
/// <param name="IsPermanent">is_permanent.</param>
/// <param name="StartEvent">start_event.</param>
/// <param name="ActionOnExpiry">action_on_expiry.</param>
/// <param name="LegalBasis">legal_basis, không rỗng.</param>
/// <param name="EffectiveFrom">effective_from.</param>
/// <param name="EffectiveTo">effective_to; null khi chưa hết áp dụng.</param>
public sealed record RetentionPolicyWrite(
    string? Name,
    string? DocumentGroup,
    int? RetentionMonths,
    bool IsPermanent,
    RetentionStartEvent StartEvent,
    RetentionExpiryAction ActionOnExpiry,
    string? LegalBasis,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo);

/// <summary>
/// Một dòng danh mục thời hạn lưu trữ (document.retention_policy, docs/03 mục 10.14). Thời hạn là dữ liệu, không
/// viết cứng trong mã (docs/10 mục 10.5). CẦN CHỐT: QT-RT6 — số tháng cụ thể từng nhóm do Sở trả lời và nhập qua
/// POST /admin/retention-policies (QT-RT6a); service không nạp dòng nào thay. Mỗi lần thêm, sửa, CSDL ghi bản chụp vào
/// retention_policy_history (V007); sửa phải tăng version, không đổi mã, không xoá (QT-RT5a).
/// </summary>
public sealed partial class RetentionPolicy
{
    /// <summary>Độ dài tối đa của căn cứ pháp lý và tên nhóm.</summary>
    public const int MaxTextLength = 2000;

    /// <summary>Độ dài tối đa của tên dòng.</summary>
    public const int MaxNameLength = 500;

    /// <summary>Độ dài tối đa của mã.</summary>
    public const int MaxCodeLength = 64;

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

    /// <summary>version (khoá lạc quan; phiên bản ở retention_policy_history).</summary>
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

    /// <summary>Thêm một dòng (POST /admin/retention-policies, QT-RT6a). Mã sai dạng: VALIDATION_FAILED.</summary>
    public static RetentionPolicy Create(string? code, RetentionPolicyWrite write, Guid? officerId)
    {
        ArgumentNullException.ThrowIfNull(write);
        if (string.IsNullOrEmpty(code))
        {
            throw Invalid("code", "required");
        }

        if (code.Length > MaxCodeLength || !CodePattern().IsMatch(code))
        {
            throw Invalid("code", "invalid_value");
        }

        var policy = new RetentionPolicy { Code = code, Version = 1, UpdatedBy = officerId };
        policy.Apply(write);
        return policy;
    }

    /// <summary>Tạo một dòng (kiểm thử).</summary>
    public static RetentionPolicy Create(
        string code,
        string name,
        string documentGroup,
        int? retentionMonths,
        bool isPermanent,
        RetentionStartEvent startEvent,
        RetentionExpiryAction actionOnExpiry,
        string legalBasis,
        DateOnly effectiveFrom) =>
        Create(code, new RetentionPolicyWrite(name, documentGroup, retentionMonths, isPermanent, startEvent, actionOnExpiry, legalBasis, effectiveFrom, null), null);

    /// <summary>
    /// Thay toàn bộ dòng (PUT, QT-RT5a). Căn cứ pháp lý không rỗng; effective_from không lùi về trước hôm nay (giờ
    /// Việt Nam): sửa danh mục không áp ngược, mục đã tính giữ nguyên thời hạn trong retention_due_item. Tăng version.
    /// </summary>
    public void Revise(RetentionPolicyWrite write, Guid officerId, DateOnly today, int expectedVersion)
    {
        ArgumentNullException.ThrowIfNull(write);
        if (expectedVersion != Version)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion);
        }

        if (write.EffectiveFrom < today)
        {
            throw Invalid("effective_from", "retroactive");
        }

        Apply(write);
        UpdatedBy = officerId;
        Version++;
    }

    private void Apply(RetentionPolicyWrite write)
    {
        var name = Required(write.Name, "name", MaxNameLength);
        var group = Required(write.DocumentGroup, "document_group", MaxTextLength);
        var basis = Required(write.LegalBasis, "legal_basis", MaxTextLength);
        if (write.IsPermanent && write.RetentionMonths is not null)
        {
            throw Invalid("retention_months", "must_be_null_when_permanent");
        }

        if (!write.IsPermanent && write.RetentionMonths is not > 0)
        {
            throw Invalid("retention_months", write.RetentionMonths is null ? "required" : "out_of_range");
        }

        if (write.IsPermanent && write.ActionOnExpiry != RetentionExpiryAction.Archive)
        {
            // Tài liệu lưu vĩnh viễn không bao giờ chuyển sang hành động tiêu huỷ (chk_rp_permanent_action).
            throw Invalid("action_on_expiry", "must_be_archive_when_permanent");
        }

        if (write.EffectiveTo is { } to && to <= write.EffectiveFrom)
        {
            throw Invalid("effective_to", "not_after_effective_from");
        }

        Name = name;
        DocumentGroup = group;
        LegalBasis = basis;
        IsPermanent = write.IsPermanent;
        RetentionMonths = write.RetentionMonths;
        StartEvent = write.StartEvent;
        ActionOnExpiry = write.ActionOnExpiry;
        EffectiveFrom = write.EffectiveFrom;
        EffectiveTo = write.EffectiveTo;
    }

    private static string Required(string? value, string field, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw Invalid(field, "required");
        }

        return trimmed.Length > maxLength ? throw Invalid(field, "max_length") : trimmed;
    }

    private static GdddException Invalid(string field, string issue) =>
        new(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, issue)]);

    [GeneratedRegex("^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
}

/// <summary>Một phiên bản của dòng danh mục (document.retention_policy_history, V007; chỉ đọc, ghi bằng trigger).</summary>
public sealed class RetentionPolicyVersion
{
    private RetentionPolicyVersion()
    {
        PolicyCode = string.Empty;
        Operation = string.Empty;
        Name = string.Empty;
        DocumentGroup = string.Empty;
        LegalBasis = string.Empty;
    }

    /// <summary>id.</summary>
    public Guid Id { get; private set; }

    /// <summary>policy_code.</summary>
    public string PolicyCode { get; private set; }

    /// <summary>policy_version.</summary>
    public int PolicyVersion { get; private set; }

    /// <summary>operation: insert hoặc update.</summary>
    public string Operation { get; private set; }

    /// <summary>name.</summary>
    public string Name { get; private set; }

    /// <summary>document_group.</summary>
    public string DocumentGroup { get; private set; }

    /// <summary>retention_months.</summary>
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

    /// <summary>changed_by.</summary>
    public Guid? ChangedBy { get; private set; }

    /// <summary>changed_at.</summary>
    public DateTimeOffset ChangedAt { get; private set; }
}
