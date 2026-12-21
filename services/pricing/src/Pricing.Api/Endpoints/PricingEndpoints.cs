using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Pricing.Api.Contracts;
using Gddd.Pricing.Api.Security;
using Gddd.Pricing.Application;
using Gddd.Pricing.Application.Commands;
using Gddd.Pricing.Application.Queries;
using Gddd.Pricing.Domain;
using Microsoft.AspNetCore.Mvc;

namespace Gddd.Pricing.Api.Endpoints;

/// <summary>
/// Đường dẫn REST của pricing-service theo contracts/openapi/pricing-service.openapi.yaml, gốc /api/v1.
/// Chưa làm (lý do ở báo cáo T1.8, T1.8b): /tiles/price-zones/{z}/{x}/{y}.mvt; vùng giá theo thửa còn
/// CẦN CHỐT CC-104, lộ trình làm sau. /land-prices/parcel/{parcel_code} tra thửa qua RPC GetParcelByCode.
/// </summary>
public static class PricingEndpoints
{
    /// <summary>Tiền tố đường dẫn (docs/04 mục 1.1).</summary>
    public const string Prefix = "/api/v1";

    /// <summary>Câu lưu ý bắt buộc (docs/03 mục 3.5, docs/04 mục 3.10).</summary>
    public const string Notice = "Giá bảng là căn cứ tính thuế, lệ phí và tiền sử dụng đất, không phải giá thị trường.";

    /// <summary>Gắn mọi đường dẫn REST.</summary>
    public static IEndpointRouteBuilder MapPricingEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup(Prefix);
        api.MapGet("/land-prices", LookupAsync);
        api.MapGet("/land-prices/zones", ListZonesAsync);
        api.MapGet("/land-prices/compare", CompareAsync);
        api.MapGet("/land-prices/parcel/{parcel_code}", ParcelPriceAsync);
        api.MapGet("/land-prices/export", ExportAsync);

