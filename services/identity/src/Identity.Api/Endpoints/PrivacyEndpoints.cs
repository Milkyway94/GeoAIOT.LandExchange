using System.Globalization;
using System.Text.Json.Nodes;
using Identity.Api.Security;
using Identity.Application;
using Identity.Domain;

namespace Identity.Api.Endpoints;

/// <summary>
/// Yêu cầu của chủ thể dữ liệu (docs/04 mục 3.21, task T4.2). Thời hạn 72 giờ liên tục là hằng của
/// <see cref="PrivacyDeadline"/> và của CSDL, không có endpoint, tham số hay cấu hình nào gia hạn. Kiểm quyền chi tiết
/// và phạm vi trong service (<see cref="PrivacyRequestHandlingService"/>), không trông vào gateway.
/// </summary>
public static class PrivacyEndpoints
{
    /// <summary>Gắn đường dẫn dưới <paramref name="api"/>.</summary>
    public static RouteGroupBuilder MapPrivacyEndpoints(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapGet("/me/privacy-requests", OwnListAsync).RequireCitizen();
        api.MapPost("/me/privacy-requests", SubmitAsync).RequireCitizen();
        api.MapGet("/me/privacy-requests/{id:guid}", OwnGetAsync).RequireCitizen();
        api.MapGet("/me/data-export", DataExportAsync).RequireCitizen();
        api.MapPost("/me/deletion-request", DeletionRequestAsync).RequireCitizen();

        var admin = api.MapGroup("/admin/privacy-requests");
        // Mã quyền kiểm trong service: người chỉ có privacy.request.handle thấy yêu cầu giao cho mình.
        admin.MapGet(string.Empty, ListAsync).RequireOfficer();
        admin.MapGet("/{id:guid}", GetAsync).RequireOfficer(Permissions.PrivacyRequestHandle);
        admin.MapPost("/{id:guid}/assign", AssignAsync).RequireOfficer(Permissions.PrivacyRequestList);
        admin.MapPost("/{id:guid}/respond", RespondAsync).RequireOfficer(Permissions.PrivacyRequestHandle);
        admin.MapPost("/{id:guid}/refuse", RefuseAsync).RequireOfficer(Permissions.PrivacyRequestRefuse);
        return api;
    }

    private static async Task<IResult> OwnListAsync(HttpContext http, PrivacyRequestIntakeService intake)
    {
        var (page, size) = Http.Paging(http);
        var (items, total) = await intake.ListOwnAsync(RequestContext.Citizen(http), page, size, http.RequestAborted).ConfigureAwait(false);
        return Http.Page(new JsonArray([.. items.Select(i => (JsonNode?)Mappers.PrivacyRequest(i))]), page, size, total);
    }

    private static async Task<IResult> OwnGetAsync(HttpContext http, Guid id, PrivacyRequestIntakeService intake)
    {
        var view = await intake.GetOwnAsync(RequestContext.Citizen(http), id, http.RequestAborted).ConfigureAwait(false);
        return Http.Data(Mappers.PrivacyRequest(view), etagVersion: Version(view));
    }

    private static async Task<IResult> SubmitAsync(HttpContext http, PrivacyRequestIntakeService intake, IdempotencyGuard idempotency)
    {
        var body = Http.Only(await Http.BodyAsync(http).ConfigureAwait(false), "request_type", "subject_scope", "request_text", "related_case_code");
        var command = new SubmitPrivacyRequestCommand(
            Http.Enum<DataSubjectRequestType>(Http.Str(body, "request_type"), "request_type"),
            Http.Str(body, "subject_scope"),
            Http.Str(body, "request_text"),
            Http.Str(body, "related_case_code"));
        return await SubmitOnceAsync(http, intake, idempotency, "privacy-request", body, command).ConfigureAwait(false);
    }

    private static async Task<IResult> DeletionRequestAsync(HttpContext http, PrivacyRequestIntakeService intake, IdempotencyGuard idempotency)
    {
        // Đường rút gọn (QT-PR9): cùng bảng, cùng thời hạn với POST /me/privacy-requests, request_type = deletion.
        var body = Http.Only(await Http.BodyAsync(http).ConfigureAwait(false), "subject_scope", "request_text");
        var command = new SubmitPrivacyRequestCommand(DataSubjectRequestType.Deletion, Http.Str(body, "subject_scope"), Http.Str(body, "request_text"), null);
        return await SubmitOnceAsync(http, intake, idempotency, "deletion-request", body, command).ConfigureAwait(false);
    }

