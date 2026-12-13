using Gddd.Errors;
using Identity.Application;
using Microsoft.Extensions.Logging.Abstractions;

namespace Identity.Unit.Tests;

/// <summary>
/// Đệm access_review_months đọc qua SettingService (task T2.C5): có đệm, làm mới khi hết hạn hoặc nhận setting.changed,
/// không gọi được thì dùng giá trị đệm gần nhất, chưa có thì báo lỗi rõ. Nguồn là bản giả (transaction-service chưa
/// hiện thực RPC này).
/// </summary>
public sealed class SystemSettingsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReadsThroughCache_UntilExpiry()
    {
        var (settings, source, clock) = Create();
        source.Values[SettingKeys.AccessReviewMonths] = "6";

        Assert.Equal(6, await settings.AccessReviewMonthsAsync(Ct));
        source.Values[SettingKeys.AccessReviewMonths] = "4";
        Assert.Equal(6, await settings.AccessReviewMonthsAsync(Ct));
        Assert.Equal(1, source.Calls);

        clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal(4, await settings.AccessReviewMonthsAsync(Ct));
        Assert.Equal(2, source.Calls);
    }

    [Fact]
    public async Task SettingChanged_ForcesRefresh()
    {
        var (settings, source, _) = Create();
        source.Values[SettingKeys.AccessReviewMonths] = "6";
        Assert.Equal(6, await settings.AccessReviewMonthsAsync(Ct));

        source.Values[SettingKeys.AccessReviewMonths] = "3";
        settings.OnSettingChanged(SettingKeys.AccessReviewMonths, "3");
        Assert.Equal(3, await settings.AccessReviewMonthsAsync(Ct));
        Assert.Equal(2, source.Calls);

        // Khoá khác không làm mới.
        settings.OnSettingChanged("reminder_before_hours", "12");
        Assert.Equal(3, await settings.AccessReviewMonthsAsync(Ct));
        Assert.Equal(2, source.Calls);
    }

    [Fact]
    public async Task SourceDown_UsesLatestCachedValue_IncludingEventValue()
    {
        var (settings, source, clock) = Create();
        source.Values[SettingKeys.AccessReviewMonths] = "6";
        Assert.Equal(6, await settings.AccessReviewMonthsAsync(Ct));

        source.Failing = true;
        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(6, await settings.AccessReviewMonthsAsync(Ct));

        settings.OnSettingChanged(SettingKeys.AccessReviewMonths, "\"8\"");
        Assert.Equal(8, await settings.AccessReviewMonthsAsync(Ct));
    }

    [Fact]
    public async Task SourceDown_NoCache_FailsWithoutInventingValue()
    {
        var (settings, source, _) = Create();
        source.Failing = true;
        var ex = await Assert.ThrowsAsync<GdddException>(() => settings.AccessReviewMonthsAsync(Ct));
        Assert.Equal(ErrorCodes.InternalError, ex.Code);
        Assert.Contains("access_review_months", ex.InnerException!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task KeyAbsent_NoCache_Fails()
    {
        var (settings, _, _) = Create();
        var ex = await Assert.ThrowsAsync<GdddException>(() => settings.AccessReviewMonthsAsync(Ct));
        Assert.Equal(ErrorCodes.InternalError, ex.Code);
    }

    [Theory]
    [InlineData("6", true, 6)]
    [InlineData("\"12\"", true, 12)]
    [InlineData("0", false, 0)]
    [InlineData("-3", false, 0)]
    [InlineData("6.5", false, 0)]
    [InlineData("\"sáu\"", false, 0)]
    [InlineData("{}", false, 0)]
    [InlineData("khong-phai-json", false, 0)]
    public void ParsesPositiveInteger(string json, bool ok, int expected)
    {
        Assert.Equal(ok, CachedSystemSettings.TryParsePositiveInt(json, out var value));
        if (ok)
        {
            Assert.Equal(expected, value);
        }
    }

    private static (CachedSystemSettings Settings, FakeSource Source, ManualClock Clock) Create()
    {
        var source = new FakeSource();
        var clock = new ManualClock();
        var settings = new CachedSystemSettings(source, new SettingCacheOptions { CacheDuration = TimeSpan.FromMinutes(10) }, clock, NullLogger<CachedSystemSettings>.Instance);
        return (settings, source, clock);
    }

    private sealed class FakeSource : ISettingSource
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);

        public bool Failing { get; set; }

        public int Calls { get; private set; }

        public Task<IReadOnlyList<SettingValue>> GetAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken)
        {
            Calls++;
            if (Failing)
            {
                throw new HttpRequestException("transaction-service giả không phản hồi");
            }

            IReadOnlyList<SettingValue> result = [.. keys.Where(Values.ContainsKey).Select(k => new SettingValue(k, Values[k], 1))];
            return Task.FromResult(result);
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 13, 3, 0, 0, TimeSpan.Zero);

        public void Advance(TimeSpan by) => _now += by;

        public override DateTimeOffset GetUtcNow() => _now;
    }
}
