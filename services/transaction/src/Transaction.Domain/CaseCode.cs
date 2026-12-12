using System.Globalization;
using System.Text.RegularExpressions;

namespace Transaction.Domain;

/// <summary>
/// Mã hồ sơ CT-NK-025-148 (chương 03 mục 2.2): tiền tố tỉnh (system_setting.case_code_province_prefix), mã viết tắt
/// phường xã (admin_unit.short_code), số tờ bản đồ đệm 3 chữ số, số thứ tự 3 chữ số (tràn thì 4).
/// </summary>
public static partial class CaseCode
{
    /// <summary>Đúng biểu thức của chk_case_code_format.</summary>
    public static bool IsValid(string? code) => code is not null && Pattern().IsMatch(code);

    /// <summary>Dựng mã; thành phần sai dạng thì ném <see cref="ArgumentException"/>.</summary>
    public static string Format(string provincePrefix, string unitShortCode, string mapSheetNo, int sequence)
    {
        if (!TwoLetters().IsMatch(provincePrefix ?? string.Empty))
        {
            throw new ArgumentException("Tiền tố tỉnh phải là 2 chữ cái in hoa.", nameof(provincePrefix));
        }

        if (!TwoLetters().IsMatch(unitShortCode ?? string.Empty))
        {
            throw new ArgumentException("Mã viết tắt phường, xã phải là 2 chữ cái in hoa.", nameof(unitShortCode));
        }

        // CẦN CHỐT: T2.6-MAP-SHEET-FORMAT — số tờ bản đồ không phải số hoặc quá 3 chữ số thì chưa có quy tắc đánh mã.
        if (!int.TryParse(mapSheetNo, NumberStyles.None, CultureInfo.InvariantCulture, out var sheet) || sheet > 999)
        {
            throw new ArgumentException("Số tờ bản đồ phải là số tối đa 3 chữ số.", nameof(mapSheetNo));
        }

        if (sequence is < 1 or > 9999)
        {
            throw new ArgumentOutOfRangeException(nameof(sequence), "Số thứ tự hồ sơ ngoài khoảng 1..9999.");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{provincePrefix}-{unitShortCode}-{sheet:000}-{sequence:000}");
    }

    [GeneratedRegex("^[A-Z]{2}-[A-Z]{2}-[0-9]{3}-[0-9]{3,4}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    [GeneratedRegex("^[A-Z]{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex TwoLetters();
}
