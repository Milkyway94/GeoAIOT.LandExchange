using Transaction.Api.Auth;
using Transaction.Application;

namespace Transaction.Api.Endpoints;

/// <summary>Cấu hình hệ thống (docs/04 mục 3.15, QT-S1–QT-S5; task T4.5).</summary>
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
    }
}
