using System.Text.Json.Nodes;
using Gddd.Errors;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Transaction.Api.Auth;
using Transaction.Application;
using Transaction.Domain;

namespace Transaction.Api.Endpoints;

/// <summary>Đường của công dân (docs/04 mục 3.4, contracts/openapi/transaction-service.openapi.yaml).</summary>
internal static class CitizenEndpoints
{
    public static void MapCitizenEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1").AsCitizen();

        g.MapGet("/cases", async (HttpContext http, CaseQueries q) =>
        {
            var (page, size) = Http.Paging(http);
            return Http.Page(await q.CitizenListAsync(Http.QueryEnums<CaseState>(http, "state"), Http.QueryStr(http, "case_code"), page, size, http.RequestAborted), page, size);
        });

        g.MapPost("/cases", async (HttpContext http, CitizenCaseCommands commands, CaseQueries q, ActorContext actor, IDistributedCache cache) =>
        {
            var key = IdempotencyGuard.RequireKey(http);
            var body = await Http.BodyAsync(http);
            var guard = new IdempotencyGuard(cache);
            var scope = actor.Label + ":create";
            if (await guard.ReplayAsync(http, scope, key, body) is { } replay)
            {
                return replay;
            }

            var input = new CreateCaseInput(
                Http.RequiredStr(body, "parcel_code"),
                Http.Enum<CaseType>(Http.Str(body, "case_type"), "case_type") ?? throw Required("case_type"),
                Http.Bool(body, "is_partial") ?? false,
                Http.Dec(body, "partial_area_m2"),
                Http.Str(body, "partial_description"),
                Http.Uuid(body, "acting_via_delegation_id"))
            {
                DecedentNationalId = Http.Str(body, "decedent_national_id"),
            };
            var c = await commands.CreateAsync(input, http.RequestAborted);
            var data = await q.CitizenDetailAsync(c, http.RequestAborted);
            await guard.StoreAsync(http, scope, key, body, data);
            return Http.Data(data, StatusCodes.Status201Created, c.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        });

        g.MapGet("/cases/{id:guid}", async (Guid id, HttpContext http, CaseQueries q) => Http.Data(await q.CitizenDetailAsync(id, http.RequestAborted)));

        g.MapPatch("/cases/{id:guid}", async (Guid id, HttpContext http, CitizenCaseCommands commands) =>
        {
            var version = Http.IfMatch(http);
            var body = await Http.BodyAsync(http);
            var input = new PatchCaseInput
            {
                CaseType = Http.Enum<CaseType>(Http.Str(body, "case_type"), "case_type"),
                IsPartial = Http.Bool(body, "is_partial"),
                HasPartialArea = body.ContainsKey("partial_area_m2"),
                PartialAreaM2 = Http.Dec(body, "partial_area_m2"),
                HasPartialDescription = body.ContainsKey("partial_description"),
                PartialDescription = Http.Str(body, "partial_description"),
                DeclaredPriceVnd = Http.Long(body, "declared_price_vnd") is { } p ? (p > 0 ? p : throw Http.Invalid("declared_price_vnd")) : null,
                PaymentMode = Http.Str(body, "payment_mode") is { } m
                    ? (m is "through_platform" or "direct_transfer" or "other_agreement" ? m : throw Http.Invalid("payment_mode"))
                    : null,
                PublishListing = Http.Bool(body, "publish_listing"),
                AllowPricePublication = Http.Bool(body, "allow_price_publication"),
                ShowPhoneOnListing = Http.Bool(body, "show_phone_on_listing"),
                Parties = body["parties"] is null ? null : Parties(body),
            };
            var (c, price, flags) = await commands.PatchAsync(id, version, input, http.RequestAborted);
            return Http.Data(CaseQueries.PriceView(c, price, flags));
        });

        g.MapPost("/cases/{id:guid}/precheck", async (Guid id, HttpContext http, CitizenCaseCommands commands) =>
            Http.Data(await commands.PrecheckAsync(id, http.RequestAborted)));

        g.MapPost("/cases/{id:guid}/submit", async (Guid id, HttpContext http, CitizenCaseCommands commands, ActorContext actor, IDistributedCache cache) =>
        {
            var key = IdempotencyGuard.RequireKey(http);
            var body = await Http.BodyAsync(http);
            var guard = new IdempotencyGuard(cache);
            var scope = actor.Label + ":submit:" + id.ToString("D");
            if (await guard.ReplayAsync(http, scope, key, body) is { } replay)
            {
                return replay;
            }

            if (Http.Bool(body, "confirm_declaration") != true)
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("confirm_declaration", "must_be_true")]);
            }

