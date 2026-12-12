using System.Formats.Asn1;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Gddd.Document.Infrastructure.Signatures;

/// <summary>Một chữ ký tìm thấy trong tệp PDF (từ điển /Sig với /ByteRange và /Contents).</summary>
/// <param name="ByteRange">Bốn số [a b c d] của /ByteRange.</param>
/// <param name="Cms">CMS SignedData (DER, đã bỏ phần đệm 0).</param>
/// <param name="SubFilter">/SubFilter, ví dụ ETSI.CAdES.detached.</param>
/// <param name="ClaimedSigningTime">/M do người ký tự khai (không phải bằng chứng thời điểm).</param>
public sealed record PdfSignature(long[] ByteRange, byte[] Cms, string? SubFilter, string? ClaimedSigningTime)
{
    /// <summary>Dữ liệu được ký: nối hai đoạn của /ByteRange.</summary>
    public byte[] SignedContent(ReadOnlySpan<byte> pdf)
    {
        var result = new byte[ByteRange[1] + ByteRange[3]];
        pdf.Slice((int)ByteRange[0], (int)ByteRange[1]).CopyTo(result);
        pdf.Slice((int)ByteRange[2], (int)ByteRange[3]).CopyTo(result.AsSpan((int)ByteRange[1]));
        return result;
    }

    /// <summary>Chữ ký phủ đến hết tệp (không có phần thêm sau khi ký).</summary>
    public bool CoversWholeFile(long fileLength) => ByteRange[2] + ByteRange[3] == fileLength;
}

/// <summary>
/// Tìm chữ ký PAdES trong tệp PDF theo /ByteRange. Phần bị loại khỏi /ByteRange đúng là giá trị /Contents
/// &lt;hex&gt;, nên không cần dựng cây đối tượng PDF. Tệp cấu trúc sai thì coi như chữ ký không hợp lệ.
/// </summary>
public static partial class PdfSignatureLocator
{
    private static readonly byte[] ByteRangeKey = "/ByteRange"u8.ToArray();

    /// <summary>Mọi chữ ký trong tệp; ném <see cref="FormatException"/> khi /ByteRange hoặc /Contents hỏng.</summary>
    public static IReadOnlyList<PdfSignature> Find(ReadOnlySpan<byte> pdf)
    {
        var found = new List<PdfSignature>();
        var offset = 0;
        while (true)
        {
            var index = pdf[offset..].IndexOf(ByteRangeKey);
            if (index < 0)
            {
                break;
            }

            var position = offset + index;
            offset = position + ByteRangeKey.Length;
            var range = ParseByteRange(pdf, offset);
            if (range is null)
            {
                continue; // "/ByteRange" nằm trong luồng nội dung hoặc chỗ giữ chỗ chưa điền
            }

            found.Add(Build(pdf, position, range));
        }

        return found;
    }

    private static PdfSignature Build(ReadOnlySpan<byte> pdf, int position, long[] range)
    {
        if (range[0] != 0 || range[1] <= 0 || range[2] <= range[1] || range[3] < 0 || range[2] + range[3] > pdf.Length)
        {
            throw new FormatException("/ByteRange không hợp lệ.");
        }

        var gap = pdf.Slice((int)range[1], (int)(range[2] - range[1]));
        if (gap.Length < 2 || gap[0] != (byte)'<' || gap[^1] != (byte)'>')
        {
            throw new FormatException("/Contents không nằm đúng khoảng trống của /ByteRange.");
        }

        var cms = DecodeHex(gap[1..^1]);
        // Bỏ phần đệm 0 sau CMS: lấy đúng độ dài của phần tử DER đầu.
        AsnDecoder.ReadEncodedValue(cms, AsnEncodingRules.BER, out _, out _, out var consumed);
        var dictionary = DictionaryText(pdf, position, (int)range[1], (int)range[2]);
        return new PdfSignature(
            range,
            cms[..consumed],
            SubFilterPattern().Match(dictionary) is { Success: true } sf ? sf.Groups[1].Value : null,
            SigningTimePattern().Match(dictionary) is { Success: true } m ? m.Groups[1].Value : null);
    }

    private static long[]? ParseByteRange(ReadOnlySpan<byte> pdf, int offset)
    {
        var end = Math.Min(pdf.Length, offset + 128);
        var text = Encoding.ASCII.GetString(pdf[offset..end]);
        var match = ByteRangePattern().Match(text);
        if (!match.Success)
        {
            return null;
        }

        var values = new long[4];
        for (var i = 0; i < 4; i++)
        {
            if (!long.TryParse(match.Groups[i + 1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out values[i]))
            {
                return null;
            }
        }

        return values;
    }

    // Từ điển chứa /ByteRange: từ "obj" gần nhất phía trước tới "endobj" phía sau, bỏ khoảng /Contents.
    private static string DictionaryText(ReadOnlySpan<byte> pdf, int position, int gapStart, int gapEnd)
    {
        var start = pdf[..position].LastIndexOf("obj"u8);
        start = start < 0 ? Math.Max(0, position - 4096) : start;
        var after = pdf[gapEnd..].IndexOf("endobj"u8);
        var end = after < 0 ? Math.Min(pdf.Length, gapEnd + 4096) : gapEnd + after;
        var builder = new StringBuilder();
        if (gapStart > start)
        {
            builder.Append(Encoding.Latin1.GetString(pdf[start..Math.Min(gapStart, end)]));
        }

        if (end > gapEnd)
        {
            builder.Append(Encoding.Latin1.GetString(pdf[Math.Max(gapEnd, start)..end]));
        }

        return builder.ToString();
    }

    private static byte[] DecodeHex(ReadOnlySpan<byte> hex)
    {
        var digits = new StringBuilder(hex.Length);
        foreach (var b in hex)
        {
            if (Uri.IsHexDigit((char)b))
            {
                digits.Append((char)b);
            }
            else if (!char.IsWhiteSpace((char)b))
            {
                throw new FormatException("/Contents có ký tự không phải hex.");
            }
        }

        if (digits.Length % 2 == 1)
        {
            digits.Append('0');
        }

        return Convert.FromHexString(digits.ToString());
    }

    [GeneratedRegex(@"^\s*\[\s*(\d+)\s+(\d+)\s+(\d+)\s+(\d+)\s*\]", RegexOptions.CultureInvariant)]
    private static partial Regex ByteRangePattern();

    [GeneratedRegex(@"/SubFilter\s*/([A-Za-z0-9.#_-]+)", RegexOptions.CultureInvariant)]
    private static partial Regex SubFilterPattern();

    [GeneratedRegex(@"/M\s*\((D:[^)]*)\)", RegexOptions.CultureInvariant)]
    private static partial Regex SigningTimePattern();
}
