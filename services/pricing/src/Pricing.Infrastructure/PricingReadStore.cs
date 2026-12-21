using Gddd.Pricing.Application;
using Gddd.Pricing.Domain;
using Microsoft.EntityFrameworkCore;

namespace Gddd.Pricing.Infrastructure;

/// <summary>Đọc bảng giá bằng EF Core, không theo dõi thay đổi.</summary>
public sealed class PricingReadStore(PricingDbContext db) : IPricingReadStore
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<PricePeriodSummary>> FindPeriodsEffectiveOnAsync(DateOnly day, CancellationToken cancellationToken)
    {
        var ids = await db.PriceRows.AsNoTracking()
            .Where(r => r.ValidFrom <= day && (r.ValidTo == null || day < r.ValidTo))
            .Select(r => r.PeriodId)
            .Distinct()
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var result = new List<PricePeriodSummary>(ids.Count);
        foreach (var id in ids)
        {
            if (await FindPeriodAsync(id, cancellationToken).ConfigureAwait(false) is { } period)
            {
                result.Add(period);
            }
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<PricePeriodSummary?> FindPeriodAsync(Guid periodId, CancellationToken cancellationToken)
    {
        var rows = await SummaryQuery().Where(s => s.PeriodId == periodId).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Count == 0 ? null : ToSummary(rows[0]);
    }

    /// <inheritdoc />
    public Task<LandPriceZone?> FindZoneAsync(Guid periodId, string zoneCode, CancellationToken cancellationToken) =>
        db.Zones.AsNoTracking().SingleOrDefaultAsync(z => z.PricePeriodId == periodId && z.ZoneCode == zoneCode, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<LandPriceTableRow>> ListPriceRowsAsync(Guid periodId, Guid zoneId, string landTypeCode, CancellationToken cancellationToken) =>
        await db.PriceRows.AsNoTracking()
            .Where(r => r.PeriodId == periodId && r.ZoneId == zoneId && r.LandTypeCode == landTypeCode)
            .OrderBy(r => r.Position)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<IReadOnlyList<KCoefficient>> ListKCoefficientsAsync(string landTypeCode, CancellationToken cancellationToken) =>
        await db.KCoefficients.AsNoTracking()
            .Where(k => k.LandTypeCode == landTypeCode)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public Task<KCoefficient?> FindKCoefficientAsync(Guid id, CancellationToken cancellationToken) =>
        db.KCoefficients.AsNoTracking().SingleOrDefaultAsync(k => k.Id == id, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<KCoefficient>> ListAllKCoefficientsAsync(CancellationToken cancellationToken) =>
        await db.KCoefficients.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<IReadOnlyList<ZonePriceRow>> ListExportRowsAsync(Guid periodId, CancellationToken cancellationToken)
    {
        var rows = await (from r in db.PriceRows.AsNoTracking()
                          join z in db.Zones.AsNoTracking() on r.ZoneId equals z.Id
                          where r.PeriodId == periodId && z.IsActive
                          orderby z.AdminUnitCode, z.ZoneCode, r.LandTypeCode, r.Position, r.Id
                          select new { Zone = z, Row = r }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(x => new ZonePriceRow(x.Zone, x.Row)).ToList();
    }

    /// <inheritdoc />
    public async Task<PageResult<PricePeriodSummary>> ListPeriodsAsync(PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var query = SummaryQuery();
        var total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query.OrderByDescending(s => s.ValidFrom).ThenBy(s => s.PeriodId)
            .Skip(page.Skip).Take(page.PageSize)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new PageResult<PricePeriodSummary>(items.Select(ToSummary).ToList(), total);
    }

    /// <inheritdoc />
    public async Task<PageResult<KCoefficient>> ListKCoefficientsPageAsync(PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var query = db.KCoefficients.AsNoTracking();
        var total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query.OrderByDescending(k => k.ValidFrom).ThenBy(k => k.LandTypeCode).ThenBy(k => k.AdminUnitCode).ThenBy(k => k.Id)
            .Skip(page.Skip).Take(page.PageSize)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new PageResult<KCoefficient>(items, total);
    }

    /// <inheritdoc />
    public async Task<PageResult<LandPriceZone>> ListZonesAsync(
        Guid periodId, string adminUnitCode, string? landTypeCode, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var query = db.Zones.AsNoTracking().Where(z => z.PricePeriodId == periodId && z.AdminUnitCode == adminUnitCode && z.IsActive);
        if (landTypeCode is not null)
        {
            query = query.Where(z => db.PriceRows.Any(r => r.PeriodId == periodId && r.ZoneId == z.Id && r.LandTypeCode == landTypeCode));
        }

        var total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query.OrderBy(z => z.ZoneCode).Skip(page.Skip).Take(page.PageSize)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new PageResult<LandPriceZone>(items, total);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ZonePriceRow>> ListZonePricesAsync(
        Guid periodId, string adminUnitCode, string landTypeCode, LandPricePosition position, CancellationToken cancellationToken)
    {
        var zones = await db.Zones.AsNoTracking()
            .Where(z => z.PricePeriodId == periodId && z.AdminUnitCode == adminUnitCode && z.IsActive)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (zones.Count == 0)
        {
            return [];
        }

        var zoneIds = zones.Select(z => z.Id).ToList();
        var rows = await db.PriceRows.AsNoTracking()
            .Where(r => r.PeriodId == periodId && r.LandTypeCode == landTypeCode && r.Position == position && zoneIds.Contains(r.ZoneId))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var byId = zones.ToDictionary(z => z.Id);
        return rows.Select(r => new ZonePriceRow(byId[r.ZoneId], r)).ToList();
    }

    /// <inheritdoc />
    public async Task<PricePeriodContent?> LoadPeriodContentAsync(Guid periodId, CancellationToken cancellationToken)
    {
        var period = await FindPeriodAsync(periodId, cancellationToken).ConfigureAwait(false);
        if (period is null)
        {
            return null;
        }

        var zones = await db.Zones.AsNoTracking().Where(z => z.PricePeriodId == periodId).ToListAsync(cancellationToken).ConfigureAwait(false);
        var codeById = zones.ToDictionary(z => z.Id, z => z.ZoneCode);
        var rows = await db.PriceRows.AsNoTracking().Where(r => r.PeriodId == periodId).ToListAsync(cancellationToken).ConfigureAwait(false);
        var ks = await db.KCoefficients.AsNoTracking().Where(k => k.ValidFrom == period.ValidFrom).ToListAsync(cancellationToken).ConfigureAwait(false);
        return new PricePeriodContent(
            periodId,
            period.PeriodName,
            period.ValidFrom,
            period.LegalBasis,
            zones.Select(z => new ZoneContent(z.ZoneCode, z.Name, z.AdminUnitCode, z.StreetName, z.SegmentDesc)).ToList(),
            rows.Select(r => new PriceContent(codeById[r.ZoneId], r.LandTypeCode, r.Position, r.PositionDesc, r.PricePerM2)).ToList(),
            ks.Select(k => new KContent(k.LandTypeCode, k.AdminUnitCode, k.Coefficient, k.LegalBasis)).ToList());
    }

    private IQueryable<PeriodRow> SummaryQuery() =>
        db.PriceRows.AsNoTracking()
            .GroupBy(r => r.PeriodId)
            .Select(g => new PeriodRow
            {
                PeriodId = g.Key,
                PeriodName = g.Max(r => r.PeriodName)!,
                ValidFrom = g.Min(r => r.ValidFrom),
                OpenRows = g.Count(r => r.ValidTo == null),
                ValidTo = g.Max(r => r.ValidTo),
                LegalBasis = g.Max(r => r.LegalBasis),
                RowCount = g.Count(),
            });

    private static PricePeriodSummary ToSummary(PeriodRow row) =>
        new(row.PeriodId, row.PeriodName, row.ValidFrom, row.OpenRows > 0 ? null : row.ValidTo, row.LegalBasis, row.RowCount);

    private sealed class PeriodRow
    {
        public Guid PeriodId { get; init; }

        public string PeriodName { get; init; } = string.Empty;

        public DateOnly ValidFrom { get; init; }

        public int OpenRows { get; init; }

        public DateOnly? ValidTo { get; init; }

        public string? LegalBasis { get; init; }

        public int RowCount { get; init; }
    }
}
