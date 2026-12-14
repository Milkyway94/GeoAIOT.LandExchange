using System.Text.Json.Nodes;
using Gddd.Errors;
using Identity.Api.Security;
using Identity.Application;
using Identity.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Identity.Api.Endpoints;

/// <summary>
/// Đăng nhập VNeID qua realm công dân (D-08) và hồ sơ của chính công dân. Không có đăng ký email, mật khẩu, OTP
/// SMS (ràng buộc 4), không có ô tải giấy tờ nhân thân (ràng buộc 8). /me/privacy-requests/**, /me/data-export,
/// /me/deletion-request ở <see cref="PrivacyEndpoints"/> (task T4.2). Chưa làm: /me/delegations/** (CẦN CHỐT:
/// T3.C0-DELEGATIONS, chưa giao task).
/// CẦN CHỐT: CC-155 — đăng xuất từ xa phiên công dân chưa có.
/// </summary>
public static class CitizenEndpoints
{
    /// <summary>Gắn đường dẫn xác thực và /me.</summary>
    public static RouteGroupBuilder MapCitizenEndpoints(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapGet("/auth/vneid/authorize-url", AuthorizeUrlAsync);
        api.MapPost("/auth/vneid/callback", CallbackAsync);
        api.MapPost("/auth/refresh", RefreshAsync);
        // Token realm cán bộ hoặc công dân; bộ lọc chọn theo scheme xác thực được (docs/04 mục 2.3).
        api.MapPost("/auth/logout", LogoutAsync);
        api.MapGet("/.well-known/jwks.json", JwksAsync);

        api.MapGet("/me", MeAsync).RequireCitizen();
        api.MapPost("/me/onboarding", OnboardAsync).RequireCitizen();
        api.MapPatch("/me/contact", ContactAsync).RequireCitizen();
        api.MapGet("/me/consents", ConsentsAsync).RequireCitizen();
        api.MapPost("/me/consents", GrantConsentAsync).RequireCitizen();
        api.MapDelete("/me/consents/{purpose}", WithdrawConsentAsync).RequireCitizen();
        // Task T2.C3: phiên đang mở của chính công dân (session.read_own của bên dân), đọc từ realm công dân.
        api.MapGet("/me/sessions", SessionsAsync).RequireCitizen();
        return api;
    }

    private static async Task<IResult> AuthorizeUrlAsync(HttpContext http, CitizenService citizens)
    {
        var raw = http.Request.Query["redirect_uri"].ToString();
        var url = await citizens.BuildAuthorizeUrlAsync(Uri.TryCreate(raw, UriKind.Absolute, out var u) ? u : null, http.RequestAborted).ConfigureAwait(false);
        return Http.Data(new JsonObject
        {
            ["authorize_url"] = url.Url.AbsoluteUri,
            ["state"] = url.State,
            ["code_challenge"] = url.CodeChallenge,
            ["code_challenge_method"] = "S256",
        });
    }

    private static async Task<IResult> CallbackAsync(HttpContext http, CitizenService citizens, IAdminUnitDirectory units, IIdentityStore store)
    {
        var body = await Http.BodyAsync(http).ConfigureAwait(false);
        var login = await citizens.CompleteLoginAsync(
            Http.Str(body, "code"), Http.Str(body, "state"), RequestContext.Meta(http), http.RequestAborted).ConfigureAwait(false);
        var data = TokenPair(login.Tokens);
        data["requires_onboarding"] = login.RequiresOnboarding;
        data["citizen"] = await Mappers.CitizenAsync(login.Citizen, citizens, units, store, http.RequestAborted).ConfigureAwait(false);
        return Http.Data(data);
    }

    private static async Task<IResult> RefreshAsync(HttpContext http, CitizenService citizens, IOptions<IdentityAuthOptions> auth)
    {
        var body = await Http.BodyAsync(http).ConfigureAwait(false);
        var token = Http.Str(body, "refresh_token");
        var tokens = await citizens.RefreshAsync(RealmOf(token, auth.Value), token, http.RequestAborted).ConfigureAwait(false);
        return Http.Data(TokenPair(tokens));
    }

