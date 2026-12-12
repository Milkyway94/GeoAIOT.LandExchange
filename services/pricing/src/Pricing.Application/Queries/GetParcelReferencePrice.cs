using Gddd.Errors;
using Gddd.Pricing.Domain;
using Gddd.Time;

namespace Gddd.Pricing.Application.Queries;

/// <summary>Truy vấn giá tham chiếu của một thửa (gRPC PricingService.GetParcelReferencePrice).</summary>
/// <param name="ParcelId">shared.land_parcel.id.</param>
/// <param name="PeriodId">Chọn kỳ theo mã.</param>
/// <param name="EffectiveOn">Chọn kỳ có hiệu lực tại ngày này.</param>
/// <param name="DeclaredPrice">Giá khai của hồ sơ; có thì trả mức lệch.</param>
public sealed record GetParcelReferencePriceQuery(Guid ParcelId, Guid? PeriodId, DateOnly? EffectiveOn, MoneyVnd? DeclaredPrice);

/// <summary>Kết quả giá tham chiếu.</summary>
/// <param name="Parcel">Thửa.</param>
/// <param name="Period">Kỳ bảng giá đã dùng.</param>
/// <param name="Zone">Vùng giá trị.</param>
/// <param name="Row">Dòng giá.</param>
/// <param name="Price">Kết quả tính.</param>
/// <param name="DeviationPercent">Mức lệch của giá khai, khi có giá khai.</param>
public sealed record ParcelReferencePrice(
    ParcelSnapshot Parcel,
    PricePeriodSummary Period,
    LandPriceZone Zone,
    LandPriceTableRow Row,
    ReferencePriceResult Price,
    decimal? DeviationPercent);

/// <summary>
/// Tính giá tham chiếu nhà nước = giá bảng × hệ số K × diện tích (docs/03 mục 3.6) cho một thửa trong một kỳ.
/// Không xác định được vùng, vị trí, dòng giá, hệ số K hay quy tắc làm tròn thì ném
/// PRICE_REFERENCE_UNAVAILABLE, không trả số nào và không đoán vị trí 1.
/// </summary>
public sealed class ParcelPriceEvaluator(IPricingReadStore store, IParcelPriceZoneResolver zoneResolver, PricingOptions options)
{
    /// <summary>Tính giá của <paramref name="parcel"/> theo kỳ <paramref name="period"/> tại ngày <paramref name="day"/>.</summary>
    public async Task<(LandPriceZone Zone, LandPriceTableRow Row, ReferencePriceResult Price)> EvaluateAsync(
        ParcelSnapshot parcel, PricePeriodSummary period, DateOnly day, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(parcel);
        ArgumentNullException.ThrowIfNull(period);

        // CẦN CHỐT: CC-104 — vùng và vị trí chỉ lấy từ khai báo tường minh qua IParcelPriceZoneResolver.
        var assignment = await zoneResolver.ResolveAsync(parcel, period.PeriodId, cancellationToken).ConfigureAwait(false)
            ?? throw PriceLookupSupport.Unavailable("zone", "price_zone_unresolved");
        var zone = await store.FindZoneAsync(period.PeriodId, assignment.ZoneCode, cancellationToken).ConfigureAwait(false)
            ?? throw PriceLookupSupport.Unavailable("zone", "price_zone_not_in_period");
        if (!string.Equals(zone.AdminUnitCode, parcel.AdminUnitCode, StringComparison.Ordinal))
        {
            // Khai báo trỏ tới vùng của phường, xã khác: dữ liệu mâu thuẫn, không tự chọn.
            throw PriceLookupSupport.Unavailable("zone", "price_zone_admin_unit_mismatch");
        }

        var rows = await store.ListPriceRowsAsync(period.PeriodId, zone.Id, parcel.LandTypeCode, cancellationToken).ConfigureAwait(false);
        var row = rows.SingleOrDefault(r => r.Position == assignment.Position)
            ?? throw PriceLookupSupport.Unavailable("position_code", "price_row_missing");

        var coefficientDay = PriceLookupSupport.CoefficientDay(period, day);
        var k = await PriceLookupSupport.SelectCoefficientAsync(store, parcel.LandTypeCode, parcel.AdminUnitCode, coefficientDay, cancellationToken)
            .ConfigureAwait(false);

        var policy = options.RoundingPolicy; // CẦN CHỐT: CC-105
        var price = PriceLookupSupport.Compute(() => ReferencePriceCalculator.Calculate(row.Price, k.Coefficient, parcel.Area, policy));
        return (zone, row, price);
    }
}

