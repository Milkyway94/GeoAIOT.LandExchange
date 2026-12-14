using Microsoft.Extensions.Caching.Distributed;
using Transaction.Api.Auth;
using Transaction.Application;
using Transaction.Domain;

namespace Transaction.Api.Endpoints;

/// <summary>Phản ánh, kiến nghị, khiếu nại, tố cáo (docs/04 mục 3.11; task T4.5).</summary>
internal static class ComplaintEndpoints
{
    public static void MapComplaintEndpoints(this IEndpointRouteBuilder app)
    {
        var citizen = app.MapGroup("/api/v1/complaints").AsCitizen();

        citizen.MapGet("", async (HttpContext http, ComplaintCommands commands) =>
        {
            var (page, size) = Http.Paging(http);
            return Http.Page(await commands.CitizenListAsync(page, size, http.RequestAborted), page, size);
        });

        citizen.MapPost("", async (HttpContext http, ComplaintCommands commands, ActorContext actor, IDistributedCache cache) =>
        {
            var key = IdempotencyGuard.RequireKey(http);
            var body = await Http.BodyAsync(http);
            var guard = new IdempotencyGuard(cache);
            var scope = actor.Label + ":complaint";
            if (await guard.ReplayAsync(http, scope, key, body) is { } replay)
            {
                return replay;
            }

            Http.RequireOnly(body, "complaint_type", "case_id", "title", "content", "declaration_confirmed");
            var input = new ComplaintCreateInput(
                Http.Enum<ComplaintType>(Http.Str(body, "complaint_type"), "complaint_type") ?? throw Errors.Validation("complaint_type", "required"),
                Http.Uuid(body, "case_id"),
                Http.Str(body, "title"),
                Http.Str(body, "content"),
                Http.Bool(body, "declaration_confirmed") ?? false);
            var complaint = await commands.CitizenCreateAsync(input, http.RequestAborted);
            var data = await commands.ViewAsync(complaint, http.RequestAborted);
            await guard.StoreAsync(http, scope, key, body, data);
            return Http.Data(data, StatusCodes.Status201Created);
        });

        citizen.MapGet("/{id:guid}", async (Guid id, HttpContext http, ComplaintCommands commands) =>
            Http.Data(await commands.CitizenGetAsync(id, http.RequestAborted)));

        citizen.MapPost("/{id:guid}/appeal", async (Guid id, HttpContext http, ComplaintCommands commands, ActorContext actor, IDistributedCache cache) =>
        {
            var body = await Http.BodyAsync(http);
            var key = IdempotencyGuard.OptionalKey(http);
            var guard = new IdempotencyGuard(cache);
            var scope = actor.Label + ":complaint-appeal:" + id.ToString("D");
            if (key is not null && await guard.ReplayAsync(http, scope, key, body) is { } replay)
            {
                return replay;
            }

            Http.RequireOnly(body, "title", "content", "declaration_confirmed");
            var complaint = await commands.CitizenAppealAsync(id, new ComplaintAppealInput(
                Http.Str(body, "title"), Http.Str(body, "content"), Http.Bool(body, "declaration_confirmed") ?? false), http.RequestAborted);
            var data = await commands.ViewAsync(complaint, http.RequestAborted);
            if (key is not null)
            {
                await guard.StoreAsync(http, scope, key, body, data);
            }

            return Http.Data(data);
        });

        var admin = app.MapGroup("/api/v1/admin/complaints").AsOfficer();

        admin.MapGet("", async (HttpContext http, ComplaintCommands commands) =>
        {
            var (page, size) = Http.Paging(http);
            var filter = new ComplaintFilter(
                Http.QueryEnums<ComplaintType>(http, "complaint_type"),
                Http.QueryEnums<ComplaintStatus>(http, "status"),
                Http.QueryBool(http, "overdue"));
            return Http.Page(await commands.OfficerListAsync(filter, page, size, http.RequestAborted), page, size);
        });

        admin.MapPost("/{id:guid}/assign", async (Guid id, HttpContext http, ComplaintCommands commands) =>
        {
            var body = await Http.BodyAsync(http);
            Http.RequireOnly(body, "assigned_unit", "assigned_officer_id", "note");
            return Http.Data(await commands.AssignAsync(id, new ComplaintAssignInput(
                Http.Str(body, "assigned_unit"), Http.Uuid(body, "assigned_officer_id"), Http.Str(body, "note")), http.RequestAborted));
        });

        admin.MapPost("/{id:guid}/responses", async (Guid id, HttpContext http, ComplaintCommands commands) =>
        {
            var body = await Http.BodyAsync(http);
            Http.RequireOnly(body, "content", "legal_basis", "conclusion", "response_no", "document_key", "responded_by_unit", "is_final");
            var input = new ComplaintRespondInput(
                Http.Str(body, "content"),
                Http.Str(body, "legal_basis"),
                Http.Str(body, "conclusion"),
                Http.Str(body, "response_no"),
                Http.Str(body, "document_key"),
                Http.Str(body, "responded_by_unit"),
                Http.Bool(body, "is_final") ?? true);
            return Http.Data(await commands.RespondAsync(id, input, http.RequestAborted), StatusCodes.Status201Created);
        });
    }
}
