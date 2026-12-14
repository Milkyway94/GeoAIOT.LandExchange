using System.Security.Claims;
using Gddd.DataScope;
using Gddd.Errors;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;
using Transaction.Application;
using Transaction.Domain;
using Transaction.Infrastructure.Integration;
using Transaction.Infrastructure.Messaging;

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

    /// <summary>Realm cán bộ: sub bằng officer.external_id (docs/04 mục 2.3, CC-106); sid bắt buộc (QT-A19, KC-03).</summary>
    public RealmOptions Officer { get; set; } = new() { Audience = "gddd-admin-api", SubjectClaim = "sub", RequireSessionId = true };

    /// <summary>Realm công dân: claim vneid_subject_id bằng citizen.vneid_subject_id (docs/04 mục 2.3, CC-106).</summary>
    public RealmOptions Citizen { get; set; } = new() { Audience = "gddd-public-api", SubjectClaim = "vneid_subject_id" };
}

/// <summary>Một realm Keycloak.</summary>
public sealed class RealmOptions
{
    /// <summary>Địa chỉ realm.</summary>
    public string? Authority { get; set; }

    /// <summary>
    /// Giá trị aud bắt buộc (docs/04 mục 2.3, KC-01): mọi token phải mang đúng giá trị này. Trống thì không khởi động.
    /// Giá trị mặc định gddd-admin-api, gddd-public-api là đề xuất của tài liệu.
    /// </summary>
    public string? Audience { get; set; }

    /// <summary>Claim dùng tra người gọi ở identity-service.</summary>
    public string SubjectClaim { get; set; } = "sub";

    /// <summary>
    /// Tuỳ chọn: claim mang mã nội bộ (officer_id, citizen_id). Trống thì không đọc. Có cấu hình và token mang claim thì
    /// giá trị phải trùng mã identity-service trả về, lệch thì 401. CẦN CHỐT: T1.6-TOKEN-ID-CLAIM.
    /// </summary>
    public string? IdClaim { get; set; }

    /// <summary>Token phải mang sid (chỉ realm cán bộ, nơi có bảng officer_session để kiểm phiên).</summary>
    public bool RequireSessionId { get; set; }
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
            var http = ctx.HttpContext;
            var sp = http.RequestServices;
            var realm = sp.GetRequiredService<IOptions<AuthOptions>>().Value.Citizen;
            var subject = ReadClaim(http.User, realm.SubjectClaim) ?? throw new GdddException(ErrorCodes.AuthRequired);
            var citizen = await sp.GetRequiredService<ICitizenDirectory>().ResolveAsync(subject, http.RequestAborted)
                ?? throw new GdddException(ErrorCodes.AuthRequired);
            EnsureIdClaimMatches(http.User, realm, citizen.CitizenId);
            if (!citizen.IsActive)
            {
                throw new GdddException(ErrorCodes.PermissionDenied);
            }

