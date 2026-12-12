using Gddd.Pricing.Domain;
using Gddd.Time;

namespace Gddd.Pricing.Unit.Tests;

/// <summary>Hiệu lực theo kỳ và chọn hệ số K. Mã đơn vị hành chính, giá, hệ số là dữ liệu giả lập.</summary>
public sealed class ValidityTests
{
    private const string Ward = "99001"; // dữ liệu giả lập
    private const string OtherWard = "99002"; // dữ liệu giả lập

    [Fact]
    public void Validity_is_half_open_from_inclusive_to_exclusive()
    {
        var from = new DateOnly(2026, 1, 1);
        var to = new DateOnly(2027, 1, 1);
        Assert.False(Validity.Covers(from, to, new DateOnly(2025, 12, 31)));
        Assert.True(Validity.Covers(from, to, from));
        Assert.True(Validity.Covers(from, to, new DateOnly(2026, 12, 31)));
        Assert.False(Validity.Covers(from, to, to));
        Assert.True(Validity.Covers(from, null, new DateOnly(2099, 1, 1)));
    }

    [Fact]
    public void Closing_a_row_sets_end_once_and_bumps_version()
    {
        var row = Row(new DateOnly(2026, 1, 1));
        row.CloseValidity(new DateOnly(2027, 1, 1));
        Assert.Equal(new DateOnly(2027, 1, 1), row.ValidTo);
        Assert.Equal(2, row.Version);

        var ex = Assert.Throws<PricingRuleException>(() => row.CloseValidity(new DateOnly(2028, 1, 1)));
        Assert.Equal("already_closed", ex.Issue);
    }

    [Fact]
    public void Closing_at_or_before_start_is_an_overlap()
    {
        var row = Row(new DateOnly(2026, 1, 1));
        var ex = Assert.Throws<PricingRuleException>(() => row.CloseValidity(new DateOnly(2026, 1, 1)));
        Assert.Equal("overlaps_existing_period", ex.Issue);
    }

    [Fact]
    public void Ward_specific_k_wins_over_city_wide()
    {
        var cityWide = KCoefficient.Create("ODT", null, 1.1m, new DateOnly(2026, 1, 1), null);
        var ward = KCoefficient.Create("ODT", Ward, 1.2m, new DateOnly(2026, 1, 1), null);
        var day = new DateOnly(2026, 6, 1);

        Assert.Same(ward, KCoefficient.SelectFor([cityWide, ward], "ODT", Ward, day));
        Assert.Same(cityWide, KCoefficient.SelectFor([cityWide, ward], "ODT", OtherWard, day));
    }

    [Fact]
    public void K_follows_validity_at_reference_day()
    {
        var old = KCoefficient.Create("ODT", null, 1.1m, new DateOnly(2025, 1, 1), null);
        old.CloseValidity(new DateOnly(2026, 1, 1));
        var current = KCoefficient.Create("ODT", null, 1.3m, new DateOnly(2026, 1, 1), null);

        Assert.Same(old, KCoefficient.SelectFor([old, current], "ODT", Ward, new DateOnly(2025, 12, 31)));
        Assert.Same(current, KCoefficient.SelectFor([old, current], "ODT", Ward, new DateOnly(2026, 1, 1)));
    }

    [Fact]
    public void Missing_k_is_null_never_assumed_one()
    {
        var other = KCoefficient.Create("CLN", null, 1.1m, new DateOnly(2026, 1, 1), null);
        Assert.Null(KCoefficient.SelectFor([other], "ODT", Ward, new DateOnly(2026, 6, 1)));
        Assert.Null(KCoefficient.SelectFor([], "ODT", Ward, new DateOnly(2026, 6, 1)));
    }

    [Fact]
    public void Two_k_for_same_scope_is_ambiguous()
    {
        var a = KCoefficient.Create("ODT", Ward, 1.1m, new DateOnly(2026, 1, 1), null);
        var b = KCoefficient.Create("ODT", Ward, 1.2m, new DateOnly(2026, 1, 1), null);
        var ex = Assert.Throws<PricingRuleException>(() => KCoefficient.SelectFor([a, b], "ODT", Ward, new DateOnly(2026, 6, 1)));
        Assert.Equal("coefficient_ambiguous", ex.Issue);
    }

    [Fact]
    public void Position_text_matches_postgres_enum()
    {
        Assert.Equal("position_1", LandPricePositions.ToText(LandPricePosition.Position1));
        Assert.Equal("position_4", LandPricePositions.ToText(LandPricePosition.Position4));
        Assert.True(LandPricePositions.TryParse("position_3", out var p));
        Assert.Equal(LandPricePosition.Position3, p);
        Assert.False(LandPricePositions.TryParse("position_5", out _));
    }

    private static LandPriceTableRow Row(DateOnly from) =>
        LandPriceTableRow.Create(Guid.CreateVersion7(), "Kỳ giả lập", Guid.CreateVersion7(), "ODT", LandPricePosition.Position1, null,
            MoneyVnd.FromDong(1_000_000), from, null);
}