    private static async Task<IResult> LogoutAsync(HttpContext http, CitizenService citizens, SessionManagementService sessions)
    {
        var body = Http.Only(await Http.BodyAsync(http, allowEmpty: true).ConfigureAwait(false), "refresh_token");
        var refreshToken = Http.Str(body, "refresh_token");
        var officer = await http.AuthenticateAsync(IdentityAuthOptions.OfficerScheme).ConfigureAwait(false);
        DateTimeOffset at;
        if (officer.Succeeded)
        {
            // Phiên cán bộ: kết thúc officer_session theo sid, phát security.session_revoked.
            var principal = await OfficerFilter.SignInAsync(http, officer, null).ConfigureAwait(false);
            at = await sessions.LogoutAsync(principal, refreshToken, http.RequestAborted).ConfigureAwait(false);
        }
        else
        {
            var citizen = await CitizenFilter.SignInAsync(http, await http.AuthenticateAsync(IdentityAuthOptions.CitizenScheme).ConfigureAwait(false))
                .ConfigureAwait(false);
            at = await citizens.LogoutAsync(citizen, refreshToken, http.RequestAborted).ConfigureAwait(false);
        }

        return Http.Data(new JsonObject { ["logged_out_at"] = Http.Time(at) }, StatusCodes.Status201Created);
    }

    private static async Task<IResult> JwksAsync(HttpContext http, IOptionsMonitor<JwtBearerOptions> bearer)
    {
        var keys = new JsonArray();
        foreach (var scheme in new[] { IdentityAuthOptions.CitizenScheme, IdentityAuthOptions.OfficerScheme })
        {
            IReadOnlyList<Microsoft.IdentityModel.Tokens.JsonWebKey> realmKeys;
            try
            {
                realmKeys = await RealmKeys.KeysAsync(bearer.Get(scheme), http.RequestAborted).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                throw new GdddException(ErrorCodes.IntegrationUnavailable, innerException: ex);
            }

            foreach (var k in realmKeys)
            {
                var o = new JsonObject { ["kid"] = k.Kid, ["kty"] = k.Kty, ["use"] = k.Use, ["alg"] = k.Alg };
                foreach (var (name, value) in new[] { ("n", k.N), ("e", k.E), ("crv", k.Crv), ("x", k.X), ("y", k.Y) })
                {
                    if (!string.IsNullOrEmpty(value))
                    {
                        o[name] = value;
                    }
                }

                keys.Add(o);
            }
        }

        return Http.Data(new JsonObject { ["keys"] = keys });
    }

    private static async Task<IResult> MeAsync(HttpContext http, CitizenService citizens, IAdminUnitDirectory units, IIdentityStore store)
    {
        var p = RequestContext.Citizen(http);
        return Http.Data(await Mappers.CitizenAsync(p.Citizen, citizens, units, store, http.RequestAborted).ConfigureAwait(false));
    }

    private static async Task<IResult> OnboardAsync(HttpContext http, CitizenService citizens, IAdminUnitDirectory units, IIdentityStore store)
    {
        var body = await Http.BodyAsync(http).ConfigureAwait(false);
        var consents = body["consents"] switch
        {
            null => null,
            JsonArray a => a.Select(n => n is JsonObject c
                    ? new ConsentInput(
                        Http.Enum<ConsentPurpose>(Http.Str(c, "purpose"), "consents.purpose") ?? throw Invalid("consents.purpose"),
                        Http.Bool(c, "granted") ?? throw Invalid("consents.granted"),
                        Http.Str(c, "policy_version"))
                    : throw Invalid("consents"))
                .ToList(),
            _ => throw Invalid("consents"),
        };
        var command = new OnboardingCommand(
            Http.Str(body, "phone"),
            Http.Str(body, "email"),
            Http.Enums<NotificationChannel>(body, "notification_channels"),
            Http.Strings(body, "notification_topics"),
            Http.Str(body, "acting_as"),
            Http.Uuid(body, "organization_id"),
            consents,
            Http.Str(body, "accepted_terms_version"));
        var citizen = await citizens.OnboardAsync(RequestContext.Citizen(http), command, http.RequestAborted).ConfigureAwait(false);
        return Http.Data(await Mappers.CitizenAsync(citizen, citizens, units, store, http.RequestAborted).ConfigureAwait(false));
    }

