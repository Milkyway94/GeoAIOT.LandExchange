using System.Security.Claims;
using Gddd.DataScope;
using Gddd.Errors;
using LandParcel.Application;
using LandParcel.Infrastructure.Identity;

namespace LandParcel.Api.Auth;

/// <summary>Cấu hình xác thực. Keycloak tự host (cán bộ: realm cán bộ; công dân: VNeID qua Keycloak làm IdP môi giới).</summary>
public sealed class AuthOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Auth";

    /// <summary>Tên lược đồ xác thực của cán bộ.</summary>
    public const string OfficerScheme = "officer";

    /// <summary>Tên lược đồ xác thực của công dân.</summary>
    public const string CitizenScheme = "citizen";

    /// <summary>Realm cán bộ.</summary>
    public RealmOptions Officer { get; set; } = new() { IdClaim = "officer_id" };

    /// <summary>Realm công dân (VNeID).</summary>
    public RealmOptions Citizen { get; set; } = new() { IdClaim = "citizen_id" };
}

/// <summary>Một realm Keycloak.</summary>
public sealed class RealmOptions
{
    /// <summary>Địa chỉ realm (OIDC discovery).</summary>
    public string? Authority { get; set; }

    /// <summary>audience của token.</summary>
    public string? Audience { get; set; }

    /// <summary>
    /// Claim mang mã nội bộ (officer.id hoặc citizen.id). CẦN CHỐT: T1.6-TOKEN-ID-CLAIM — docs/06 nói sub
    /// của token cán bộ là officer.external_id, còn AccessService nhận officer_id; chưa có claim chuẩn
    /// mang mã nội bộ. Mặc định "officer_id" và "citizen_id", đổi trong cấu hình.
    /// </summary>
    public string IdClaim { get; set; } = "sub";
}

/// <summary>
/// Gắn người gọi và phạm vi dữ liệu cho từng yêu cầu, trước khi trình xử lý chạm cơ sở dữ liệu. Quyền và
/// phạm vi của cán bộ đọc từ identity-service ở mỗi yêu cầu, không đọc từ token (docs/06 mục 5.3).
/// Service tự kiểm quyền, không trông vào gateway.
/// </summary>
public static class ActorResolution
{
    /// <summary>Đường công khai: vai trò gddd_public_read, chỉ view công khai.</summary>
    public static RouteGroupBuilder AsPublic(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.AllowAnonymous();
        group.AddEndpointFilter(async (ctx, next) =>
        {
            var sp = ctx.HttpContext.RequestServices;
            sp.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.Public);
            var actor = sp.GetRequiredService<ActorContext>();
            actor.SetPublic();
            actor.RequestId = ctx.HttpContext.TraceIdentifier;
            return await next(ctx);
        });
        return group;
    }

    /// <summary>Đường của công dân (/me).</summary>
    public static RouteGroupBuilder AsCitizen(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.RequireAuthorization(AuthOptions.CitizenScheme);
        group.AddEndpointFilter(async (ctx, next) =>
        {
            var sp = ctx.HttpContext.RequestServices;
            var options = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AuthOptions>>().Value;
            var citizenId = ReadId(ctx.HttpContext.User, options.Citizen.IdClaim);
            sp.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.ForCitizen(citizenId));
            var actor = sp.GetRequiredService<ActorContext>();
            actor.SetCitizen(citizenId);
            actor.RequestId = ctx.HttpContext.TraceIdentifier;
            return await next(ctx);
        });
        return group;
    }

    /// <summary>Đường của cán bộ (/admin).</summary>
    public static RouteGroupBuilder AsOfficer(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.RequireAuthorization(AuthOptions.OfficerScheme);
        group.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            var sp = http.RequestServices;
            var options = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AuthOptions>>().Value;
            var officerId = ReadId(http.User, options.Officer.IdClaim);
            var access = await sp.GetRequiredService<IOfficerAccessProvider>().GetAsync(officerId, http.RequestAborted);
            var scope = DataScopeContext.FromAccessContext(access);
            if (scope.Kind == DataScopeKind.None)
            {
                // Tài khoản không còn hoạt động: mọi danh sách quyền rỗng.
                throw new GdddException(ErrorCodes.PermissionDenied);
            }

            sp.GetRequiredService<DataScopeAccessor>().Set(scope);
            var actor = sp.GetRequiredService<ActorContext>();
            actor.SetOfficer(officerId, access.Roles.Select(r => r.RoleCode), access.PermissionCodes);
            actor.RequestId = http.TraceIdentifier;
            return await next(ctx);
        });
        return group;
    }

    private static Guid ReadId(ClaimsPrincipal user, string claim)
    {
        var value = user.FindFirst(claim)?.Value;
        return Guid.TryParse(value, out var id) ? id : throw new GdddException(ErrorCodes.AuthRequired);
    }
}
