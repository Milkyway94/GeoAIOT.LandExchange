namespace Gddd.Time.Tests;

public sealed class VietnamTimeTests
{
    [Fact]
    public void ToDisplay_converts_utc_to_plus_seven()
    {
        var utc = new DateTimeOffset(2026, 12, 8, 7, 32, 8, TimeSpan.Zero);

        var display = VietnamTime.ToDisplay(utc);

        Assert.Equal(TimeSpan.FromHours(7), display.Offset);
        Assert.Equal(utc, display);
        Assert.Equal("2026-12-08T14:32:08+07:00", VietnamTime.ToDisplayRfc3339(utc));
    }

    [Fact]
    public void ToUtcRfc3339_matches_event_timestamp_pattern()
    {
        var value = new DateTimeOffset(2026, 12, 8, 14, 32, 8, 123, TimeSpan.FromHours(7));

        var text = VietnamTime.ToUtcRfc3339(value);

        Assert.Equal("2026-12-08T07:32:08.123000Z", text);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,6})?(Z|[+-]\d{2}:\d{2})$", text);
    }

    [Fact]
    public void ToStorage_returns_zero_offset_for_timestamptz()
    {
        var local = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(7));

        Assert.Equal(TimeSpan.Zero, VietnamTime.ToStorage(local).Offset);
    }

    [Fact]
    public void TruncateToMicroseconds_drops_sub_microsecond_ticks()
    {
        var value = new DateTimeOffset(638_000_000_000_000_007, TimeSpan.Zero);

        Assert.Equal(0, VietnamTime.TruncateToMicroseconds(value).Ticks % 10);
    }
}

public sealed class MoneyVndTests
{
    [Fact]
    public void FromDong_rejects_negative_and_overflow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MoneyVnd.FromDong(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => MoneyVnd.FromDong(MoneyVnd.MaxDong + 1));
        Assert.Equal(MoneyVnd.MaxDong, MoneyVnd.FromDong(MoneyVnd.MaxDong).Dong);
    }

    [Fact]
    public void FromNumeric_rejects_fraction()
    {
        Assert.Throws<ArgumentException>(() => MoneyVnd.FromNumeric(1.5m));
        Assert.Equal(1_500_000_000L, MoneyVnd.FromNumeric(1_500_000_000m).Dong);
    }

    [Fact]
    public void Arithmetic_is_integer_and_signed_difference_allowed()
    {
        var a = MoneyVnd.FromDong(100);
        var b = MoneyVnd.FromDong(250);

        Assert.Equal(350, (a + b).Dong);
        Assert.Equal(-150, (a - b).Dong);
        Assert.True(a < b);
        Assert.Equal("350", (a + b).ToString());
    }
}

public sealed class AreaM2Tests
{
    [Fact]
    public void FromSquareMetres_keeps_two_decimals()
    {
        Assert.Equal("120.50", AreaM2.FromSquareMetres(120.5m).ToString());
        Assert.Equal("100.00", AreaM2.FromSquareMetres(100m).ToString());
    }

    [Fact]
    public void FromSquareMetres_rejects_more_than_two_decimals_and_negative()
    {
        Assert.Throws<ArgumentException>(() => AreaM2.FromSquareMetres(1.234m));
        Assert.Throws<ArgumentOutOfRangeException>(() => AreaM2.FromSquareMetres(-1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => AreaM2.FromSquareMetres(AreaM2.MaxValue + 0.01m));
    }
}
