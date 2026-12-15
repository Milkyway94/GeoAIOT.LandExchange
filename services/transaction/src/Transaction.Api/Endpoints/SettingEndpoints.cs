using Transaction.Api.Auth;
using Transaction.Application;

namespace Transaction.Api.Endpoints;

/// <summary>Cấu hình hệ thống (docs/04 mục 3.15, QT-S1–QT-S9; task T4.5, T4.16).</summary>
internal static class SettingEndpoints
{
    public static void MapSettingEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/admin/settings").AsOfficer();

        g.MapGet("", async (HttpContext http, SettingCommands commands) => Http.Data(await commands.ListGroupedAsync(http.RequestAborted)));

        g.MapGet("/history", async (HttpContext http, SettingCommands commands) =>
        {
            var (page, size) = Http.Paging(http);
            return Http.Page(await commands.HistoryAsync(Http.QueryStr(http, "setting_key"), page, size, http.RequestAborted), page, size);
        });

        g.MapGet("/{key}", async (string key, HttpContext http, SettingCommands commands) =>
        {
            var (data, version) = await commands.GetAsync(key, http.RequestAborted);
            return Http.Data(data, etagVersion: Http.ETag(version));
        });

        g.MapPut("/{key}", async (string key, HttpContext http, SettingCommands commands) =>
        {
            var ifMatch = Http.IfMatch(http);
            var body = await Http.BodyAsync(http);
            Http.RequireOnly(body, "value", "change_note");
            if (!body.ContainsKey("value"))
            {
                throw Errors.Validation("value", "required");
            }

            var (data, version) = await commands.UpdateAsync(key, ifMatch, body["value"]?.DeepClone(), Http.Str(body, "change_note"), http.RequestAborted);
            return Http.Data(data, etagVersion: Http.ETag(version));
        });

        g.MapPost("/{key}/approve", (string key, HttpContext http, SettingCommands commands) =>
            DecideAsync(http, key, approve: true, commands));

        g.MapPost("/{key}/reject", (string key, HttpContext http, SettingCommands commands) =>
            DecideAsync(http, key, approve: false, commands));
    }

    // QT-S6–QT-S8: thân SettingDecisionRequest {proposal_id, decision_note?}.
    private static async Task<IResult> DecideAsync(HttpContext http, string key, bool approve, SettingCommands commands)
    {
        var body = await Http.BodyAsync(http);
        Http.RequireOnly(body, "proposal_id", "decision_note");
        var proposalId = Http.Uuid(body, "proposal_id") ?? throw Errors.Validation("proposal_id", "required");
        var note = Http.Str(body, "decision_note");
        var (data, version) = approve
            ? await commands.ApprovePendingAsync(key, proposalId, note, http.RequestAborted)
            : await commands.RejectPendingAsync(key, proposalId, note, http.RequestAborted);
        return Http.Data(data, etagVersion: Http.ETag(version));
    }
}
