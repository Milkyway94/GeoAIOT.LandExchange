using System.Globalization;

namespace Gddd.Time;

/// <summary>
/// Quy ước thời gian của sàn (CLAUDE.md, mục "Quy ước mã nguồn"): mọi mốc thời gian lưu kèm múi giờ
/// (timestamptz, lưu ở UTC); giờ hiển thị là Asia/Ho_Chi_Minh.
/// </summary>
public static class VietnamTime
{
    /// <summary>Mã múi giờ IANA dùng khi hiển thị.</summary>
    public const string TimeZoneId = "Asia/Ho_Chi_Minh";

    // Asia/Ho_Chi_Minh cố định UTC+07:00, không có giờ mùa hè. Ảnh container tối giản có thể
    // thiếu tzdata; khi đó dùng múi giờ dựng sẵn cùng độ lệch thay vì ném lỗi lúc chạy.
    private static readonly TimeSpan FixedOffset = TimeSpan.FromHours(7);

    /// <summary>Múi giờ hiển thị.</summary>
    public static TimeZoneInfo Zone { get; } = ResolveZone();

    private static TimeZoneInfo ResolveZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.CreateCustomTimeZone(TimeZoneId, FixedOffset, TimeZoneId, TimeZoneId);
        }
        catch (InvalidTimeZoneException)
        {
            return TimeZoneInfo.CreateCustomTimeZone(TimeZoneId, FixedOffset, TimeZoneId, TimeZoneId);
        }
    }

    /// <summary>Chuẩn hoá một mốc thời gian để lưu vào cột timestamptz (Npgsql đòi độ lệch 0).</summary>
    public static DateTimeOffset ToStorage(DateTimeOffset value) => value.ToUniversalTime();

    /// <summary>Đổi một mốc thời gian sang giờ hiển thị Asia/Ho_Chi_Minh, giữ nguyên thời điểm.</summary>
    public static DateTimeOffset ToDisplay(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, Zone);

    /// <summary>
    /// Chuỗi RFC 3339 theo giờ hiển thị, ví dụ <c>2026-12-08T14:32:08+07:00</c> như mẫu ở
    /// docs/04 mục 1.4. Phần lẻ giây chỉ ghi khi khác 0.
    /// </summary>
    public static string ToDisplayRfc3339(DateTimeOffset value)
    {
        var local = ToDisplay(value);
        var format = local.Ticks % TimeSpan.TicksPerSecond == 0
            ? "yyyy-MM-dd'T'HH:mm:sszzz"
            : "yyyy-MM-dd'T'HH:mm:ss.ffffffzzz";
        return local.ToString(format, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Chuỗi RFC 3339 ở UTC với 6 chữ số lẻ giây (độ chính xác của timestamptz), dùng cho vỏ sự kiện
    /// (contracts/events/common/types.v1.schema.json, kiểu timestamp).
    /// </summary>
    public static string ToUtcRfc3339(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture);

    /// <summary>Cắt mốc thời gian về độ chính xác micro giây của PostgreSQL timestamptz.</summary>
    public static DateTimeOffset TruncateToMicroseconds(DateTimeOffset value) =>
        new(value.Ticks - (value.Ticks % 10), value.Offset);
}
