using System.Security.Claims;
using Gddd.DataScope;
using Gddd.Errors;
using Gddd.Reporting.Application;
using Gddd.Reporting.Infrastructure.Grpc;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;

namespace Gddd.Reporting.Api.Security;

/// <summary>Cấu hình xác thực token cán bộ (mục <c>Gddd:Auth</c>, realm cán bộ Keycloak, docs/06 KC-01).</summary>
public sealed class OfficerAuthOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Gddd:Auth";

    /// <summary>Issuer (realm cán bộ).</summary>
    public string? Authority { get; set; }

    /// <summary>aud bắt buộc.</summary>
    public string? Audience { get; set; } = "gddd-admin-api";

    /// <summary>Bắt buộc HTTPS khi lấy metadata.</summary>
    public bool RequireHttpsMetadata { get; set; } = true;

    /// <summary>Claim chứa identity.officer.external_id.</summary>
    public string SubjectClaim { get; set; } = "sub";

    /// <summary>Claim phiên.</summary>
    public string SessionClaim { get; set; } = "sid";

    /// <summary>Claim chứa identity.officer.id (nếu có, phải khớp).</summary>
    public string? OfficerIdClaim { get; set; }
}

/// <summary>
/// Kiểm quyền cán bộ trong service (không trông vào gateway): xác thực token, tra quyền và phạm vi dữ liệu hiện hành từ
/// identity-service mỗi yêu cầu (AC-005), đòi ít nhất một trong các mã quyền, rồi đặt ngữ cảnh phạm vi cho tầng truy vấn
/// (ràng buộc 9, 10).
/// </summary>
public sealed class OfficerPermissionFilter(IReadOnlyList<string> anyOfPermissions) : IEndpointFilter
{
    /// <summary>Khoá HttpContext.Items của người gọi.</summary>
    public const string ActorItemKey = "gddd.reporting.actor";

    /// <inheritdoc />
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var http = context.HttpContext;
        var result = await http.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme);
        if (!result.Succeeded || result.Principal is null)
        {
            throw new GdddException(result.Failure is null ? ErrorCodes.AuthRequired : ErrorCodes.AuthTokenInvalid);
        }

        var options = http.RequestServices.GetRequiredService<IOptions<OfficerAuthOptions>>().Value;
        var principal = result.Principal;
        var subject = ReadClaim(principal, options.SubjectClaim) ?? throw new GdddException(ErrorCodes.AuthTokenInvalid);
        var sid = ReadClaim(principal, options.SessionClaim);

        var provider = http.RequestServices.GetRequiredService<IOfficerAccessProvider>();
        var lookup = await provider.GetByExternalIdAsync(subject, sid, http.RequestAborted)
            ?? throw new GdddException(ErrorCodes.AuthRequired);
        if (!lookup.Active || (sid is not null && lookup.SessionActive != true))
        {
            throw new GdddException(ErrorCodes.AuthRequired);
        }

        if (!string.IsNullOrWhiteSpace(options.OfficerIdClaim) && ReadClaim(principal, options.OfficerIdClaim) is { } claimed
            && (!Guid.TryParse(claimed, out var claimedId) || claimedId != lookup.OfficerId))
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid);
        }

        if (!anyOfPermissions.Any(lookup.PermissionCodes.Contains))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }

        http.User = principal;
        http.RequestServices.GetRequiredService<DataScopeAccessor>().Set(lookup.Scope);
        http.Items[ActorItemKey] = new OfficerActor(
            lookup.OfficerId,
            lookup.RoleCodes,
            lookup.PermissionCodes,
            lookup.AllowPersonalData,
            http.TraceIdentifier,
            http.Connection.RemoteIpAddress,
            http.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null,
            sid,
            await provider.GetOfficerNameAsync(lookup.OfficerId, http.RequestAborted));
        return await next(context);
    }

    /// <summary>Người gọi của yêu cầu (sau bộ lọc).</summary>
    public static OfficerActor Actor(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return http.Items[ActorItemKey] as OfficerActor ?? throw new InvalidOperationException("Endpoint chưa gắn OfficerPermissionFilter.");
    }

    /// <summary>Phạm vi dữ liệu của yêu cầu.</summary>
    public static DataScopeContext Scope(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return http.RequestServices.GetRequiredService<IDataScopeAccessor>().Current;
    }

    private static string? ReadClaim(ClaimsPrincipal principal, string claim) =>
        principal.FindFirst(claim)?.Value is { Length: > 0 } value ? value : null;
}

/// <summary>Gắn bộ lọc quyền cán bộ.</summary>
public static class OfficerAuthorizationExtensions
{
    /// <summary>Đòi ít nhất một trong các mã quyền.</summary>
    public static TBuilder RequireOfficerPermission<TBuilder>(this TBuilder builder, params string[] anyOfPermissions)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.AddEndpointFilter(new OfficerPermissionFilter(anyOfPermissions));
        return builder;
    }
}
