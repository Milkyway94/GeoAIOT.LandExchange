using Gddd.Errors;
using Gddd.Pricing.Domain;
using Gddd.Time;

namespace Gddd.Pricing.Application.Queries;

/// <summary>Tra bảng giá của một vùng, một loại đất (<c>GET /api/v1/land-prices</c>).</summary>
/// <param name="ZoneCode">Mã vùng giá trị.</param>
/// <param name="LandTypeCode">Loại đất.</param>
/// <param name="EffectiveOn">Ngày tra cứu; mặc định hôm nay.</param>
public sealed record LandPriceLookupQuery(string? ZoneCode, string? LandTypeCode, DateOnly? EffectiveOn);

/// <summary>Giá một vị trí.</summary>
/// <param name="Position">Vị trí.</param>
/// <param name="PositionDesc">Mô tả vị trí.</param>
/// <param name="PricePerM2">Giá bảng.</param>
/// <param name="PriceAfterKPerM2">Giá sau hệ số K.</param>
public sealed record PositionPrice(LandPricePosition Position, string? PositionDesc, MoneyVnd PricePerM2, MoneyVnd PriceAfterKPerM2);

/// <summary>Kết quả tra bảng giá.</summary>
/// <param name="Zone">Vùng.</param>
/// <param name="AdminUnit">Phường, xã (từ land-parcel-service); null khi không có.</param>
/// <param name="LandTypeCode">Loại đất.</param>
/// <param name="Period">Kỳ.</param>
/// <param name="EffectiveOn">Ngày tra đã dùng.</param>
/// <param name="KCoefficient">Hệ số K.</param>
/// <param name="Positions">Giá theo vị trí.</param>
public sealed record LandPriceLookupResult(
    LandPriceZone Zone,
    AdminUnitInfo? AdminUnit,
    string LandTypeCode,
    PricePeriodSummary Period,
    DateOnly EffectiveOn,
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
        PriceLookupSupport.Require(query.ZoneCode, "zone_code", errors);
        PriceLookupSupport.Require(query.LandTypeCode, "land_type_code", errors);
        PriceLookupSupport.ThrowIfAny(errors);

        var day = query.EffectiveOn ?? PriceLookupSupport.Today(timeProvider);
        var period = await PriceLookupSupport.SelectPeriodAsync(store, null, day, cancellationToken).ConfigureAwait(false);
        var zone = await store.FindZoneAsync(period.PeriodId, query.ZoneCode!.Trim(), cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound, "Không có vùng giá trị này trong kỳ bảng giá đang áp dụng.", [new ErrorDetail("zone_code", "not_found")]);
        var landType = query.LandTypeCode!.Trim();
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
        var unit = await directory.FindAdminUnitAsync(zone.AdminUnitCode, cancellationToken).ConfigureAwait(false);
        return new LandPriceLookupResult(zone, unit, landType, period, day, k.Coefficient, positions);
    }
}

/// <summary>Kết quả danh sách vùng giá.</summary>
/// <param name="Period">Kỳ đang áp dụng tại ngày tra.</param>
/// <param name="EffectiveOn">Ngày tra đã dùng.</param>
/// <param name="AdminUnit">Phường, xã; null khi không có vùng nào hoặc land-parcel-service không trả.</param>
/// <param name="Zones">Một trang vùng giá.</param>
public sealed record ZoneListResult(PricePeriodSummary Period, DateOnly EffectiveOn, AdminUnitInfo? AdminUnit, PageResult<LandPriceZone> Zones);

/// <summary>Vùng giá trị của một phường, xã (<c>GET /api/v1/land-prices/zones</c>).</summary>
public sealed class ListZonesHandler(IPricingReadStore store, ILandParcelDirectory directory, TimeProvider timeProvider)
{
    /// <summary>Thực hiện truy vấn trong kỳ đang áp dụng tại ngày tra cứu.</summary>
    public async Task<ZoneListResult> HandleAsync(
        string? adminUnitCode, string? landTypeCode, DateOnly? effectiveOn, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var errors = new List<ErrorDetail>();
        PriceLookupSupport.Require(adminUnitCode, "admin_unit_code", errors);
        PriceLookupSupport.ThrowIfAny(errors);

        var unitCode = adminUnitCode!.Trim();
        var landType = string.IsNullOrWhiteSpace(landTypeCode) ? null : landTypeCode.Trim();
        var day = effectiveOn ?? PriceLookupSupport.Today(timeProvider);
        var period = await PriceLookupSupport.SelectPeriodAsync(store, null, day, cancellationToken).ConfigureAwait(false);
        var zones = await store.ListZonesAsync(period.PeriodId, unitCode, landType, page, cancellationToken).ConfigureAwait(false);
        var unit = zones.Items.Count == 0 ? null : await directory.FindAdminUnitAsync(unitCode, cancellationToken).ConfigureAwait(false);
        return new ZoneListResult(period, day, unit, zones);
    }
}

