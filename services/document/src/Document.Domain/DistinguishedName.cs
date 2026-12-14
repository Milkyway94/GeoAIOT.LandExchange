using System.Formats.Asn1;
using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Gddd.Document.Domain;

/// <summary>
/// Tên phân biệt (DN) của certificate_issuer, certificate_subject (V006) và cách so bền. Dòng gắn có thể do nơi khác
/// ghi (dev seed của infra viết bằng Go: RFC 4514 không có khoảng trắng sau dấu phẩy, thuộc tính lạ dạng
/// <c>OID=#hex</c>), còn .NET in <c>", "</c>, đặt giá trị có ký tự đặc biệt trong nháy kép và thuộc tính lạ dạng
/// <c>OID.x.y=giá trị</c>. Vì vậy không so chuỗi: tách thành dãy (OID, giá trị) theo thứ tự RDN, giá trị bỏ thoát,
/// bỏ khoảng trắng thừa, so không phân biệt hoa thường (caseIgnoreMatch, RFC 4517/4518). Đề xuất của T2.5g; DER của
/// tổ chức cấp không lưu trong V006 nên không so theo DER được.
/// </summary>
public static class DistinguishedName
{
    private static readonly Dictionary<string, string> Oids = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CN"] = "2.5.4.3",
        ["SN"] = "2.5.4.4",
        ["SERIALNUMBER"] = "2.5.4.5",
        ["C"] = "2.5.4.6",
        ["L"] = "2.5.4.7",
        ["S"] = "2.5.4.8",
        ["ST"] = "2.5.4.8",
        ["STREET"] = "2.5.4.9",
        ["O"] = "2.5.4.10",
        ["OU"] = "2.5.4.11",
        ["T"] = "2.5.4.12",
        ["TITLE"] = "2.5.4.12",
        ["POSTALCODE"] = "2.5.4.17",
        ["G"] = "2.5.4.42",
        ["GIVENNAME"] = "2.5.4.42",
        ["I"] = "2.5.4.43",
        ["DC"] = "0.9.2342.19200300.100.1.25",
        ["UID"] = "0.9.2342.19200300.100.1.1",
        ["USERID"] = "0.9.2342.19200300.100.1.1",
        ["E"] = "1.2.840.113549.1.9.1",
        ["EMAIL"] = "1.2.840.113549.1.9.1",
    };

    // Tên ngắn khi ghi dạng chuẩn: đúng bộ Go in (pkix.Name.String), để dòng do service khai trùng dạng với dev seed.
    private static readonly Dictionary<string, string> ShortNames = new(StringComparer.Ordinal)
    {
        ["2.5.4.3"] = "CN",
        ["2.5.4.5"] = "SERIALNUMBER",
        ["2.5.4.6"] = "C",
        ["2.5.4.7"] = "L",
        ["2.5.4.8"] = "ST",
        ["2.5.4.9"] = "STREET",
        ["2.5.4.10"] = "O",
        ["2.5.4.11"] = "OU",
        ["2.5.4.17"] = "POSTALCODE",
    };

    /// <summary>
    /// Dạng lưu (docs/03 mục 6.4b "Dạng lưu và cách so tên phân biệt"): RFC 4514, RDN cụ thể nhất trước, nối bằng
    /// <c>","</c> không khoảng trắng; thuộc tính ngoài bộ tên ngắn ghi bằng OID dạng chấm; giá trị chuỗi chuẩn hoá Unicode
    /// NFC rồi mới thoát (RFC 4514 mục 2.4; tiếng Việt dựng sẵn hay tổ hợp cho cùng một chuỗi lưu, task T2.C12). Giá trị
    /// không phải chuỗi giữ dạng <c>#hex</c> DER, không thoát. RDN nhiều thuộc tính nối bằng <c>"+"</c>.
    /// </summary>
    public static string Canonical(X500DistinguishedName name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var parts = new List<string>();
        foreach (var rdn in name.EnumerateRelativeDistinguishedNames())
        {
            parts.Add(string.Join('+', Attributes(rdn).Select(a => (ShortNames.GetValueOrDefault(a.Oid) ?? a.Oid) + "=" + StoredValue(a.Value, a.IsHex))));
        }

        return string.Join(',', parts);
    }

    private static string StoredValue(string value, bool isHex) =>
        isHex ? value : Escape(value.Normalize(NormalizationForm.FormC));

    /// <summary>Hai DN dạng chuỗi (RFC 4514 hoặc dạng .NET) chỉ cùng một tên. Chuỗi không đọc được: không bằng.</summary>
    public static bool Equivalent(string? left, string? right)
    {
        if (left is null || right is null)
        {
            return false;
        }

        if (string.Equals(left, right, StringComparison.Ordinal))
        {
            return true;
        }

        var a = Parse(left);
        var b = Parse(right);
        return a is not null && b is not null && a.SequenceEqual(b);
    }

    /// <summary>DN dạng chuỗi chỉ đúng tên <paramref name="name"/> của chứng thư.</summary>
    public static bool Matches(string? stored, X500DistinguishedName name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Equivalent(stored, Canonical(name));
    }

    /// <summary>Dãy (OID, giá trị chuẩn hoá) theo thứ tự trong chuỗi; null khi sai cú pháp.</summary>
    public static IReadOnlyList<(string Oid, string Value)>? Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var result = new List<(string, string)>();
        var i = 0;
        while (i < value.Length)
        {
            while (i < value.Length && value[i] == ' ')
            {
                i++;
            }

            var eq = value.IndexOf('=', i);
            if (eq <= i)
            {
                return null;
            }

            var oid = TypeOid(value[i..eq].Trim());
            if (oid is null)
            {
                return null;
            }

            i = eq + 1;
            var attribute = ReadValue(value, ref i);
            if (attribute is null)
            {
                return null;
            }

            result.Add((oid, Normalize(attribute)));
            if (i < value.Length)
            {
                if (value[i] is not (',' or ';' or '+'))
                {
                    return null;
                }

                i++;
            }
        }

        return result.Count == 0 ? null : result;
    }

    // SET OF AttributeTypeAndValue của một RDN; giá trị không phải chuỗi giữ dạng #hex DER như RFC 4514.
    private static IEnumerable<(string Oid, string Value, bool IsHex)> Attributes(X500RelativeDistinguishedName rdn)
    {
        var set = new AsnReader(rdn.RawData, AsnEncodingRules.DER).ReadSetOf(skipSortOrderValidation: true);
        while (set.HasData)
        {
            var pair = set.ReadSequence();
            var oid = pair.ReadObjectIdentifier();
            var raw = pair.ReadEncodedValue();
            var text = DecodeString(raw.Span);
            yield return text is null ? (oid, HexValue(raw), true) : (oid, text, false);
        }
    }

    private static string HexValue(ReadOnlyMemory<byte> raw) => "#" + Convert.ToHexStringLower(raw.Span);

    private static string? TypeOid(string type)
    {
        if (type.StartsWith("OID.", StringComparison.OrdinalIgnoreCase))
        {
            type = type[4..];
        }

        if (Oids.TryGetValue(type, out var oid))
        {
            return oid;
        }

        return type.Length > 0 && char.IsAsciiDigit(type[0]) && type.All(c => char.IsAsciiDigit(c) || c == '.') ? type : null;
    }

    // Giá trị RFC 4514 (thoát bằng \, \XX, hoặc #hex của DER) hoặc dạng nháy kép của .NET; dừng ở , ; + không thoát.
    private static string? ReadValue(string s, ref int i)
    {
        if (i < s.Length && s[i] == '#')
        {
            var start = ++i;
            while (i < s.Length && Uri.IsHexDigit(s[i]))
            {
                i++;
            }

            try
            {
                var der = Convert.FromHexString(s[start..i]);
                return DecodeString(der) ?? "#" + Convert.ToHexStringLower(der);
            }
            catch (FormatException)
            {
                return null;
            }
        }

        if (i < s.Length && s[i] == '"')
        {
            var quoted = new StringBuilder();
            i++;
            while (i < s.Length)
            {
                if (s[i] == '"' && i + 1 < s.Length && s[i + 1] == '"')
                {
                    quoted.Append('"');
                    i += 2;
                }
                else if (s[i] == '"')
                {
                    i++;
                    while (i < s.Length && s[i] == ' ')
                    {
                        i++;
                    }

                    return quoted.ToString();
                }
                else
                {
                    quoted.Append(s[i++]);
                }
            }

            return null;
        }

        var bytes = new List<byte>();
        while (i < s.Length && s[i] is not (',' or ';' or '+'))
        {
            if (s[i] == '\\')
            {
                if (i + 2 < s.Length && Uri.IsHexDigit(s[i + 1]) && Uri.IsHexDigit(s[i + 2]))
                {
                    bytes.Add(byte.Parse(s.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                    i += 3;
                    continue;
                }

                if (i + 1 >= s.Length)
                {
                    return null;
                }

                i++;
            }

            var end = char.IsHighSurrogate(s[i]) && i + 1 < s.Length ? i + 2 : i + 1;
            bytes.AddRange(Encoding.UTF8.GetBytes(s[i..end]));
            i = end;
        }

        return Encoding.UTF8.GetString([.. bytes]);
    }

    private static string? DecodeString(ReadOnlySpan<byte> der)
    {
        try
        {
            var tag = Asn1Tag.Decode(der, out _);
            return tag.TagClass == TagClass.Universal && Enum.IsDefined((UniversalTagNumber)tag.TagValue)
                ? AsnDecoder.ReadCharacterString(der, AsnEncodingRules.BER, (UniversalTagNumber)tag.TagValue, out _)
                : null;
        }
        catch (Exception ex) when (ex is AsnContentException or ArgumentException)
        {
            return null;
        }
    }

    private static string Normalize(string value) =>
        string.Join(' ', value.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)).Normalize(NormalizationForm.FormC).ToUpperInvariant();

    private static string Escape(string value)
    {
        var builder = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            var special = c is ',' or '+' or '"' or '\\' or '<' or '>' or ';'
                || (i == 0 && c is '#' or ' ')
                || (i == value.Length - 1 && c == ' ');
            if (special)
            {
                builder.Append('\\');
            }

            builder.Append(c);
        }

        return builder.ToString();
    }
}
