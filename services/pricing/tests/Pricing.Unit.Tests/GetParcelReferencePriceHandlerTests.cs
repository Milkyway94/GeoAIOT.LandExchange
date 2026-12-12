using Gddd.Errors;
using Gddd.Pricing.Application;
using Gddd.Pricing.Application.Queries;
using Gddd.Pricing.Domain;
using Gddd.Time;

namespace Gddd.Pricing.Unit.Tests;

/// <summary>Giá tham chiếu một thửa theo kỳ. Toàn bộ thửa, vùng, giá, hệ số là dữ liệu giả lập.</summary>
public sealed class GetParcelReferencePriceHandlerTests
{
    private const string Ward = "99001"; // dữ liệu giả lập
    private static readonly Guid Period2026 = Guid.CreateVersion7();
    private static readonly Guid Period2027 = Guid.CreateVersion7();
    private static readonly ParcelSnapshot Parcel = new(Guid.CreateVersion7(), "GL-0001", Ward, "ODT", AreaM2.FromSquareMetres(100.00m));

    private readonly InMemoryPricingStore _store = new();

    public GetParcelReferencePriceHandlerTests()
    {
        AddPeriod(Period2026, "Kỳ giả lập 2026", new DateOnly(2026, 1, 1), 5_000_000);
        foreach (var row in _store.Rows)
        {
            row.CloseValidity(new DateOnly(2027, 1, 1));
        }

        AddPeriod(Period2027, "Kỳ giả lập 2027", new DateOnly(2027, 1, 1), 6_000_000);
        var k2026 = KCoefficient.Create("ODT", null, 1.2m, new DateOnly(2026, 1, 1), null);
        k2026.CloseValidity(new DateOnly(2027, 1, 1));
        _store.Ks.Add(k2026);
        _store.Ks.Add(KCoefficient.Create("ODT", null, 1.5m, new DateOnly(2027, 1, 1), null));
    }

    [Fact]
    public async Task Uses_period_and_k_effective_on_reference_day()
    {
        var a = await Handler().HandleAsync(new GetParcelReferencePriceQuery(Parcel.Id, null, new DateOnly(2026, 6, 1), null), CancellationToken.None);
        var b = await Handler().HandleAsync(new GetParcelReferencePriceQuery(Parcel.Id, null, new DateOnly(2027, 6, 1), null), CancellationToken.None);

        Assert.Equal(Period2026, a.Period.PeriodId);
        Assert.Equal(600_000_000, a.Price.ReferencePrice.Dong); // 5.000.000 × 1,2 × 100
        Assert.Equal(Period2027, b.Period.PeriodId);
        Assert.Equal(900_000_000, b.Price.ReferencePrice.Dong); // 6.000.000 × 1,5 × 100
    }

    [Fact]
    public async Task Today_is_computed_in_vietnam_time()
    {
        // 31/12/2026 17:30 UTC là 01/01/2027 00:30 giờ Việt Nam.
        var handler = Handler(now: new DateTimeOffset(2026, 12, 31, 17, 30, 0, TimeSpan.Zero));
        var result = await handler.HandleAsync(new GetParcelReferencePriceQuery(Parcel.Id, null, null, null), CancellationToken.None);
        Assert.Equal(Period2027, result.Period.PeriodId);
    }

    [Fact]
    public async Task Deviation_is_returned_when_declared_price_given()
    {
        var result = await Handler().HandleAsync(
            new GetParcelReferencePriceQuery(Parcel.Id, Period2026, null, MoneyVnd.FromDong(300_000_000)), CancellationToken.None);
        Assert.Equal(-50.00m, result.DeviationPercent);
    }

