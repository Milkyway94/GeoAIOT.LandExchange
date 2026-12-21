using System.Text.Json.Nodes;
using Gddd.Errors;
using Identity.Api.Security;
using Identity.Application;
using Identity.Domain;

namespace Identity.Api.Endpoints;

/// <summary>
/// Uỷ quyền công dân (docs/04 mục 3.1, docs/06 mục 6): GET/POST/DELETE /me/delegations và bước cán bộ
/// xác nhận văn bản công chứng POST /admin/delegations/{id}/verify (QT-ID7, QT-ID8). Không lộ số định danh rõ.
/// </summary>
public static class DelegationEndpoints
{
    /// <summary>Kích thước tối đa tệp văn bản uỷ quyền gửi lên API (đề xuất của service: 4 MiB).</summary>
    public const long MaxDeedBytes = 4L * 1024 * 1024;

    /// <summary>Gắn đường dẫn dưới <paramref name="api"/>.</summary>
    public static RouteGroupBuilder MapDelegationEndpoints(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapGet("/me/delegations", ListAsync).RequireCitizen();
        api.MapPost("/me/delegations", CreateAsync).RequireCitizen();
        api.MapDelete("/me/delegations/{id:guid}", RevokeAsync).RequireCitizen();
        api.MapPost("/admin/delegations/{id:guid}/verify", VerifyAsync)
            .RequireOfficer(Permissions.DelegationVerify);
        return api;
    }

    private static async Task<IResult> ListAsync(HttpContext http, DelegationService delegations)
    {
        var (page, size) = Http.Paging(http);
        var (items, total) = await delegations.ListAsync(RequestContext.Citizen(http), page, size, http.RequestAborted)
            .ConfigureAwait(false);
        var array = new JsonArray();
        foreach (var row in items)
        {
            array.Add((JsonNode?)Json(new DelegationView(row.Delegation, row.Granted, row.CounterpartName, row.CounterpartNationalIdMasked)));
        }

        return Http.Page(array, page, size, total);
    }

    private static async Task<IResult> CreateAsync(HttpContext http, DelegationService delegations)
    {
        if (!http.Request.HasFormContentType)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "multipart_required")]);
        }

        var form = await http.Request.ReadFormAsync(http.RequestAborted).ConfigureAwait(false);
        var actions = form["scope_actions"]
            .SelectMany(value => (value ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .ToList();
        byte[]? content = null;
        string? mime = null;
        string? fileName = null;
        if (form.Files.GetFile("deed_file") is { } file)
        {
            if (file.Length > MaxDeedBytes)
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("deed_file", "too_large")]);
            }

            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, http.RequestAborted).ConfigureAwait(false);
            content = buffer.ToArray();
            mime = file.ContentType;
            fileName = file.FileName;
        }

        var view = await delegations.CreateAsync(
            RequestContext.Citizen(http),
            new CreateDelegationCommand(
                form["agent_national_id"].ToString(),
                form["relationship"].ToString(),
                form["scope_parcel_code"].ToString(),
                actions,
                form["valid_from"].ToString(),
                form["valid_to"].ToString(),
                content,
                mime,
                fileName),
            http.RequestAborted).ConfigureAwait(false);
        return Http.Data(Json(view), StatusCodes.Status201Created);
    }

    private static async Task<IResult> RevokeAsync(HttpContext http, Guid id, DelegationService delegations)
    {
        var view = await delegations.RevokeAsync(RequestContext.Citizen(http), id, http.RequestAborted).ConfigureAwait(false);
        return Http.Data(Json(view));
    }

    private static async Task<IResult> VerifyAsync(HttpContext http, Guid id, DelegationService delegations)
    {
        var view = await delegations.VerifyAsync(RequestContext.Officer(http), id, http.RequestAborted).ConfigureAwait(false);
        return Http.Data(Json(view));
    }

    private static JsonObject Json(DelegationView view)
    {
        var delegation = view.Delegation;
        return new JsonObject
        {
            ["id"] = delegation.Id.ToString("D"),
            ["direction"] = view.Granted ? "granted" : "received",
            ["counterpart_name"] = view.CounterpartName,
            ["counterpart_national_id_masked"] = view.CounterpartNationalIdMasked,
            ["relationship"] = delegation.Relationship,
            ["scope_parcel_code"] = null,
            ["scope_actions"] = Http.Array(delegation.ScopeActions),
            ["valid_from"] = Http.Day(delegation.ValidFrom),
            ["valid_to"] = Http.Day(delegation.ValidTo),
            ["status"] = EnumText.Of(delegation.Status),
            ["deed_signature_status"] = EnumText.Of(delegation.DeedSignatureStatus),
            ["verified_at"] = Http.Time(delegation.VerifiedAt),
            ["revoked_at"] = Http.Time(delegation.RevokedAt),
            ["version"] = delegation.Version,
        };
    }
}
