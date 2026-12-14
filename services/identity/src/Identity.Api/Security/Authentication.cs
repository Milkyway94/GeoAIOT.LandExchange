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

    /// <summary>
    /// Giá trị aud bắt buộc có trong access_token (docs/04 mục 2.3): gddd-admin-api ở realm cán bộ, gddd-public-api
    /// ở realm công dân (oidc-audience-mapper trong infra/keycloak/realms). Trống thì service không khởi động.
    /// </summary>
    public string? Audience { get; set; }

    /// <summary>Đòi HTTPS khi lấy metadata. Chỉ tắt ở máy phát triển và trong cụm compose.</summary>
    public bool RequireHttpsMetadata { get; set; } = true;
}

/// <summary>
/// Tên claim định danh VNeID trong token realm công dân (Keycloak môi giới VNeID, D-08), theo bộ ánh xạ của client
/// citizen-portal trong infra/keycloak/realms/citizens-realm.json: access_token mang vneid_subject_id và vneid_level;
/// id_token mang personal_id, full_name, birthdate (không vào access_token để token gửi tới mọi service không chứa
/// dữ liệu nhân thân). Bộ đọc tìm claim ở access_token trước, rồi ở id_token.
/// </summary>
public sealed class CitizenClaimOptions
{
    /// <summary>Claim mang vneid_subject_id (thuộc tính người dùng ánh xạ từ claim sub của VNeID).</summary>
    public string VneidSubject { get; set; } = "vneid_subject_id";

    /// <summary>Claim họ tên.</summary>
    public string FullName { get; set; } = "full_name";

    /// <summary>Claim số định danh cá nhân.</summary>
    public string NationalId { get; set; } = "personal_id";

    /// <summary>Claim ngày sinh (yyyy-MM-dd).</summary>
    public string DateOfBirth { get; set; } = "birthdate";

    /// <summary>
    /// Claim mã phường, xã nơi thường trú. CẦN CHỐT: T2.2c-RESIDENCE-CLAIM — realm citizens chỉ có permanent_address
    /// (chuỗi địa chỉ), không có mã đơn vị hành chính; để trống thì citizen.residence_admin_unit_code để trống, không
    /// tự suy mã từ chuỗi địa chỉ.
    /// </summary>
    public string ResidenceAdminUnitCode { get; set; } = string.Empty;

    /// <summary>Claim mức định danh (level_1, level_2), ánh xạ từ identity_level của VNeID.</summary>
    public string IdentityLevel { get; set; } = "vneid_level";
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

    /// <summary>
    /// aud của id_token realm công dân: client_id của client đổi mã (citizen-portal, infra/keycloak/realms). id_token
    /// chỉ đọc ở bước callback, sau khi chính identity-service đổi mã.
    /// </summary>
    public string CitizenIdTokenAudience { get; set; } = "citizen-portal";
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
        await SignInAsync(http, result, permissionCode).ConfigureAwait(false);
        return await next(context).ConfigureAwait(false);
    }

    /// <summary>
    /// Chặng 1 và 2 với kết quả xác thực scheme cán bộ đã có (iss, aud, chữ ký, thời hạn do JwtBearer kiểm); gắn
    /// <see cref="OfficerPrincipal"/> vào yêu cầu.
    /// </summary>
    public static async Task<OfficerPrincipal> SignInAsync(HttpContext http, AuthenticateResult result, string? permissionCode)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(result);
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
        return principal;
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
        await SignInAsync(http, result).ConfigureAwait(false);
        return await next(context).ConfigureAwait(false);
    }

    /// <summary>
    /// Công dân của token realm công dân (đã kiểm iss, aud gddd-public-api, chữ ký, thời hạn), tra theo claim
    /// vneid_subject_id (ánh xạ thuộc tính người dùng của realm citizens); gắn <see cref="CitizenPrincipal"/>.
    /// </summary>
    public static async Task<CitizenPrincipal> SignInAsync(HttpContext http, AuthenticateResult result)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(result);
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
        return principal;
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
