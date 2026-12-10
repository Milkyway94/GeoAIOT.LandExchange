using Gddd.Errors;
using Gddd.Pricing.Application;
using Gddd.Pricing.Application.Commands;
using Gddd.Pricing.Infrastructure;
using Microsoft.Extensions.Options;

namespace Gddd.Pricing.Unit.Tests;

/// <summary>Kiểm thân yêu cầu ban hành kỳ, idempotency và bộ xác định vùng theo khai báo. Dữ liệu giả lập.</summary>
public sealed class IssuePricePeriodTests
{
    internal static IssuePricePeriodRequest Sample() => new()
    {
        PeriodName = "Bảng giá giả lập 2026",
        ValidFrom = "2026-01-01",
        LegalBasis = "Văn bản giả lập số 01",
        Zones = [new ZoneInput { ZoneCode = "Z-01", Name = "Vùng giả lập 01", AdminUnitCode = "99001" }],
        Prices = [new PriceInput { ZoneCode = "Z-01", LandTypeCode = "ODT", PositionCode = "position_1", PricePerM2 = 5_000_000 }],
        KCoefficients = [new KInput { LandTypeCode = "ODT", Coefficient = 1.2m }],
    };

    [Fact]
    public void Valid_request_builds_content()
    {
        var content = IssuePricePeriodValidator.Validate(Sample(), Guid.CreateVersion7());
        Assert.Equal(new DateOnly(2026, 1, 1), content.ValidFrom);
        Assert.Single(content.Prices);
        Assert.Equal(1.2m, Assert.Single(content.KCoefficients).Coefficient);
    }

    [Fact]
    public void All_field_errors_are_collected()
    {
        var request = Sample() with
        {
            PeriodName = " ",
            ValidFrom = "01/01/2026",
            Prices =
            [
                new PriceInput { ZoneCode = "Z-99", LandTypeCode = "ODT", PositionCode = "position_1", PricePerM2 = 1 },
                new PriceInput { ZoneCode = "Z-01", LandTypeCode = "ODT", PositionCode = "position_9", PricePerM2 = 0 },
            ],
            KCoefficients = [new KInput { LandTypeCode = "ODT", Coefficient = 0m }],
        };

        var ex = Assert.Throws<GdddException>(() => IssuePricePeriodValidator.Validate(request, Guid.CreateVersion7()));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        var issues = ex.Details!.Select(d => d.Field + ":" + d.Issue).ToList();
        Assert.Contains("period_name:required", issues);
        Assert.Contains("valid_from:invalid_date", issues);
        Assert.Contains("prices[0].zone_code:unknown_zone", issues);
        Assert.Contains("prices[1].position_code:invalid_enum", issues);
        Assert.Contains("prices[1].price_per_m2:must_be_positive_integer", issues);
        Assert.Contains(issues, i => i.StartsWith("k_coefficients[0].coefficient:", StringComparison.Ordinal));
    }

    [Fact]
    public void Period_id_is_deterministic_per_idempotency_key()
    {
        Assert.Equal(PricePeriodContent.PeriodIdFromIdempotencyKey("abc"), PricePeriodContent.PeriodIdFromIdempotencyKey("abc"));
        Assert.NotEqual(PricePeriodContent.PeriodIdFromIdempotencyKey("abc"), PricePeriodContent.PeriodIdFromIdempotencyKey("abd"));
    }

    [Fact]
    public void Fingerprint_ignores_order_but_not_values()
    {
        var id = Guid.CreateVersion7();
        var a = IssuePricePeriodValidator.Validate(Sample(), id);
        var b = IssuePricePeriodValidator.Validate(Sample(), id);
        var c = IssuePricePeriodValidator.Validate(Sample() with
        {
            Prices = [new PriceInput { ZoneCode = "Z-01", LandTypeCode = "ODT", PositionCode = "position_1", PricePerM2 = 5_000_001 }],
        }, id);
        Assert.Equal(a.Fingerprint(), b.Fingerprint());
        Assert.NotEqual(a.Fingerprint(), c.Fingerprint());
    }

    [Fact]
    public async Task Missing_idempotency_key_is_rejected()
    {
        var handler = new IssuePricePeriodHandler(new InMemoryPricingStore(), new ThrowingWriter());
        var ex = await Assert.ThrowsAsync<GdddException>(() => handler.HandleAsync(Sample(), null, Actor(), CancellationToken.None));
        Assert.Equal(ErrorCodes.IdempotencyKeyRequired, ex.Code);
    }

    [Fact]
    public async Task Same_key_with_other_content_is_reused_error()
    {
        var store = new InMemoryPricingStore();
        var id = PricePeriodContent.PeriodIdFromIdempotencyKey("k-1");
        store.Stored = IssuePricePeriodValidator.Validate(Sample() with { PeriodName = "Khác" }, id);
        var handler = new IssuePricePeriodHandler(store, new ThrowingWriter());

        var ex = await Assert.ThrowsAsync<GdddException>(() => handler.HandleAsync(Sample(), "k-1", Actor(), CancellationToken.None));
        Assert.Equal(ErrorCodes.IdempotencyKeyReused, ex.Code);
    }

    [Fact]
    public async Task Declared_resolver_reads_only_explicit_declarations()
    {
        var parcelId = Guid.CreateVersion7();
        var period = Guid.CreateVersion7();
        var options = new ParcelZoneDeclarationOptions();
        options.Items.Add(new ParcelZoneDeclaration { ParcelId = parcelId, ZoneCode = "Z-01", PositionCode = "position_2" });
        var resolver = new DeclaredParcelPriceZoneResolver(new StaticMonitor(options));
        var parcel = new ParcelSnapshot(parcelId, "GL-1", "99001", "ODT", Gddd.Time.AreaM2.FromSquareMetres(1m));

        var found = await resolver.ResolveAsync(parcel, period, CancellationToken.None);
        Assert.Equal(new ParcelZoneAssignment("Z-01", Domain.LandPricePosition.Position2), found);
        Assert.Null(await resolver.ResolveAsync(parcel with { Id = Guid.CreateVersion7() }, period, CancellationToken.None));

        options.Items.Add(new ParcelZoneDeclaration { ParcelId = parcelId, ZoneCode = "Z-02", PositionCode = "position_1" });
        Assert.Null(await resolver.ResolveAsync(parcel, period, CancellationToken.None)); // hai khai báo mâu thuẫn

        options.Items.Add(new ParcelZoneDeclaration { ParcelId = parcelId, PeriodId = period, ZoneCode = "Z-03", PositionCode = "position_1" });
        Assert.Equal("Z-03", (await resolver.ResolveAsync(parcel, period, CancellationToken.None))!.ZoneCode); // khai báo riêng kỳ ưu tiên
    }

    private static ActorContext Actor() => new(Guid.CreateVersion7(), "system_admin", "req-1", null, null, null);

    private sealed class ThrowingWriter : IPricePeriodWriter
    {
        public Task<(IssueWriteOutcome Outcome, int ClosedRows)> IssueAsync(PricePeriodContent content, ActorContext actor, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Không được gọi.");
    }

    private sealed class StaticMonitor(ParcelZoneDeclarationOptions value) : IOptionsMonitor<ParcelZoneDeclarationOptions>
    {
        public ParcelZoneDeclarationOptions CurrentValue => value;

        public ParcelZoneDeclarationOptions Get(string? name) => value;

        public IDisposable? OnChange(Action<ParcelZoneDeclarationOptions, string?> listener) => null;
    }
}
