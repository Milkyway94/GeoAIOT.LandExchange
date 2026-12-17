namespace Transaction.Domain;

/// <summary>
/// Thời điểm ghi của một dòng trong chuỗi có thứ tự (task T4.23, T4.24): lịch sử cấu hình theo khoá, lịch sử trạng thái hồ sơ
/// theo hồ sơ, lần nộp theo đơn nộp, văn bản trả lời theo khiếu nại. Các truy vấn "dòng mới nhất" của những chuỗi này sắp theo
/// cột thời điểm, nên thứ tự đó phải là thứ tự ghi; nhưng đồng hồ treo tường có thể lùi giữa hai lần ghi (đồng bộ NTP bước lùi).
/// Lấy giờ hiện tại làm tròn xuống micro giây (độ chính xác timestamptz); nếu không sau dòng mới nhất của chuỗi thì lấy dòng đó
/// cộng một micro giây. Thời điểm tăng ngặt trong chuỗi, không trùng nhau nên không phụ thuộc khoá phụ id.
/// </summary>
public static class WriteOrderClock
{
    private const long TicksPerMicrosecond = TimeSpan.TicksPerMillisecond / 1000;

    /// <summary>Thời điểm ghi của dòng kế tiếp trong chuỗi.</summary>
    /// <param name="now">Giờ hiện tại của TimeProvider.</param>
    /// <param name="latest">Thời điểm của dòng mới nhất trong chuỗi; null nếu chuỗi chưa có dòng nào.</param>
    public static DateTimeOffset Next(DateTimeOffset now, DateTimeOffset? latest)
    {
        var at = TruncateToMicroseconds(now.ToUniversalTime());
        if (latest is not { } last)
        {
            return at;
        }

        var floor = TruncateToMicroseconds(last.ToUniversalTime()).AddTicks(TicksPerMicrosecond);
        return at >= floor ? at : floor;
    }

    /// <summary>Thời điểm muộn hơn trong hai giá trị (bỏ qua null), ví dụ dòng đã lưu và dòng mới thêm chưa lưu.</summary>
    public static DateTimeOffset? Max(DateTimeOffset? a, DateTimeOffset? b) => (a, b) switch
    {
        (null, _) => b,
        (_, null) => a,
        _ => a.Value >= b.Value ? a : b,
    };

    /// <summary>Thời điểm muộn nhất trong dãy (bỏ qua null); dãy rỗng thì null.</summary>
    public static DateTimeOffset? Max(IEnumerable<DateTimeOffset?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        DateTimeOffset? result = null;
        foreach (var v in values)
        {
            result = Max(result, v);
        }

        return result;
    }

    private static DateTimeOffset TruncateToMicroseconds(DateTimeOffset value) =>
        value.AddTicks(-(value.Ticks % TicksPerMicrosecond));
}