        var admin = api.MapGroup("/admin");
        admin.MapGet("/land-prices/periods", ListPeriodsAsync).RequireOfficerPermission(PricingPermissions.ConfigLandPrice);
        admin.MapPost("/land-prices/periods", IssuePeriodAsync).RequireOfficerPermission(PricingPermissions.ConfigLandPrice);
        admin.MapGet("/k-coefficients", ListKCoefficientsAsync).RequireOfficerPermission(PricingPermissions.ConfigLandPrice);
        admin.MapPut("/k-coefficients/{id:guid}", UpdateKCoefficientAsync).RequireOfficerPermission(PricingPermissions.ConfigLandPrice);
        return app;
    }

    private static async Task<IResult> LookupAsync(HttpContext http, LandPriceLookupHandler handler)
    {
        var query = http.Request.Query;
        var result = await handler.HandleAsync(
            new LandPriceLookupQuery(query["zone_code"].ToString(), query["land_type_code"].ToString(), ParseDate(query["effective_on"], "effective_on")),
            http.RequestAborted).ConfigureAwait(false);
        var period = ToDto(result.Period, result.EffectiveOn).Period;
        var dto = new LandPriceDto(
            ToDto(result.Zone, result.AdminUnit),
            new LandTypeRefDto(result.LandTypeCode),
            period,
            result.KCoefficient,
            result.Positions.Select(p => new PositionPriceDto(LandPricePositions.ToText(p.Position), p.PositionDesc, p.PricePerM2.Dong, p.PriceAfterKPerM2.Dong)).ToList(),
            Notice);
        return Results.Json(
            new DataMetaEnvelope<LandPriceDto, LandPriceMetaDto>(dto, new LandPriceMetaDto(period, result.EffectiveOn)),
            PricingJsonContext.Default.DataMetaEnvelopeLandPriceDtoLandPriceMetaDto);
    }

    private static async Task<IResult> ListZonesAsync(HttpContext http, ListZonesHandler handler)
    {
        var query = http.Request.Query;
        var page = ParsePage(http);
        var result = await handler.HandleAsync(
                query["admin_unit_code"].ToString(), query["land_type_code"].ToString(), ParseDate(query["effective_on"], "effective_on"), page, http.RequestAborted)
            .ConfigureAwait(false);
        IReadOnlyList<LandPriceZoneDto> items = result.Zones.Items.Select(z => ToDto(z, result.AdminUnit)).ToList();
        var paging = Meta(page, result.Zones.TotalItems);
        var meta = new ZoneListMetaDto
        {
            Page = paging.Page,
            PageSize = paging.PageSize,
            TotalItems = paging.TotalItems,
            TotalPages = paging.TotalPages,
            Period = ToDto(result.Period, result.EffectiveOn).Period,
            EffectiveOn = result.EffectiveOn,
        };
        return Results.Json(
            new DataMetaEnvelope<IReadOnlyList<LandPriceZoneDto>, ZoneListMetaDto>(items, meta),
            PricingJsonContext.Default.DataMetaEnvelopeIReadOnlyListLandPriceZoneDtoZoneListMetaDto);
    }

    private static async Task<IResult> CompareAsync(HttpContext http, CompareLandPricesHandler handler)
    {
        var query = http.Request.Query;
        var position = query.ContainsKey("position_code") ? query["position_code"].ToString() : null;
        var result = await handler.HandleAsync(
            new CompareLandPricesQuery(query["admin_unit_code"].ToString(), query["land_type_code"].ToString(), position, ParseDate(query["effective_on"], "effective_on")),
            http.RequestAborted).ConfigureAwait(false);
        IReadOnlyList<ComparedZoneDto> items = result.Items
            .Select(i => new ComparedZoneDto(ToDto(i.Zone, result.AdminUnit), i.PricePerM2.Dong, i.PriceAfterKPerM2.Dong))
            .ToList();
        var meta = new CompareMetaDto(
            ToDto(result.Period, result.EffectiveOn).Period,
            result.EffectiveOn,
            new LandTypeRefDto(result.LandTypeCode),
            LandPricePositions.ToText(result.Position),
            result.KCoefficient);
        return Results.Json(
            new DataMetaEnvelope<IReadOnlyList<ComparedZoneDto>, CompareMetaDto>(items, meta),
            PricingJsonContext.Default.DataMetaEnvelopeIReadOnlyListComparedZoneDtoCompareMetaDto);
    }

    private static async Task<IResult> ParcelPriceAsync(HttpContext http, [FromRoute(Name = "parcel_code")] string parcelCode, ParcelLandPriceHandler handler)
    {
        var result = await handler.HandleAsync(parcelCode, ParseDate(http.Request.Query["effective_on"], "effective_on"), http.RequestAborted)
            .ConfigureAwait(false);
        var price = result.Price;
        var meta = ToDto(price.Period, result.EffectiveOn);
        var dto = new ParcelLandPriceDto
        {
            ParcelCode = price.Parcel.ParcelCode,
            AdminUnit = ToDto(result.AdminUnit),
            LandType = new LandTypeRefDto(price.Parcel.LandTypeCode),
            AreaM2 = price.Price.Area.SquareMetres,
            Zone = ToDto(price.Zone, result.AdminUnit),
            PositionCode = LandPricePositions.ToText(price.Row.Position),
            PricePerM2 = price.Price.PricePerM2.Dong,
            KCoefficient = price.Price.KCoefficient,
            PriceAfterKPerM2 = price.Price.PriceAfterKPerM2.Dong,
            TotalVnd = price.Price.ReferencePrice.Dong,
            Period = meta.Period,
        };
        return Results.Json(
            new DataMetaEnvelope<ParcelLandPriceDto, LandPriceMetaDto>(dto, meta),
            PricingJsonContext.Default.DataMetaEnvelopeParcelLandPriceDtoLandPriceMetaDto);
    }

    private static LandPriceMetaDto ToDto(PricePeriodSummary p, DateOnly effectiveOn) =>
        new(new LandPricePeriodDto(p.PeriodId, p.PeriodName, p.ValidFrom, p.ValidTo, p.LegalBasis), effectiveOn);

    private static AdminUnitRefDto? ToDto(AdminUnitInfo? unit) =>
        unit is null ? null : new AdminUnitRefDto(unit.Code, unit.Name, unit.Level, unit.LegacyProvinceCode, unit.LegacyProvinceName);

    /// <summary>Vùng giá; admin_unit chỉ gắn khi đơn vị tra được trùng mã với vùng.</summary>
    private static LandPriceZoneDto ToDto(LandPriceZone zone, AdminUnitInfo? unit) =>
        new(
            zone.ZoneCode,
            zone.Name,
            unit is not null && string.Equals(unit.Code, zone.AdminUnitCode, StringComparison.Ordinal) ? ToDto(unit) : null,
            zone.StreetName,
            zone.SegmentDesc);

    private static async Task<IResult> ListPeriodsAsync(HttpContext http, IPricingReadStore store)
    {
        var page = ParsePage(http);
        var periods = await store.ListPeriodsAsync(page, http.RequestAborted).ConfigureAwait(false);
        return Results.Json(
            new PageEnvelope<PeriodDto>(periods.Items.Select(ToDto).ToList(), Meta(page, periods.TotalItems)),
            PricingJsonContext.Default.PageEnvelopePeriodDto);
    }

    private static async Task<IResult> ListKCoefficientsAsync(HttpContext http, IPricingReadStore store)
    {
        var page = ParsePage(http);
        var ks = await store.ListKCoefficientsPageAsync(page, http.RequestAborted).ConfigureAwait(false);
        var items = ks.Items.Select(k => new KCoefficientDto
        {
            Id = k.Id,
            LandTypeCode = k.LandTypeCode,
            AdminUnitCode = k.AdminUnitCode,
            Coefficient = k.Coefficient,
            ValidFrom = k.ValidFrom,
            ValidTo = k.ValidTo,
            LegalBasis = k.LegalBasis,
            Version = k.Version,
        }).ToList();
        return Results.Json(new PageEnvelope<KCoefficientDto>(items, Meta(page, ks.TotalItems)), PricingJsonContext.Default.PageEnvelopeKCoefficientDto);
    }

    private static async Task<IResult> ExportAsync(ExportLandPricesHandler handler, HttpContext http)
    {
        var file = await handler.HandleAsync(http.RequestAborted).ConfigureAwait(false);
        return Results.File(file.Content, ExportLandPricesHandler.ContentType, file.FileName);
    }

    private static async Task<IResult> UpdateKCoefficientAsync(
        Guid id, HttpContext http, UpdateKCoefficientHandler handler)
    {
        JsonNode? parsed;
        try
        {
            parsed = await JsonNode.ParseAsync(http.Request.Body, cancellationToken: http.RequestAborted).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "invalid_json")]);
        }
        catch (InvalidOperationException)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "unsupported_content_type")]);
        }

        if (parsed is not JsonObject body)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "required")]);
        }

        var update = KCoefficientUpdateValidator.Parse(body);
        var result = await handler.HandleAsync(
            id,
            http.Request.Headers["If-Match"].ToString(),
            update,
            OfficerPermissionFilter.Actor(http),
            http.RequestAborted).ConfigureAwait(false);
        http.Response.Headers["ETag"] = "\"" + result.Version.ToString(CultureInfo.InvariantCulture) + "\"";
        return Results.Json(
            new DataEnvelope<KCoefficientDto>(ToDto(result)),
            PricingJsonContext.Default.DataEnvelopeKCoefficientDto);
    }

    private static KCoefficientDto ToDto(KCoefficient k) => new()
    {
        Id = k.Id,
        LandTypeCode = k.LandTypeCode,
        AdminUnitCode = k.AdminUnitCode,
        Coefficient = k.Coefficient,
        ValidFrom = k.ValidFrom,
        ValidTo = k.ValidTo,
        LegalBasis = k.LegalBasis,
        Version = k.Version,
    };

    private static async Task<IResult> IssuePeriodAsync(HttpContext http, IssuePricePeriodHandler handler)
    {
        IssuePricePeriodRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync(PricingJsonContext.Default.IssuePricePeriodRequest, http.RequestAborted).ConfigureAwait(false);
        }
        catch (System.Text.Json.JsonException)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "invalid_json")]);
        }
        catch (InvalidOperationException)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "unsupported_content_type")]);
        }

        if (request is null)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "required")]);
        }

        var result = await handler.HandleAsync(
            request,
            http.Request.Headers["Idempotency-Key"].ToString(),
            OfficerPermissionFilter.Actor(http),
            http.RequestAborted).ConfigureAwait(false);
        var dto = new DataEnvelope<IssuedPeriodDto>(new IssuedPeriodDto
        {
            Period = ToDto(result.Period),
            ZoneCount = result.ZoneCount,
            KCoefficientCount = result.KCoefficientCount,
        });
        if (result.Replayed)
        {
            http.Response.Headers["Idempotent-Replay"] = "true";
            return Results.Json(dto, PricingJsonContext.Default.DataEnvelopeIssuedPeriodDto, statusCode: StatusCodes.Status200OK);
        }

        return Results.Json(dto, PricingJsonContext.Default.DataEnvelopeIssuedPeriodDto, statusCode: StatusCodes.Status201Created);
    }

    private static PeriodDto ToDto(PricePeriodSummary p) => new()
    {
        PeriodId = p.PeriodId,
        PeriodName = p.PeriodName,
        ValidFrom = p.ValidFrom,
        ValidTo = p.ValidTo,
        LegalBasis = p.LegalBasis,
        PriceRowCount = p.PriceRowCount,
    };

    private static PageMeta Meta(PageRequest page, int total) =>
        new(page.Page, page.PageSize, total, total == 0 ? 0 : (total + page.PageSize - 1) / page.PageSize);

    /// <summary>Đọc page, page_size (common.yaml: page ≥ 1, 1 ≤ page_size ≤ 100, mặc định 1 và 20).</summary>
    internal static PageRequest ParsePage(HttpContext http)
    {
        var query = http.Request.Query;
        var page = ParseInt(query["page"].ToString(), "page", 1, int.MaxValue, 1);
        var size = ParseInt(query["page_size"].ToString(), "page_size", 1, PageRequest.MaxPageSize, PageRequest.DefaultPageSize);
        return new PageRequest(page, size);
    }

    private static int ParseInt(string raw, string field, int min, int max, int fallback)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return fallback;
        }

        return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max
            ? value
            : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, "out_of_range")]);
    }

    private static DateOnly? ParseDate(Microsoft.Extensions.Primitives.StringValues raw, string field)
    {
        var text = raw.ToString();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, "invalid_date")]);
    }
}
