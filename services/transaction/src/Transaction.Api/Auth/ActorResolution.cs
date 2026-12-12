using System.Security.Claims;
using Gddd.DataScope;
using Gddd.Errors;
using Microsoft.Extensions.Options;
using Transaction.Application;
using Transaction.Domain;
using Transaction.Infrastructure.Integration;

namespace Transaction.Api.Auth;

/// <summary>Cấu hình xác thực: Keycloak tự host, realm cán bộ và realm công dân (VNeID là IdP môi giới duy nhất).</summary>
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
    /// <summary>Địa chỉ realm.</summary>
    public string? Authority { get; set; }

    /// <summary>audience.</summary>
    public string? Audience { get; set; }

    /// <summary>
    /// Claim mang mã nội bộ. CẦN CHỐT: T1.6-TOKEN-ID-CLAIM — mặc định "officer_id" và "citizen_id", đổi trong cấu hình.
    /// </summary>
    public string IdClaim { get; set; } = "sub";
}

/// <summary>
/// Gắn người gọi và phạm vi dữ liệu cho từng yêu cầu trước khi chạm cơ sở dữ liệu. Quyền, phạm vi và hình thức
/// được giao của cán bộ đọc từ identity-service ở mỗi yêu cầu (docs/06 mục 5.3), không đọc từ token, không trông
/// vào gateway.
/// </summary>
public static class ActorResolution
{
    /// <summary>Đường công khai: vai trò gddd_public_read.</summary>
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
            Stamp(actor, ctx.HttpContext);
            return await next(ctx);
        });
        return group;
    }

    /// <summary>Đường của công dân.</summary>
    public static RouteGroupBuilder AsCitizen(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.RequireAuthorization(AuthOptions.CitizenScheme);
        group.AddEndpointFilter(async (ctx, next) =>
        {
            var sp = ctx.HttpContext.RequestServices;
            var options = sp.GetRequiredService<IOptions<AuthOptions>>().Value;
            var citizenId = ReadId(ctx.HttpContext.User, options.Citizen.IdClaim);
            sp.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.ForCitizen(citizenId));
            var actor = sp.GetRequiredService<ActorContext>();
            actor.SetCitizen(citizenId);
            Stamp(actor, ctx.HttpContext);
            return await next(ctx);
        });
        return group;
    }

    /// <summary>Đường của cán bộ.</summary>
    public static RouteGroupBuilder AsOfficer(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.RequireAuthorization(AuthOptions.OfficerScheme);
        group.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            var sp = http.RequestServices;
            var options = sp.GetRequiredService<IOptions<AuthOptions>>().Value;
            var officerId = ReadId(http.User, options.Officer.IdClaim);
            var access = await sp.GetRequiredService<IOfficerAccessProvider>().GetAsync(officerId, http.RequestAborted);
            var scope = DataScopeContext.FromAccessContext(access);
            if (scope.Kind == DataScopeKind.None)
            {
                throw new GdddException(ErrorCodes.PermissionDenied);
            }

            sp.GetRequiredService<DataScopeAccessor>().Set(scope);
            var actor = sp.GetRequiredService<ActorContext>();
            actor.SetOfficer(
                officerId,
                access.Roles.Select(r => r.RoleCode),
                access.PermissionCodes,
                access.AssignedCaseTypes
                    .Where(t => t != Gddd.Common.V1.CaseType.Unspecified)
                    .Select(ProtoEnums.To<Gddd.Common.V1.CaseType, CaseType>));
            Stamp(actor, http);
            http.Items[AllowedUnitsKey] = access.IsCityWide ? null : access.EffectiveAdminUnitCodes.ToHashSet(StringComparer.Ordinal);
            return await next(ctx);
        });
        return group;
    }

    /// <summary>Khoá HttpContext.Items chứa tập phường xã trong phạm vi (null là toàn thành phố).</summary>
    public const string AllowedUnitsKey = "gddd.allowed_units";

    private static void Stamp(ActorContext actor, HttpContext http)
    {
        actor.RequestId = http.TraceIdentifier;
        actor.ClientIp = http.Connection.RemoteIpAddress;
        actor.UserAgent = http.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null;
    }

    private static Guid ReadId(ClaimsPrincipal user, string claim)
    {
        var value = user.FindFirst(claim)?.Value;
        return Guid.TryParse(value, out var id) ? id : throw new GdddException(ErrorCodes.AuthRequired);
    }
}