            // QT-C18a: bước gửi không dùng If-Match, target_version = null.
            var data = await commands.SubmitAsync(id, Signature(body, null), http.RequestAborted);
            await guard.StoreAsync(http, scope, key, body, data);
            return Http.Data(data);
        });

        g.MapPost("/cases/{id:guid}/cancel", async (Guid id, HttpContext http, CitizenCaseCommands commands) =>
        {
            var body = await Http.BodyAsync(http, allowEmpty: true);
            var c = await commands.CancelAsync(id, Http.Str(body, "reason_text"), http.RequestAborted);
            return Http.Data(Views.StateResult(c, null));
        });

        g.MapGet("/cases/{id:guid}/supplements", async (Guid id, HttpContext http, CaseQueries q) =>
        {
            var (page, size) = Http.Paging(http);
            return Http.Page(await q.CitizenSupplementsAsync(id, page, size, http.RequestAborted), page, size);
        });

        g.MapPost("/cases/{id:guid}/supplements/{supId:guid}/fulfil", async (Guid id, Guid supId, HttpContext http, CitizenCaseCommands commands) =>
        {
            var (request, c) = await commands.FulfilAsync(id, supId, http.RequestAborted);
            return Http.Data(Views.Supplement(request, c.State));
        });

        g.MapGet("/cases/{id:guid}/intake-receipt", async (Guid id, HttpContext http, CaseQueries q) =>
            Http.Data(await q.IntakeReceiptAsync(id, http.RequestAborted)));

        g.MapGet("/cases/{id:guid}/timeline", async (Guid id, HttpContext http, CaseQueries q) =>
        {
            var (page, size) = Http.Paging(http);
            return Http.Page(await q.CitizenTimelineAsync(id, page, size, http.RequestAborted), page, size);
        });

        g.MapGet("/me/parcels/{parcelCode}/allowed-case-types", async (string parcelCode, HttpContext http, IParcelDirectory parcels, ActorContext actor, ISystemScope system) =>
        {
            var citizenId = actor.RequireCitizenId();
            var parcel = await parcels.GetParcelByCodeAsync(parcelCode, http.RequestAborted) ?? throw new GdddException(ErrorCodes.NotFound);
            var owners = await parcels.ListOwnersAsync(parcel.Id, http.RequestAborted);
            if (!owners.Any(o => o.IsCurrent && o.CitizenId == citizenId))
            {
                throw new GdddException(ErrorCodes.PermissionDenied);
            }

            var view = await system.RunAsync("transaction-allowed-case-types",
                sp => sp.GetRequiredService<CatalogQueries>().AllowedCaseTypesAsync(parcel.Id, null, CancellationToken.None));
            return Http.Data(CatalogQueries.ForCitizen(view));
        });
    }

    /// <summary>
    /// Khối chữ ký số của thân yêu cầu kèm phần đã ký (thân, If-Match nguyên văn) để kiểm qua DocumentService.VerifySignature
    /// (docs/04 QT-SIG1, task T2.C10). Thiếu khối thì null; bên gọi trả AUTH_SIGNATURE_REQUIRED sau bốn chặng phân quyền
    /// (QT-SIG4). Khối có mà thiếu signature_id hoặc certificate_serial thì AUTH_SIGNATURE_REQUIRED (QT-AC7).
    /// </summary>
    public static SignedRequest? Signature(JsonObject body, string? ifMatch)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (body["signature"] is null)
        {
            return null;
        }

        if (body["signature"] is not JsonObject sig
            || Http.Str(sig, "signature_id") is not { Length: > 0 } id
            || Http.Str(sig, "certificate_serial") is not { Length: > 0 } serial)
        {
            throw new GdddException(ErrorCodes.AuthSignatureRequired);
        }

        return new SignedRequest(id, serial, body, ifMatch);
    }

    /// <summary>If-Match nguyên văn (đưa vào target_version của đối tượng được ký).</summary>
    public static string? RawIfMatch(HttpContext http) =>
        http.Request.Headers.IfMatch.ToString() is { Length: > 0 } raw ? raw : null;

    public static GdddException Required(string name) => new(ErrorCodes.ValidationFailed, details: [new ErrorDetail(name, "required")]);

    private static List<PartyInput> Parties(JsonObject body)
    {
        if (body["parties"] is not JsonArray array)
        {
            throw Http.Invalid("parties");
        }

        var result = new List<PartyInput>();
        foreach (var node in array)
        {
            if (node is not JsonObject p)
            {
                throw Http.Invalid("parties");
            }

            result.Add(new PartyInput(
                Http.Enum<CasePartyRole>(Http.Str(p, "role"), "parties.role") ?? throw Required("parties.role"),
                Http.Enum<PartyKind>(Http.Str(p, "party_kind"), "parties.party_kind") ?? throw Required("parties.party_kind"),
                Http.Str(p, "national_id"),
                Http.Str(p, "tax_code"),
                Http.Dec(p, "share_pct"),
                Http.Dec(p, "share_area_m2"),
                Http.Str(p, "relation_to_subject"))
            {
                Id = Http.Uuid(p, "id"),
                FullName = Http.Str(p, "full_name"),
                RepresentativeName = Http.Str(p, "representative_name"),
                HeadOfficeAddress = Http.Str(p, "head_office_address"),
                ResidesAbroad = Http.Bool(p, "resides_abroad"),
                Present = p.Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal),
            });
        }

        return result;
    }
}
