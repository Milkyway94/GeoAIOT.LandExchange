using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Document.Api.Auth;
using Gddd.Document.Api.Contracts;
using Gddd.Document.Application;
using Gddd.Document.Application.Signing;
using Gddd.Document.Domain;
using Gddd.Errors;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;

namespace Gddd.Document.Api.Endpoints;

/// <summary>
/// Ký số cá nhân qua nhà cung cấp ký từ xa và gắn chứng thư (docs/04 mục 3.6a, task T2.5g theo hợp đồng T2.C11;
/// đề xuất của tài liệu, CẦN CHỐT: CC-169, CC-176, CC-189, CC-194). Giới hạn tần suất do API Gateway (docs/04 mục 1.7).
/// </summary>
public static class SigningEndpoints
{
    private const int MaxReferenceLength = 200;

    /// <summary>Gắn đường dẫn.</summary>
    public static IEndpointRouteBuilder MapSigningEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var api = app.MapGroup("/api/v1");

        var citizen = api.MapGroup(string.Empty).AsCitizen();
        citizen.MapPost("/signing-requests", CreateAsync);
        citizen.MapGet("/signing-requests/{id}", GetAsync);

        var admin = api.MapGroup("/admin").AsOfficer();
        admin.MapPost("/signing-requests", CreateAsync);
        admin.MapGet("/signing-requests/{id}", GetAsync);
        admin.MapGet("/signer-bindings", ListBindingsAsync);
        admin.MapPost("/signer-bindings", DeclareAsync);
        admin.MapPost("/signer-bindings/{id}/revoke", RevokeAsync);
        return app;
    }

    private static async Task<IResult> CreateAsync(
        HttpContext http, SigningRequestCommands commands, ActorContext actor, IDistributedCache cache, TimeProvider time, IOptions<SigningRequestOptions> options)
    {
        var key = IdempotencyGuard.RequireKey(http);
        var raw = await SigningJson.ReadRawAsync(http);
        var guard = new IdempotencyGuard(cache, time);
        var scope = actor.Label + ":signing-request";
        if (await guard.BeginAsync(http, scope, key, raw) is { } replay)
        {
            return replay;
        }

        try
        {
            var result = await commands.CreateAsync(ParseCreate(raw), http.RequestAborted);
            var json = JsonSerializer.Serialize(
                new DataEnvelope<SigningRequestDto>(SigningRequestDto.From(result.Request, options.Value.SigningRequestPollAfterSeconds)),
                DocumentJsonContext.Default.DataEnvelopeSigningRequestDto);
            await guard.CompleteAsync(http, scope, key, raw, json);
            return Results.Content(json, "application/json; charset=utf-8", statusCode: result.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK);
        }
        catch
        {
            await guard.AbortAsync(scope, key);
            throw;
        }
    }

    // Mã không phải UUID: 404 như yêu cầu không có (hợp đồng không khai 400 cho đường này).
    private static async Task<IResult> GetAsync(string id, SigningRequestCommands commands, IOptions<SigningRequestOptions> options, CancellationToken ct)
    {
        if (!Guid.TryParse(id, out var requestId))
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        var request = await commands.GetAsync(requestId, ct);
        return Results.Json(
            new DataEnvelope<SigningRequestDto>(SigningRequestDto.From(request, options.Value.SigningRequestPollAfterSeconds)),
            DocumentJsonContext.Default.DataEnvelopeSigningRequestDto);
    }

    private static async Task<IResult> ListBindingsAsync(
        [Microsoft.AspNetCore.Mvc.FromQuery(Name = "officer_id")] string? officerId,
        string? status,
        int? page,
        [Microsoft.AspNetCore.Mvc.FromQuery(Name = "page_size")] int? pageSize,
        SignerBindingCommands commands,
        CancellationToken ct)
    {
        Guid? officer = null;
        if (!string.IsNullOrEmpty(officerId))
        {
            officer = Guid.TryParse(officerId, out var parsed) ? parsed : throw SigningJson.Invalid("officer_id", "invalid_uuid");
        }

        if (status is not null and not SignerCertificateBinding.StatusActive and not SignerCertificateBinding.StatusRevoked)
        {
            throw SigningJson.Invalid("status", "invalid_value");
        }

        var request = PageRequest.From(page, pageSize);
        var (items, total) = await commands.ListAsync(officer, status, request, ct);
        return Results.Json(
            new PageEnvelope<SignerBindingDto>([.. items.Select(SignerBindingDto.From)], PageMeta.From(request, total)),
            DocumentJsonContext.Default.PageEnvelopeSignerBindingDto);
    }

    private static async Task<IResult> DeclareAsync(HttpContext http, SignerBindingCommands commands, ActorContext actor, IDistributedCache cache, TimeProvider time)
    {
        var key = IdempotencyGuard.RequireKey(http);
        var raw = await SigningJson.ReadRawAsync(http);
        var guard = new IdempotencyGuard(cache, time);
        var scope = actor.Label + ":signer-binding";
        if (await guard.BeginAsync(http, scope, key, raw) is { } replay)
        {
            return replay;
        }

        try
        {
            var body = SigningJson.ParseObject(raw);
            SigningJson.RequireOnly(body, string.Empty, "officer_id", "provider_code", "provider_signer_ref", "declare_reason");
            var officerId = SigningJson.OptionalUuid(body, "officer_id", "officer_id") ?? throw SigningJson.Invalid("officer_id", "required");
            var providerCode = SigningJson.RequiredString(body, "provider_code", "provider_code", MaxReferenceLength);
            if (!SignerCertificateBinding.IsProviderCode(providerCode))
            {
                throw SigningJson.Invalid("provider_code", "invalid_value");
            }

            var view = await commands.DeclareAsync(
                new SignerBindingDeclaration(
                    officerId,
                    providerCode,
                    SigningJson.RequiredString(body, "provider_signer_ref", "provider_signer_ref", SignerCertificateBinding.MaxSignerRefLength),
                    SigningJson.RequiredString(body, "declare_reason", "declare_reason", SignerCertificateBinding.MaxReasonLength)),
                http.RequestAborted);
            var json = JsonSerializer.Serialize(new DataEnvelope<SignerBindingDto>(SignerBindingDto.From(view)), DocumentJsonContext.Default.DataEnvelopeSignerBindingDto);
            await guard.CompleteAsync(http, scope, key, raw, json);
            http.Response.Headers.ETag = $"\"{view.Binding.Version}\"";
            return Results.Content(json, "application/json; charset=utf-8", statusCode: StatusCodes.Status201Created);
        }
        catch
        {
            await guard.AbortAsync(scope, key);
            throw;
        }
    }

    // Mã không phải UUID: 404 như dòng không có.
    private static async Task<IResult> RevokeAsync(string id, HttpContext http, SignerBindingCommands commands)
    {
        if (!Guid.TryParse(id, out var bindingId))
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        var version = SigningJson.IfMatch(http);
        var body = SigningJson.ParseObject(await SigningJson.ReadRawAsync(http));
        SigningJson.RequireOnly(body, string.Empty, "reason");
        var reason = SigningJson.RequiredString(body, "reason", "reason", SignerCertificateBinding.MaxReasonLength);
        var view = await commands.RevokeAsync(bindingId, version, reason, http.RequestAborted);
        http.Response.Headers.ETag = $"\"{view.Binding.Version}\"";
        return Results.Json(new DataEnvelope<SignerBindingDto>(SignerBindingDto.From(view)), DocumentJsonContext.Default.DataEnvelopeSignerBindingDto);
    }

    // SigningRequestCreate (additionalProperties: false) với SignedObjectInput (QT-SR1).
    private static SigningRequestInput ParseCreate(byte[] raw)
    {
        var body = SigningJson.ParseObject(raw);
        SigningJson.RequireOnly(body, string.Empty, "signed_object", "display_text", "binding_id");
        if (body["signed_object"] is not JsonObject signed)
        {
            throw SigningJson.Invalid("signed_object", body.ContainsKey("signed_object") ? "invalid_type" : "required");
        }

        SigningJson.RequireOnly(signed, "signed_object.", "action_code", "target_type", "target_id", "target_version", "body");
        var actionCode = SigningJson.RequiredString(signed, "action_code", "signed_object.action_code", MaxReferenceLength);
        if (!SigningJson.IsActionCode(actionCode))
        {
            throw SigningJson.Invalid("signed_object.action_code", "invalid_value");
        }

        var targetType = SigningJson.RequiredString(signed, "target_type", "signed_object.target_type", MaxReferenceLength);
        var targetId = SigningJson.RequiredString(signed, "target_id", "signed_object.target_id", MaxReferenceLength);
        if (!signed.ContainsKey("target_version"))
        {
            throw SigningJson.Invalid("signed_object.target_version", "required");
        }

        var targetVersion = SigningJson.OptionalString(signed, "target_version", "signed_object.target_version", MaxReferenceLength);
        if (targetVersion is not null && !OfficerSignatureVerification.IsShortestDecimal(targetVersion))
        {
            // Đã chuẩn hoá ở client (bỏ W/ và nháy, không số 0 đứng đầu, docs/09 mục 9.4a); không tự chuẩn hoá hộ.
            throw SigningJson.Invalid("signed_object.target_version", "invalid_value");
        }

        if (signed["body"] is not JsonObject signedBody)
        {
            throw SigningJson.Invalid("signed_object.body", signed.ContainsKey("body") ? "not_object" : "required");
        }

        var displayText = SigningJson.OptionalString(body, "display_text", "display_text", SigningRequest.MaxDisplayTextLength)?.Trim();
        var bindingId = SigningJson.OptionalUuid(body, "binding_id", "binding_id");
        return new SigningRequestInput(
            new SignedObjectKeys(actionCode, targetType, targetId, targetVersion),
            signedBody.DeepClone().AsObject(),
            displayText,
            bindingId);
    }
}
