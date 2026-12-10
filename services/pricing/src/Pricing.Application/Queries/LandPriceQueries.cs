using Gddd.Errors;
using Gddd.Pricing.Domain;
using Gddd.Time;

namespace Gddd.Pricing.Application.Queries;

/// <summary>Tra bảng giá của một vùng, một loại đất (<c>GET /api/v1/land-prices</c>).</summary>
/// <param name="ZoneCode">Mã vùng giá trị.</param>
/// <param name="LandTypeCode">Loại đất.</param>
/// <param name="EffectiveOn">Ngày tra cứu; mặc định hôm nay.</param>
public sealed record LandPriceLookupQuery(string ZoneCode, string LandTypeCode, DateOnly? EffectiveOn);

/// <summary>Giá một vị trí.</summary>
/// <param name="Position">Vị trí.</param>
/// <param name="PositionDesc">Mô tả vị trí.</param>
/// <param name="PricePerM2">Giá bảng.</param>
/// <param name="PriceAfterKPerM2">Giá sau hệ số K.</param>
public sealed record PositionPrice(LandPricePosition Position, string? PositionDesc, MoneyVnd PricePerM2, MoneyVnd PriceAfterKPerM2);

/// <summary>Kết quả tra bảng giá.</summary>
/// <param name="Zone">Vùng.</param>
/// <param name="AdminUnitName">Tên phường, xã (từ land-parcel-service).</param>
/// <param name="LandTypeCode">Loại đất.</param>
/// <param name="Period">Kỳ.</param>
/// <param name="KCoefficient">Hệ số K.</param>
/// <param name="Positions">Giá theo vị trí.</param>
public sealed record LandPriceLookupResult(
    LandPriceZone Zone,
    string? AdminUnitName,
    string LandTypeCode,
    PricePeriodSummary Period,
    decimal KCoefficient,
    IReadOnlyList<PositionPrice> Positions);

/// <summary>
/// Bảng giá theo vùng và loại đất kèm giá sau hệ số K (docs/04 mục 3.10). Không xác định được kỳ thì không
/// hiển thị số (docs/07 C-12: một con số giá không rõ kỳ là thông tin sai).
/// </summary>
public sealed class LandPriceLookupHandler(IPricingReadStore store, ILandParcelDirectory directory, PricingOptions options, TimeProvider timeProvider)
{
    /// <summary>Thực hiện truy vấn.</summary>
    public async Task<LandPriceLookupResult> HandleAsync(LandPriceLookupQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var errors = new List<ErrorDetail>();
        if (string.IsNullOrWhiteSpace(query.ZoneCode))
        {
            errors.Add(new ErrorDetail("zone_code", "required"));
        }

        if (string.IsNullOrWhiteSpace(query.LandTypeCode))
        {
            errors.Add(new ErrorDetail("land_type_code", "required"));
        }

        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        var day = query.EffectiveOn ?? PriceLookupSupport.Today(timeProvider);
        var period = await PriceLookupSupport.SelectPeriodAsync(store, null, day, cancellationToken).ConfigureAwait(false);
        var zone = await store.FindZoneAsync(period.PeriodId, query.ZoneCode.Trim(), cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound, "Không có vùng giá trị này trong kỳ bảng giá đang áp dụng.", [new ErrorDetail("zone_code", "not_found")]);
        var landType = query.LandTypeCode.Trim();
        var rows = await store.ListPriceRowsAsync(period.PeriodId, zone.Id, landType, cancellationToken).ConfigureAwait(false);
        if (rows.Count == 0)
        {
            throw new GdddException(ErrorCodes.NotFound, "Bảng giá không có loại đất này tại vùng đã chọn.", [new ErrorDetail("land_type_code", "not_found")]);
        }

        var k = await PriceLookupSupport.SelectCoefficientAsync(store, landType, zone.AdminUnitCode, day, cancellationToken).ConfigureAwait(false);
        var policy = options.RoundingPolicy; // CẦN CHỐT: CC-105
        var positions = rows
            .OrderBy(r => r.Position)
            .Select(r => new PositionPrice(
                r.Position,
                r.PositionDesc,
                r.Price,
                PriceLookupSupport.Compute(() => ReferencePriceCalculator.PriceAfterK(r.Price, k.Coefficient, policy))))
            .ToList();
        var unitName = await directory.FindAdminUnitNameAsync(zone.AdminUnitCode, cancellationToken).ConfigureAwait(false);
        return new LandPriceLookupResult(zone, unitName, landType, period, k.Coefficient, positions);
    }
}

/// <summary>Vùng giá trị của một phường, xã (<c>GET /api/v1/land-prices/zones</c>).</summary>
public sealed class ListZonesHandler(IPricingReadStore store, TimeProvider timeProvider)
{
    /// <summary>Thực hiện truy vấn trong kỳ đang áp dụng tại ngày tra cứu.</summary>
    public async Task<(PricePeriodSummary Period, PageResult<LandPriceZone> Zones)> HandleAsync(
        string? adminUnitCode, DateOnly? effectiveOn, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (string.IsNullOrWhiteSpace(adminUnitCode))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("admin_unit_code", "required")]);
        }

        var day = effectiveOn ?? PriceLookupSupport.Today(timeProvider);
        var period = await PriceLookupSupport.SelectPeriodAsync(store, null, day, cancellationToken).ConfigureAwait(false);
        var zones = await store.ListZonesAsync(period.PeriodId, adminUnitCode.Trim(), page, cancellationToken).ConfigureAwait(false);
        return (period, zones);
    }
}
