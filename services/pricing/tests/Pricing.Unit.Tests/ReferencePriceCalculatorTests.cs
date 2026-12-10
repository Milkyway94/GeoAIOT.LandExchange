using Gddd.Pricing.Domain;
using Gddd.Time;

namespace Gddd.Pricing.Unit.Tests;

/// <summary>Tính giá tham chiếu. Mọi con số là dữ liệu giả lập, không phải giá thật của bảng giá Cần Thơ.</summary>
public sealed class ReferencePriceCalculatorTests
{
    private static readonly PriceRoundingPolicy NoRounding = PriceRoundingPolicy.Default;

    [Fact]
    public void Default_policy_is_no_rounding_final_only()
    {
        Assert.Equal(PriceRoundingMode.None, PriceRoundingPolicy.Default.Mode);
        Assert.Equal(PriceRoundingStage.FinalOnly, PriceRoundingPolicy.Default.Stage);
    }

    [Fact]
    public void Reference_price_is_table_price_times_k_times_area()
    {
        // Dữ liệu giả lập: 8.400.000 đ/m2, K = 1,1500, 420,00 m2.
        var result = ReferencePriceCalculator.Calculate(MoneyVnd.FromDong(8_400_000), 1.15m, AreaM2.FromSquareMetres(420.00m), NoRounding);

        Assert.Equal(9_660_000, result.PriceAfterKPerM2.Dong);
        Assert.Equal(4_057_200_000, result.ReferencePrice.Dong);
        Assert.Equal("1.1500", result.KCoefficientText);
        Assert.Equal("420.00", result.Area.ToString());
    }

    [Fact]
    public void No_rounding_refuses_fractional_result_instead_of_returning_a_number()
    {
        // Dữ liệu giả lập: 1.000.001 × 1,0001 không ra số nguyên đồng.
        var ex = Assert.Throws<PricingRuleException>(() =>
            ReferencePriceCalculator.Calculate(MoneyVnd.FromDong(1_000_001), 1.0001m, AreaM2.FromSquareMetres(1.00m), NoRounding));
        Assert.Equal("rounding_rule_required", ex.Issue);
    }

    [Theory]
    [InlineData(PriceRoundingMode.HalfUp, 150_002)]
    [InlineData(PriceRoundingMode.HalfEven, 150_002)]
    [InlineData(PriceRoundingMode.Down, 150_001)]
    [InlineData(PriceRoundingMode.Up, 150_002)]
    public void Rounding_mode_comes_from_policy(PriceRoundingMode mode, long expected)
    {
        // Dữ liệu giả lập: 100.001 × 1,5 = 150.001,5 đ/m2.
        var afterK = ReferencePriceCalculator.PriceAfterK(MoneyVnd.FromDong(100_001), 1.5m, new PriceRoundingPolicy(mode, PriceRoundingStage.FinalOnly));
        Assert.Equal(expected, afterK.Dong);
    }

    [Fact]
    public void Half_even_differs_from_half_up_on_even_neighbour()
    {
        // Dữ liệu giả lập: 100.003 × 1,5 = 150.004,5.
        var even = ReferencePriceCalculator.PriceAfterK(MoneyVnd.FromDong(100_003), 1.5m, new PriceRoundingPolicy(PriceRoundingMode.HalfEven, PriceRoundingStage.FinalOnly));
        var up = ReferencePriceCalculator.PriceAfterK(MoneyVnd.FromDong(100_003), 1.5m, new PriceRoundingPolicy(PriceRoundingMode.HalfUp, PriceRoundingStage.FinalOnly));
        Assert.Equal(150_004, even.Dong);
        Assert.Equal(150_005, up.Dong);
    }

    [Fact]
    public void Rounding_stage_changes_total_only_when_configured()
    {
        // Dữ liệu giả lập: 100.001 × 1,5 = 150.001,5 đ/m2; diện tích 3,00 m2.
        var area = AreaM2.FromSquareMetres(3.00m);
        var final = ReferencePriceCalculator.Calculate(MoneyVnd.FromDong(100_001), 1.5m, area,
            new PriceRoundingPolicy(PriceRoundingMode.HalfUp, PriceRoundingStage.FinalOnly));
        var perM2 = ReferencePriceCalculator.Calculate(MoneyVnd.FromDong(100_001), 1.5m, area,
            new PriceRoundingPolicy(PriceRoundingMode.HalfUp, PriceRoundingStage.PerSquareMetreThenFinal));

        Assert.Equal(450_005, final.ReferencePrice.Dong); // 450.004,5 → 450.005
        Assert.Equal(450_006, perM2.ReferencePrice.Dong); // 150.002 × 3
    }

    [Fact]
    public void Fractional_area_is_exact_in_decimal()
    {
        // Dữ liệu giả lập: 0,1 + 0,2 sai ở số thực; ở decimal đúng.
        var result = ReferencePriceCalculator.Calculate(MoneyVnd.FromDong(1_000_000), 1m, AreaM2.FromSquareMetres(0.30m), NoRounding);
        Assert.Equal(300_000, result.ReferencePrice.Dong);
    }

    [Fact]
    public void Overflow_is_rejected_not_truncated()
    {
        var ex = Assert.Throws<PricingRuleException>(() =>
            ReferencePriceCalculator.Calculate(MoneyVnd.FromDong(MoneyVnd.MaxDong), 99m, AreaM2.FromSquareMetres(1000m),
                new PriceRoundingPolicy(PriceRoundingMode.HalfUp, PriceRoundingStage.FinalOnly)));
        Assert.Equal("amount_overflow", ex.Issue);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Non_positive_k_is_rejected(int k)
    {
        var ex = Assert.Throws<PricingRuleException>(() =>
            ReferencePriceCalculator.Calculate(MoneyVnd.FromDong(1_000), k, AreaM2.FromSquareMetres(1m), NoRounding));
        Assert.Equal("coefficient_not_positive", ex.Issue);
    }

    [Fact]
    public void K_with_more_than_four_decimals_is_rejected()
    {
        var ex = Assert.Throws<PricingRuleException>(() => KCoefficient.EnsureValid(1.00001m));
        Assert.Equal("coefficient_out_of_range", ex.Issue);
    }

    [Fact]
    public void Deviation_percent_is_signed_two_decimals()
    {
        Assert.Equal(-25.00m, ReferencePriceCalculator.DeviationPercent(MoneyVnd.FromDong(750), MoneyVnd.FromDong(1_000)));
        Assert.Equal(33.33m, ReferencePriceCalculator.DeviationPercent(MoneyVnd.FromDong(4), MoneyVnd.FromDong(3)));
        Assert.Equal("33.33", ReferencePriceCalculator.FormatPercent(33.33m));
    }
}
