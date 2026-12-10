namespace LandParcel.Domain;

/// <summary>Độ chắc chắn của một ứng viên (contracts/openapi AdminUnitResolveResult.confidence).</summary>
public enum ResolutionConfidence
{
    /// <summary>exact: một đường ánh xạ duy nhất, không dòng nào đánh dấu tách nhiều nơi.</summary>
    Exact,

    /// <summary>probable: chỉ suy từ previous_code, không có dòng admin_unit_mapping.</summary>
    Probable,

    /// <summary>needs_officer_confirmation: nhiều ứng viên hoặc đi qua dòng is_ambiguous.</summary>
    NeedsOfficerConfirmation,
}

/// <summary>Một đơn vị hiện hành ứng viên cho một mã cũ.</summary>
/// <param name="Unit">Đơn vị hiện hành.</param>
/// <param name="Confidence">Độ chắc chắn.</param>
/// <param name="MappingId">Dòng admin_unit_mapping cuối cùng trên đường đi; null khi chỉ qua previous_code hoặc chính nó.</param>
/// <param name="ResolutionHint">Gợi ý của dòng ánh xạ cuối.</param>
public sealed record ResolutionCandidate(AdminUnit Unit, ResolutionConfidence Confidence, Guid? MappingId, string? ResolutionHint);

/// <summary>Kết quả tra một mã đơn vị (có thể là mã cũ trước 01/7/2025) ra đơn vị hiện hành.</summary>
/// <param name="RequestedUnit">Bản ghi ứng với mã yêu cầu, đúng bản ghi lịch sử nếu là mã cũ; null nếu không có.</param>
/// <param name="Candidates">Ứng viên hiện hành. Nhiều hơn một phần tử thì cán bộ phải chọn (QT-AM2).</param>
/// <param name="ValidOnDocumentDate">
/// Mã yêu cầu có hiệu lực vào ngày ghi trên giấy tờ không; null khi không truyền ngày. false là dấu hiệu
/// địa chỉ trên giấy tờ không khớp danh mục của thời điểm cấp.
/// </param>
public sealed record ResolutionResult(AdminUnit? RequestedUnit, IReadOnlyList<ResolutionCandidate> Candidates, bool? ValidOnDocumentDate)
{
    /// <summary>Phải để cán bộ chọn: không có, hoặc có nhiều ứng viên, hoặc ứng viên không chắc chắn.</summary>
    public bool RequiresOfficerConfirmation =>
        Candidates.Count != 1 || Candidates[0].Confidence != ResolutionConfidence.Exact;
}

/// <summary>
/// Tra địa chỉ cũ ra đơn vị hành chính hiện hành theo ngày hiệu lực (CLAUDE.md ràng buộc 2; docs/04
/// mục 3.17 QT-AM2, QT-AM7). Hàm thuần, không đọc cơ sở dữ liệu. Không bao giờ tự chọn một ứng viên khi
/// có nhiều: trả hết, bên gọi để cán bộ quyết.
/// </summary>
public static class LegacyAddressResolver
{
    /// <summary>Số bước tối đa khi đi theo chuỗi sắp xếp đơn vị (chặn vòng lặp dữ liệu lỗi).</summary>
    public const int MaxDepth = 16;

    /// <summary>Tra <paramref name="code"/> ra đơn vị hiện hành tại ngày <paramref name="asOf"/>.</summary>
    /// <param name="code">Mã đơn vị, hiện hành hoặc cũ.</param>
    /// <param name="asOf">Ngày cần biết đơn vị hiện hành; ánh xạ có effective_date sau ngày này không áp.</param>
    /// <param name="units">Mọi bản ghi admin_unit (cả lịch sử) theo mã.</param>
    /// <param name="mappings">Mọi dòng admin_unit_mapping.</param>
    /// <param name="documentDate">Ngày cấp giấy tờ ghi mã này (để kiểm mã có hiệu lực vào ngày đó).</param>
    public static ResolutionResult Resolve(
        string code,
        DateOnly asOf,
        IReadOnlyDictionary<string, AdminUnit> units,
        IReadOnlyCollection<AdminUnitMapping> mappings,
        DateOnly? documentDate = null)
    {
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(mappings);
        if (string.IsNullOrWhiteSpace(code) || !units.TryGetValue(code.Trim(), out var requested))
        {
            return new ResolutionResult(null, [], null);
        }

        bool? validOnDocumentDate = documentDate is { } d ? requested.IsValidOn(d) : null;
        var found = new Dictionary<string, ResolutionCandidate>(StringComparer.Ordinal);
        Walk(requested, asOf, units, mappings, ambiguous: false, viaMapping: false, lastMapping: null, depth: 0,
            visited: new HashSet<string>(StringComparer.Ordinal), found);

        var candidates = found.Values
            .Select(c => found.Count > 1 ? c with { Confidence = ResolutionConfidence.NeedsOfficerConfirmation } : c)
            .OrderBy(c => c.Unit.Code, StringComparer.Ordinal)
            .ToList();
        return new ResolutionResult(requested, candidates, validOnDocumentDate);
    }

    private static void Walk(
        AdminUnit unit,
        DateOnly asOf,
        IReadOnlyDictionary<string, AdminUnit> units,
        IReadOnlyCollection<AdminUnitMapping> mappings,
        bool ambiguous,
        bool viaMapping,
        AdminUnitMapping? lastMapping,
        int depth,
        HashSet<string> visited,
        Dictionary<string, ResolutionCandidate> found)
    {
        if (depth > MaxDepth || !visited.Add(unit.Code))
        {
            return;
        }

        // Đơn vị có hiệu lực vào ngày tra (đơn vị đã đóng thì hiệu lực đến valid_to, loại trừ).
        if (unit.IsValidOn(asOf) && (unit.Status == AdminUnitStatus.Active || unit.ValidTo is not null))
        {
            var confidence = ambiguous ? ResolutionConfidence.NeedsOfficerConfirmation
                : depth > 0 && !viaMapping ? ResolutionConfidence.Probable
                : ResolutionConfidence.Exact;
            found.TryAdd(unit.Code, new ResolutionCandidate(unit, confidence, lastMapping?.Id, lastMapping?.ResolutionHint));
            return;
        }

        var explicitMappings = mappings
            .Where(m => string.Equals(m.OldUnitCode, unit.Code, StringComparison.Ordinal) && m.EffectiveDate <= asOf)
            .ToList();
        foreach (var mapping in explicitMappings)
        {
            if (units.TryGetValue(mapping.NewUnitCode, out var next))
            {
                Walk(next, asOf, units, mappings, ambiguous || mapping.IsAmbiguous || explicitMappings.Count > 1,
                    viaMapping: true, mapping, depth + 1, visited, found);
            }
        }

        if (explicitMappings.Count > 0)
        {
            return;
        }

        // Không có dòng ánh xạ: theo previous_code (quan hệ một đối một), chỉ đơn vị đã có hiệu lực.
        var successors = units.Values
            .Where(u => string.Equals(u.PreviousCode, unit.Code, StringComparison.Ordinal) && u.ValidFrom <= asOf)
            .ToList();
        foreach (var next in successors)
        {
            Walk(next, asOf, units, mappings, ambiguous || successors.Count > 1, viaMapping, lastMapping, depth + 1, visited, found);
        }
    }
}
