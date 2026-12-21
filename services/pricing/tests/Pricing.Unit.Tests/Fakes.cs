using Gddd.Pricing.Application;
using Gddd.Pricing.Domain;

namespace Gddd.Pricing.Unit.Tests;

/// <summary>Kho bảng giá trong bộ nhớ cho kiểm thử đơn vị; nội dung là dữ liệu giả lập.</summary>
internal sealed class InMemoryPricingStore : IPricingReadStore
{
    public List<LandPriceZone> Zones { get; } = [];

    public List<LandPriceTableRow> Rows { get; } = [];

    public List<KCoefficient> Ks { get; } = [];

    public Task<IReadOnlyList<PricePeriodSummary>> FindPeriodsEffectiveOnAsync(DateOnly day, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PricePeriodSummary>>(Rows
            .Where(r => Validity.Covers(r.ValidFrom, r.ValidTo, day))
            .Select(r => r.PeriodId).Distinct()
            .Select(Summary).ToList());

    public Task<PricePeriodSummary?> FindPeriodAsync(Guid periodId, CancellationToken cancellationToken) =>
        Task.FromResult(Rows.Any(r => r.PeriodId == periodId) ? Summary(periodId) : null);

    public Task<LandPriceZone?> FindZoneAsync(Guid periodId, string zoneCode, CancellationToken cancellationToken) =>
        Task.FromResult(Zones.SingleOrDefault(z => z.PricePeriodId == periodId && z.ZoneCode == zoneCode));

    public Task<IReadOnlyList<LandPriceTableRow>> ListPriceRowsAsync(Guid periodId, Guid zoneId, string landTypeCode, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<LandPriceTableRow>>(Rows.Where(r => r.PeriodId == periodId && r.ZoneId == zoneId && r.LandTypeCode == landTypeCode).ToList());

    public Task<IReadOnlyList<KCoefficient>> ListKCoefficientsAsync(string landTypeCode, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<KCoefficient>>(Ks.Where(k => k.LandTypeCode == landTypeCode).ToList());

    public Task<KCoefficient?> FindKCoefficientAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Ks.SingleOrDefault(k => k.Id == id));

    public Task<IReadOnlyList<KCoefficient>> ListAllKCoefficientsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<KCoefficient>>(Ks.ToList());

    public Task<IReadOnlyList<ZonePriceRow>> ListExportRowsAsync(Guid periodId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ZonePriceRow>>(Zones
            .Where(z => z.PricePeriodId == periodId)
            .SelectMany(z => Rows.Where(r => r.PeriodId == periodId && r.ZoneId == z.Id).Select(r => new ZonePriceRow(z, r)))
            .ToList());

    public Task<PageResult<PricePeriodSummary>> ListPeriodsAsync(PageRequest page, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<PageResult<KCoefficient>> ListKCoefficientsPageAsync(PageRequest page, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<PageResult<LandPriceZone>> ListZonesAsync(
        Guid periodId, string adminUnitCode, string? landTypeCode, PageRequest page, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<ZonePriceRow>> ListZonePricesAsync(
        Guid periodId, string adminUnitCode, string landTypeCode, LandPricePosition position, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ZonePriceRow>>(Zones
            .Where(z => z.PricePeriodId == periodId && z.AdminUnitCode == adminUnitCode)
            .SelectMany(z => Rows.Where(r => r.PeriodId == periodId && r.ZoneId == z.Id && r.LandTypeCode == landTypeCode && r.Position == position)
                .Select(r => new ZonePriceRow(z, r)))
            .ToList());

    public PricePeriodContent? Stored { get; set; }

    public Task<PricePeriodContent?> LoadPeriodContentAsync(Guid periodId, CancellationToken cancellationToken) =>
        Task.FromResult(Stored is { } s && s.PeriodId == periodId ? s : null);

    private PricePeriodSummary Summary(Guid periodId)
    {
        var rows = Rows.Where(r => r.PeriodId == periodId).ToList();
        return new PricePeriodSummary(periodId, rows[0].PeriodName, rows.Min(r => r.ValidFrom),
            rows.Any(r => r.ValidTo is null) ? null : rows.Max(r => r.ValidTo), rows[0].LegalBasis, rows.Count);
    }
}

internal sealed class FakeParcels(params ParcelSnapshot[] parcels) : ILandParcelDirectory
{
    public Task<ParcelSnapshot?> FindParcelAsync(Guid parcelId, CancellationToken cancellationToken) =>
        Task.FromResult(parcels.SingleOrDefault(p => p.Id == parcelId));

    public Task<ParcelSnapshot?> FindParcelByCodeAsync(string parcelCode, CancellationToken cancellationToken) =>
        Task.FromResult(parcels.SingleOrDefault(p => p.ParcelCode == parcelCode));

    public Task<AdminUnitInfo?> FindAdminUnitAsync(string adminUnitCode, CancellationToken cancellationToken) =>
        Task.FromResult<AdminUnitInfo?>(new AdminUnitInfo(adminUnitCode, "Phường giả lập " + adminUnitCode, "ward", null));
}

internal sealed class FixedZoneResolver(ParcelZoneAssignment? assignment) : IParcelPriceZoneResolver
{
    public ValueTask<ParcelZoneAssignment?> ResolveAsync(ParcelSnapshot parcel, Guid periodId, CancellationToken cancellationToken) =>
        ValueTask.FromResult(assignment);
}

internal sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
