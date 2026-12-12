using Gddd.Errors;
using LandParcel.Api.Auth;
using LandParcel.Application;
using LandParcel.Application.Commands;
using LandParcel.Application.Queries;
using Microsoft.AspNetCore.Mvc;

namespace LandParcel.Api.Endpoints;

/// <summary>Thân yêu cầu POST /admin/admin-units/mappings.</summary>
public sealed record CreateMappingRequest(
    string? OldUnitCode,
    string? NewUnitCode,
    string? EffectiveDate,
    bool? IsAmbiguous,
    string? ResolutionHint,
    string? LegalBasis);

/// <summary>Đường dẫn REST của danh mục hành chính (tag admin-units, docs/04 mục 3.17).</summary>
internal static class AdminUnitEndpoints
{
    public static void MapAdminUnitEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/admin/admin-units").AsOfficer();

        g.MapGet(string.Empty, async ([FromQuery] string? page, [FromQuery(Name = "page_size")] string? pageSize, AdminUnitQueries q, CancellationToken ct) =>
        {
            var result = await q.ListCurrentAsync(QueryArgs.Page(page, pageSize), ct);
            return Results.Ok(new { data = result.Items, meta = result.Meta });
        });
        g.MapGet("/versions", async (
            [FromQuery(Name = "valid_on")] string? validOn,
            [FromQuery] string? page,
            [FromQuery(Name = "page_size")] string? pageSize,
            AdminUnitQueries q,
            CancellationToken ct) =>
        {
            var result = await q.ListVersionsAsync(QueryArgs.Date(validOn, "valid_on"), QueryArgs.Page(page, pageSize), ct);
            return Results.Ok(new { data = result.Items, meta = result.Meta });
        });
        g.MapGet("/mappings", async (
            [FromQuery(Name = "old_unit_code")] string? oldUnitCode,
            [FromQuery(Name = "new_unit_code")] string? newUnitCode,
            [FromQuery] string? page,
            [FromQuery(Name = "page_size")] string? pageSize,
            AdminUnitQueries q,
            CancellationToken ct) =>
        {
            var result = await q.ListMappingsAsync(oldUnitCode, newUnitCode, QueryArgs.Page(page, pageSize), ct);
            return Results.Ok(new { data = result.Items, meta = result.Meta });
        });
        g.MapPost("/mappings", async (CreateMappingRequest? body, AdminUnitCommands commands, AdminUnitQueries q, CancellationToken ct) =>
        {
            if (body?.OldUnitCode is not { Length: > 0 } oldCode || body.NewUnitCode is not { Length: > 0 } newCode)
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("old_unit_code", "required")]);
            }

            var effective = QueryArgs.Date(body.EffectiveDate, "effective_date")
                ?? throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("effective_date", "required")]);
            var mapping = await commands.CreateMappingAsync(
                new CreateMappingCommand(oldCode, newCode, effective, body.IsAmbiguous ?? false, body.ResolutionHint, body.LegalBasis), ct);
            return Results.Created($"/api/v1/admin/admin-units/mappings/{mapping.Id:D}", new { data = await q.GetMappingAsync(mapping.Id, ct) });
        });
        g.MapPost("/mappings/import", async (
            [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
            CatalogFile? body,
            AdminUnitCommands commands,
            CancellationToken ct) =>
        {
            // Idempotency bắt buộc theo hợp đồng. Lệnh nhập vốn luỹ đẳng theo nội dung (chỉ thêm dòng chưa có),
            // nên gửi lại cùng khoá cho cùng kết quả; chưa có kho lưu khoá chung (Cần sửa hợp đồng ở báo cáo).
            if (string.IsNullOrWhiteSpace(idempotencyKey))
            {
                throw new GdddException(ErrorCodes.IdempotencyKeyRequired);
            }

            if (body is null)
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "required")]);
            }

            var result = await commands.ImportAsync(body, ct);
            return Results.Ok(new
            {
                data = new
                {
                    units_inserted = result.UnitsInserted,
                    units_unchanged = result.UnitsUnchanged,
                    mappings_inserted = result.MappingsInserted,
                    mappings_unchanged = result.MappingsUnchanged,
                },
            });
        });
        g.MapGet("/mappings/resolve", async (
            [FromQuery] string? q,
            [FromQuery(Name = "as_of")] string? asOf,
            [FromQuery(Name = "document_date")] string? documentDate,
            AdminUnitQueries queries,
            CancellationToken ct) =>
            Results.Ok(new
            {
                data = await queries.ResolveAsync(q ?? string.Empty, QueryArgs.Date(asOf, "as_of"), QueryArgs.Date(documentDate, "document_date"), ct),
            }));
        g.MapGet("/mappings/{id:guid}", async (Guid id, AdminUnitQueries q, CancellationToken ct) =>
            Results.Ok(new { data = await q.GetMappingAsync(id, ct) }));
    }
}
