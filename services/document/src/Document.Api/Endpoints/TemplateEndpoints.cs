using System.Globalization;
using System.Text.Json.Nodes;
using Gddd.Document.Api.Auth;
using Gddd.Document.Api.Contracts;
using Gddd.Document.Application;
using Gddd.Document.Application.Signing;
using Gddd.Document.Application.Templates;
using Gddd.Document.Domain;
using Gddd.Errors;

namespace Gddd.Document.Api.Endpoints;

/// <summary>
/// Biểu mẫu hành chính (docs/04 mục 3.19, QT-TP1–QT-TP9; task T4.C1): <c>/admin/document-templates/**</c>. Soạn
/// (template.draft) và phát hành, thu hồi (template.publish) là hai endpoint, hai mã quyền; người phát hành khác người
/// soạn (QT-TP2). Kiểm quyền ở <see cref="TemplateCommands"/>.
/// </summary>
public static class TemplateEndpoints
{
    private const int MaxNoteLength = 2000;

    /// <summary>Gắn đường dẫn.</summary>
    public static IEndpointRouteBuilder MapTemplateEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.MapGroup("/api/v1/admin/document-templates").AsOfficer();
        group.MapGet(string.Empty, ListAsync);
        group.MapPost(string.Empty, CreateAsync);
        group.MapGet("/{code}", GetAsync);
        group.MapPost("/{code}/drafts", CreateDraftAsync);
        group.MapPatch("/{code}/drafts/{draft_id}", UpdateDraftAsync);
        group.MapPost("/{code}/drafts/{draft_id}/preview", PreviewAsync);
        group.MapPost("/{code}/drafts/{draft_id}/publish", PublishAsync);
        group.MapPost("/{code}/versions/{version_no}/withdraw", WithdrawAsync);
        return app;
    }

    private static async Task<IResult> ListAsync(
        int? page, [Microsoft.AspNetCore.Mvc.FromQuery(Name = "page_size")] int? pageSize, TemplateCommands commands, CancellationToken ct)
    {
        var request = PageRequest.From(page, pageSize);
        var result = await commands.ListAsync(request, ct);
        var empty = new Dictionary<Guid, OfficerName>();
        return Results.Json(
            new PageEnvelope<DocumentTemplateDto>([.. result.Items.Select(t => DocumentTemplateDto.From(t, [], empty, includeVersions: false))], PageMeta.From(request, result.TotalItems)),
            DocumentJsonContext.Default.PageEnvelopeDocumentTemplateDto);
    }

    private static async Task<IResult> CreateAsync(HttpContext http, TemplateCommands commands)
    {
        var body = SigningJson.ParseObject(await SigningJson.ReadRawAsync(http));
        SigningJson.RequireOnly(body, string.Empty, "code", "name", "description");
        var template = await commands.CreateTemplateAsync(
            SigningJson.RequiredString(body, "code", "code", 64),
            SigningJson.RequiredString(body, "name", "name", 500),
            OptionalNullableString(body, "description", MaxNoteLength),
            http.RequestAborted);
        return Results.Json(
            new DataEnvelope<DocumentTemplateDto>(DocumentTemplateDto.From(template, [], new Dictionary<Guid, OfficerName>(), includeVersions: true)),
            DocumentJsonContext.Default.DataEnvelopeDocumentTemplateDto, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> GetAsync(string code, TemplateCommands commands, IOfficerDirectory officers, CancellationToken ct)
    {
        var detail = await commands.GetAsync(code, ct);
        var names = await RetentionEndpoints.NamesAsync(officers, detail.Versions.SelectMany(DocumentTemplateVersionDto.Officers).Select(g => (Guid?)g), ct);
        return Results.Json(
            new DataEnvelope<DocumentTemplateDto>(DocumentTemplateDto.From(detail.Template, detail.Versions, names, includeVersions: true)),
            DocumentJsonContext.Default.DataEnvelopeDocumentTemplateDto);
    }

    private static async Task<IResult> CreateDraftAsync(string code, HttpContext http, TemplateCommands commands, IOfficerDirectory officers)
    {
        var body = SigningJson.ParseObject(await SigningJson.ReadRawAsync(http));
        var patch = ReadDraft(body);
        if (patch.Body is null)
        {
            throw SigningJson.Invalid("body", "required");
        }

        var draft = await commands.CreateDraftAsync(code, patch.Body, patch.SampleData, patch.ChangeNote, http.RequestAborted);
        return await VersionResultAsync(draft, officers, StatusCodes.Status201Created, http.RequestAborted);
    }

    private static async Task<IResult> UpdateDraftAsync(
        string code, [Microsoft.AspNetCore.Mvc.FromRoute(Name = "draft_id")] string draftId, HttpContext http, TemplateCommands commands, IOfficerDirectory officers)
    {
        var id = ParseId(draftId);
        var version = SigningJson.IfMatch(http);
        var body = SigningJson.ParseObject(await SigningJson.ReadRawAsync(http));
        if (body.Count == 0)
        {
            throw SigningJson.Invalid("body", "empty_patch");
        }

        var draft = await commands.UpdateDraftAsync(code, id, ReadDraft(body), version, http.RequestAborted);
        return await VersionResultAsync(draft, officers, StatusCodes.Status200OK, http.RequestAborted);
    }

    private static async Task<IResult> PreviewAsync(
        string code, [Microsoft.AspNetCore.Mvc.FromRoute(Name = "draft_id")] string draftId, HttpContext http, TemplateCommands commands)
    {
        var id = ParseId(draftId);
        var raw = await SigningJson.ReadRawAsync(http);
        JsonObject? sample = null;
        if (raw.Length > 0)
        {
            var body = SigningJson.ParseObject(raw);
            SigningJson.RequireOnly(body, string.Empty, "sample_data");
            sample = SampleData(body);
        }

        var preview = await commands.PreviewAsync(code, id, sample, http.RequestAborted);
        return Results.Json(new DataEnvelope<DocumentTemplatePreviewDto>(DocumentTemplatePreviewDto.From(preview)),
            DocumentJsonContext.Default.DataEnvelopeDocumentTemplatePreviewDto);
    }

    private static async Task<IResult> PublishAsync(
        string code, [Microsoft.AspNetCore.Mvc.FromRoute(Name = "draft_id")] string draftId, HttpContext http, TemplateCommands commands, IOfficerDirectory officers)
    {
        var id = ParseId(draftId);
        var raw = await SigningJson.ReadRawAsync(http);
        DateTimeOffset? effectiveFrom = null;
        if (raw.Length > 0)
        {
            var body = SigningJson.ParseObject(raw);
            SigningJson.RequireOnly(body, string.Empty, "effective_from");
            if (OptionalNullableString(body, "effective_from", 64) is { } text)
            {
                effectiveFrom = DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
                    && text.Contains('T', StringComparison.Ordinal)
                    ? at
                    : throw SigningJson.Invalid("effective_from", "invalid_date_time");
            }
        }

        var version = await commands.PublishAsync(code, id, effectiveFrom, http.RequestAborted);
        return await VersionResultAsync(version, officers, StatusCodes.Status200OK, http.RequestAborted);
    }

    private static async Task<IResult> WithdrawAsync(
        string code, [Microsoft.AspNetCore.Mvc.FromRoute(Name = "version_no")] string versionNo, HttpContext http, TemplateCommands commands, IOfficerDirectory officers)
    {
        if (!int.TryParse(versionNo, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 1)
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        var body = SigningJson.ParseObject(await SigningJson.ReadRawAsync(http));
        SigningJson.RequireOnly(body, string.Empty, "reason");
        var reason = SigningJson.RequiredString(body, "reason", "reason", MaxNoteLength);
        var version = await commands.WithdrawAsync(code, number, reason, http.RequestAborted);
        return await VersionResultAsync(version, officers, StatusCodes.Status200OK, http.RequestAborted);
    }

    private static async Task<IResult> VersionResultAsync(DocumentTemplateVersion version, IOfficerDirectory officers, int status, CancellationToken ct)
    {
        var names = await RetentionEndpoints.NamesAsync(officers, DocumentTemplateVersionDto.Officers(version).Select(g => (Guid?)g), ct);
        return Results.Json(new DataEnvelope<DocumentTemplateVersionDto>(DocumentTemplateVersionDto.From(version, names)),
            DocumentJsonContext.Default.DataEnvelopeDocumentTemplateVersionDto, statusCode: status);
    }

    // DocumentTemplateDraftWrite (additionalProperties: false): body, sample_data, change_note; vắng mặt là giữ nguyên.
    private static TemplateDraftPatch ReadDraft(JsonObject body)
    {
        SigningJson.RequireOnly(body, string.Empty, "body", "sample_data", "change_note");
        var text = SigningJson.OptionalString(body, "body", "body", FormTemplateRules.MaxBodyLength);
        var hasNote = body.ContainsKey("change_note");
        return new TemplateDraftPatch(text, SampleData(body), hasNote, hasNote ? OptionalNullableString(body, "change_note", MaxNoteLength) : null);
    }

    private static JsonObject? SampleData(JsonObject body)
    {
        if (!body.TryGetPropertyValue("sample_data", out var node) || node is null)
        {
            return null;
        }

        return node as JsonObject is { } obj ? obj.DeepClone().AsObject() : throw SigningJson.Invalid("sample_data", "invalid_type");
    }

    private static string? OptionalNullableString(JsonObject body, string name, int max)
    {
        if (!body.TryGetPropertyValue(name, out var node) || node is null)
        {
            return null;
        }

        return node is JsonValue v && v.TryGetValue<string>(out var s)
            ? (s.Length > max ? throw SigningJson.Invalid(name, "max_length") : s)
            : throw SigningJson.Invalid(name, "invalid_type");
    }

    private static Guid ParseId(string value) =>
        Guid.TryParse(value, CultureInfo.InvariantCulture, out var id) ? id : throw new GdddException(ErrorCodes.NotFound);
}