    private static async Task<IResult> ContactAsync(HttpContext http, CitizenService citizens, IAdminUnitDirectory units, IIdentityStore store)
    {
        // ContactUpdateRequest: additionalProperties false, minProperties 1, notification_channels minItems 1.
        var body = Http.Only(await Http.BodyAsync(http).ConfigureAwait(false), "phone", "email", "notification_channels", "notification_topics");
        if (body.Count == 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "min_properties")]);
        }

        if (body["notification_channels"] is JsonArray { Count: 0 })
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("notification_channels", "min_items")]);
        }

        var command = new ContactCommand(
            Http.Str(body, "phone"),
            Http.Str(body, "email"),
            Http.Enums<NotificationChannel>(body, "notification_channels"),
            Http.Strings(body, "notification_topics"));
        var citizen = await citizens.UpdateContactAsync(RequestContext.Citizen(http), command, http.RequestAborted).ConfigureAwait(false);
        return Http.Data(await Mappers.CitizenAsync(citizen, citizens, units, store, http.RequestAborted).ConfigureAwait(false));
    }

    private static async Task<IResult> ConsentsAsync(HttpContext http, CitizenService citizens)
    {
        var items = await citizens.ListConsentsAsync(RequestContext.Citizen(http), http.RequestAborted).ConfigureAwait(false);
        return Http.Data(new JsonArray([.. items.Select(c => (JsonNode?)Mappers.Consent(c))]));
    }

    private static async Task<IResult> GrantConsentAsync(HttpContext http, CitizenService citizens)
    {
        var body = Http.Only(await Http.BodyAsync(http).ConfigureAwait(false), "purpose", "policy_version");
        var consent = await citizens.GrantConsentAsync(
                RequestContext.Citizen(http), Http.Enum<ConsentPurpose>(Http.Str(body, "purpose"), "purpose"), Http.Str(body, "policy_version"), http.RequestAborted)
            .ConfigureAwait(false);
        return Http.Data(Mappers.Consent(consent), StatusCodes.Status201Created);
    }

    private static async Task<IResult> WithdrawConsentAsync(HttpContext http, string purpose, CitizenService citizens)
    {
        var value = Http.Enum<ConsentPurpose>(purpose, "purpose") ?? throw Invalid("purpose");
        var consent = await citizens.WithdrawConsentAsync(RequestContext.Citizen(http), value, http.RequestAborted).ConfigureAwait(false);
        return Http.Data(Mappers.Consent(consent));
    }

    private static async Task<IResult> SessionsAsync(HttpContext http, ICitizenSessions sessions)
    {
        // sub của token realm công dân là id người dùng Keycloak; chỉ đọc phiên của chính người gọi.
        var subject = http.User.FindFirst("sub")?.Value;
        if (string.IsNullOrWhiteSpace(subject))
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid);
        }

        var items = await sessions.ListAsync(subject, http.RequestAborted).ConfigureAwait(false);
        var current = http.User.FindFirst("sid")?.Value;
        return Http.Data(new JsonArray([.. items.Select(s => (JsonNode?)Mappers.CitizenSession(s, current))]));
    }

    private static JsonObject TokenPair(TokenSet tokens) => new()
    {
        ["access_token"] = tokens.AccessToken,
        ["refresh_token"] = tokens.RefreshToken,
        ["token_type"] = "Bearer",
        ["expires_in"] = tokens.ExpiresIn,
    };

    /// <summary>Realm của refresh_token theo iss (chỉ để chọn điểm token; Keycloak tự xác minh token).</summary>
    private static Realm? RealmOf(string? refreshToken, IdentityAuthOptions auth)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return null;
        }

        string issuer;
        try
        {
            issuer = new JsonWebToken(refreshToken).Issuer;
        }
        catch (ArgumentException)
        {
            return null;
        }

        static bool Same(string? a, string b) => a is not null && string.Equals(a.TrimEnd('/'), b.TrimEnd('/'), StringComparison.Ordinal);
        return Same(auth.Citizens.Authority, issuer) ? Realm.Citizens : Same(auth.Officers.Authority, issuer) ? Realm.Officers : null;
    }

    private static GdddException Invalid(string field) => new(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, "invalid")]);
}
