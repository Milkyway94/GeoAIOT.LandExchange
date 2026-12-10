using LandParcel.Domain;

namespace LandParcel.UnitTests;

// Danh mục giả lập: hai phường cũ sáp nhập, một xã cũ tách vào hai đơn vị mới. Không phải danh mục thật.
public sealed class LegacyAddressResolverTests
{
    private static readonly DateOnly Reform = new(2025, 7, 1);
    private static readonly DateOnly Old = new(2008, 1, 1);

    private static (Dictionary<string, AdminUnit> Units, List<AdminUnitMapping> Mappings) Catalog()
    {
        var units = new[]
        {
            AdminUnit.Create("92L01", "Phường Cũ Một (giả lập)", AdminUnitLevel.Ward, Old, status: AdminUnitStatus.Merged, validTo: Reform),
            AdminUnit.Create("92L02", "Phường Cũ Hai (giả lập)", AdminUnitLevel.Ward, Old, status: AdminUnitStatus.Merged, validTo: Reform),
            AdminUnit.Create("92L03", "Xã Cũ Ba (giả lập)", AdminUnitLevel.Commune, Old, status: AdminUnitStatus.Dissolved, validTo: Reform),
            AdminUnit.Create("92L04", "Phường Cũ Bốn (giả lập)", AdminUnitLevel.Ward, Old, status: AdminUnitStatus.Merged, validTo: Reform),
            AdminUnit.Create("92TA", "Phường Tân An (giả lập)", AdminUnitLevel.Ward, Reform),
            AdminUnit.Create("92NK", "Phường Ninh Kiều (giả lập)", AdminUnitLevel.Ward, Reform),
            AdminUnit.Create("92PD", "Xã Phong Điền (giả lập)", AdminUnitLevel.Commune, Reform),
            AdminUnit.Create("92CR", "Phường Cái Răng (giả lập)", AdminUnitLevel.Ward, Reform, previousCode: "92L04"),
        }.ToDictionary(u => u.Code, StringComparer.Ordinal);
        var mappings = new List<AdminUnitMapping>
        {
            AdminUnitMapping.Create("92L01", "92TA", Reform, false),
            AdminUnitMapping.Create("92L02", "92TA", Reform, false),
            AdminUnitMapping.Create("92L03", "92NK", Reform, isAmbiguous: true, resolutionHint: "Theo số tờ bản đồ"),
            AdminUnitMapping.Create("92L03", "92PD", Reform, isAmbiguous: true, resolutionHint: "Theo số tờ bản đồ"),
        };
        return (units, mappings);
    }

    [Fact]
    public void Merged_unit_resolves_exactly_to_the_single_current_unit()
    {
        var (units, mappings) = Catalog();
        var result = LegacyAddressResolver.Resolve("92L01", new DateOnly(2026, 1, 1), units, mappings, documentDate: new DateOnly(2015, 5, 2));

        var candidate = Assert.Single(result.Candidates);
        Assert.Equal("92TA", candidate.Unit.Code);
        Assert.Equal(ResolutionConfidence.Exact, candidate.Confidence);
        Assert.False(result.RequiresOfficerConfirmation);
        Assert.True(result.ValidOnDocumentDate);
    }

    [Fact]
    public void Split_unit_returns_all_candidates_and_needs_officer_confirmation()
    {
        var (units, mappings) = Catalog();
        var result = LegacyAddressResolver.Resolve("92L03", new DateOnly(2026, 1, 1), units, mappings);

        Assert.Equal(["92NK", "92PD"], result.Candidates.Select(c => c.Unit.Code));
        Assert.All(result.Candidates, c => Assert.Equal(ResolutionConfidence.NeedsOfficerConfirmation, c.Confidence));
        Assert.True(result.RequiresOfficerConfirmation);
        Assert.Equal("Theo số tờ bản đồ", result.Candidates[0].ResolutionHint);
    }

    [Fact]
    public void Previous_code_is_used_when_no_mapping_row_exists()
    {
        var (units, mappings) = Catalog();
        var candidate = Assert.Single(LegacyAddressResolver.Resolve("92L04", new DateOnly(2026, 1, 1), units, mappings).Candidates);
        Assert.Equal("92CR", candidate.Unit.Code);
        Assert.Equal(ResolutionConfidence.Probable, candidate.Confidence);
    }

    [Fact]
    public void Lookup_before_effective_date_keeps_the_old_unit()
    {
        var (units, mappings) = Catalog();
        var candidate = Assert.Single(LegacyAddressResolver.Resolve("92L01", new DateOnly(2025, 6, 30), units, mappings).Candidates);
        Assert.Equal("92L01", candidate.Unit.Code);
    }

    [Fact]
    public void Current_unit_resolves_to_itself_and_unknown_code_returns_nothing()
    {
        var (units, mappings) = Catalog();
        Assert.Equal("92TA", Assert.Single(LegacyAddressResolver.Resolve("92TA", new DateOnly(2026, 1, 1), units, mappings).Candidates).Unit.Code);
        var unknown = LegacyAddressResolver.Resolve("99ZZ", new DateOnly(2026, 1, 1), units, mappings);
        Assert.Null(unknown.RequestedUnit);
        Assert.Empty(unknown.Candidates);
    }

    [Fact]
    public void Document_date_outside_validity_is_reported()
    {
        var (units, mappings) = Catalog();
        var result = LegacyAddressResolver.Resolve("92L01", new DateOnly(2026, 1, 1), units, mappings, documentDate: new DateOnly(2025, 8, 1));
        Assert.False(result.ValidOnDocumentDate);
    }
}
