using Gddd.Errors;

namespace Gddd.Document.Domain;

/// <summary>
/// Cờ giữ lại vì lý do pháp lý ở mức hồ sơ (document.retention_legal_hold, V007; docs/04 QT-RT9, docs/09 mục 9.11).
/// Lan sang mọi giấy tờ của hồ sơ; ưu tiên cao hơn mọi chính sách thời hạn. Chỉ một chuyển: đang hiệu lực -> đã gỡ;
/// không xoá (trg_rlh_guard_upd, trg_rlh_no_delete).
/// </summary>
public sealed class RetentionLegalHold
{
    /// <summary>Độ dài tối đa của lý do.</summary>
    public const int MaxReasonLength = 2000;

    /// <summary>Độ dài tối đa của số văn bản căn cứ.</summary>
    public const int MaxBasisLength = 200;

    private RetentionLegalHold()
    {
        CaseCode = string.Empty;
        AdminUnitCode = string.Empty;
        Reason = string.Empty;
    }

    /// <summary>id.</summary>
    public Guid Id { get; private set; }

    /// <summary>case_id.</summary>
    public Guid CaseId { get; private set; }

    /// <summary>case_code.</summary>
    public string CaseCode { get; private set; }

    /// <summary>admin_unit_code (lấy từ CaseAccessService lúc đặt cờ).</summary>
    public string AdminUnitCode { get; private set; }

    /// <summary>reason.</summary>
    public string Reason { get; private set; }

    /// <summary>basis_document_no.</summary>
    public string? BasisDocumentNo { get; private set; }

    /// <summary>set_by_officer_id.</summary>
    public Guid SetByOfficerId { get; private set; }

    /// <summary>set_at.</summary>
    public DateTimeOffset SetAt { get; private set; }

    /// <summary>released_by_officer_id.</summary>
    public Guid? ReleasedByOfficerId { get; private set; }

    /// <summary>released_at.</summary>
    public DateTimeOffset? ReleasedAt { get; private set; }

    /// <summary>release_reason.</summary>
    public string? ReleaseReason { get; private set; }

    /// <summary>version (khoá lạc quan).</summary>
    public int Version { get; private set; }

    /// <summary>Cờ đang hiệu lực.</summary>
    public bool IsActive => ReleasedAt is null;

    /// <summary>Đặt cờ cho hồ sơ (lãnh đạo đơn vị). Lý do bắt buộc; số văn bản căn cứ tuỳ chọn.</summary>
    public static RetentionLegalHold Place(
        Guid caseId, string caseCode, string adminUnitCode, string? reason, string? basisDocumentNo, Guid officerId, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(caseCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(adminUnitCode);
        if (caseId == Guid.Empty || officerId == Guid.Empty)
        {
            throw new ArgumentException("Mã hồ sơ, người đặt cờ không được rỗng.");
        }

        var basis = basisDocumentNo?.Trim();
        if (basisDocumentNo is not null && (basis!.Length == 0 || basis.Length > MaxBasisLength))
        {
            throw Invalid("basis_document_no", basis.Length == 0 ? "required" : "max_length");
        }

        return new RetentionLegalHold
        {
            Id = Guid.CreateVersion7(),
            CaseId = caseId,
            CaseCode = caseCode,
            AdminUnitCode = adminUnitCode,
            Reason = RequiredReason(reason, "reason"),
            BasisDocumentNo = basis,
            SetByOfficerId = officerId,
            SetAt = now,
            Version = 1,
        };
    }

    /// <summary>Gỡ cờ, lý do bắt buộc. Cờ đã gỡ: 422 CASE_INVALID_TRANSITION, issue already_released.</summary>
    public void Release(Guid officerId, string? reason, DateTimeOffset now)
    {
        var why = RequiredReason(reason, "reason");
        if (!IsActive)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, details: [new ErrorDetail("status", "already_released")]);
        }

        ReleasedByOfficerId = officerId;
        ReleasedAt = now < SetAt ? SetAt : now;
        ReleaseReason = why;
        Version++;
    }

    private static string RequiredReason(string? value, string field)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw Invalid(field, "required");
        }

        return trimmed.Length > MaxReasonLength ? throw Invalid(field, "max_length") : trimmed;
    }

    private static GdddException Invalid(string field, string issue) =>
        new(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, issue)]);
}
