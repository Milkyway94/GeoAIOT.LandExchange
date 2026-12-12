using System.Security.Claims;
using Gddd.DataScope;
using Gddd.Document.Application;
using Gddd.Document.Infrastructure.Grpc;
using Gddd.Errors;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Gddd.Document.Api.Auth;

/// <summary>
/// Cấu hình xác thực (mục <c>Auth</c>). Keycloak tự host: realm <c>officers</c> cho cán bộ, realm
/// <c>citizens</c> cho công dân (VNeID là IdP duy nhất của realm này, ràng buộc 4).
/// </summary>
public sealed class AuthOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Auth";

    /// <summary>Lược đồ xác thực của cán bộ.</summary>
    public const string OfficerScheme = "officer";

    /// <summary>Lược đồ xác thực của công dân.</summary>
    public const string CitizenScheme = "citizen";

    /// <summary>Realm cán bộ.</summary>
    public RealmOptions Officer { get; set; } = new() { IdClaim = "officer_id" };

    /// <summary>Realm công dân.</summary>
    public RealmOptions Citizen { get; set; } = new() { IdClaim = "citizen_id" };
}

/// <summary>Một realm Keycloak.</summary>
public sealed class RealmOptions
{
    /// <summary>Địa chỉ realm (bên phát hành; JWKS lấy từ đây).</summary>
    public string? Authority { get; set; }

    /// <summary>aud bắt buộc trong token.</summary>
    public string? Audience { get; set; }

    /// <summary>
    /// Claim mang mã nội bộ (officer.id hoặc citizen.id). CẦN CHỐT: T1.6-TOKEN-ID-CLAIM — docs/06 nói sub
    /// của token cán bộ là officer.external_id, còn AccessService nhận officer.id. Mặc định
    /// "officer_id" và "citizen_id", đổi trong cấu hình.
    /// </summary>
    public string IdClaim { get; set; } = "sub";
}

/// <summary>
/// Gắn người gọi và phạm vi dữ liệu cho từng yêu cầu, trước khi trình xử lý chạm CSDL. Quyền, phạm vi của
/// cán bộ đọc từ identity-service ở mỗi yêu cầu (AC-005), không đọc từ token, không trông vào gateway.
/// </summary>
public static class ActorResolution
{
    /// <summary>Đường của công dân.</summary>
    public static RouteGroupBuilder AsCitizen(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            var principal = await AuthenticateAsync(http, AuthOptions.CitizenScheme);
            var options = http.RequestServices.GetRequiredService<IOptions<AuthOptions>>().Value;
            var citizenId = ReadId(principal, options.Citizen.IdClaim);
            http.RequestServices.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.ForCitizen(citizenId));
            var actor = http.RequestServices.GetRequiredService<ActorContext>();
            actor.SetCitizen(citizenId);
            Describe(actor, http, principal);
            return await next(ctx);
        });
        return group;
    }

    /// <summary>Đường của cán bộ.</summary>
    public static RouteGroupBuilder AsOfficer(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            var principal = await AuthenticateAsync(http, AuthOptions.OfficerScheme);
            var options = http.RequestServices.GetRequiredService<IOptions<AuthOptions>>().Value;
            var officerId = ReadId(principal, options.Officer.IdClaim);
            var access = await http.RequestServices.GetRequiredService<IOfficerAccessProvider>().GetAsync(officerId, http.RequestAborted);
            var scope = DataScopeContext.FromAccessContext(access);
            if (scope.Kind == DataScopeKind.None)
            {
                // Tài khoản không còn hoạt động: danh sách quyền rỗng.
                throw new GdddException(ErrorCodes.PermissionDenied);
            }

            http.RequestServices.GetRequiredService<DataScopeAccessor>().Set(scope);
            var actor = http.RequestServices.GetRequiredService<ActorContext>();
            actor.SetOfficer(officerId, access.Roles.Select(r => r.RoleCode));
            Describe(actor, http, principal);
            return await next(ctx);
        });
        return group;
    }

    private static async Task<ClaimsPrincipal> AuthenticateAsync(HttpContext http, string scheme)
    {
        var result = await http.AuthenticateAsync(scheme);
        if (!result.Succeeded || result.Principal is null)
        {
            throw new GdddException(result.Failure is null ? ErrorCodes.AuthRequired : ErrorCodes.AuthTokenInvalid);
        }

        http.User = result.Principal;
        return result.Principal;
    }

    private static void Describe(ActorContext actor, HttpContext http, ClaimsPrincipal principal)
    {
        actor.RequestId = http.TraceIdentifier;
        // CẦN CHỐT: EV-03 — IP thật của công dân khi đi qua API Gateway (X-Forwarded-For tin cậy từ đâu).
        actor.ClientIp = http.Connection.RemoteIpAddress;
        actor.UserAgent = http.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null;
        actor.SessionId = principal.FindFirstValue("sid");
    }

    private static Guid ReadId(ClaimsPrincipal user, string claim) =>
        Guid.TryParse(user.FindFirst(claim)?.Value, out var id) ? id : throw new GdddException(ErrorCodes.AuthTokenInvalid);
}
