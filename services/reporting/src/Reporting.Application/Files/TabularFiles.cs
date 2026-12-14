using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace Gddd.Reporting.Application.Files;

/// <summary>Bảng dữ liệu kết xuất: tên cột và các dòng chuỗi (null là ô trống).</summary>
public sealed class TabularData(IReadOnlyList<string> columns)
{
    private readonly List<IReadOnlyList<string?>> _rows = [];

    /// <summary>Tên cột.</summary>
    public IReadOnlyList<string> Columns { get; } = columns;

    /// <summary>Các dòng.</summary>
    public IReadOnlyList<IReadOnlyList<string?>> Rows => _rows;

    /// <summary>Thêm một dòng; số ô phải bằng số cột.</summary>
    public void Add(IReadOnlyList<string?> row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Count != Columns.Count)
        {
            throw new ArgumentException("Số ô khác số cột.", nameof(row));
        }

        _rows.Add(row);
    }
}

/// <summary>
/// Ghi CSV theo RFC 4180, UTF-8 có BOM (Excel đọc đúng tiếng Việt). Ô bắt đầu bằng ký tự công thức (= + - @ tab, CR)
/// mà không phải số được thêm dấu nháy đơn để chặn chèn công thức khi mở bằng bảng tính.
/// </summary>
public static class CsvWriter
{
    /// <summary>Nội dung tệp.</summary>
    public static byte[] Write(TabularData table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var builder = new StringBuilder();
        AppendRow(builder, table.Columns);
        foreach (var row in table.Rows)
        {
            AppendRow(builder, row);
        }

        var preamble = Encoding.UTF8.GetPreamble();
        var body = Encoding.UTF8.GetBytes(builder.ToString());
        return [.. preamble, .. body];
    }

    /// <summary>Chuỗi an toàn cho một ô.</summary>
    public static string Cell(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var safe = NeutralizeFormula(value);
        return safe.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + safe.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : safe;
    }

    /// <summary>Thêm nháy đơn trước ô có dạng công thức.</summary>
    public static string NeutralizeFormula(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length == 0 || value[0] is not ('=' or '+' or '-' or '@' or '\t' or '\r'))
        {
            return value;
        }

        return decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _) ? value : "'" + value;
    }

    private static void AppendRow(StringBuilder builder, IReadOnlyList<string?> row)
    {
        for (var i = 0; i < row.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(',');
            }

            builder.Append(Cell(row[i]));
        }

        builder.Append("\r\n");
    }
}

/// <summary>
/// Ghi tệp xlsx tối thiểu (SpreadsheetML trong gói ZIP, chuỗi nội tuyến): một trang tính, dòng đầu là tên cột. Không
/// dùng thư viện ngoài; ô số (theo định dạng bất biến) ghi kiểu số, ô khác ghi chuỗi đã trung hoà công thức.
/// </summary>
public static class XlsxWriter
{
    /// <summary>Nội dung tệp.</summary>
    public static byte[] Write(TabularData table, string sheetName = "BaoCao")
    {
        ArgumentNullException.ThrowIfNull(table);
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Entry(zip, "[Content_Types].xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
                + "<Default Extension=\"xml\" ContentType=\"application/xml\"/>"
                + "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>"
                + "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"
                + "</Types>");
            Entry(zip, "_rels/.rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>"
                + "</Relationships>");
            Entry(zip, "xl/workbook.xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                + "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">"
                + "<sheets><sheet name=\"" + SecurityElement.Escape(sheetName) + "\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Entry(zip, "xl/_rels/workbook.xml.rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>"
                + "</Relationships>");
            Entry(zip, "xl/worksheets/sheet1.xml", Sheet(table));
        }

        return stream.ToArray();
    }

    private static string Sheet(TabularData table)
    {
        var builder = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
            + "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
        AppendRow(builder, 1, table.Columns, numeric: false);
        var index = 2;
        foreach (var row in table.Rows)
        {
            AppendRow(builder, index++, row, numeric: true);
        }

        return builder.Append("</sheetData></worksheet>").ToString();
    }

    private static void AppendRow(StringBuilder builder, int rowIndex, IReadOnlyList<string?> cells, bool numeric)
    {
        builder.Append("<row r=\"").Append(rowIndex.ToString(CultureInfo.InvariantCulture)).Append("\">");
        foreach (var cell in cells)
        {
            if (cell is null)
            {
                builder.Append("<c/>");
            }
            else if (numeric && IsNumber(cell))
            {
                builder.Append("<c><v>").Append(cell).Append("</v></c>");
            }
            else
            {
                builder.Append("<c t=\"inlineStr\"><is><t xml:space=\"preserve\">")
                    .Append(SecurityElement.Escape(CsvWriter.NeutralizeFormula(cell)))
                    .Append("</t></is></c>");
            }
        }

        builder.Append("</row>");
    }

    private static bool IsNumber(string value) =>
        value.Length is > 0 and <= 30 && decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _);

    private static void Entry(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
