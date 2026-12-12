using System.Net;
using System.Security.Claims;
using Gddd.Errors;
using Identity.Application;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Identity.Api.Security;

/// <summary>Kiểm token của một realm Keycloak.</summary>
public sealed class RealmAuthOptions
{
    /// <summary>Bên phát hành, ví dụ http://keycloak:8080/realms/officers. JWKS lấy theo discovery của địa chỉ này.</summary>
    public string? Authority { get; set; }

    /// <summary>Giá trị aud phải có trong token.</summary>
    public string? Audience { get; set; }

    /// <summary>Đòi HTTPS khi lấy metadata. Chỉ tắt ở máy phát triển và trong cụm compose.</summary>
    public bool RequireHttpsMetadata { get; set; } = true;
}

/// <summary>
/// Tên claim định danh VNeID trong token realm công dân (Keycloak môi giới VNeID, D-08).
/// CẦN CHỐT: T2.2-VNEID-CLAIMS — tên claim do bộ ánh xạ IdP của realm citizens (T2.1) quyết định; giá trị trong
/// appsettings là tạm theo tên cột identity.citizen.
/// </summary>
public sealed class CitizenClaimOptions
{
    /// <summary>Claim mang vneid_subject_id.</summary>
    public string VneidSubject { get; set; } = string.Empty;

    /// <summary>Claim họ tên.</summary>
    public string FullName { get; set; } = string.Empty;

    /// <summary>Claim số định danh cá nhân.</summary>
    public string NationalId { get; set; } = string.Empty;

    /// <summary>Claim ngày sinh (yyyy-MM-dd).</summary>
    public string DateOfBirth { get; set; } = string.Empty;

    /// <summary>Claim mã phường, xã nơi thường trú.</summary>
    public string ResidenceAdminUnitCode { get; set; } = string.Empty;

    /// <summary>Claim mức định danh (level_1, level_2).</summary>
    public string IdentityLevel { get; set; } = string.Empty;
}

/// <summary>Cấu hình xác thực (mục <c>Gddd:Auth</c>).</summary>
public sealed class IdentityAuthOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Gddd:Auth";

    /// <summary>Scheme JwtBearer của realm cán bộ.</summary>
    public const string OfficerScheme = "officers";

    /// <summary>Scheme JwtBearer của realm công dân.</summary>
    public const string CitizenScheme = "citizens";

    /// <summary>Realm cán bộ (docs/06 mục 5.2).</summary>
    public RealmAuthOptions Officers { get; set; } = new();

    /// <summary>Realm công dân.</summary>
    public RealmAuthOptions Citizens { get; set; } = new();

    /// <summary>Claim định danh VNeID.</summary>
    public CitizenClaimOptions CitizenClaims { get; set; } = new();
}

/// <summary>Đọc ngữ cảnh yêu cầu.</summary>
public static class RequestContext
{
    /// <summary>Khoá lưu <see cref="OfficerPrincipal"/>.</summary>
    public const string OfficerKey = "identity.officer";

    /// <summary>Khoá lưu <see cref="CitizenPrincipal"/>.</summary>
    public const string CitizenKey = "identity.citizen";

    /// <summary>Siêu dữ liệu yêu cầu cho nhật ký kiểm toán.</summary>
    public static RequestMeta Meta(HttpContext http, string? sid = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        var ua = http.Request.Headers.UserAgent.ToString();
        return new RequestMeta(http.TraceIdentifier, ClientIp(http), ua.Length == 0 ? null : ua, sid);
    }

    /// <summary>Cán bộ của yêu cầu (endpoint đã gắn bộ lọc cán bộ).</summary>
    public static OfficerPrincipal Officer(HttpContext http) =>
        http?.Items[OfficerKey] as OfficerPrincipal ?? throw new InvalidOperationException("Endpoint chưa gắn OfficerFilter.");

    /// <summary>Công dân của yêu cầu (endpoint đã gắn bộ lọc công dân).</summary>
    public static CitizenPrincipal Citizen(HttpContext http) =>
        http?.Items[CitizenKey] as CitizenPrincipal ?? throw new InvalidOperationException("Endpoint chưa gắn CitizenFilter.");

