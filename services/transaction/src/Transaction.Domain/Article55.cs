namespace Transaction.Domain;

/// <summary>Văn bản ngăn chặn hoặc hạn chế quyền đang hiệu lực, đọc từ land-parcel-service.</summary>
/// <param name="Id">parcel_restriction.id.</param>
/// <param name="RestrictionType">seizure, mortgage, planning_recovery, court_order, other.</param>
/// <param name="Impact">block_all, partial_limit, informational.</param>
/// <param name="AffectsCondition">Điều kiện Điều 55 bị ảnh hưởng.</param>
/// <param name="DocumentNo">Số văn bản.</param>
/// <param name="IssuingAuthority">Cơ quan ban hành.</param>
public sealed record RestrictionFact(
    Guid Id,
    string RestrictionType,
    string Impact,
    IReadOnlyList<VerificationConditionCode> AffectsCondition,
    string DocumentNo,
    string IssuingAuthority);

/// <summary>Dữ liệu thửa đất cần cho phép kiểm Điều 55, đọc trực tiếp nguồn tại thời điểm kiểm.</summary>
/// <param name="SourceAvailable">Đọc được nguồn (land-parcel, iLIS); false thì mọi điều kiện cần nguồn là manual_check.</param>
/// <param name="IsDigitized">Thửa đã số hoá.</param>
/// <param name="IssuedCertificateNo">Số Giấy chứng nhận đang hiệu lực (status issued); null là không có.</param>
/// <param name="TermType">Loại thời hạn.</param>
/// <param name="TermEndDate">Ngày hết hạn (fixed_term).</param>
/// <param name="ActiveRestrictions">Văn bản đang hiệu lực.</param>
public sealed record ParcelFacts(
    bool SourceAvailable,
    bool IsDigitized,
    string? IssuedCertificateNo,
    LandUseTermType? TermType,
    DateOnly? TermEndDate,
    IReadOnlyList<RestrictionFact> ActiveRestrictions);

/// <summary>Kết quả một điều kiện.</summary>
public sealed record ConditionOutcome(
    VerificationConditionCode Code,
    string LegalClause,
    VerificationResult Result,
    VerificationDataSource DataSource,
    string? SourceReference,
    Guid? RelatedRestrictionId);

/// <summary>Kết quả kiểm bổ sung thứ năm (EC-05), KHÔNG thuộc Điều 55 và không cộng vào số điều kiện đạt.</summary>
public sealed record SupplementaryOutcome(
    string CheckCode,
    string LegalClause,
    VerificationResult Result,
    VerificationDataSource DataSource,
    string? SourceReference,
    Guid? RelatedRestrictionId);

/// <summary>Kết quả kiểm: đúng 4 điều kiện Điều 55 và khối kiểm bổ sung tách riêng.</summary>
public sealed record Article55Outcome(IReadOnlyList<ConditionOutcome> Conditions, IReadOnlyList<SupplementaryOutcome> Supplementary)
{
    /// <summary>Tổng số điều kiện Điều 55: luôn 4.</summary>
    public const int TotalCount = 4;

    /// <summary>Số điều kiện đạt (0..4). Kiểm bổ sung thứ năm không cộng vào đây.</summary>
    public int PassedCount => Conditions.Count(c => c.Result == VerificationResult.Pass);

    /// <summary>Có điều kiện fail (BR-002).</summary>
    public bool AnyFailed => Conditions.Any(c => c.Result == VerificationResult.Fail);
}

/// <summary>
/// Tự kiểm 4 điều kiện Điều 55 (EC-01..EC-04, chương 01 mục 6) và kiểm bổ sung thứ năm EC-05 "không bị hạn chế
/// quyền" tách riêng (chương 01 mục 6.1). Không bao giờ trả pass khi không tra được nguồn.
/// </summary>
public static class Article55
{
    /// <summary>Mã kiểm bổ sung thứ năm (SupplementaryCheckCode).</summary>
    public const string NoRightRestriction = "no_right_restriction";

    /// <summary>Căn cứ của kiểm bổ sung thứ năm (đúng như reject_reason restricted_by_planning).</summary>
    public const string SupplementaryLegalClause = "Luật Đất đai 2024; không thuộc Điều 55 Luật Kinh doanh bất động sản 2023";

    /// <summary>Thứ tự cố định của 4 điều kiện.</summary>
    public static IReadOnlyList<VerificationConditionCode> Codes { get; } =
    [
        VerificationConditionCode.HasCertificate, VerificationConditionCode.NoDispute,
        VerificationConditionCode.NoSeizure, VerificationConditionCode.WithinTerm,
    ];

    /// <summary>"Khoản N Điều 55 Luật Kinh doanh bất động sản 2023".</summary>
    public static string LegalClause(VerificationConditionCode code) =>
        $"Khoản {(int)code + 1} Điều 55 Luật Kinh doanh bất động sản 2023";

