using System.Text.Json;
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
/// Cờ giữ lại vì lý do pháp lý ở mức hồ sơ (docs/04 QT-RT9, task T4.C1): <c>/admin/retention-legal-holds/**</c>. Đặt, gỡ
/// bắt buộc Idempotency-Key; kiểm quyền, phạm vi, nhật ký và ghi mốc ở <see cref="LegalHoldCommands"/>.
/// </summary>
public static class LegalHoldEndpoints
{
    /// <summary>Gắn đường dẫn.</summary>
    public static IEndpointRouteBuilder MapLegalHoldEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var admin = app.MapGroup("/api/v1/admin/retention-legal-holds").AsOfficer();
        admin.MapGet(string.Empty, ListAsync);
        admin.MapPost(string.Empty, PlaceAsync);
        admin.MapPost("/{id}/release", ReleaseAsync);
        return app;
    }

    private static async Task<IResult> ListAsync(
        int? page, [Microsoft.AspNetCore.Mvc.FromQuery(Name = "page_size")] int? pageSize,
        [Microsoft.AspNetCore.Mvc.FromQuery(Name = "case_id")] string? caseId, string? active,
        LegalHoldCommands commands, IOfficerDirectory officers, CancellationToken ct)
    {
        var request = PageRequest.From(page, pageSize);
        Guid? caseFilter = null;
        if (caseId is not null)
        {
            caseFilter = Guid.TryParse(caseId, out var parsed) ? parsed : throw SigningJson.Invalid("case_id", "invalid_uuid");
        }

        var onlyActive = active switch
        {
            null or "true" => true,
            "false" => false,
            _ => throw SigningJson.Invalid("active", "invalid_value"),
        };
        var result = await commands.ListAsync(caseFilter, onlyActive, request, ct);
        var names = await NamesAsync(officers, result.Items, ct);
        return Results.Json(
            new PageEnvelope<RetentionLegalHoldDto>([.. result.Items.Select(v => RetentionLegalHoldDto.From(v, names))], PageMeta.From(request, result.TotalItems)),
            DocumentJsonContext.Default.PageEnvelopeRetentionLegalHoldDto);
    }

    private static async Task<IResult> PlaceAsync(
        HttpContext http, LegalHoldCommands commands, ActorContext actor, IOfficerDirectory officers, IDistributedCache cache, TimeProvider time)
    {
        var key = IdempotencyGuard.RequireKey(http);
        var raw = await SigningJson.ReadRawAsync(http);
        var body = SigningJson.ParseObject(raw);
        SigningJson.RequireOnly(body, string.Empty, "case_id", "reason", "basis_document_no");
        var caseId = SigningJson.OptionalUuid(body, "case_id", "case_id") ?? throw SigningJson.Invalid("case_id", "required");
        var reason = SigningJson.RequiredString(body, "reason", "reason", RetentionLegalHold.MaxReasonLength);
        var basis = SigningJson.OptionalString(body, "basis_document_no", "basis_document_no", RetentionLegalHold.MaxBasisLength);
        return await new IdempotencyGuard(cache, time).RunAsync(http, actor.Label + ":legal-hold-set", key, raw, StatusCodes.Status201Created, async () =>
        {
            var view = await commands.PlaceAsync(caseId, reason, basis, http.RequestAborted);
            return Serialize(view, await NamesAsync(officers, [view], http.RequestAborted));
        });
    }

    private static async Task<IResult> ReleaseAsync(
        string id, HttpContext http, LegalHoldCommands commands, ActorContext actor, IOfficerDirectory officers, IDistributedCache cache, TimeProvider time)
    {
        if (!Guid.TryParse(id, out var holdId))
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        var key = IdempotencyGuard.RequireKey(http);
        var raw = await SigningJson.ReadRawAsync(http);
        var body = SigningJson.ParseObject(raw);
        SigningJson.RequireOnly(body, string.Empty, "reason");
        var reason = SigningJson.RequiredString(body, "reason", "reason", RetentionLegalHold.MaxReasonLength);
        var scope = actor.Label + ":legal-hold-release:" + holdId.ToString("D");
        return await new IdempotencyGuard(cache, time).RunAsync(http, scope, key, raw, StatusCodes.Status200OK, async () =>
        {
            var view = await commands.ReleaseAsync(holdId, reason, http.RequestAborted);
            return Serialize(view, await NamesAsync(officers, [view], http.RequestAborted));
        });
    }

    private static string Serialize(LegalHoldView view, IReadOnlyDictionary<Guid, OfficerName> names) =>
        JsonSerializer.Serialize(new DataEnvelope<RetentionLegalHoldDto>(RetentionLegalHoldDto.From(view, names)),
            DocumentJsonContext.Default.DataEnvelopeRetentionLegalHoldDto);

    private static Task<IReadOnlyDictionary<Guid, OfficerName>> NamesAsync(IOfficerDirectory officers, IEnumerable<LegalHoldView> views, CancellationToken ct) =>
        RetentionEndpoints.NamesAsync(officers, views.SelectMany(v => new[] { (Guid?)v.Hold.SetByOfficerId, v.Hold.ReleasedByOfficerId }), ct);
}