            sp.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.ForCitizen(citizen.CitizenId));
            var actor = sp.GetRequiredService<ActorContext>();
            actor.SetCitizen(citizen.CitizenId, citizen.RepresentedOrganizationId, citizen.NationalIdHash);
            actor.SetCitizenVneidData(citizen.FullName, citizen.NationalIdMasked);

            // Phiên công dân không có bảng phiên trên sàn (CẦN CHỐT: CC-155): sid chỉ ghi vào nhật ký, không kiểm.
            actor.SessionId = ReadClaim(http.User, "sid");
            Stamp(actor, http);

            // docs/04 QT-C19 (CẦN CHỐT: CC-204): mỗi yêu cầu của phiên công dân gắn các dòng case_party chưa gắn có cùng băm
            // số định danh, trong ngữ cảnh hệ thống, trước khi đọc hồ sơ.
            if (citizen.NationalIdHash is { Length: 32 } hash)
            {
                await sp.GetRequiredService<ISystemScope>().RunAsync(PartyLinker.ProcessName,
                    s => s.GetRequiredService<PartyLinker>().LinkAsync(citizen.CitizenId, hash, http.RequestAborted));
            }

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
            var realm = sp.GetRequiredService<IOptions<AuthOptions>>().Value.Officer;
            var (officerId, access, sid) = await ResolveOfficerAsync(
                http, realm, sp.GetRequiredService<IOfficerAccessProvider>(), sp.GetRequiredService<SessionRevocationList>());
            var scope = DataScopeContext.FromAccessContext(access);
            if (scope.Kind == DataScopeKind.None)
            {
                throw new GdddException(ErrorCodes.PermissionDenied);
            }

            sp.GetRequiredService<DataScopeAccessor>().Set(scope);
            var actor = sp.GetRequiredService<ActorContext>();
            actor.SetOfficer(
                officerId,
                access.Roles.Select(r => new OfficerRoleGrant(r.RoleCode, [.. r.PermissionCodes])),
                access.PermissionCodes,
                access.AssignedCaseTypes
                    .Where(t => t != Gddd.Common.V1.CaseType.Unspecified)
                    .Select(ProtoEnums.To<Gddd.Common.V1.CaseType, CaseType>));
            actor.SessionId = sid;
            actor.SetOfficerFullName(await OfficerNameAsync(sp, officerId, http.RequestAborted));
            Stamp(actor, http);
            http.Items[AllowedUnitsKey] = access.IsCityWide ? null : access.EffectiveAdminUnitCodes.ToHashSet(StringComparer.Ordinal);
            return await next(ctx);
        });
        return group;
    }

    /// <summary>Khoá HttpContext.Items chứa tập phường xã trong phạm vi (null là toàn thành phố).</summary>
    public const string AllowedUnitsKey = "gddd.allowed_units";

    /// <summary>Thời gian giữ họ tên cán bộ trong bộ nhớ đệm (nhãn actor_label, QT-AA1).</summary>
    private static readonly TimeSpan OfficerNameTtl = TimeSpan.FromMinutes(10);

    // Họ tên chỉ phục vụ nhãn hiển thị: identity-service tạm lỗi thì ghi tên vai trò, không chặn thao tác.
    private static async Task<string?> OfficerNameAsync(IServiceProvider sp, Guid officerId, CancellationToken cancellationToken)
    {
        var cache = sp.GetRequiredService<IDistributedCache>();
        var key = "officer-name:" + officerId.ToString("N");
        if (await cache.GetStringAsync(key, cancellationToken) is { } cached)
        {
            return cached;
        }

        try
        {
            var name = await sp.GetRequiredService<IOfficerDirectory>().GetOfficerNameAsync(officerId, cancellationToken);
            if (name is { Length: > 0 })
            {
                await cache.SetStringAsync(key, name, new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = OfficerNameTtl }, cancellationToken);
            }

            return name;
        }
        catch (GdddException)
        {
            return null;
        }
    }

    private static void Stamp(ActorContext actor, HttpContext http)
    {
        actor.RequestId = http.TraceIdentifier;
        actor.ClientIp = http.Connection.RemoteIpAddress;
        actor.UserAgent = http.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null;
    }

    /// <summary>
    /// Kiểm sid trong danh sách thu hồi cục bộ (QT-SS7), rồi tra cán bộ theo claim sub bằng GetOfficerAccessContextByExternalId, kèm sid để kiểm phiên trong cùng lời gọi
    /// (docs/04 mục 2.3, QT-A19, QT-SS7). Phiên đã thu hồi, đăng xuất, quá hạn hoặc của người khác: 401.
    /// </summary>
    private static async Task<(Guid OfficerId, Gddd.Identity.V1.GetOfficerAccessContextResponse Access, string? Sid)> ResolveOfficerAsync(
        HttpContext http, RealmOptions realm, IOfficerAccessProvider provider, SessionRevocationList revocations)
    {
        var subject = ReadClaim(http.User, realm.SubjectClaim) ?? throw new GdddException(ErrorCodes.AuthRequired);
        var sid = ReadClaim(http.User, "sid");
        if (sid is null && realm.RequireSessionId)
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid);
        }

        // QT-SS7: sid đã thu hồi (security.session_revoked) bị từ chối ngay, trước khi gọi identity-service.
        if (sid is not null && await revocations.IsRevokedAsync(sid, http.RequestAborted))
        {
            throw new GdddException(ErrorCodes.AuthRequired);
        }

        var lookup = await provider.GetByExternalIdAsync(subject, sid, http.RequestAborted)
            ?? throw new GdddException(ErrorCodes.AuthRequired);
        if (sid is not null && lookup.SessionActive != true)
        {
            throw new GdddException(ErrorCodes.AuthRequired);
        }

        if (!Guid.TryParse(lookup.Access.OfficerId, out var officerId))
        {
            throw new GdddException(ErrorCodes.AuthRequired);
        }

        EnsureIdClaimMatches(http.User, realm, officerId);
        return (officerId, lookup.Access, sid);
    }

    private static void EnsureIdClaimMatches(ClaimsPrincipal user, RealmOptions realm, Guid resolvedId)
    {
        if (string.IsNullOrEmpty(realm.IdClaim) || ReadClaim(user, realm.IdClaim) is not { } value)
        {
            return;
        }

        if (!Guid.TryParse(value, out var claimed) || claimed != resolvedId)
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid);
        }
    }

    private static string? ReadClaim(ClaimsPrincipal user, string claim) =>
        user.FindFirst(claim)?.Value is { Length: > 0 } value ? value : null;
}
