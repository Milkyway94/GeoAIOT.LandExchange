using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Document.Api.Auth;
using Gddd.Document.Api.Contracts;
using Gddd.Document.Application;
using Gddd.Document.Application.Retention;
using Gddd.Document.Application.Signing;
using Gddd.Document.Domain;
using Gddd.Errors;
using Microsoft.Extensions.Caching.Distributed;

namespace Gddd.Document.Api.Endpoints;

/// <summary>
/// Thời hạn lưu trữ (docs/04 mục 3.22, task T4.3). Định tuyến <c>/admin/retention-policies/**</c>,
/// <c>/admin/retention-due-items/**</c> sang document-service theo docs/04 mục 1.9 (đề xuất, CẦN CHỐT ở bảng định tuyến).
/// </summary>
public static partial class RetentionEndpoints
{
    private const int MaxTextLength = 2000;

    /// <summary>Gắn đường dẫn.</summary>
    public static IEndpointRouteBuilder MapRetentionEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var admin = app.MapGroup("/api/v1/admin").AsOfficer();
        admin.MapGet("/retention-policies", ListPoliciesAsync);
        admin.MapGet("/retention-policies/{code}", GetPolicyAsync);
        admin.MapPut("/retention-policies/{code}", PutPolicyAsync);
        admin.MapGet("/retention-due-items", ListDueItemsAsync);
        admin.MapPost("/retention-due-items/{id}/confirm-destruction", ConfirmAsync);
        return app;
    }

    private static async Task<IResult> ListPoliciesAsync(
        int? page, [Microsoft.AspNetCore.Mvc.FromQuery(Name = "page_size")] int? pageSize, RetentionCommands commands, CancellationToken ct)
    {
        var request = PageRequest.From(page, pageSize);
        var result = await commands.ListPoliciesAsync(request, ct);
        return Results.Json(
            new PageEnvelope<RetentionPolicyDto>([.. result.Items.Select(RetentionPolicyDto.From)], PageMeta.From(request, result.TotalItems)),
            DocumentJsonContext.Default.PageEnvelopeRetentionPolicyDto);
    }

    private static async Task<IResult> GetPolicyAsync(string code, RetentionCommands commands, CancellationToken ct)
    {
        var policy = await commands.GetPolicyAsync(code, ct);
        return Results.Json(new DataEnvelope<RetentionPolicyDto>(RetentionPolicyDto.From(policy)), DocumentJsonContext.Default.DataEnvelopeRetentionPolicyDto);
    }

    private static async Task<IResult> PutPolicyAsync(string code, HttpContext http, RetentionCommands commands)
    {
        var version = SigningJson.IfMatch(http);
        var body = SigningJson.ParseObject(await SigningJson.ReadRawAsync(http));
        SigningJson.RequireOnly(body, string.Empty, "code", "document_group", "retention_months", "is_permanent", "legal_basis", "effective_from", "version");
        if (SigningJson.OptionalString(body, "code", "code", 200) is { } bodyCode && !string.Equals(bodyCode, code, StringComparison.Ordinal))
        {
            throw SigningJson.Invalid("code", "mismatch_path");
        }

        var revision = new RetentionPolicyRevision(
            SigningJson.RequiredString(body, "document_group", "document_group", MaxTextLength),
            OptionalInt(body, "retention_months"),
            RequiredBool(body, "is_permanent"),
            SigningJson.RequiredString(body, "legal_basis", "legal_basis", MaxTextLength),
            RequiredDate(body, "effective_from"));
        var policy = await commands.RevisePolicyAsync(code, revision, version, http.RequestAborted);
        return Results.Json(new DataEnvelope<RetentionPolicyDto>(RetentionPolicyDto.From(policy)), DocumentJsonContext.Default.DataEnvelopeRetentionPolicyDto);
    }

    private static async Task<IResult> ListDueItemsAsync(
        int? page, [Microsoft.AspNetCore.Mvc.FromQuery(Name = "page_size")] int? pageSize,
        RetentionCommands commands, IOfficerDirectory officers, CancellationToken ct)
    {
        var request = PageRequest.From(page, pageSize);
        var result = await commands.ListDueItemsAsync(request, ct);
        var groups = await commands.PolicyGroupsAsync(result.Items.Select(i => i.PolicyCode), ct);
        var names = await NamesAsync(officers, result.Items, ct);
        return Results.Json(
            new PageEnvelope<RetentionDueItemDto>([.. result.Items.Select(i => RetentionDueItemDto.From(i, groups, names))], PageMeta.From(request, result.TotalItems)),
            DocumentJsonContext.Default.PageEnvelopeRetentionDueItemDto);
    }

    // Idempotency bắt buộc (docs/04 mục 3.22). Sau khi giao dịch xác nhận cam kết, xoá tệp ngay; kho đối tượng lỗi thì
    // mục giữ confirmed và tiến trình nền làm lại (RetentionWorker).
    private static async Task<IResult> ConfirmAsync(
        string id, HttpContext http, RetentionCommands commands, ActorContext actor, IObjectStorage storage,
        IOfficerDirectory officers, IDistributedCache cache, TimeProvider time, ILoggerFactory loggers)
    {
        if (!Guid.TryParse(id, out var itemId))
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        var key = IdempotencyGuard.RequireKey(http);
        var raw = await SigningJson.ReadRawAsync(http);
        var body = SigningJson.ParseObject(raw);
        SigningJson.RequireOnly(body, string.Empty, "reason", "decision_document_no");
        var reason = SigningJson.RequiredString(body, "reason", "reason", MaxTextLength);
        var decisionNo = SigningJson.RequiredString(body, "decision_document_no", "decision_document_no", MaxTextLength);
        var guard = new IdempotencyGuard(cache, time);
        var scope = actor.Label + ":retention-confirm:" + itemId.ToString("D");
        if (await guard.BeginAsync(http, scope, key, raw) is { } replay)
        {
            return replay;
        }

        try
        {
            var item = await commands.ConfirmDestructionAsync(itemId, decisionNo, reason, http.RequestAborted);
            try
            {
                await commands.TryDestroyAsync(storage, item, http.RequestAborted);
            }
            catch (Exception ex) when (ex is HttpRequestException or GdddException or IOException or TaskCanceledException)
            {
                // Quyết định đã cam kết; xoá tệp làm lại ở lượt sau của tiến trình nền.
                LogDeferred(loggers.CreateLogger(typeof(RetentionEndpoints)), itemId, ex);
            }

            var groups = await commands.PolicyGroupsAsync([item.PolicyCode], http.RequestAborted);
            var names = await NamesAsync(officers, [item], http.RequestAborted);
            var json = JsonSerializer.Serialize(
                new DataEnvelope<RetentionDueItemDto>(RetentionDueItemDto.From(item, groups, names)),
                DocumentJsonContext.Default.DataEnvelopeRetentionDueItemDto);
            await guard.CompleteAsync(http, scope, key, raw, json);
            return Results.Content(json, "application/json; charset=utf-8", statusCode: StatusCodes.Status200OK);
        }
        catch
        {
            await guard.AbortAsync(scope, key);
            throw;
        }
    }

    private static Task<IReadOnlyDictionary<Guid, OfficerName>> NamesAsync(
        IOfficerDirectory officers, IEnumerable<RetentionDueItem> items, CancellationToken ct)
    {
        var ids = items.Select(i => i.ConfirmedByOfficerId).OfType<Guid>().Distinct().ToList();
        return ids.Count == 0
            ? Task.FromResult<IReadOnlyDictionary<Guid, OfficerName>>(new Dictionary<Guid, OfficerName>())
            : officers.GetNamesAsync(ids, ct);
    }

    private static int? OptionalInt(JsonObject body, string name)
    {
        if (!body.TryGetPropertyValue(name, out var node) || node is null)
        {
            return null;
        }

        return node is JsonValue v && v.TryGetValue<int>(out var value) ? value : throw SigningJson.Invalid(name, "invalid_type");
    }

    private static bool RequiredBool(JsonObject body, string name)
    {
        if (!body.TryGetPropertyValue(name, out var node) || node is null)
        {
            throw SigningJson.Invalid(name, "required");
        }

        return node is JsonValue v && v.TryGetValue<bool>(out var value) ? value : throw SigningJson.Invalid(name, "invalid_type");
    }

    private static DateOnly RequiredDate(JsonObject body, string name)
    {
        var text = SigningJson.RequiredString(body, name, name, 10);
        return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw SigningJson.Invalid(name, "invalid_date");
    }

    [LoggerMessage(EventId = 5432, Level = LogLevel.Warning, Message = "Xoá tệp của mục {ItemId} chưa xong, chờ tiến trình nền.")]
    private static partial void LogDeferred(ILogger logger, Guid itemId, Exception exception);
}
