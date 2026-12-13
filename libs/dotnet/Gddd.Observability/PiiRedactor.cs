using System.Text.RegularExpressions;

namespace Gddd.Observability;

/// <summary>
/// Che dữ liệu cá nhân trong chuỗi trước khi ghi nhật ký kỹ thuật (docs/09 mục 9.11: che trước khi
/// ghi, không ghi rồi che khi hiển thị): số định danh cá nhân (CCCD 12 chữ số), số điện thoại Việt Nam,
/// địa chỉ email. Che theo mẫu nên có thể che cả số không phải dữ liệu cá nhân (ví dụ một số tiền 12
/// chữ số); đánh đổi này là chủ ý: thà che thừa còn hơn lọt.
/// </summary>
public static partial class PiiRedactor
{
    /// <summary>Chuỗi thay cho số định danh cá nhân.</summary>
    public const string NationalIdMask = "[da-che:cccd]";

    /// <summary>Chuỗi thay cho số điện thoại.</summary>
    public const string PhoneMask = "[da-che:sdt]";

    /// <summary>Chuỗi thay cho email.</summary>
    public const string EmailMask = "[da-che:email]";

    /// <summary>Chuỗi thay cho token dạng JWT.</summary>
    public const string TokenMask = "[da-che:token]";

    /// <summary>Chuỗi thay cho toàn bộ giá trị của thuộc tính có tên nhạy cảm.</summary>
    public const string ValueMask = "[da-che]";

    // Tên thuộc tính nhật ký mà giá trị luôn bị che toàn bộ, bất kể nội dung.
    private static readonly string[] SensitiveKeyFragments =
    [
        "national_id", "nationalid", "cccd", "cmnd", "citizen_id_number", "identity_number",
        "phone", "mobile", "sdt", "email", "full_name", "fullname", "date_of_birth", "dob",
        "password", "secret", "token", "authorization", "cookie",
    ];

    /// <summary>Che các mẫu dữ liệu cá nhân trong một chuỗi.</summary>
    public static string Redact(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value ?? string.Empty;
        }

        var result = JwtPattern().Replace(value, TokenMask);
        result = EmailPattern().Replace(result, EmailMask);
        result = NationalIdPattern().Replace(result, NationalIdMask);
        result = PhonePattern().Replace(result, PhoneMask);
        return result;
    }

    /// <summary>Tên thuộc tính có thuộc nhóm luôn che toàn bộ giá trị không.</summary>
    public static bool IsSensitiveKey(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        foreach (var fragment in SensitiveKeyFragments)
        {
            if (key.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Che một cặp thuộc tính nhật ký: tên nhạy cảm thì che toàn bộ, chuỗi thì che theo mẫu.</summary>
    public static object? RedactAttribute(string key, object? value) => value switch
    {
        null => null,
        _ when IsSensitiveKey(key) => ValueMask,
        string s => Redact(s),
        long or int or decimal when NationalIdPattern().IsMatch(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!) => NationalIdMask,
        _ => value is IFormattable or bool ? value : Redact(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)),
    };

    // JWT (ba đoạn base64url, đoạn đầu là header JSON "eyJ"): access_token, id_token lọt vào câu nhật ký.
    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]*", RegexOptions.CultureInvariant)]
    private static partial Regex JwtPattern();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex EmailPattern();

    // 12 chữ số (Căn cước, số định danh cá nhân); cho phép một khoảng trắng hoặc dấu chấm giữa các
    // nhóm 3 chữ số như cách người dùng hay gõ. Không khớp khi dính chữ, số hay gạch nối (đoạn cuối UUID).
    [GeneratedRegex(@"(?<![0-9A-Za-z-])\d{3}[ .]?\d{3}[ .]?\d{3}[ .]?\d{3}(?![0-9A-Za-z])", RegexOptions.CultureInvariant)]
    private static partial Regex NationalIdPattern();

    // Số di động Việt Nam: 0 hoặc +84/84, rồi đầu số 3, 5, 7, 8, 9 và 8 chữ số; cho phép dấu cách,
    // chấm, gạch giữa các nhóm.
    [GeneratedRegex(@"(?<![0-9A-Za-z+-])(?:\+?84|0)[ .-]?[35789](?:[ .-]?\d){8}(?![0-9A-Za-z])", RegexOptions.CultureInvariant)]
    private static partial Regex PhonePattern();
}