/// <summary>So sánh giá bảng giữa các vùng của một phường, xã (<c>GET /api/v1/land-prices/compare</c>).</summary>
/// <param name="AdminUnitCode">Mã phường, xã hiện hành.</param>
/// <param name="LandTypeCode">Loại đất.</param>
/// <param name="PositionCode">Vị trí; null là position_1 (mặt tiền đường) theo hợp đồng.</param>
/// <param name="EffectiveOn">Ngày tra cứu; mặc định hôm nay.</param>
public sealed record CompareLandPricesQuery(string? AdminUnitCode, string? LandTypeCode, string? PositionCode, DateOnly? EffectiveOn);

/// <summary>Giá một vùng trong bảng so sánh.</summary>
/// <param name="Zone">Vùng.</param>
/// <param name="PricePerM2">Giá bảng.</param>
/// <param name="PriceAfterKPerM2">Giá sau hệ số K.</param>
public sealed record ComparedZonePrice(LandPriceZone Zone, MoneyVnd PricePerM2, MoneyVnd PriceAfterKPerM2);

/// <summary>Kết quả so sánh.</summary>
/// <param name="Period">Kỳ.</param>
/// <param name="EffectiveOn">Ngày tra đã dùng.</param>
/// <param name="AdminUnit">Phường, xã; null khi không có vùng nào hoặc land-parcel-service không trả.</param>
/// <param name="LandTypeCode">Loại đất.</param>
/// <param name="Position">Vị trí so sánh.</param>
/// <param name="KCoefficient">Hệ số K.</param>
/// <param name="Items">Vùng xếp theo giá bảng giảm dần.</param>
public sealed record CompareLandPricesResult(
    PricePeriodSummary Period,
    DateOnly EffectiveOn,
    AdminUnitInfo? AdminUnit,
    string LandTypeCode,
    LandPricePosition Position,
    decimal KCoefficient,
    IReadOnlyList<ComparedZonePrice> Items);

/// <summary>
/// Giá bảng của mọi vùng giá (đoạn đường) trong một phường, xã, cùng loại đất và vị trí, xếp theo giá bảng
/// giảm dần. Hệ số K áp theo loại đất và phường, xã nên chung cho mọi phần tử; chưa có hệ số K hiệu lực thì
/// trả PRICE_REFERENCE_UNAVAILABLE (docs/04 mục 3.10), không trả giá chưa nhân K.
/// </summary>
public sealed class CompareLandPricesHandler(IPricingReadStore store, ILandParcelDirectory directory, PricingOptions options, TimeProvider timeProvider)
{
    /// <summary>Thực hiện truy vấn.</summary>
    public async Task<CompareLandPricesResult> HandleAsync(CompareLandPricesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var errors = new List<ErrorDetail>();
        PriceLookupSupport.Require(query.AdminUnitCode, "admin_unit_code", errors);
        PriceLookupSupport.Require(query.LandTypeCode, "land_type_code", errors);
        var position = LandPricePosition.Position1;
        if (query.PositionCode is not null && !LandPricePositions.TryParse(query.PositionCode, out position))
        {
            errors.Add(new ErrorDetail("position_code", "invalid_enum"));
        }

        PriceLookupSupport.ThrowIfAny(errors);

        var unitCode = query.AdminUnitCode!.Trim();
        var landType = query.LandTypeCode!.Trim();
        var day = query.EffectiveOn ?? PriceLookupSupport.Today(timeProvider);
        var period = await PriceLookupSupport.SelectPeriodAsync(store, null, day, cancellationToken).ConfigureAwait(false);
        var k = await PriceLookupSupport.SelectCoefficientAsync(store, landType, unitCode, day, cancellationToken).ConfigureAwait(false);
        var rows = await store.ListZonePricesAsync(period.PeriodId, unitCode, landType, position, cancellationToken).ConfigureAwait(false);
        var policy = options.RoundingPolicy; // CẦN CHỐT: CC-105
        var items = rows
            .OrderByDescending(r => r.Row.PricePerM2)
            .ThenBy(r => r.Zone.ZoneCode, StringComparer.Ordinal)
            .Select(r => new ComparedZonePrice(
                r.Zone,
                r.Row.Price,
                PriceLookupSupport.Compute(() => ReferencePriceCalculator.PriceAfterK(r.Row.Price, k.Coefficient, policy))))
            .ToList();
        var unit = items.Count == 0 ? null : await directory.FindAdminUnitAsync(unitCode, cancellationToken).ConfigureAwait(false);
        return new CompareLandPricesResult(period, day, unit, landType, position, k.Coefficient, items);
    }
}
