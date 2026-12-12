using Gddd.Errors;
using LandParcel.Application.Commands;
using LandParcel.Domain;

namespace LandParcel.UnitTests;

// Mọi mã, tên đơn vị dưới đây là dữ liệu giả lập.
public sealed class AdminUnitTests
{
    private static readonly DateOnly Reform = new(2025, 7, 1);

    [Fact]
    public void Validity_window_is_half_open_and_current_requires_active_without_valid_to()
    {
        var old = AdminUnit.Create("92L01", "Phường giả lập cũ", AdminUnitLevel.Ward, new DateOnly(2008, 1, 1),
            status: AdminUnitStatus.Merged, validTo: Reform);

        Assert.True(old.IsValidOn(new DateOnly(2025, 6, 30)));
        Assert.False(old.IsValidOn(Reform));
        Assert.False(old.IsCurrent);
    }

    [Fact]
    public void Close_sets_lifecycle_only_and_cannot_reopen()
    {
        var unit = AdminUnit.Create("92L01", "Phường giả lập cũ", AdminUnitLevel.Ward, new DateOnly(2008, 1, 1));
        unit.Close(Reform, AdminUnitStatus.Merged);

        Assert.Equal(AdminUnitStatus.Merged, unit.Status);
        Assert.Equal(Reform, unit.ValidTo);
        Assert.Equal("Phường giả lập cũ", unit.Name);
        var again = Assert.Throws<GdddException>(() => unit.Close(Reform.AddDays(1), AdminUnitStatus.Dissolved));
        Assert.Equal(ErrorCodes.ConflictStaleVersion, again.Code);
    }

    [Fact]
    public void Close_rejects_status_other_than_merged_or_dissolved()
    {
        var unit = AdminUnit.Create("92L01", "Phường giả lập cũ", AdminUnitLevel.Ward, new DateOnly(2008, 1, 1));
        Assert.Throws<GdddException>(() => unit.Close(Reform, AdminUnitStatus.Active));
    }

    [Theory]
    [InlineData("district")]
    [InlineData("quan")]
    [InlineData("huyen")]
    public void Catalog_entry_with_district_level_is_rejected(string level)
    {
        var entry = new CatalogUnitEntry { Code = "92X1", Name = "Giả lập", Level = level, ValidFrom = Reform };
        var ex = Assert.Throws<GdddException>(() => AdminUnitCommands.ToUnit(entry));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
    }

    [Fact]
    public void Catalog_entry_maps_all_columns()
    {
        var entry = new CatalogUnitEntry
        {
            Code = "92TA",
            Name = "Phường Tân An (giả lập)",
            Level = "ward",
            ParentCode = "92",
            ShortCode = "TA",
            ValidFrom = Reform,
            LegalBasis = "Nghị quyết 1668/NQ-UBTVQH15",
            Centroid = [105.78, 10.03],
        };
        var unit = AdminUnitCommands.ToUnit(entry);
        Assert.Equal(AdminUnitLevel.Ward, unit.Level);
        Assert.Equal(AdminUnitStatus.Active, unit.Status);
        Assert.Equal(4326, unit.Centroid!.SRID);
        Assert.True(unit.IsCurrent);
    }

    [Fact]
    public void Short_code_must_be_two_uppercase_letters()
    {
        Assert.Throws<GdddException>(() => AdminUnit.Create("92TA", "Giả lập", AdminUnitLevel.Ward, Reform, shortCode: "ta"));
    }

    [Fact]
    public void Mapping_requires_different_codes()
    {
        Assert.Throws<GdddException>(() => AdminUnitMapping.Create("92L01", "92L01", Reform, false));
    }
}
