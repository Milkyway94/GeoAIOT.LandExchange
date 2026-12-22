using System.Text.Json.Nodes;
using Transaction.Api.Auth;
using Transaction.Application;

namespace Transaction.Api.Endpoints;

/// <summary>
/// GET /admin/workload, POST /admin/workload/rebalance, POST /admin/cases/bulk-assign (docs/04 mục 3.6, task T2.C3). Mã
/// quyền case.bulk_assign kiểm trong Application; phạm vi dữ liệu ở tầng truy vấn.
/// </summary>
internal static class WorkloadEndpoints
{
    /// <summary>maxItems của case_ids và moves trong hợp đồng.</summary>
    public const int MaxItems = 200;

    private static readonly string[] AssignmentReasons = ["auto_rebalance", "reassign"];

    public static void MapWorkloadEndpoints(this RouteGroupBuilder g)
    {
        g.MapGet("/workload", async (HttpContext http, WorkloadQueries q) =>
        {
            var branch = Http.QueryStr(http, "registry_branch_id") is { } b
                ? (Guid.TryParse(b, out var id) ? id : throw Http.Invalid("registry_branch_id"))
                : (Guid?)null;
            var filter = new WorkloadFilter(Http.QueryList(http, "admin_unit_code"), branch);
            var allowed = http.Items[ActorResolution.AllowedUnitsKey] as IReadOnlySet<string>;
            return Http.Data(await q.ReportAsync(filter, allowed, http.RequestAborted));
        });

        g.MapPost("/cases/bulk-assign", async (HttpContext http, OfficerCaseCommands commands, CaseQueries q) =>
        {
            var body = await Http.BodyAsync(http);
            Http.RequireOnly(body, "case_ids", "officer_id", "role_code", "note");
            var officerId = Http.Uuid(body, "officer_id") ?? throw CitizenEndpoints.Required("officer_id");
            var roleCode = RoleCode(body);
            var caseIds = Ids(body, "case_ids");
            if (caseIds.Distinct().Count() != caseIds.Count)
            {
                throw Http.Invalid("case_ids");
            }

            var outcome = await commands.BulkAssignAsync([.. caseIds.Select(c => new AssignMove(c, officerId))], roleCode, "manual", Http.Str(body, "note"), http.RequestAborted);
            return Http.Data(await ResultAsync(outcome, q, http.RequestAborted));
        });

        g.MapPost("/workload/rebalance", async (HttpContext http, OfficerCaseCommands commands, CaseQueries q) =>
        {
            var body = await Http.BodyAsync(http);
            Http.RequireOnly(body, "role_code", "moves", "assignment_reason", "note");
            var roleCode = RoleCode(body);
            var reason = Http.Str(body, "assignment_reason") ?? "reassign";
            if (!AssignmentReasons.Contains(reason, StringComparer.Ordinal))
            {
                throw Http.Invalid("assignment_reason");
            }

            var moves = Moves(body);
            var outcome = await commands.BulkAssignAsync(moves, roleCode, reason, Http.Str(body, "note"), http.RequestAborted);
            return Http.Data(await ResultAsync(outcome, q, http.RequestAborted));
        });
    }

    private static string RoleCode(JsonObject body)
    {
        var role = Http.RequiredStr(body, "role_code");
        return CaseQueries.AssignableRoles.Contains(role) ? role : throw Http.Invalid("role_code");
    }

    private static List<Guid> Ids(JsonObject body, string name)
    {
        if (body[name] is null)
        {
            throw CitizenEndpoints.Required(name);
        }

        if (body[name] is not JsonArray array || array.Count is 0 or > MaxItems)
        {
            throw Http.Invalid(name);
        }

        return [.. array.Select(n => n is JsonValue v && v.TryGetValue<string>(out var s) && Guid.TryParse(s, out var id) ? id : throw Http.Invalid(name))];
    }

    private static List<AssignMove> Moves(JsonObject body)
    {
        if (body["moves"] is null)
        {
            throw CitizenEndpoints.Required("moves");
        }

        if (body["moves"] is not JsonArray array || array.Count is 0 or > MaxItems)
        {
            throw Http.Invalid("moves");
        }

        var result = new List<AssignMove>();
        foreach (var node in array)
        {
            if (node is not JsonObject o)
            {
                throw Http.Invalid("moves");
            }

            Http.RequireOnly(o, "case_id", "to_officer_id");
            result.Add(new AssignMove(
                Http.Uuid(o, "case_id") ?? throw CitizenEndpoints.Required("moves.case_id"),
                Http.Uuid(o, "to_officer_id") ?? throw CitizenEndpoints.Required("moves.to_officer_id")));
        }

        return result;
    }

    private static async Task<JsonObject> ResultAsync(BulkAssignOutcome outcome, CaseQueries q, CancellationToken cancellationToken)
    {
        var assigned = new JsonArray();
        foreach (var a in outcome.Assigned)
        {
            assigned.Add(await q.AssignmentAsync(a, cancellationToken));
        }

        return new JsonObject
        {
            ["assigned"] = assigned,
            ["skipped"] = new JsonArray([.. outcome.Skipped.Select(s => (JsonNode)new JsonObject
            {
                ["case_id"] = s.CaseId.ToString("D"),
                ["error_code"] = s.ErrorCode,
            })]),
        };
    }
}