/// <summary>
/// Giá tham chiếu nhà nước theo kỳ có hiệu lực tại ngày tham chiếu. pricing-service chỉ trả giá và mức
/// lệch; không quyết định gắn cờ rủi ro (docs/02 mục 3.2).
/// </summary>
public sealed class GetParcelReferencePriceHandler(
    IPricingReadStore store,
    ILandParcelDirectory parcels,
    ParcelPriceEvaluator evaluator,
    TimeProvider timeProvider)
{
    /// <summary>Thực hiện truy vấn.</summary>
    public async Task<ParcelReferencePrice> HandleAsync(GetParcelReferencePriceQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.DeclaredPrice is { Dong: <= 0 })
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("declared_price_vnd", "must_be_positive")]);
        }

        var parcel = await parcels.FindParcelAsync(query.ParcelId, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound, "Không tìm thấy thửa đất.", [new ErrorDetail("parcel_id", "not_found")]);

        var day = query.EffectiveOn ?? PriceLookupSupport.Today(timeProvider);
        var period = await PriceLookupSupport.SelectPeriodAsync(store, query.PeriodId, day, cancellationToken).ConfigureAwait(false);
        var (zone, row, price) = await evaluator.EvaluateAsync(parcel, period, day, cancellationToken).ConfigureAwait(false);
        decimal? deviation = query.DeclaredPrice is { } declared
            ? PriceLookupSupport.Compute(() => ReferencePriceCalculator.DeviationPercent(declared, price.ReferencePrice))
            : null;
        return new ParcelReferencePrice(parcel, period, zone, row, price, deviation);
    }
}

/// <summary>Kết quả <c>GET /api/v1/land-prices/parcel/{parcel_code}</c>.</summary>
/// <param name="Price">Giá tham chiếu.</param>
/// <param name="AdminUnit">Phường, xã của thửa; null khi land-parcel-service không trả.</param>
/// <param name="EffectiveOn">Ngày tra đã dùng.</param>
public sealed record ParcelLandPriceResult(ParcelReferencePrice Price, AdminUnitInfo? AdminUnit, DateOnly EffectiveOn);

/// <summary>
/// Giá tham chiếu nhà nước của một thửa theo mã thửa (<c>GET /api/v1/land-prices/parcel/{parcel_code}</c>).
/// Tra thửa theo parcel_code cần RPC của land-parcel-service; chưa có thì trả PRICE_REFERENCE_UNAVAILABLE,
/// không đoán thửa.
/// </summary>
public sealed class ParcelLandPriceHandler(
    IPricingReadStore store,
    ILandParcelDirectory parcels,
    ParcelPriceEvaluator evaluator,
    TimeProvider timeProvider)
{
    /// <summary>Độ dài tối đa của mã thửa nhận vào.</summary>
    public const int MaxParcelCodeLength = 64;

    /// <summary>Thực hiện truy vấn.</summary>
    public async Task<ParcelLandPriceResult> HandleAsync(string? parcelCode, DateOnly? effectiveOn, CancellationToken cancellationToken)
    {
        var code = parcelCode?.Trim();
        if (string.IsNullOrEmpty(code) || code.Length > MaxParcelCodeLength)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("parcel_code", "invalid")]);
        }

        var day = effectiveOn ?? PriceLookupSupport.Today(timeProvider);
        var period = await PriceLookupSupport.SelectPeriodAsync(store, null, day, cancellationToken).ConfigureAwait(false);
        var lookup = await parcels.FindParcelByCodeAsync(code, cancellationToken).ConfigureAwait(false);
        if (!lookup.Supported)
        {
            throw PriceLookupSupport.Unavailable("parcel_code", "parcel_lookup_by_code_unavailable");
        }

        var parcel = lookup.Parcel
            ?? throw new GdddException(ErrorCodes.NotFound, "Không tìm thấy thửa đất.", [new ErrorDetail("parcel_code", "not_found")]);
        var (zone, row, price) = await evaluator.EvaluateAsync(parcel, period, day, cancellationToken).ConfigureAwait(false);
        var unit = await parcels.FindAdminUnitAsync(parcel.AdminUnitCode, cancellationToken).ConfigureAwait(false);
        return new ParcelLandPriceResult(new ParcelReferencePrice(parcel, period, zone, row, price, null), unit, day);
    }
}
