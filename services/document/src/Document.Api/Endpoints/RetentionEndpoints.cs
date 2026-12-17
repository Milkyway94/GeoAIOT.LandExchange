using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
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
/// Thời hạn lưu trữ (docs/04 mục 3.22, task T4.3, T4.13): danh mục, lịch sử phiên bản, mục đến hạn, xác nhận tiêu huỷ.
/// Cờ giữ lại ở <see cref="LegalHoldEndpoints"/>. Định tuyến theo docs/04 mục 1.9.
/// </summary>
public static partial class RetentionEndpoints
{
    private const int MaxTextLength = 2000;

    private static readonly string[] PolicyFields =
        ["code", "name", "document_group", "retention_months", "is_permanent", "start_event", "action_on_expiry", "legal_basis", "effective_from", "effective_to"];

    /// <summary>Gắn đường dẫn.</summary>
    public static IEndpointRouteBuilder MapRetentionEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var admin = app.MapGroup("/api/v1/admin").AsOfficer();
        admin.MapGet("/retention-policies", ListPoliciesAsync);
        admin.MapPost("/retention-policies", CreatePolicyAsync);
        admin.MapGet("/retention-policies/{code}", GetPolicyAsync);
        admin.MapPut("/retention-policies/{code}", PutPolicyAsync);
        admin.MapGet("/retention-policies/{code}/history", HistoryAsync);
        admin.MapPut("/document-types/{code}/retention-policy", PutDocumentTypePolicyAsync);
        admin.MapGet("/retention-due-items", ListDueItemsAsync);
        admin.MapPost("/retention-due-items/{id}/confirm-destruction", ConfirmAsync);
        return app;
    }

    private static async Task<IResult> ListPoliciesAsync(
        int? page, [Microsoft.AspNetCore.Mvc.FromQuery(Name = "page_size")] int? pageSize, RetentionCommands commands,
        IOfficerDirectory officers, CancellationToken ct)
    {
        var request = PageRequest.From(page, pageSize);
        var result = await commands.ListPoliciesAsync(request, ct);
        var names = await NamesAsync(officers, result.Items.Select(p => p.UpdatedBy), ct);
        return Results.Json(
            new PageEnvelope<RetentionPolicyDto>([.. result.Items.Select(p => RetentionPolicyDto.From(p, names))], PageMeta.From(request, result.TotalItems)),
            DocumentJsonContext.Default.PageEnvelopeRetentionPolicyDto);
    }

    private static async Task<IResult> GetPolicyAsync(string code, RetentionCommands commands, IOfficerDirectory officers, CancellationToken ct)
    {
        var policy = await commands.GetPolicyAsync(code, ct);
        return await PolicyResultAsync(policy, officers, StatusCodes.Status200OK, ct);
    }

    // QT-RT6a: thân RetentionPolicyWrite kèm code.
    private static async Task<IResult> CreatePolicyAsync(HttpContext http, RetentionCommands commands, IOfficerDirectory officers)
    {
        var body = SigningJson.ParseObject(await SigningJson.ReadRawAsync(http));
        SigningJson.RequireOnly(body, string.Empty, PolicyFields);
        var code = SigningJson.RequiredString(body, "code", "code", RetentionPolicy.MaxCodeLength);
        var policy = await commands.CreatePolicyAsync(code, ReadPolicyWrite(body), http.RequestAborted);
        return await PolicyResultAsync(policy, officers, StatusCodes.Status201Created, http.RequestAborted);
    }

    // QT-RT5a: PUT thay toàn bộ dòng, If-Match bắt buộc; code trong thân (nếu có) phải trùng đường dẫn.
    private static async Task<IResult> PutPolicyAsync(string code, HttpContext http, RetentionCommands commands, IOfficerDirectory officers)
    {
        var version = SigningJson.IfMatch(http);
        var body = SigningJson.ParseObject(await SigningJson.ReadRawAsync(http));
        SigningJson.RequireOnly(body, string.Empty, PolicyFields);
        if (SigningJson.OptionalString(body, "code", "code", 200) is { } bodyCode && !string.Equals(bodyCode, code, StringComparison.Ordinal))
        {
            throw SigningJson.Invalid("code", "mismatch_path");
        }

        var policy = await commands.RevisePolicyAsync(code, ReadPolicyWrite(body), version, http.RequestAborted);
        return await PolicyResultAsync(policy, officers, StatusCodes.Status200OK, http.RequestAborted);
    }

    // QT-RT6b: gắn (mã) hoặc gỡ (null) document_type.retention_policy_code; If-Match bắt buộc là version.
    private static async Task<IResult> PutDocumentTypePolicyAsync(
        string code, HttpContext http, DocumentTypeCommands commands)
    {
        var version = SigningJson.IfMatch(http);
        var body = SigningJson.ParseObject(await SigningJson.ReadRawAsync(http));
        SigningJson.RequireOnly(body, string.Empty, "retention_policy_code");
        var policyCode = ReadRetentionPolicyCode(body);
        var type = await commands.AssignRetentionPolicyAsync(code, policyCode, version, http.RequestAborted);
        http.Response.Headers.ETag = $"\"{type.Version}\"";
        return Results.Json(
            new DataEnvelope<DocumentTypeDto>(DocumentTypeDto.From(type)),
            DocumentJsonContext.Default.DataEnvelopeDocumentTypeDto);
    }

    private static string? ReadRetentionPolicyCode(JsonObject body)
    {
        if (!body.TryGetPropertyValue("retention_policy_code", out var node))
        {
            throw SigningJson.Invalid("retention_policy_code", "required");
        }

        if (node is null)
        {
            return null;
        }

        if (node is not JsonValue value || !value.TryGetValue<string>(out var text))
        {
            throw SigningJson.Invalid("retention_policy_code", "invalid_type");
        }

        if (text.Length > DocumentType.MaxRetentionPolicyCodeLength)
        {
            throw SigningJson.Invalid("retention_policy_code", "max_length");
        }

        return RetentionPolicyCodePattern().IsMatch(text)
            ? text
            : throw SigningJson.Invalid("retention_policy_code", "invalid_value");
    }

    private static async Task<IResult> HistoryAsync(
        string code, int? page, [Microsoft.AspNetCore.Mvc.FromQuery(Name = "page_size")] int? pageSize,
        RetentionCommands commands, IOfficerDirectory officers, CancellationToken ct)
    {
        var request = PageRequest.From(page, pageSize);
        var result = await commands.ListPolicyHistoryAsync(code, request, ct);
        var names = await NamesAsync(officers, result.Items.Select(v => v.ChangedBy), ct);
        return Results.Json(
            new PageEnvelope<RetentionPolicyVersionDto>([.. result.Items.Select(v => RetentionPolicyVersionDto.From(v, names))], PageMeta.From(request, result.TotalItems)),
            DocumentJsonContext.Default.PageEnvelopeRetentionPolicyVersionDto);
    }

    private static async Task<IResult> ListDueItemsAsync(
        int? page, [Microsoft.AspNetCore.Mvc.FromQuery(Name = "page_size")] int? pageSize,
        RetentionCommands commands, IOfficerDirectory officers, CancellationToken ct)
    {
        var request = PageRequest.From(page, pageSize);
        var result = await commands.ListDueItemsAsync(request, ct);
        var groups = await commands.PolicyGroupsAsync(result.Items.Select(i => i.PolicyCode), ct);
        var names = await NamesAsync(officers, result.Items.Select(i => i.ConfirmedByOfficerId), ct);
        return Results.Json(
            new PageEnvelope<RetentionDueItemDto>([.. result.Items.Select(i => RetentionDueItemDto.From(i, groups, names))], PageMeta.From(request, result.TotalItems)),
            DocumentJsonContext.Default.PageEnvelopeRetentionDueItemDto);
    }

    // Idempotency bắt buộc (QT-RT10). Sau khi giao dịch xác nhận cam kết, xoá tệp ngay; kho đối tượng lỗi thì mục giữ
    // confirmed và tiến trình nền làm lại (RetentionWorker).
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
        var scope = actor.Label + ":retention-confirm:" + itemId.ToString("D");
        return await new IdempotencyGuard(cache, time).RunAsync(http, scope, key, raw, StatusCodes.Status200OK, async () =>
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
            var names = await NamesAsync(officers, [item.ConfirmedByOfficerId], http.RequestAborted);
            return JsonSerializer.Serialize(
                new DataEnvelope<RetentionDueItemDto>(RetentionDueItemDto.From(item, groups, names)),
                DocumentJsonContext.Default.DataEnvelopeRetentionDueItemDto);
        });
    }

    private static async Task<IResult> PolicyResultAsync(RetentionPolicy policy, IOfficerDirectory officers, int status, CancellationToken ct)
    {
        var names = await NamesAsync(officers, [policy.UpdatedBy], ct);
        return Results.Json(new DataEnvelope<RetentionPolicyDto>(RetentionPolicyDto.From(policy, names)),
            DocumentJsonContext.Default.DataEnvelopeRetentionPolicyDto, statusCode: status);
    }

    /// <summary>Tên cán bộ cho OfficerRef; không có mã nào thì không gọi identity-service.</summary>
    internal static Task<IReadOnlyDictionary<Guid, OfficerName>> NamesAsync(IOfficerDirectory officers, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var distinct = ids.OfType<Guid>().Distinct().ToList();
        return distinct.Count == 0
            ? Task.FromResult<IReadOnlyDictionary<Guid, OfficerName>>(new Dictionary<Guid, OfficerName>())
            : officers.GetNamesAsync(distinct, ct);
    }

    // RetentionPolicyWrite: mọi trường trừ code bắt buộc; retention_months và effective_to có mặt, nhận null.
    private static RetentionPolicyWrite ReadPolicyWrite(JsonObject body)
    {
        var startText = SigningJson.RequiredString(body, "start_event", "start_event", 64);
        var actionText = SigningJson.RequiredString(body, "action_on_expiry", "action_on_expiry", 64);
        return new RetentionPolicyWrite(
            SigningJson.RequiredString(body, "name", "name", RetentionPolicy.MaxNameLength),
            SigningJson.RequiredString(body, "document_group", "document_group", MaxTextLength),
            NullableInt(body, "retention_months"),
            RequiredBool(body, "is_permanent"),
            RetentionText.ParseStartEvent(startText) ?? throw SigningJson.Invalid("start_event", "invalid_value"),
            RetentionText.ParseExpiryAction(actionText) ?? throw SigningJson.Invalid("action_on_expiry", "invalid_value"),
            SigningJson.RequiredString(body, "legal_basis", "legal_basis", MaxTextLength),
            ParseDate(SigningJson.RequiredString(body, "effective_from", "effective_from", 10), "effective_from"),
            NullableDate(body, "effective_to"));
    }

    private static int? NullableInt(JsonObject body, string name)
    {
        if (!body.TryGetPropertyValue(name, out var node))
        {
            throw SigningJson.Invalid(name, "required");
        }

        return node is null ? null
            : node is JsonValue v && v.TryGetValue<int>(out var value) ? value : throw SigningJson.Invalid(name, "invalid_type");
    }

    private static DateOnly? NullableDate(JsonObject body, string name)
    {
        if (!body.TryGetPropertyValue(name, out var node))
        {
            throw SigningJson.Invalid(name, "required");
        }

        return node is null ? null : ParseDate(SigningJson.RequiredString(body, name, name, 10), name);
    }

    private static bool RequiredBool(JsonObject body, string name)
    {
        if (!body.TryGetPropertyValue(name, out var node) || node is null)
        {
            throw SigningJson.Invalid(name, "required");
        }

        return node is JsonValue v && v.TryGetValue<bool>(out var value) ? value : throw SigningJson.Invalid(name, "invalid_type");
    }

    private static DateOnly ParseDate(string text, string name) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw SigningJson.Invalid(name, "invalid_date");

    [LoggerMessage(EventId = 5432, Level = LogLevel.Warning, Message = "Xoá tệp của mục {ItemId} chưa xong, chờ tiến trình nền.")]
    private static partial void LogDeferred(ILogger logger, Guid itemId, Exception exception);

    [GeneratedRegex("^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex RetentionPolicyCodePattern();
}