    [Fact]
    public async Task Unresolved_zone_returns_error_not_a_number()
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            Handler(resolver: new FixedZoneResolver(null)).HandleAsync(new GetParcelReferencePriceQuery(Parcel.Id, Period2026, null, null), CancellationToken.None));
        Assert.Equal(ErrorCodes.PriceReferenceUnavailable, ex.Code);
        Assert.Equal(422, ex.Definition.HttpStatus);
        Assert.Equal("price_zone_unresolved", Assert.Single(ex.Details!).Issue);
    }

    [Fact]
    public async Task Zone_of_another_ward_is_rejected()
    {
        _store.Zones.Add(LandPriceZone.Create(Period2026, "Z-KHAC", "Vùng giả lập khác", "99002", null, null));
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            Handler(resolver: new FixedZoneResolver(new ParcelZoneAssignment("Z-KHAC", LandPricePosition.Position1)))
                .HandleAsync(new GetParcelReferencePriceQuery(Parcel.Id, Period2026, null, null), CancellationToken.None));
        Assert.Equal("price_zone_admin_unit_mismatch", Assert.Single(ex.Details!).Issue);
    }

    [Fact]
    public async Task Missing_position_row_is_an_error()
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            Handler(resolver: new FixedZoneResolver(new ParcelZoneAssignment("Z-01", LandPricePosition.Position4)))
                .HandleAsync(new GetParcelReferencePriceQuery(Parcel.Id, Period2026, null, null), CancellationToken.None));
        Assert.Equal("price_row_missing", Assert.Single(ex.Details!).Issue);
    }

    [Fact]
    public async Task Missing_k_is_an_error()
    {
        _store.Ks.Clear();
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            Handler().HandleAsync(new GetParcelReferencePriceQuery(Parcel.Id, Period2026, null, null), CancellationToken.None));
        Assert.Equal(ErrorCodes.PriceReferenceUnavailable, ex.Code);
        Assert.Equal("k_coefficient_missing", Assert.Single(ex.Details!).Issue);
    }

    [Fact]
    public async Task Fractional_result_without_rounding_rule_is_an_error()
    {
        // Dữ liệu giả lập: 1.000.001 × 1,2 = 1.200.001,2 đ/m2 — không ra số nguyên đồng.
        var zone = _store.Zones.Single(z => z.PricePeriodId == Period2026);
        _store.Rows.Add(LandPriceTableRow.Create(Period2026, "Kỳ giả lập 2026", zone.Id, "ODT", LandPricePosition.Position2, null,
            MoneyVnd.FromDong(1_000_001), new DateOnly(2026, 1, 1), null));
        var handler = Handler(resolver: new FixedZoneResolver(new ParcelZoneAssignment("Z-01", LandPricePosition.Position2)));

        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            handler.HandleAsync(new GetParcelReferencePriceQuery(Parcel.Id, Period2026, null, null), CancellationToken.None));
        Assert.Equal("rounding_rule_required", Assert.Single(ex.Details!).Issue);
    }

    [Fact]
    public async Task Unknown_parcel_is_not_found()
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            Handler().HandleAsync(new GetParcelReferencePriceQuery(Guid.CreateVersion7(), Period2026, null, null), CancellationToken.None));
        Assert.Equal(ErrorCodes.NotFound, ex.Code);
        Assert.Equal("parcel_id", Assert.Single(ex.Details!).Field);
    }

    [Fact]
    public async Task No_effective_period_is_an_error()
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            Handler().HandleAsync(new GetParcelReferencePriceQuery(Parcel.Id, null, new DateOnly(2020, 1, 1), null), CancellationToken.None));
        Assert.Equal("no_effective_period", Assert.Single(ex.Details!).Issue);
    }

    [Fact]
    public async Task Parcel_by_code_returns_reference_price_when_lookup_is_supported()
    {
        var result = await ByCodeHandler(new FakeParcels(Parcel)).HandleAsync(" GL-0001 ", new DateOnly(2026, 6, 1), CancellationToken.None);
        Assert.Equal(600_000_000, result.Price.Price.ReferencePrice.Dong);
        Assert.Equal(Period2026, result.Price.Period.PeriodId);
        Assert.Equal(Ward, result.AdminUnit!.Code);
        Assert.Equal(new DateOnly(2026, 6, 1), result.EffectiveOn);
    }

    [Fact]
    public async Task Parcel_by_code_without_lookup_source_is_price_reference_unavailable()
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            ByCodeHandler(new FakeParcels(Parcel) { SupportsLookupByCode = false }).HandleAsync("GL-0001", new DateOnly(2026, 6, 1), CancellationToken.None));
        Assert.Equal(ErrorCodes.PriceReferenceUnavailable, ex.Code);
        Assert.Equal("parcel_lookup_by_code_unavailable", Assert.Single(ex.Details!).Issue);
    }

    [Fact]
    public async Task Parcel_by_code_unknown_is_not_found()
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            ByCodeHandler(new FakeParcels(Parcel)).HandleAsync("GL-9999", new DateOnly(2026, 6, 1), CancellationToken.None));
        Assert.Equal(ErrorCodes.NotFound, ex.Code);
        Assert.Equal("parcel_code", Assert.Single(ex.Details!).Field);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Parcel_by_code_requires_code(string code)
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            ByCodeHandler(new FakeParcels(Parcel)).HandleAsync(code, null, CancellationToken.None));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
    }

    private GetParcelReferencePriceHandler Handler(IParcelPriceZoneResolver? resolver = null, DateTimeOffset? now = null) =>
        new(_store, new FakeParcels(Parcel), Evaluator(resolver), new FixedTime(now ?? new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)));

    private ParcelLandPriceHandler ByCodeHandler(FakeParcels parcels) =>
        new(_store, parcels, Evaluator(null), new FixedTime(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)));

    private ParcelPriceEvaluator Evaluator(IParcelPriceZoneResolver? resolver) =>
        new(_store, resolver ?? new FixedZoneResolver(new ParcelZoneAssignment("Z-01", LandPricePosition.Position1)), new PricingOptions());

    private void AddPeriod(Guid periodId, string name, DateOnly from, long price)
    {
        var zone = LandPriceZone.Create(periodId, "Z-01", "Vùng giả lập 01", Ward, null, null);
        _store.Zones.Add(zone);
        _store.Rows.Add(LandPriceTableRow.Create(periodId, name, zone.Id, "ODT", LandPricePosition.Position1, null, MoneyVnd.FromDong(price), from, null));
    }
}
