using System.Globalization;
using Gddd.Errors;
using Gddd.Pricing.Api.Contracts;
using Gddd.Pricing.Api.Security;
using Gddd.Pricing.Application;
using Gddd.Pricing.Application.Commands;
using Gddd.Pricing.Application.Queries;
using Gddd.Pricing.Domain;

namespace Gddd.Pricing.Api.Endpoints;

/// <summary>
/// Đường dẫn REST của pricing-service theo contracts/openapi/pricing-service.openapi.yaml, gốc /api/v1.
/// Chưa làm ở T1.8 (lý do ở báo cáo): /land-prices/compare, /land-prices/export,
/// /land-prices/parcel/{parcel_code}, /tiles/price-zones/{z}/{x}/{y}.mvt, PUT /admin/k-coefficients/{id}.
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

        var admin = api.MapGroup("/admin");
        admin.MapGet("/land-prices/periods", ListPeriodsAsync).RequireOfficerPermission(PricingPermissions.ConfigLandPrice);
        admin.MapPost("/land-prices/periods", IssuePeriodAsync).RequireOfficerPermission(PricingPermissions.ConfigLandPrice);
        admin.MapGet("/k-coefficients", ListKCoefficientsAsync).RequireOfficerPermission(PricingPermissions.ConfigLandPrice);
        return app;
    }

    private static async Task<IResult> LookupAsync(HttpContext http, LandPriceLookupHandler handler)
    {
        var query = http.Request.Query;
        var result = await handler.HandleAsync(
            new LandPriceLookupQuery(query["zone_code"].ToString(), query["land_type_code"].ToString(), ParseDate(query["effective_on"], "effective_on")),
            http.RequestAborted).ConfigureAwait(false);
        var dto = new LandPriceDto(
            new LookupZoneDto(result.Zone.ZoneCode, result.Zone.Name, new AdminUnitRefDto(result.Zone.AdminUnitCode, result.AdminUnitName)),
            new LandTypeRefDto(result.LandTypeCode),
            new LookupPeriodDto(result.Period.PeriodId, result.Period.PeriodName, result.Period.ValidFrom, result.Period.ValidTo),
            result.KCoefficient,
            result.Positions.Select(p => new PositionPriceDto(LandPricePositions.ToText(p.Position), p.PositionDesc, p.PricePerM2.Dong, p.PriceAfterKPerM2.Dong)).ToList(),
            Notice);
        return Results.Json(new DataEnvelope<LandPriceDto>(dto), PricingJsonContext.Default.DataEnvelopeLandPriceDto);
    }

    private static async Task<IResult> ListZonesAsync(HttpContext http, ListZonesHandler handler)
    {
        var query = http.Request.Query;
        var page = ParsePage(http);
        var (_, zones) = await handler.HandleAsync(query["admin_unit_code"].ToString(), ParseDate(query["effective_on"], "effective_on"), page, http.RequestAborted)
            .ConfigureAwait(false);
        var items = zones.Items.Select(z => new ZoneDto
        {
            Id = z.Id,
            ZoneCode = z.ZoneCode,
            Name = z.Name,
            AdminUnitCode = z.AdminUnitCode,
            StreetName = z.StreetName,
            SegmentDesc = z.SegmentDesc,
        }).ToList();
        return Results.Json(new PageEnvelope<ZoneDto>(items, Meta(page, zones.TotalItems)), PricingJsonContext.Default.PageEnvelopeZoneDto);
    }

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
