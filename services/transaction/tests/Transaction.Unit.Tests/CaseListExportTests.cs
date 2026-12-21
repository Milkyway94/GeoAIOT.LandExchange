using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Transaction.Application;
using Transaction.Application.Files;
using Transaction.Domain;

namespace Transaction.Unit.Tests;

/// <summary>Bộ lọc và tệp XLSX của kết xuất case_list (docs/04 QT-RP9, CaseExportService).</summary>
public sealed class CaseListExportTests
{
    [Fact]
    public void Empty_filters_allow_everything()
    {
        var filter = CaseListExportFilters.Parse(null);
        Assert.Empty(filter.States);
        Assert.Empty(filter.Steps);
        Assert.Null(filter.OfficerId);
        Assert.False(filter.Unassigned);
        Assert.Null(filter.Sort);

        Assert.Empty(CaseListExportFilters.Parse("{}").States);
    }

    [Fact]
    public void Parses_query_lists_and_scalars()
    {
        var filter = CaseListExportFilters.Parse("""
            {
              "case_code": "CT-TA-001-001",
              "state": "received,verifying",
              "step_no": ["2", 3],
              "case_type": ["transfer"],
              "admin_unit_code": "92TA,92NK",
              "officer_id": "unassigned",
              "sla_breached": "true",
              "has_risk_flag": ["low_price"],
              "submitted_from": "2026-12-01",
              "submitted_to": "2026-12-02",
              "value_min": "100",
              "value_max": 200,
              "q": "CT-TA",
              "sort": "-submitted_at"
            }
            """);

        Assert.Equal("CT-TA-001-001", filter.CaseCode);
        Assert.Equal([CaseState.Received, CaseState.Verifying], filter.States);
        Assert.Equal([2, 3], filter.Steps);
        Assert.Equal([CaseType.Transfer], filter.CaseTypes);
        Assert.Equal(["92TA", "92NK"], filter.AdminUnitCodes);
        Assert.True(filter.Unassigned);
        Assert.Null(filter.OfficerId);
        Assert.True(filter.SlaBreached);
        Assert.Equal([RiskFlagCode.LowPrice], filter.RiskFlags);
        Assert.NotNull(filter.SubmittedFrom);
        Assert.NotNull(filter.SubmittedTo);
        Assert.Equal(100, filter.ValueMin);
        Assert.Equal(200, filter.ValueMax);
        Assert.Equal("CT-TA", filter.Q);
        Assert.Equal("-submitted_at", filter.Sort);
    }

    [Fact]
    public void Parses_assigned_officer()
    {
        var id = Guid.NewGuid();
        var filter = CaseListExportFilters.Parse($$"""{"officer_id":"{{id:D}}"}""");
        Assert.Equal(id, filter.OfficerId);
        Assert.False(filter.Unassigned);
    }

    [Theory]
    [InlineData("""{"citizen_id":"x"}""")]
    [InlineData("""{"registry_branch_id":"00000000-0000-0000-0000-000000000001"}""")]
    public void Unknown_key_is_validation_unknown_filter(string json)
    {
        var ex = Assert.Throws<GdddException>(() => CaseListExportFilters.Parse(json));
        Assert.Equal(ErrorCodes.ValidationUnknownFilter, ex.Code);
        Assert.StartsWith("filters.", Assert.Single(ex.Details!).Field, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"state":"khong_co"}""")]
    [InlineData("""{"step_no":"9"}""")]
    [InlineData("""{"case_type":"other"}""")]
    [InlineData("""{"officer_id":"khong-phai-uuid"}""")]
    [InlineData("""{"sla_breached":"co_le"}""")]
    [InlineData("""{"has_risk_flag":["unknown"]}""")]
    [InlineData("""{"submitted_from":"01/12/2026"}""")]
    [InlineData("""{"value_min":-1}""")]
    [InlineData("""{"sort":"unknown_field"}""")]
    [InlineData("""{"q":123}""")]
    public void Invalid_value_is_validation_failed(string json)
    {
        var ex = Assert.Throws<GdddException>(() => CaseListExportFilters.Parse(json));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        Assert.StartsWith("filters.", Assert.Single(ex.Details!).Field, StringComparison.Ordinal);
    }

    [Fact]
    public void Xlsx_neutralizes_formula_and_escapes_xml()
    {
        var table = new TabularData(["Tên", "Giá trị"]);
        table.Add(["=HYPERLINK(\"x\")", "A&B<C>"]);

        using var zip = new ZipArchive(new MemoryStream(CaseListXlsx.Write(table, "DanhSachHoSo")));
        using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open(), Encoding.UTF8);
        var xml = reader.ReadToEnd();

        Assert.Contains("Tên", xml, StringComparison.Ordinal);
        Assert.Contains("&apos;=HYPERLINK(&quot;x&quot;)", xml, StringComparison.Ordinal);
        Assert.Contains("A&amp;B&lt;C&gt;", xml, StringComparison.Ordinal);
    }
}
