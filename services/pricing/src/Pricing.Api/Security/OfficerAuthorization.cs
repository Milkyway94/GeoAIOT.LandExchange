using System.Security.Claims;
using Gddd.Errors;
using Gddd.Pricing.Application;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace Gddd.Pricing.Api.Security;

/// <summary>Cấu hình xác thực cán bộ (mục <c>Gddd:Auth</c>).</summary>
public sealed class OfficerAuthOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Gddd:Auth";

    /// <summary>Địa chỉ realm cán bộ của Keycloak (bên phát hành, JWKS lấy từ đây).</summary>
    public string? Authority { get; set; }

    /// <summary>
    /// Giá trị aud bắt buộc (docs/04 mục 2.3, KC-01): hai realm chung một Keycloak, client khác trong cùng realm
    /// cũng xin được token đúng iss. Trống thì service không khởi động. Mặc định gddd-admin-api là đề xuất của tài liệu.
    /// </summary>
    public string? Audience { get; set; } = "gddd-admin-api";

    /// <summary>Đòi HTTPS khi lấy metadata. Chỉ tắt ở máy phát triển.</summary>
    public bool RequireHttpsMetadata { get; set; } = true;

    /// <summary>Claim tra cán bộ ở identity-service: sub bằng officer.external_id (docs/04 mục 2.3, CC-106).</summary>
    public string SubjectClaim { get; set; } = "sub";

    /// <summary>Claim mã phiên Keycloak gửi kèm khi tra cán bộ để kiểm phiên (QT-SS7).</summary>
    public string SessionClaim { get; set; } = "sid";

    /// <summary>
    /// Tuỳ chọn (CC-106): claim mang identity.officer.id. Trống thì không đọc. Có cấu hình và token mang claim thì giá
    /// trị phải trùng mã identity-service trả về, lệch thì 401. CẦN CHỐT: T1.6-TOKEN-ID-CLAIM.
    /// </summary>
    public string? OfficerIdClaim { get; set; }
}

/// <summary>Mã quyền dùng ở pricing-service (bảng identity.permission, docs/06 mục 2.5).</summary>
public static class PricingPermissions
{
    /// <summary>
    /// Nhập bảng giá đất kỳ mới. Đọc danh sách kỳ và hệ số K ở cổng quản trị cũng dùng mã này — docs/06
    /// không có mã đọc riêng cho bảng giá (đề xuất của service).
    /// </summary>
    public const string ConfigLandPrice = "config.land_price";
}

/// <summary>
/// Chặng 1 và 2 của docs/06 mục 7.1 trong service: token realm cán bộ hợp lệ (kiểm lại sau gateway, KC-01),
/// rồi mã quyền đọc từ identity-service ở mỗi yêu cầu (AC-005), không đọc từ token. Không trông vào gateway.
/// </summary>
public sealed class OfficerPermissionFilter(string permissionCode) : IEndpointFilter
{
    /// <summary>Khoá lưu <see cref="OfficerAccess"/> trong HttpContext.Items.</summary>
    public const string AccessItemKey = "gddd.officer_access";

    /// <summary>Khoá lưu họ tên cán bộ (nhãn actor_label, QT-AA1) trong HttpContext.Items.</summary>
    public const string NameItemKey = "gddd.officer_full_name";

    /// <inheritdoc />
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var http = context.HttpContext;
        var result = await http.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme).ConfigureAwait(false);
        if (!result.Succeeded || result.Principal is null)
        {
            throw new GdddException(result.Failure is null ? ErrorCodes.AuthRequired : ErrorCodes.AuthTokenInvalid);
        }

        var options = http.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<OfficerAuthOptions>>().Value;
        var principal = result.Principal;
        var subject = ReadClaim(principal, options.SubjectClaim) ?? throw new GdddException(ErrorCodes.AuthTokenInvalid);
        var sid = ReadClaim(principal, options.SessionClaim);

        var provider = http.RequestServices.GetRequiredService<IOfficerAccessProvider>();
        var lookup = await provider.GetByExternalIdAsync(subject, sid, http.RequestAborted).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.AuthRequired);

        // Có sid thì phiên phải còn hiệu lực (thu hồi, đăng xuất, quá hạn, của cán bộ khác: 401; QT-A19, QT-SS7).
        if (sid is not null && lookup.SessionActive != true)
        {
            throw new GdddException(ErrorCodes.AuthRequired);
        }

        var access = lookup.Access;
        EnsureOfficerIdClaimMatches(principal, options, access.OfficerId);
        if (!access.Has(permissionCode))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }

        http.User = principal;
        http.Items[AccessItemKey] = access;
        http.Items[NameItemKey] = await provider.GetOfficerNameAsync(access.OfficerId, http.RequestAborted).ConfigureAwait(false);
        return await next(context).ConfigureAwait(false);
    }

    /// <summary>Người thực hiện của yêu cầu hiện hành, cho nhật ký kiểm toán.</summary>
    public static ActorContext Actor(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        var access = http.Items[AccessItemKey] as OfficerAccess
            ?? throw new InvalidOperationException("Endpoint chưa gắn OfficerPermissionFilter.");
        var role = access.RoleCodes.Count == 0 ? null : access.RoleCodes[0];
        return new ActorContext(
            access.OfficerId,
            role,
            http.TraceIdentifier,
            http.Connection.RemoteIpAddress,
            http.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null,
            http.User.FindFirstValue(http.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<OfficerAuthOptions>>().Value.SessionClaim),
            http.Items[NameItemKey] as string);
    }

    private static void EnsureOfficerIdClaimMatches(ClaimsPrincipal principal, OfficerAuthOptions options, Guid resolvedId)
    {
        if (string.IsNullOrWhiteSpace(options.OfficerIdClaim) || ReadClaim(principal, options.OfficerIdClaim) is not { } value)
        {
            return;
        }

        if (!Guid.TryParse(value, out var claimed) || claimed != resolvedId)
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid);
        }
    }

    private static string? ReadClaim(ClaimsPrincipal principal, string claim) =>
        principal.FindFirst(claim)?.Value is { Length: > 0 } value ? value : null;
}

/// <summary>Gắn kiểm quyền cán bộ cho một endpoint.</summary>
public static class OfficerAuthorizationExtensions
{
    /// <summary>Yêu cầu token cán bộ và mã quyền <paramref name="permissionCode"/>.</summary>
    public static TBuilder RequireOfficerPermission<TBuilder>(this TBuilder builder, string permissionCode)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.AddEndpointFilter(new OfficerPermissionFilter(permissionCode));
        return builder;
    }
}
