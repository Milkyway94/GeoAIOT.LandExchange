using Transaction.Domain;

namespace Transaction.Unit.Tests;

/// <summary>
/// Task T4.23: created_at của system_setting_history tăng ngặt theo khoá dù đồng hồ treo tường lùi hoặc hai lần ghi rơi vào
/// cùng một micro giây (độ chính xác timestamptz).
/// </summary>
public sealed class T423UnitTests
{
    private static readonly DateTimeOffset Latest = new(2026, 12, 15, 3, 0, 0, TimeSpan.Zero);

    [Fact]
    public void NextHistoryTime_NoHistory_IsNowTruncatedToMicroseconds()
    {
        var now = Latest.AddTicks(7);
        Assert.Equal(Latest, SettingRules.NextHistoryTime(now, null));
    }

    [Fact]
    public void NextHistoryTime_ClockMovedForward_IsNow()
    {
        var now = Latest.AddMilliseconds(5);
        Assert.Equal(now, SettingRules.NextHistoryTime(now, Latest));
    }

    [Fact]
    public void NextHistoryTime_ClockSteppedBack_IsOneMicrosecondAfterLatest()
    {
        var now = Latest.AddSeconds(-2);
        Assert.Equal(Latest.AddTicks(10), SettingRules.NextHistoryTime(now, Latest));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(9)]
    public void NextHistoryTime_SameMicrosecond_NeverTies(int extraTicks)
    {
        var next = SettingRules.NextHistoryTime(Latest.AddTicks(extraTicks), Latest);
        Assert.Equal(Latest.AddTicks(10), next);
        Assert.True(next > Latest);
    }

    [Fact]
    public void NextHistoryTime_ComparesInstantsAcrossOffsets()
    {
        var latestLocal = Latest.ToOffset(TimeSpan.FromHours(7));
        var next = SettingRules.NextHistoryTime(Latest.AddSeconds(-1), latestLocal);
        Assert.Equal(TimeSpan.Zero, next.Offset);
        Assert.Equal(Latest.AddTicks(10), next);
    }
}
