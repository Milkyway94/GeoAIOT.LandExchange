namespace Transaction.Domain;

/// <summary>Một cặp có thứ tự trong shared.transaction_type_compatibility.</summary>
public sealed record CompatibilityRule(CaseType TypeA, CaseType TypeB, bool IsCompatible, bool RequiresDisjointArea, string Reason);

/// <summary>Hồ sơ mở trên cùng thửa đất.</summary>
public sealed record OpenCaseRef(string CaseCode, CaseType CaseType, CaseState State, bool IsPartial, decimal? PartialAreaM2);

/// <summary>Gợi ý cho một hình thức (AllowedCaseTypes.allowed[]).</summary>
public sealed record AllowedType(CaseType CaseType, bool Allowed, bool RequiresPartial, decimal? MaxPartialAreaM2, string? Reason, string? BlockingCaseCode);

/// <summary>
/// Ma trận tương thích 25 cặp (ADR-001, chương 03 mục 6.14). Phán quyết cuối là trigger
/// shared.check_case_type_compatibility và chỉ mục uq_case_exclusive_open ở cơ sở dữ liệu; lớp này chỉ dựng
/// gợi ý hiển thị theo đúng logic của trigger, không thay thế trigger.
/// </summary>
public static class CompatibilityMatrix
{
    /// <summary>Số cặp có thứ tự phải nạp (5 x 5).</summary>
    public const int PairCount = 25;

    /// <summary>Chỉ thế chấp và cho thuê được là hồ sơ một phần ở giai đoạn 1 (chk_case_partial_type).</summary>
    public static bool PartialAllowed(CaseType type) => type is CaseType.Mortgage or CaseType.Lease;

    /// <summary>Ma trận đủ 25 cặp và đối xứng.</summary>
    public static (int Loaded, bool Symmetric) Inspect(IReadOnlyCollection<CompatibilityRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var map = rules.ToDictionary(r => (r.TypeA, r.TypeB));
        var symmetric = rules.All(r => map.TryGetValue((r.TypeB, r.TypeA), out var other)
            && other.IsCompatible == r.IsCompatible && other.RequiresDisjointArea == r.RequiresDisjointArea);
        return (map.Count, symmetric);
    }

    /// <summary>Đánh giá đủ năm hình thức trên thửa đất có các hồ sơ mở <paramref name="openCases"/>.</summary>
    public static IReadOnlyList<AllowedType> Evaluate(IReadOnlyCollection<CompatibilityRule> rules, IReadOnlyList<OpenCaseRef> openCases, decimal parcelAreaM2)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(openCases);
        var map = rules.ToDictionary(r => (r.TypeA, r.TypeB));
        var committed = openCases.Where(c => c.IsPartial).Sum(c => c.PartialAreaM2 ?? 0m);
        var remaining = Math.Max(0m, parcelAreaM2 - committed);
        var result = new List<AllowedType>(5);
        foreach (var type in Enum.GetValues<CaseType>())
        {
            result.Add(EvaluateOne(map, type, openCases, remaining));
        }

        return result;
    }

    private static AllowedType EvaluateOne(Dictionary<(CaseType, CaseType), CompatibilityRule> map, CaseType type, IReadOnlyList<OpenCaseRef> openCases, decimal remaining)
    {
        var requiresPartial = false;
        foreach (var other in openCases)
        {
            if (!map.TryGetValue((type, other.CaseType), out var rule))
            {
                return new AllowedType(type, false, false, null, "Chưa nạp ma trận tương thích cho cặp hình thức này", other.CaseCode);
            }

            if (!rule.IsCompatible)
            {
                return new AllowedType(type, false, false, null, rule.Reason, other.CaseCode);
            }

            if (rule.RequiresDisjointArea)
            {
                if (!other.IsPartial || !PartialAllowed(type))
                {
                    return new AllowedType(type, false, false, null, "Hai hồ sơ cùng tồn tại trên thửa đất này phải là hồ sơ một phần", other.CaseCode);
                }

                requiresPartial = true;
            }
        }

        if (requiresPartial && remaining <= 0m)
        {
            return new AllowedType(type, false, true, 0m, "Tổng diện tích các phần đang giao dịch đã bằng diện tích thửa đất", null);
        }

        return new AllowedType(type, true, requiresPartial, PartialAllowed(type) ? remaining : null, null, null);
    }
}