    private static IPAddress? ClientIp(HttpContext http)
    {
        // CẦN CHỐT: T2.2-CLIENT-IP — IP gốc qua gateway (X-Forwarded-For) chỉ tin khi đã cấu hình proxy tin cậy
        // (ForwardedHeaders); mặc định dùng địa chỉ kết nối.
        var ip = http.Connection.RemoteIpAddress;
        return ip is { IsIPv4MappedToIPv6: true } ? ip.MapToIPv4() : ip;
    }
}

/// <summary>
/// Chặng 1 và 2 của docs/06 mục 7.1 cho cổng quản trị: token realm cán bộ hợp lệ (kiểm lại sau gateway, KC-01),
/// cán bộ theo sub = external_id, phiên theo sid, dải IP; rồi mã quyền đọc từ CSDL ở mỗi yêu cầu (AC-005).
/// </summary>
public sealed class OfficerFilter(string? permissionCode) : IEndpointFilter
{
    /// <inheritdoc />
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var http = context.HttpContext;
        var result = await http.AuthenticateAsync(IdentityAuthOptions.OfficerScheme).ConfigureAwait(false);
        if (!result.Succeeded || result.Principal is null)
        {
            throw new GdddException(result.Failure is null ? ErrorCodes.AuthRequired : ErrorCodes.AuthTokenInvalid);
        }

        var user = result.Principal;
        var subject = user.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(subject))
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid);
        }

        var sid = user.FindFirstValue("sid");
        DateTimeOffset? authTime = long.TryParse(user.FindFirstValue("auth_time"), out var at) ? DateTimeOffset.FromUnixTimeSeconds(at) : null;
        var sessions = http.RequestServices.GetRequiredService<OfficerSessionService>();
        var principal = await sessions.AuthenticateAsync(subject, sid, authTime, RequestContext.Meta(http, sid), http.RequestAborted).ConfigureAwait(false);
        if (permissionCode is not null && !principal.Access.Has(permissionCode))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }

        http.User = user;
        http.Items[RequestContext.OfficerKey] = principal;
        return await next(context).ConfigureAwait(false);
    }
}

/// <summary>Token realm công dân hợp lệ và công dân có trong sàn, đang hoạt động.</summary>
public sealed class CitizenFilter : IEndpointFilter
{
    /// <inheritdoc />
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var http = context.HttpContext;
        var result = await http.AuthenticateAsync(IdentityAuthOptions.CitizenScheme).ConfigureAwait(false);
        if (!result.Succeeded || result.Principal is null)
        {
            throw new GdddException(result.Failure is null ? ErrorCodes.AuthRequired : ErrorCodes.AuthTokenInvalid);
        }

        var claims = http.RequestServices.GetRequiredService<IOptions<IdentityAuthOptions>>().Value.CitizenClaims;
        var subject = string.IsNullOrWhiteSpace(claims.VneidSubject) ? null : result.Principal.FindFirstValue(claims.VneidSubject);
        var citizens = http.RequestServices.GetRequiredService<CitizenService>();
        var principal = await citizens.AuthenticateAsync(subject, RequestContext.Meta(http), http.RequestAborted).ConfigureAwait(false);
        http.User = result.Principal;
        http.Items[RequestContext.CitizenKey] = principal;
        return await next(context).ConfigureAwait(false);
    }
}

/// <summary>Gắn bộ lọc xác thực cho endpoint.</summary>
public static class AuthorizationExtensions
{
    /// <summary>Token cán bộ, phiên hợp lệ và (nếu có) mã quyền <paramref name="permissionCode"/>.</summary>
    public static TBuilder RequireOfficer<TBuilder>(this TBuilder builder, string? permissionCode = null)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.AddEndpointFilter(new OfficerFilter(permissionCode));
        return builder;
    }

    /// <summary>Token công dân.</summary>
    public static TBuilder RequireCitizen<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.AddEndpointFilter(new CitizenFilter());
        return builder;
    }
}
