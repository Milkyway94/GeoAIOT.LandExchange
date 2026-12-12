using Gddd.Errors;
using Gddd.Pricing.Application.Queries;
using Gddd.Pricing.Domain;
using Gddd.Time;

namespace Gddd.Pricing.Unit.Tests;

/// <summary>So sánh giá bảng giữa các vùng của một phường, xã. Vùng, giá, hệ số là dữ liệu giả lập.</summary>
public sealed class CompareLandPricesHandlerTests
{
    private const string Ward = "99001"; // dữ liệu giả lập
    private static readonly Guid Period = Guid.CreateVersion7();
    private static readonly DateOnly From = new(2026, 1, 1);

    private readonly InMemoryPricingStore _store = new();

    public CompareLandPricesHandlerTests()
    {
        AddZone("Z-B", LandPricePosition.Position1, 4_000_000);
        AddZone("Z-A", LandPricePosition.Position1, 4_000_000);
        AddZone("Z-C", LandPricePosition.Position1, 9_000_000);
        AddZone("Z-D", LandPricePosition.Position2, 7_000_000);
        _store.Zones.Add(LandPriceZone.Create(Period, "Z-KHAC", "Vùng phường khác giả lập", "99002", null, null));
        _store.Ks.Add(KCoefficient.Create("ODT", null, 1.5m, From, null));
    }

    [Fact]
    public async Task Sorts_by_price_descending_and_defaults_to_position_1()
    {
        var result = await Handler().HandleAsync(new CompareLandPricesQuery(Ward, "ODT", null, new DateOnly(2026, 6, 1)), CancellationToken.None);

        Assert.Equal(LandPricePosition.Position1, result.Position);
        Assert.Equal(["Z-C", "Z-A", "Z-B"], result.Items.Select(i => i.Zone.ZoneCode));
        Assert.Equal(13_500_000, result.Items[0].PriceAfterKPerM2.Dong);
        Assert.Equal(1.5m, result.KCoefficient);
        Assert.Equal(Period, result.Period.PeriodId);
        Assert.Equal(Ward, result.AdminUnit!.Code);
    }

    [Fact]
    public async Task Position_filter_is_applied()
    {
        var result = await Handler().HandleAsync(new CompareLandPricesQuery(Ward, "ODT", "position_2", new DateOnly(2026, 6, 1)), CancellationToken.None);
        Assert.Equal("Z-D", Assert.Single(result.Items).Zone.ZoneCode);
    }

    [Fact]
    public async Task Missing_k_is_price_reference_unavailable()
    {
        _store.Ks.Clear();
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            Handler().HandleAsync(new CompareLandPricesQuery(Ward, "ODT", null, new DateOnly(2026, 6, 1)), CancellationToken.None));
        Assert.Equal(ErrorCodes.PriceReferenceUnavailable, ex.Code);
        Assert.Equal("k_coefficient", Assert.Single(ex.Details!).Field);
    }

    [Fact]
    public async Task Invalid_parameters_are_listed_together()
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            Handler().HandleAsync(new CompareLandPricesQuery(null, " ", "position_9", null), CancellationToken.None));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        Assert.Equal(["admin_unit_code", "land_type_code", "position_code"], ex.Details!.Select(d => d.Field));
    }

    [Fact]
    public async Task No_period_is_not_found()
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            Handler().HandleAsync(new CompareLandPricesQuery(Ward, "ODT", null, new DateOnly(2020, 1, 1)), CancellationToken.None));
        Assert.Equal(ErrorCodes.NotFound, ex.Code);
    }

    private CompareLandPricesHandler Handler() =>
        new(_store, new FakeParcels(), new PricingOptions(), new FixedTime(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)));

    private void AddZone(string code, LandPricePosition position, long price)
    {
        var zone = LandPriceZone.Create(Period, code, "Vùng giả lập " + code, Ward, null, null);
        _store.Zones.Add(zone);
        _store.Rows.Add(LandPriceTableRow.Create(Period, "Kỳ giả lập 2026", zone.Id, "ODT", position, null, MoneyVnd.FromDong(price), From, null));
    }
}
