using System.IO.Compression;
using System.Text;
using Gddd.Reporting.Application;

namespace Gddd.Reporting.Unit.Tests;

public sealed class FileTests
{
    private static TabularData Table()
    {
        var table = new TabularData(["Phường, xã", "Số hồ sơ"]);
        table.Add(["=HYPERLINK(\"http://x\")", "3"]);
        table.Add(["Phường \"Giả lập\"", null]);
        return table;
    }

    [Fact]
    public void Csv_has_bom_quotes_and_neutralizes_formulas()
    {
        var bytes = CsvWriter.Write(Table());
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes[3..]);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("\"Phường, xã\",Số hồ sơ", lines[0]);
        Assert.StartsWith("\"'=HYPERLINK", lines[1], StringComparison.Ordinal);
        Assert.Equal("\"Phường \"\"Giả lập\"\"\",", lines[2]);
    }

    [Fact]
    public void Xlsx_is_a_zip_with_a_worksheet_containing_text()
    {
        var bytes = XlsxWriter.Write(Table());
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        Assert.NotNull(zip.GetEntry("[Content_Types].xml"));
        var sheet = zip.GetEntry("xl/worksheets/sheet1.xml");
        Assert.NotNull(sheet);
        using var reader = new StreamReader(sheet.Open());
        var xml = reader.ReadToEnd();
        Assert.Contains("Số hồ sơ", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("<f>", xml, StringComparison.Ordinal);
    }
}
