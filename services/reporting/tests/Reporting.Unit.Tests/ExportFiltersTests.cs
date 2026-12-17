using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Reporting.Application;

namespace Gddd.Reporting.Unit.Tests;

public sealed class ExportFiltersTests
{
    [Fact]
    public void Unknown_filter_key_is_rejected()
    {
        var ex = Assert.Throws<GdddException>(() => ExportFilters.Parse(new JsonObject { ["period_from"] = "2026-01-01", ["citizen_id"] = "x" }));
        Assert.Equal(ErrorCodes.ValidationUnknownFilter, ex.Definition.Code);
    }

    [Fact]
    public void Period_is_required()
    {
        var ex = Assert.Throws<GdddException>(() => ExportFilters.Parse([]));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Definition.Code);
    }

    [Fact]
    public void Valid_filters_are_parsed()
    {
        var filters = ExportFilters.Parse(new JsonObject
        {
            ["period_from"] = "2026-01-01",
            ["period_to"] = "2026-03-31",
            ["case_type"] = new JsonArray("transfer"),
            ["group_by"] = "legacy_province",
        });
        Assert.Equal(AreaGrouping.LegacyProvince, filters.Grouping);
        Assert.Equal(["transfer"], filters.Period.CaseTypes);
    }

    [Theory]
    [InlineData("group_by", "district")]
    [InlineData("registry_branch_id", "khong-phai-uuid")]
    public void Invalid_values_are_rejected(string key, string value)
    {
        var ex = Assert.Throws<GdddException>(() => ExportFilters.Parse(new JsonObject { ["period_from"] = "2026-01-01", ["period_to"] = "2026-01-31", [key] = value }));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Definition.Code);
    }

    [Fact]
    public void Unknown_case_type_and_reversed_period_are_rejected()
    {
        Assert.Throws<GdddException>(() => ReportPeriodQuery.Create(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), ["district_transfer"]));
        Assert.Throws<GdddException>(() => ReportPeriodQuery.Create(new DateOnly(2026, 2, 1), new DateOnly(2026, 1, 31)));
    }
}
