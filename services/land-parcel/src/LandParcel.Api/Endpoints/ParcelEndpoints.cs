using Gddd.Errors;
using LandParcel.Api.Auth;
using LandParcel.Application;
using LandParcel.Application.Commands;
using LandParcel.Application.Queries;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace LandParcel.Api.Endpoints;

/// <summary>Thân yêu cầu POST /admin/parcels/{id}/confirm-admin-unit.</summary>
/// <param name="AdminUnitCode">admin_unit_code.</param>
/// <param name="Note">note.</param>
public sealed record ConfirmAdminUnitRequest(string? AdminUnitCode, string? Note);

/// <summary>Đường dẫn REST của thửa đất (contracts/openapi/land-parcel-service.openapi.yaml, tag parcels, map).</summary>
internal static class ParcelEndpoints
{
    public static void MapParcelEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");

        var pub = api.MapGroup(string.Empty).AsPublic();
        pub.MapGet("/parcels/{parcel_code}", async ([FromRoute(Name = "parcel_code")] string parcelCode, ParcelQueries q, CancellationToken ct) =>
            Results.Ok(new { data = await q.GetPublicAsync(parcelCode, ct) }));
        pub.MapGet("/map/clusters", async (
            [FromQuery] string? bbox,
            [FromQuery] string? zoom,
            [FromQuery(Name = "land_type_code")] string? landTypeCode,
            [FromQuery(Name = "price_min")] string? priceMin,
            [FromQuery(Name = "price_max")] string? priceMax,
            MapQueries q,
            CancellationToken ct) =>
        {
            var (clusters, meta) = await q.ClustersAsync(bbox, QueryArgs.Int(zoom, "zoom"), Input.Csv(landTypeCode),
                QueryArgs.Long(priceMin, "price_min"), QueryArgs.Long(priceMax, "price_max"), ct);
            return Results.Ok(new { data = clusters, meta });
        });

        var me = api.MapGroup("/me").AsCitizen();
        me.MapGet("/parcels", async (
            [FromQuery(Name = "trade_status")] string? tradeStatus,
            [FromQuery] string? page,
            [FromQuery(Name = "page_size")] string? pageSize,
            ParcelQueries q,
            CancellationToken ct) =>
        {
            var (result, summary, syncedAt) = await q.ListForCitizenAsync(Input.Csv(tradeStatus), QueryArgs.Page(page, pageSize), ct);
            return Results.Ok(new
            {
                data = result.Items,
                meta = new
                {
                    page = result.Meta.Page,
                    page_size = result.Meta.PageSize,
                    total_items = result.Meta.TotalItems,
                    total_pages = result.Meta.TotalPages,
                    summary,
                    ilis_synced_at = syncedAt,
                },
            });
        });
        me.MapGet("/parcels/{parcel_code}", async ([FromRoute(Name = "parcel_code")] string parcelCode, ParcelQueries q, CancellationToken ct) =>
            Results.Ok(new { data = await q.GetForCitizenAsync(parcelCode, ct) }));

        var admin = api.MapGroup("/admin").AsOfficer();
        admin.MapGet("/parcels", async (
            HttpRequest request,
            ParcelQueries q,
            IOptions<SpatialOptions> spatialOptions,
            CancellationToken ct) =>
        {
            var query = request.Query;
            var spatial = SpatialFilter.Parse(query["bbox"], QueryArgs.Double(query["lon"], "lon"), QueryArgs.Double(query["lat"], "lat"),
                QueryArgs.Double(query["radius_m"], "radius_m"), query["within_admin_unit"], spatialOptions.Value);
            var filter = new AdminParcelFilter
            {
                AdminUnitCodes = Input.Csv(query["admin_unit_code"]),
                LandTypeCodes = Input.Csv(query["land_type_code"]),
                TradeStatuses = Input.Csv(query["trade_status"]),
                SyncStatuses = Input.Csv(query["sync_status"]),
                AddressResolutionStatus = query["address_resolution_status"],
                Q = query["q"],
                Sort = query["sort"],
                Spatial = spatial,
            };
            var result = await q.ListForOfficerAsync(filter, QueryArgs.Page(query["page"], query["page_size"]), ct);
            return Results.Ok(new { data = result.Items, meta = result.Meta });
        });
        admin.MapGet("/parcels/address-resolution", async (
            [FromQuery] string? page,
            [FromQuery(Name = "page_size")] string? pageSize,
            ParcelQueries q,
            CancellationToken ct) =>
            Results.Ok(new { data = await q.AddressResolutionQueueAsync(QueryArgs.Page(page, pageSize), ct) }));
        admin.MapGet("/parcels/{id:guid}", async (Guid id, ParcelQueries q, CancellationToken ct) =>
            Results.Ok(new { data = await q.GetForOfficerAsync(id, ct) }));
        admin.MapPost("/parcels/{id:guid}/confirm-admin-unit", async (
            Guid id,
            ConfirmAdminUnitRequest? body,
            ParcelCommands commands,
            ParcelQueries q,
            CancellationToken ct) =>
        {
            if (body is null)
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "required")]);
            }

            await commands.ConfirmAdminUnitAsync(id, body.AdminUnitCode ?? string.Empty, body.Note ?? string.Empty, ct);
            return Results.Ok(new { data = await q.GetForOfficerAsync(id, ct) });
        });
    }
}
