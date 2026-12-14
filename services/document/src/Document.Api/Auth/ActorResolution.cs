using System.Security.Claims;
using Gddd.DataScope;
using Gddd.Document.Application;
using Gddd.Document.Application.Signing;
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

    /// <summary>Realm cán bộ: sub là officer.external_id.</summary>
    public RealmOptions Officer { get; set; } = new() { SubjectClaim = "sub" };

    /// <summary>Realm công dân: vneid_subject_id là citizen.vneid_subject_id.</summary>
    public RealmOptions Citizen { get; set; } = new() { SubjectClaim = "vneid_subject_id" };
}

/// <summary>Một realm Keycloak.</summary>
public sealed class RealmOptions
{
    /// <summary>Địa chỉ realm (bên phát hành; JWKS lấy từ đây).</summary>
    public string? Authority { get; set; }

    /// <summary>aud bắt buộc trong token.</summary>
    public string? Audience { get; set; }

    /// <summary>
    /// Claim định danh người dùng để tra qua identity-service: cán bộ "sub" (officer.external_id,
    /// GetOfficerAccessContextByExternalId), công dân "vneid_subject_id" (ResolveCitizenBySubject). T2.C2, CC-106.
    /// </summary>
    public string SubjectClaim { get; set; } = "sub";

    /// <summary>
    /// Tuỳ chọn: claim mang sẵn mã nội bộ (officer.id hoặc citizen.id) nếu Keycloak có ánh xạ. Không dùng thay
    /// cho việc tra; có cấu hình và token mang claim thì mã phải trùng mã tra được, khác thì 401. Trống thì bỏ qua.
    /// </summary>
    public string? IdClaim { get; set; }
}

/// <summary>
/// Gắn người gọi và phạm vi dữ liệu cho từng yêu cầu, trước khi trình xử lý chạm CSDL. Quyền, phạm vi của
/// cán bộ đọc từ identity-service ở mỗi yêu cầu (AC-005), không đọc từ token, không trông vào gateway.
/// </summary>
public static class ActorResolution
{
    /// <summary>
    /// Đường của công dân: tra citizen.id theo claim vneid_subject_id qua identity-service (token không mang
    /// citizen.id). Chưa có công dân: 401; tài khoản không hoạt động: 403.
    /// </summary>
    public static RouteGroupBuilder AsCitizen(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            var principal = await AuthenticateAsync(http, AuthOptions.CitizenScheme);
            var realm = http.RequestServices.GetRequiredService<IOptions<AuthOptions>>().Value.Citizen;
            var subject = RequireClaim(principal, realm.SubjectClaim);
            var citizen = await http.RequestServices.GetRequiredService<ICitizenDirectory>().ResolveBySubjectAsync(subject, http.RequestAborted)
                ?? throw new GdddException(ErrorCodes.AuthTokenInvalid);
            EnsureSameId(principal, realm.IdClaim, citizen.CitizenId);
            if (!citizen.IsActive)
            {
                throw new GdddException(ErrorCodes.PermissionDenied);
            }

            http.RequestServices.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.ForCitizen(citizen.CitizenId));
            var actor = http.RequestServices.GetRequiredService<ActorContext>();
            actor.SetCitizen(citizen.CitizenId);
            Describe(actor, http, principal);
            return await next(ctx);
        });
        return group;
    }

    /// <summary>
    /// Đường của cán bộ: tra cán bộ và ngữ cảnh truy cập theo claim sub (officer.external_id), kiểm phiên khi
    /// token có sid (session_active = false: 401, phiên đã thu hồi, đăng xuất hay quá hạn).
    /// </summary>
    public static RouteGroupBuilder AsOfficer(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            var principal = await AuthenticateAsync(http, AuthOptions.OfficerScheme);
            var realm = http.RequestServices.GetRequiredService<IOptions<AuthOptions>>().Value.Officer;
            var externalId = RequireClaim(principal, realm.SubjectClaim);
            var sid = principal.FindFirstValue("sid");
            var resolved = await http.RequestServices.GetRequiredService<IOfficerAccessProvider>()
                .ResolveByExternalIdAsync(externalId, string.IsNullOrEmpty(sid) ? null : sid, http.RequestAborted)
                ?? throw new GdddException(ErrorCodes.AuthTokenInvalid);
            if (!string.IsNullOrEmpty(sid) && resolved.SessionActive != true)
            {
                throw new GdddException(ErrorCodes.AuthTokenInvalid);
            }

            EnsureSameId(principal, realm.IdClaim, resolved.OfficerId);
            var scope = DataScopeContext.FromAccessContext(resolved.Access);
            if (scope.Kind == DataScopeKind.None)
            {
                // Tài khoản không còn hoạt động: danh sách quyền rỗng.
                throw new GdddException(ErrorCodes.PermissionDenied);
            }

            http.RequestServices.GetRequiredService<DataScopeAccessor>().Set(scope);
            var actor = http.RequestServices.GetRequiredService<ActorContext>();
            actor.SetOfficer(resolved.OfficerId, resolved.Access.Roles.Select(r => r.RoleCode), resolved.Access.PermissionCodes);
            // QT-AA1: họ tên cho nhãn actor_label; GetNamesAsync không ném khi identity-service lỗi (chỉ trả id).
            var names = await http.RequestServices.GetRequiredService<IOfficerDirectory>().GetNamesAsync([resolved.OfficerId], http.RequestAborted);
            actor.SetOfficerFullName(names.TryGetValue(resolved.OfficerId, out var name) ? name.FullName : null);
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

    private static string RequireClaim(ClaimsPrincipal user, string claim) =>
        user.FindFirst(claim)?.Value is { Length: > 0 } value ? value : throw new GdddException(ErrorCodes.AuthTokenInvalid);

    private static void EnsureSameId(ClaimsPrincipal user, string? idClaim, Guid resolved)
    {
        if (string.IsNullOrWhiteSpace(idClaim) || user.FindFirst(idClaim)?.Value is not { Length: > 0 } value)
        {
            return;
        }

        if (!Guid.TryParse(value, out var claimed) || claimed != resolved)
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid);
        }
    }
}