    /// <summary>Kiểm. <paramref name="courtConnected"/> false: phần Toà án chưa liên thông nên EC-02 và EC-03 là manual_check khi không có văn bản.</summary>
    public static Article55Outcome Evaluate(ParcelFacts facts, DateOnly today, IReadOnlySet<VerificationConditionCode> enabled, bool courtConnected)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(enabled);
        var conditions = Codes.Select(code => enabled.Contains(code)
                ? EvaluateOne(code, facts, today, courtConnected)
                : new ConditionOutcome(code, LegalClause(code), VerificationResult.Pending, DefaultSource(code), "Điều kiện đang tắt trong cấu hình", null))
            .ToList();
        return new Article55Outcome(conditions, [EvaluateSupplementary(facts)]);
    }

    /// <summary>Nguồn mặc định của từng điều kiện.</summary>
    public static VerificationDataSource DefaultSource(VerificationConditionCode code) => code switch
    {
        VerificationConditionCode.NoDispute => VerificationDataSource.Court,
        VerificationConditionCode.NoSeizure => VerificationDataSource.EnforcementAgency,
        _ => VerificationDataSource.Ilis,
    };

    private static ConditionOutcome EvaluateOne(VerificationConditionCode code, ParcelFacts facts, DateOnly today, bool courtConnected)
    {
        var clause = LegalClause(code);
        var source = DefaultSource(code);
        if (!facts.SourceAvailable)
        {
            return new ConditionOutcome(code, clause, VerificationResult.ManualCheck, source, "Không đọc được nguồn dữ liệu", null);
        }

        switch (code)
        {
            case VerificationConditionCode.HasCertificate:
                if (!facts.IsDigitized)
                {
                    return new ConditionOutcome(code, clause, VerificationResult.ManualCheck, source, "Thửa đất chưa số hoá", null);
                }

                return facts.IssuedCertificateNo is { } no
                    ? new ConditionOutcome(code, clause, VerificationResult.Pass, source, "Giấy chứng nhận " + no, null)
                    : new ConditionOutcome(code, clause, VerificationResult.Fail, source, "Không có Giấy chứng nhận đang hiệu lực", null);

            case VerificationConditionCode.NoDispute:
                {
                    var hit = Blocking(facts, code, null);
                    if (hit is not null)
                    {
                        return new ConditionOutcome(code, clause, VerificationResult.Fail, source, Describe(hit), hit.Id);
                    }

                    return courtConnected
                        ? new ConditionOutcome(code, clause, VerificationResult.Pass, source, "Không có văn bản tranh chấp", null)
                        : new ConditionOutcome(code, clause, VerificationResult.ManualCheck, source, "Toà án nhân dân chưa liên thông, cán bộ tra cứu thủ công", null);
                }

            case VerificationConditionCode.NoSeizure:
                {
                    var hit = Blocking(facts, code, "seizure");
                    if (hit is not null)
                    {
                        return new ConditionOutcome(code, clause, VerificationResult.Fail, source, Describe(hit), hit.Id);
                    }

                    return courtConnected
                        ? new ConditionOutcome(code, clause, VerificationResult.Pass, source, "Không có văn bản kê biên", null)
                        : new ConditionOutcome(code, clause, VerificationResult.ManualCheck, source, "Không có quyết định kê biên; phần Toà án nhân dân chưa liên thông", null);
                }

            default:
                return facts.TermType switch
                {
                    LandUseTermType.Indefinite => new ConditionOutcome(code, clause, VerificationResult.Pass, source, "Thời hạn sử dụng đất lâu dài", null),
                    LandUseTermType.FixedTerm when facts.TermEndDate is { } end && end >= today =>
                        new ConditionOutcome(code, clause, VerificationResult.Pass, source, "Thời hạn đến " + end.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture), null),
                    LandUseTermType.FixedTerm when facts.TermEndDate is { } end =>
                        new ConditionOutcome(code, clause, VerificationResult.Fail, source, "Hết thời hạn từ " + end.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture), null),
                    _ => new ConditionOutcome(code, clause, VerificationResult.ManualCheck, source, "Không đọc được thời hạn sử dụng đất", null),
                };
        }
    }

    private static SupplementaryOutcome EvaluateSupplementary(ParcelFacts facts)
    {
        if (!facts.SourceAvailable)
        {
            return new SupplementaryOutcome(NoRightRestriction, SupplementaryLegalClause, VerificationResult.ManualCheck, VerificationDataSource.PlanningDb, "Không đọc được nguồn dữ liệu", null);
        }

        var hit = facts.ActiveRestrictions.FirstOrDefault(r => r.RestrictionType is "mortgage" or "planning_recovery");
        return hit is null
            ? new SupplementaryOutcome(NoRightRestriction, SupplementaryLegalClause, VerificationResult.Pass, VerificationDataSource.PlanningDb, "Không có thế chấp, không thuộc quy hoạch thu hồi", null)
            : new SupplementaryOutcome(NoRightRestriction, SupplementaryLegalClause, VerificationResult.Fail,
                hit.RestrictionType == "mortgage" ? VerificationDataSource.Ilis : VerificationDataSource.PlanningDb, Describe(hit), hit.Id);
    }

    private static RestrictionFact? Blocking(ParcelFacts facts, VerificationConditionCode code, string? type) =>
        facts.ActiveRestrictions.FirstOrDefault(r =>
            r.Impact != "informational" && (r.AffectsCondition.Contains(code) || (type is not null && r.RestrictionType == type)));

    private static string Describe(RestrictionFact r) => $"Văn bản {r.DocumentNo} của {r.IssuingAuthority}";

    /// <summary>BR-085: transfer, gift bị chặn khi thửa còn thế chấp đang hiệu lực.</summary>
    public static bool BlockedByMortgage(CaseType caseType, IEnumerable<RestrictionFact> restrictions) =>
        caseType is CaseType.Transfer or CaseType.Gift && restrictions.Any(r => r.RestrictionType == "mortgage");
}
