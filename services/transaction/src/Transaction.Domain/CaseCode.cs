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

    /// <summary>Số tờ lớn nhất đánh được vào nhóm thứ 3 (3 chữ số).</summary>
    public const int MaxSheetGroup = 999;

    /// <summary>
    /// Nhóm thứ 3 đã chuẩn hoá từ land_parcel.map_sheet_no (docs/03 mục 2.2, docs/04 QT-C4a, task T2.C10): bỏ khoảng trắng hai
    /// đầu; phần còn lại chỉ gồm chữ số ASCII, giá trị 1–999 (số 0 đứng đầu được); đệm 0 thành đúng 3 chữ số. Đây cũng là khoá
    /// map_sheet_no của case_code_sequence (chk_case_seq_sheet_group), để '25' và '025' dùng chung một dãy số.
    /// CẦN CHỐT: CC-190 — số tờ có chữ, hậu tố hoặc lớn hơn 999 (ví dụ '42a', 'GL01', '1024') chưa có quy tắc đánh mã: trả
    /// false, bên gọi trả 422 PARCEL_NOT_TRADABLE (case_code_map_sheet_unsupported).
    /// </summary>
    public static bool TryNormalizeSheetGroup(string? mapSheetNo, out string group)
    {
        group = string.Empty;
        var value = mapSheetNo?.Trim();
        if (string.IsNullOrEmpty(value) || !value.All(char.IsAsciiDigit))
        {
            return false;
        }

        var significant = value.TrimStart('0');
        if (significant.Length is 0 or > 3)
        {
            return false;
        }

        var sheet = int.Parse(significant, NumberStyles.None, CultureInfo.InvariantCulture);
        if (sheet is < 1 or > MaxSheetGroup)
        {
            return false;
        }

        group = sheet.ToString("000", CultureInfo.InvariantCulture);
        return true;
    }

    /// <summary>Mã viết tắt phường, xã dùng được cho nhóm thứ 2 (đúng 2 chữ cái in hoa, chk_case_code_format).</summary>
    public static bool IsUnitShortCode(string? shortCode) => shortCode is not null && TwoLetters().IsMatch(shortCode);

    /// <summary>Dựng mã; thành phần sai dạng thì ném <see cref="ArgumentException"/> (bên gọi kiểm trước, QT-C4a).</summary>
    public static string Format(string provincePrefix, string unitShortCode, string mapSheetNo, int sequence)
    {
        if (!TwoLetters().IsMatch(provincePrefix ?? string.Empty))
        {
            throw new ArgumentException("Tiền tố tỉnh phải là 2 chữ cái in hoa.", nameof(provincePrefix));
        }

        if (!IsUnitShortCode(unitShortCode))
        {
            throw new ArgumentException("Mã viết tắt phường, xã phải là 2 chữ cái in hoa.", nameof(unitShortCode));
        }

        if (!TryNormalizeSheetGroup(mapSheetNo, out var group))
        {
            throw new ArgumentException("Số tờ bản đồ phải chỉ gồm chữ số, giá trị 1–999.", nameof(mapSheetNo));
        }

        if (sequence is < 1 or > 9999)
        {
            throw new ArgumentOutOfRangeException(nameof(sequence), "Số thứ tự hồ sơ ngoài khoảng 1..9999.");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{provincePrefix}-{unitShortCode}-{group}-{sequence:000}");
    }

    [GeneratedRegex("^[A-Z]{2}-[A-Z]{2}-[0-9]{3}-[0-9]{3,4}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    [GeneratedRegex("^[A-Z]{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex TwoLetters();
}
