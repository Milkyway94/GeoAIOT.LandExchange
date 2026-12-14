using System.Security.Claims;
using Gddd.DataScope;
using Gddd.Errors;
using Gddd.Identity.V1;
using LandParcel.Application;
using LandParcel.Infrastructure;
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

    /// <summary>Realm cán bộ: tra cán bộ theo claim sub (officer.external_id).</summary>
    public RealmOptions Officer { get; set; } = new() { SubjectClaim = "sub" };

    /// <summary>Realm công dân (VNeID): tra công dân theo claim vneid_subject_id.</summary>
    public RealmOptions Citizen { get; set; } = new() { SubjectClaim = "vneid_subject_id" };
}

/// <summary>Một realm Keycloak.</summary>
public sealed class RealmOptions
{
    /// <summary>Địa chỉ realm (OIDC discovery).</summary>
    public string? Authority { get; set; }

    /// <summary>audience của token.</summary>
    public string? Audience { get; set; }

    /// <summary>
    /// Claim định danh ngoài: sub của token cán bộ (officer.external_id, tra bằng
    /// GetOfficerAccessContextByExternalId) hoặc vneid_subject_id của token công dân (ResolveCitizenBySubject).
    /// Theo hợp đồng T2.C2 (CC-106).
    /// </summary>
    public string SubjectClaim { get; set; } = "sub";

    /// <summary>
    /// Tuỳ chọn: claim mang thẳng mã nội bộ (officer.id hoặc citizen.id). Trống (mặc định) thì tra theo
    /// <see cref="SubjectClaim"/>; chỉ đặt khi Keycloak được cấu hình phát claim này.
    /// </summary>
    public string? IdClaim { get; set; }

    /// <summary>Claim mã phiên Keycloak (sid) gửi kèm khi tra cán bộ để kiểm phiên (QT-SS7).</summary>
    public string SessionClaim { get; set; } = "sid";
}

/// <summary>
/// Gắn người gọi và phạm vi dữ liệu cho từng yêu cầu, trước khi trình xử lý chạm cơ sở dữ liệu. Quyền và
/// phạm vi của cán bộ đọc từ identity-service ở mỗi yêu cầu, không đọc từ token (docs/06 mục 5.3).
/// Service tự kiểm quyền, không trông vào gateway.
/// </summary>
public static class ActorResolution
{
    /// <summary>Tên tiến trình gắn chủ sử dụng với công dân (QT-P1a) trong nhật ký.</summary>
    public const string CitizenOwnerLinkProcess = "citizen-owner-link";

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
            var citizenId = await ResolveCitizenAsync(ctx.HttpContext, options.Citizen);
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
            var (officerId, access) = await ResolveOfficerAsync(http, options.Officer);
            var scope = DataScopeContext.FromAccessContext(access);
            if (scope.Kind == DataScopeKind.None)
            {
                // Tài khoản không còn hoạt động: mọi danh sách quyền rỗng.
                throw new GdddException(ErrorCodes.PermissionDenied);
            }

            sp.GetRequiredService<DataScopeAccessor>().Set(scope);
            var actor = sp.GetRequiredService<ActorContext>();
            actor.SetOfficer(officerId, access.Roles.Select(r => r.RoleCode), access.PermissionCodes);
            actor.SetOfficerFullName(await sp.GetRequiredService<IOfficerAccessProvider>().GetOfficerNameAsync(officerId, http.RequestAborted));
            actor.RequestId = http.TraceIdentifier;
            return await next(ctx);
        });
        return group;
    }

    private static async Task<(Guid OfficerId, GetOfficerAccessContextResponse Access)> ResolveOfficerAsync(HttpContext http, RealmOptions realm)
    {
        var provider = http.RequestServices.GetRequiredService<IOfficerAccessProvider>();
        if (!string.IsNullOrWhiteSpace(realm.IdClaim))
        {
            var id = ReadId(http.User, realm.IdClaim);
            return (id, await provider.GetAsync(id, http.RequestAborted));
        }

        var subject = ReadText(http.User, realm.SubjectClaim);
        var sid = http.User.FindFirst(realm.SessionClaim)?.Value;
        var lookup = await provider.GetByExternalIdAsync(subject, string.IsNullOrWhiteSpace(sid) ? null : sid, http.RequestAborted);
        if (lookup.SessionActive is false)
        {
            // Phiên đã thu hồi, đăng xuất hoặc quá hạn (QT-SS7): 401.
            throw new GdddException(ErrorCodes.AuthRequired);
        }

        return Guid.TryParse(lookup.Access.OfficerId, out var officerId)
            ? (officerId, lookup.Access)
            : throw new GdddException(ErrorCodes.AuthRequired);
    }

    private static async Task<Guid> ResolveCitizenAsync(HttpContext http, RealmOptions realm)
    {
        if (!string.IsNullOrWhiteSpace(realm.IdClaim))
        {
            return ReadId(http.User, realm.IdClaim);
        }

        var subject = ReadText(http.User, realm.SubjectClaim);
        var citizen = await http.RequestServices.GetRequiredService<ICitizenResolver>().ResolveAsync(subject, http.RequestAborted);
        if (!citizen.Active)
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }

        if (citizen.NationalIdHash is { } hash)
        {
            await LinkOwnersAsync(http, citizen.CitizenId, hash);
        }

        return citizen.CitizenId;
    }

    /// <summary>
    /// docs/04 QT-P1a (a): trước khi chạy QT-P1, gắn citizen_id cho dòng chủ sử dụng hiện hành cùng băm số định danh.
    /// Chạy trong phạm vi DI riêng dưới ngữ cảnh tài khoản dịch vụ (công dân không đọc được dòng chưa gắn với mình).
    /// </summary>
    private static async Task LinkOwnersAsync(HttpContext http, Guid citizenId, byte[] nationalIdHash)
    {
        await using var scope = SystemScopes.Create(
            http.RequestServices.GetRequiredService<IServiceScopeFactory>(), CitizenOwnerLinkProcess, http.TraceIdentifier);
        await scope.ServiceProvider.GetRequiredService<CitizenOwnerLinker>().LinkForCitizenAsync(citizenId, nationalIdHash, http.RequestAborted);
    }

    private static string ReadText(ClaimsPrincipal user, string claim)
    {
        var value = user.FindFirst(claim)?.Value;
        return string.IsNullOrWhiteSpace(value) ? throw new GdddException(ErrorCodes.AuthRequired) : value;
    }

    private static Guid ReadId(ClaimsPrincipal user, string claim)
    {
        var value = user.FindFirst(claim)?.Value;
        return Guid.TryParse(value, out var id) ? id : throw new GdddException(ErrorCodes.AuthRequired);
    }
}
