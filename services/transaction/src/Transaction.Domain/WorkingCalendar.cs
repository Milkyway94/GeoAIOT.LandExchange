using System.Globalization;
using System.Text.RegularExpressions;

namespace Transaction.Domain;

/// <summary>
/// Lịch ngày làm việc (system_setting.working_calendar, BR-050): ngày cuối tuần theo ISO (6 = thứ Bảy, 7 = Chủ nhật)
/// và danh sách ngày nghỉ lễ. Mọi phép tính theo giờ Việt Nam.
/// </summary>
public sealed partial record WorkingCalendar(IReadOnlySet<int> WeekendIsoDays, IReadOnlySet<DateOnly> Holidays)
{
    /// <summary>Mặc định của db/transaction (thứ Bảy, Chủ nhật; chưa nạp ngày lễ).</summary>
    public static WorkingCalendar Default { get; } = new(new HashSet<int> { 6, 7 }, new HashSet<DateOnly>());

    /// <summary>Là ngày làm việc.</summary>
    public bool IsWorkingDay(DateOnly day)
    {
        var iso = day.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)day.DayOfWeek;
        return !WeekendIsoDays.Contains(iso) && !Holidays.Contains(day);
    }

    /// <summary>Ngày làm việc thứ <paramref name="days"/> sau <paramref name="start"/> (không tính ngày bắt đầu).</summary>
    public DateOnly AddWorkingDays(DateOnly start, int days)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(days);
        var day = start;
        var added = 0;
        while (added < days)
        {
            day = day.AddDays(1);
            if (IsWorkingDay(day))
            {
                added++;
            }
        }

        return day;
    }

    /// <summary>Số ngày làm việc đã qua từ <paramref name="from"/> tới <paramref name="to"/> (không tính ngày đầu).</summary>
    public int WorkingDaysBetween(DateOnly from, DateOnly to)
    {
        var count = 0;
        for (var d = from.AddDays(1); d <= to; d = d.AddDays(1))
        {
            if (IsWorkingDay(d))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Hạn của bước: cuối ngày làm việc thứ N sau ngày vào bước, giờ Việt Nam.
    /// CẦN CHỐT: BR-051 — khung giờ làm việc chính thức; giờ kết thúc ngày là tham số (mặc định 17:00 theo ví dụ ở docs/04).
    /// </summary>
    public DateTimeOffset DueAt(DateTimeOffset enteredAt, int workingDays, TimeOnly endOfDay, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = TimeZoneInfo.ConvertTime(enteredAt, zone);
        var dueDay = AddWorkingDays(DateOnly.FromDateTime(local.DateTime), workingDays);
        var dueLocal = dueDay.ToDateTime(endOfDay, DateTimeKind.Unspecified);
        return new DateTimeOffset(dueLocal, zone.GetUtcOffset(dueLocal));
    }

    /// <summary>Đọc giá trị jsonb {"weekend":[6,7],"holidays":["2027-01-01"]}; sai dạng thì dùng mặc định.</summary>
    public static WorkingCalendar Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Default;
        }

        var weekend = WeekendPattern().Match(json) is { Success: true } w
            ? DigitPattern().Matches(w.Groups[1].Value).Select(m => int.Parse(m.Value, CultureInfo.InvariantCulture)).ToHashSet()
            : [6, 7];
        var holidays = DatePattern().Matches(json)
            .Select(m => DateOnly.ParseExact(m.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture))
            .ToHashSet();
        return new WorkingCalendar(weekend, holidays);
    }

    [GeneratedRegex("\"weekend\"\\s*:\\s*\\[([^\\]]*)\\]", RegexOptions.CultureInvariant)]
    private static partial Regex WeekendPattern();

    [GeneratedRegex("[1-7]", RegexOptions.CultureInvariant)]
    private static partial Regex DigitPattern();

    [GeneratedRegex("\\d{4}-\\d{2}-\\d{2}", RegexOptions.CultureInvariant)]
    private static partial Regex DatePattern();
}
