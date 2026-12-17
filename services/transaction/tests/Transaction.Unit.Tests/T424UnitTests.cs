using Transaction.Domain;

namespace Transaction.Unit.Tests;

/// <summary>
/// Task T4.24: thời điểm ghi của chuỗi có thứ tự (lịch sử trạng thái hồ sơ, lần nộp, văn bản trả lời) tăng ngặt theo thứ tự
/// ghi dù đồng hồ treo tường lùi; dòng chưa lưu trong cùng lệnh cũng tính.
/// </summary>
public sealed class T424UnitTests
{
    private static readonly DateTimeOffset Latest = new(2026, 12, 15, 13, 17, 25, 68, TimeSpan.Zero);

    [Fact]
    public void Next_RepeatedWritesWhileClockStepsBack_StrictlyIncreasing()
    {
        DateTimeOffset? last = null;
        var written = new List<DateTimeOffset>();
        var now = Latest;
        for (var i = 0; i < 6; i++)
        {
            var at = WriteOrderClock.Next(now, last);
            written.Add(at);
            last = at;
            now = now.AddSeconds(-2).AddTicks(1234);
        }

        Assert.Equal(written.Order(), written);
        Assert.Equal(written.Count, written.Distinct().Count());
        Assert.All(written, t => Assert.Equal(0, t.Ticks % 10));
    }

    [Fact]
    public void Next_ObservedFailure_CompletionAfterDecision()
    {
        // Số liệu của lần hỏng thật: dòng approve ghi trước mang 13:17:25.068747Z, đồng hồ lùi khi ghi dòng complete.
        var decision = DateTimeOffset.Parse("2026-12-15T13:17:25.068747Z", System.Globalization.CultureInfo.InvariantCulture);
        var wall = DateTimeOffset.Parse("2026-12-15T13:17:24.982216Z", System.Globalization.CultureInfo.InvariantCulture);
        var completed = WriteOrderClock.Next(wall, decision);
        Assert.True(decision < completed);
        Assert.Equal(decision.AddTicks(10), completed);
    }

    [Fact]
    public void Max_IgnoresNullsAndPicksLatestInstant()
    {
        Assert.Null(WriteOrderClock.Max(null, null));
        Assert.Equal(Latest, WriteOrderClock.Max(Latest, null));
        Assert.Equal(Latest, WriteOrderClock.Max(null, Latest));
        Assert.Equal(Latest, WriteOrderClock.Max(Latest.AddSeconds(-1), Latest.ToOffset(TimeSpan.FromHours(7))));
        Assert.Null(WriteOrderClock.Max([]));
        Assert.Equal(Latest, WriteOrderClock.Max([Latest.AddSeconds(-3), null, Latest, Latest.AddSeconds(-1)]));
    }

    [Fact]
    public void SettingRules_NextHistoryTime_DelegatesToSharedClock()
    {
        var now = Latest.AddSeconds(-2);
        Assert.Equal(WriteOrderClock.Next(now, Latest), SettingRules.NextHistoryTime(now, Latest));
    }
}
