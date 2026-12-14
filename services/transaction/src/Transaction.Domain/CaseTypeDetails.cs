using Gddd.DataScope;

namespace Transaction.Domain;

// Bảng chi tiết theo hình thức (db/transaction V001 mục 6.11–6.13, docs/04 QT-MD*, QT-LD*, QT-ID*). Một dòng cho một hồ
// sơ; bên tham gia (bên nhận thế chấp, bên thuê, người để lại di sản) là dòng case_party, bảng chi tiết chỉ trỏ tới.

/// <summary>transaction.inheritance_basis.</summary>
public enum InheritanceBasis
{
    /// <summary>Theo di chúc.</summary>
    Will,

    /// <summary>Theo pháp luật.</summary>
    Law,
}

/// <summary>transaction.lease_rent_cycle.</summary>
public enum LeaseRentCycle
{
    /// <summary>Hằng tháng.</summary>
    Monthly,

    /// <summary>Hằng quý.</summary>
    Quarterly,

    /// <summary>Sáu tháng một lần (transaction V009).</summary>
    Semiannual,

    /// <summary>Hằng năm.</summary>
    Yearly,

    /// <summary>Trả một lần cả kỳ.</summary>
    LumpSum,
}

/// <summary>transaction.case_mortgage_detail.</summary>
public sealed class CaseMortgageDetail : ICaseContent
{
    public Guid Id { get; set; }

    public Guid CaseId { get; set; }

    public Guid MortgageePartyId { get; set; }

    public string CreditInstitutionName { get; set; } = string.Empty;

    public string? CreditInstitutionCode { get; set; }

    /// <summary>Chi nhánh, phòng giao dịch nơi ký hợp đồng (transaction V009, QT-MD7).</summary>
    public string? CreditInstitutionBranch { get; set; }

    /// <summary>Mục đích vay: business, housing, consumption, other (chk_mortgage_loan_purpose, QT-MD7).</summary>
    public string? LoanPurpose { get; set; }

    public decimal SecuredAmountVnd { get; set; }

    public DateOnly TermFrom { get; set; }

    public DateOnly? TermTo { get; set; }

    public string? TermNote { get; set; }

    /// <summary>Số đăng ký thế chấp do cơ quan đăng ký đất đai cấp ở bước 7 (chỉ đọc với công dân, QT-MD5).</summary>
    public string? RegistrationNo { get; set; }

    public DateTimeOffset? RegisteredAt { get; set; }

    public string? ReleaseDocumentNo { get; set; }

    public DateTimeOffset? ReleasedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public int Version { get; set; } = 1;
}

/// <summary>transaction.case_lease_detail.</summary>
public sealed class CaseLeaseDetail : ICaseContent
{
    public Guid Id { get; set; }

    public Guid CaseId { get; set; }

    public Guid LesseePartyId { get; set; }

    public DateOnly LeaseFrom { get; set; }

    public DateOnly LeaseTo { get; set; }

    /// <summary>Tiền thuê, số nguyên đơn vị đồng (QT-LD3).</summary>
    public decimal RentAmountVnd { get; set; }

    public LeaseRentCycle RentCycle { get; set; }

    public string? RentNote { get; set; }

    public bool SubleaseAllowed { get; set; }

    /// <summary>Mục đích sử dụng đất trong thời gian thuê (transaction V009, QT-LD5).</summary>
    public string? LandUsePurpose { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public int Version { get; set; } = 1;
}

/// <summary>transaction.case_inheritance_detail.</summary>
public sealed class CaseInheritanceDetail : ICaseContent
{
    /// <summary>Chia theo tỷ lệ (case_party.share_pct).</summary>
    public const string PercentageMode = "percentage";

    /// <summary>Chia theo diện tích (case_party.share_area_m2).</summary>
    public const string AreaMode = "area";

    public Guid Id { get; set; }

    public Guid CaseId { get; set; }

    public Guid DecedentPartyId { get; set; }

    public InheritanceBasis Basis { get; set; }

    public string? WillDocumentNo { get; set; }

    public string? WillNotaryOrganization { get; set; }

    public string? DeclarationDocumentNo { get; set; }

    public DateTimeOffset? DeclarationNotarizedAt { get; set; }

    /// <summary>Ngày mất của người để lại di sản, công dân khai (transaction V009, QT-ID6b, CC-207).</summary>
    public DateOnly? DecedentDiedOn { get; set; }

    /// <summary>Nơi thường trú cuối cùng của người để lại di sản (transaction V009).</summary>
    public string? DecedentLastResidenceText { get; set; }

    public string ShareMode { get; set; } = PercentageMode;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public int Version { get; set; } = 1;
}

/// <summary>Tổng phần nhận của người thừa kế (BR-081).</summary>
/// <param name="Mode">percentage hoặc area.</param>
/// <param name="Total">Tổng hiện tại theo chế độ chia.</param>
/// <param name="Expected">100 với percentage; diện tích thửa với area.</param>
/// <param name="HeirCount">Số dòng vai heir.</param>
public sealed record HeirShareTotal(string Mode, decimal Total, decimal Expected, int HeirCount)
{
    /// <summary>Tổng đúng bằng mức yêu cầu, không làm tròn hộ (BR-081).</summary>
    public bool IsValid => HeirCount > 0 && Total == Expected;
}

/// <summary>Quy tắc phần nhận thừa kế, hàm thuần (khớp trigger check_heir_share_total và check_case_submit_requirements).</summary>
public static class HeirShares
{
    /// <summary>Tổng phần nhận phải bằng 100 khi chia theo tỷ lệ.</summary>
    public const decimal FullPercentage = 100m;

    /// <summary>Tính tổng phần nhận của các dòng vai heir theo chế độ chia.</summary>
    public static HeirShareTotal Total(string shareMode, IEnumerable<(decimal? SharePct, decimal? ShareAreaM2)> heirs, decimal parcelAreaM2)
    {
        ArgumentNullException.ThrowIfNull(heirs);
        var list = heirs.ToList();
        return shareMode == CaseInheritanceDetail.AreaMode
            ? new HeirShareTotal(shareMode, list.Sum(h => h.ShareAreaM2 ?? 0m), parcelAreaM2, list.Count)
            : new HeirShareTotal(CaseInheritanceDetail.PercentageMode, list.Sum(h => h.SharePct ?? 0m), FullPercentage, list.Count);
    }

    /// <summary>
    /// QT-ID4b: mọi dòng heir đã khai phải dùng đúng trường của chế độ chia; trả chỉ số các dòng sai.
    /// </summary>
    public static IReadOnlyList<int> MismatchedRows(string shareMode, IReadOnlyList<(decimal? SharePct, decimal? ShareAreaM2)> heirs)
    {
        ArgumentNullException.ThrowIfNull(heirs);
        var area = shareMode == CaseInheritanceDetail.AreaMode;
        return [.. heirs.Select((h, i) => (h, i))
            .Where(x => area ? x.h.SharePct is not null : x.h.ShareAreaM2 is not null)
            .Select(x => x.i)];
    }
}
