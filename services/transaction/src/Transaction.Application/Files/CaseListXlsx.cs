using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Transaction.Application.Files;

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
/// Ghi tệp XLSX tối thiểu (SpreadsheetML trong gói ZIP, chuỗi nội tuyến): một trang tính, dòng đầu là tên cột. Ô số
/// ghi kiểu số; ô khác ghi chuỗi đã trung hoà công thức. Không dùng thư viện ngoài, cùng định dạng với tệp kết xuất
/// của reporting-service.
/// </summary>
public static class CaseListXlsx
{
    /// <summary>Nội dung tệp.</summary>
    public static byte[] Write(TabularData table, string sheetName)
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
                + "<sheets><sheet name=\"" + Escape(sheetName) + "\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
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
                    .Append(Escape(NeutralizeFormula(cell)))
                    .Append("</t></is></c>");
            }
        }

        builder.Append("</row>");
    }

    private static bool IsNumber(string value) =>
        value.Length is > 0 and <= 30 && decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _);

    private static string NeutralizeFormula(string value)
    {
        if (value.Length == 0 || value[0] is not ('=' or '+' or '-' or '@' or '\t' or '\r'))
        {
            return value;
        }

        return decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _) ? value : "'" + value;
    }

    private static string Escape(string value)
    {
        var builder = new StringBuilder(value.Length + 8);
        foreach (var c in value)
        {
            switch (c)
            {
                case '&':
                    builder.Append("&amp;");
                    break;
                case '<':
                    builder.Append("&lt;");
                    break;
                case '>':
                    builder.Append("&gt;");
                    break;
                case '"':
                    builder.Append("&quot;");
                    break;
                case '\'':
                    builder.Append("&apos;");
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        return builder.ToString();
    }

    private static void Entry(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
