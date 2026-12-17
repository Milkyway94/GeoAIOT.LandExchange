using System.Text;

namespace Gddd.DataMasking;

/// <summary>
/// Mẫu che số định danh duy nhất của docs/09 mục 9.4 ("Một mẫu che số định danh cho mọi nơi", "Hàm che dùng chung"):
/// giữ <see cref="NationalIdHead"/> chữ số đầu và <see cref="NationalIdTail"/> chữ số cuối, mỗi ký tự ở giữa thay bằng
/// đúng một <see cref="MaskChar"/>, độ dài bằng độ dài số gốc (ví dụ 0920•••••417); số không quá
/// <see cref="NationalIdHead"/> + <see cref="NationalIdTail"/> chữ số thì che toàn bộ. Mã số thuế tổ chức che cùng cách.
/// Cùng kết quả với libs/go/masking: hai bên kiểm trên libs/testdata/masking/national_id.json.
/// </summary>
public static class Masking
{
    /// <summary>
    /// Ký tự che (U+2022). CẦN CHỐT: CC-222 — ký tự này trong nội dung chuyển khoản qua ngân hàng, Kho bạc; chưa có trả
    /// lời thì giữ "•" (docs/09 mục 9.4).
    /// </summary>
    public const char MaskChar = '•';

    /// <summary>
    /// Số chữ số đầu giữ lại. CẦN CHỐT: CC-222 và mục [CẦN CHỐT] mẫu che ở docs/09 mục 9.4 (Sở Nông nghiệp và Môi trường
    /// xác nhận số chữ số hiển thị). Tham số dùng chung: phải bằng head trong libs/testdata/masking/national_id.json và
    /// hằng của libs/go/masking.
    /// </summary>
    public const int NationalIdHead = 4;

    /// <summary>Số chữ số cuối giữ lại. CẦN CHỐT: CC-222, như <see cref="NationalIdHead"/>.</summary>
    public const int NationalIdTail = 3;

    /// <summary>Che số định danh (hoặc mã số thuế) theo mẫu chung, ví dụ 092012345417 thành 0920•••••417.</summary>
    /// <exception cref="ArgumentException">Giá trị rỗng hoặc toàn khoảng trắng.</exception>
    public static string NationalId(string value) => NationalId(value, NationalIdHead, NationalIdTail);

    /// <summary>Che với số ký tự đầu, cuối cho trước (service đọc tham số từ cấu hình).</summary>
    /// <exception cref="ArgumentException">Giá trị rỗng hoặc toàn khoảng trắng.</exception>
    /// <exception cref="ArgumentOutOfRangeException">head hoặc tail âm.</exception>
    public static string NationalId(string value, int head, int tail)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        ArgumentOutOfRangeException.ThrowIfNegative(head);
        ArgumentOutOfRangeException.ThrowIfNegative(tail);
        var trimmed = value.Trim();
        if (trimmed.Length <= head + tail)
        {
            return new string(MaskChar, trimmed.Length);
        }

        return new StringBuilder(trimmed.Length)
            .Append(trimmed, 0, head)
            .Append(MaskChar, trimmed.Length - head - tail)
            .Append(trimmed, trimmed.Length - tail, tail)
            .ToString();
    }

    /// <summary>
    /// Đưa số định danh đã che từ nguồn khác (service khác, dữ liệu cũ) về đúng mẫu chung: bỏ khoảng trắng và dấu chấm chen
    /// giữa, giữ chữ số đầu, cuối, mỗi ký tự ở giữa thành đúng một <see cref="MaskChar"/>. Chuỗi toàn chữ số (chưa che) thì
    /// che theo mẫu. Không đọc được chữ số đầu, cuối, hoặc phần giữa còn chữ số, thì null: bên gọi không tự che lại theo
    /// cách khác.
    /// </summary>
    public static string? NormalizeMaskedNationalId(string? masked)
    {
        if (string.IsNullOrWhiteSpace(masked))
        {
            return null;
        }

        var compact = new StringBuilder(masked.Length);
        foreach (var ch in masked)
        {
            if (!char.IsWhiteSpace(ch) && ch != '.')
            {
                compact.Append(ch);
            }
        }

        var text = compact.ToString();
        if (text.Length <= NationalIdHead + NationalIdTail)
        {
            return null;
        }

        if (text.All(char.IsAsciiDigit))
        {
            return NationalId(text);
        }

        var headPart = text[..NationalIdHead];
        var tailPart = text[^NationalIdTail..];
        var middle = text[NationalIdHead..^NationalIdTail];
        if (!headPart.All(char.IsAsciiDigit) || !tailPart.All(char.IsAsciiDigit) || middle.Any(char.IsAsciiDigit))
        {
            return null;
        }

        return headPart + new string(MaskChar, middle.Length) + tailPart;
    }
}