    /// <summary>
    /// Idempotency-Key bắt buộc (docs/04 mục 1.6): thời hạn 72 giờ tính từ lần nhận đầu, bấm lại không sinh hai yêu cầu.
    /// </summary>
    private static async Task<IResult> SubmitOnceAsync(
        HttpContext http, PrivacyRequestIntakeService intake, IdempotencyGuard idempotency, string route, JsonObject body, SubmitPrivacyRequestCommand command)
    {
        var principal = RequestContext.Citizen(http);
        var key = IdempotencyGuard.RequireKey(http);
        var scope = $"{route}:{principal.Citizen.Id:N}";
        if (await idempotency.ReplayAsync(http, scope, key, body, StatusCodes.Status201Created).ConfigureAwait(false) is { } replay)
        {
            return replay;
        }

        var view = await intake.SubmitAsync(principal, command, http.RequestAborted).ConfigureAwait(false);
        var data = Mappers.PrivacyRequest(view);
        await idempotency.StoreAsync(http, scope, key, body, data).ConfigureAwait(false);
        return Http.Data(data, StatusCodes.Status201Created, Version(view));
    }

    private static async Task<IResult> DataExportAsync(HttpContext http, PrivacyRequestIntakeService intake)
    {
        var view = await intake.RequestExportAsync(RequestContext.Citizen(http), http.RequestAborted).ConfigureAwait(false);
        return Http.Data(Mappers.PrivacyRequest(view), etagVersion: Version(view));
    }

    private static async Task<IResult> ListAsync(HttpContext http, PrivacyRequestHandlingService handling)
    {
        var (page, size) = Http.Paging(http);
        // Lọc theo loại, trạng thái, hạn (docs/04 mục 3.21). Tham số là đề xuất của service: hợp đồng chỉ khai page, page_size.
        var filter = new PrivacyRequestFilter(
            Http.QueryList(http, "request_type")?.Select(v => Http.Enum<DataSubjectRequestType>(v, "request_type")!.Value).ToList(),
            Http.QueryList(http, "status")?.Select(v => Http.Enum<DataSubjectRequestStatus>(v, "status")!.Value).ToList(),
            Http.QueryBool(http, "is_overdue"));
        var (items, total) = await handling.ListAsync(RequestContext.Officer(http), filter, page, size, http.RequestAborted).ConfigureAwait(false);
        return Http.Page(new JsonArray([.. items.Select(i => (JsonNode?)Mappers.PrivacyRequest(i))]), page, size, total);
    }

    private static async Task<IResult> GetAsync(HttpContext http, Guid id, PrivacyRequestHandlingService handling)
    {
        var view = await handling.GetAsync(RequestContext.Officer(http), id, http.RequestAborted).ConfigureAwait(false);
        return Http.Data(Mappers.PrivacyRequest(view), etagVersion: Version(view));
    }

    private static async Task<IResult> AssignAsync(HttpContext http, Guid id, PrivacyRequestHandlingService handling)
    {
        var body = Http.Only(await Http.BodyAsync(http).ConfigureAwait(false), "assigned_officer_id", "note");
        var view = await handling.AssignAsync(
            RequestContext.Officer(http), id, new AssignPrivacyRequestCommand(Http.Uuid(body, "assigned_officer_id"), Http.Str(body, "note"), OptionalIfMatch(http)),
            http.RequestAborted).ConfigureAwait(false);
        return Http.Data(Mappers.PrivacyRequest(view), etagVersion: Version(view));
    }

    private static async Task<IResult> RespondAsync(HttpContext http, Guid id, PrivacyRequestHandlingService handling)
    {
        var body = Http.Only(await Http.BodyAsync(http).ConfigureAwait(false), "response_text", "response_document_key");
        var view = await handling.RespondAsync(
            RequestContext.Officer(http), id,
            new RespondPrivacyRequestCommand(Http.Str(body, "response_text"), Http.Str(body, "response_document_key"), OptionalIfMatch(http)),
            http.RequestAborted).ConfigureAwait(false);
        return Http.Data(Mappers.PrivacyRequest(view), etagVersion: Version(view));
    }

    private static async Task<IResult> RefuseAsync(HttpContext http, Guid id, PrivacyRequestHandlingService handling)
    {
        var body = Http.Only(await Http.BodyAsync(http).ConfigureAwait(false), "refusal_legal_basis", "response_text", "response_document_key");
        var view = await handling.RefuseAsync(
            RequestContext.Officer(http), id,
            new RefusePrivacyRequestCommand(
                Http.Str(body, "refusal_legal_basis"), Http.Str(body, "response_text"), Http.Str(body, "response_document_key"), OptionalIfMatch(http)),
            http.RequestAborted).ConfigureAwait(false);
        return Http.Data(Mappers.PrivacyRequest(view), etagVersion: Version(view));
    }

    /// <summary>If-Match tuỳ chọn (hợp đồng của ba thao tác chưa khai header này): có thì phải khớp version.</summary>
    private static int? OptionalIfMatch(HttpContext http) =>
        http.Request.Headers.IfMatch.Count == 0 ? null : Http.IfMatch(http);

    private static string Version(PrivacyRequestView view) => view.Request.Version.ToString(CultureInfo.InvariantCulture);
}
