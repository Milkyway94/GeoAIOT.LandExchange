using System.Text;

namespace LandParcel.Application;

/// <summary>
/// Bỏ dấu tiếng Việt và chữ hoa để so khớp tên phường, xã (người dân hay gõ không dấu). Bảng tra cố định
/// thay cho string.Normalize vì service chạy InvariantGlobalization.
/// </summary>
public static class TextFolding
{
    private static readonly Dictionary<char, char> Map = Build();

    /// <summary>Chuỗi đã bỏ dấu, chữ thường, gộp khoảng trắng.</summary>
    public static string Fold(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        var space = false;
        foreach (var raw in text.Trim().ToLowerInvariant())
        {
            if (char.IsWhiteSpace(raw))
            {
                if (!space)
                {
                    builder.Append(' ');
                }

                space = true;
                continue;
            }

            space = false;
            builder.Append(Map.TryGetValue(raw, out var plain) ? plain : raw);
        }

        return builder.ToString();
    }

    private static Dictionary<char, char> Build()
    {
        var groups = new (char Plain, string Accented)[]
        {
            ('a', "àáảãạăằắẳẵặâầấẩẫậ"),
            ('e', "èéẻẽẹêềếểễệ"),
            ('i', "ìíỉĩị"),
            ('o', "òóỏõọôồốổỗộơờớởỡợ"),
            ('u', "ùúủũụưừứửữự"),
            ('y', "ỳýỷỹỵ"),
            ('d', "đ"),
        };
        var map = new Dictionary<char, char>();
        foreach (var (plain, accented) in groups)
        {
            foreach (var c in accented)
            {
                map[c] = plain;
            }
        }

        return map;
    }
}
