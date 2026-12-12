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

    /// <summary>Giá trị aud phải có trong token.</summary>
    public string? Audience { get; set; }

    /// <summary>Đòi HTTPS khi lấy metadata. Chỉ tắt ở máy phát triển.</summary>
    public bool RequireHttpsMetadata { get; set; } = true;

    /// <summary>
    /// Claim mang identity.officer.id. CẦN CHỐT: CC-106 — token realm cán bộ mang <c>sub</c> =
    /// officer.external_id (docs/06 AC-063), còn AccessService.GetOfficerAccessContext nhận officer.id và
    /// chưa có RPC tra theo external_id (báo cáo T1.8 mục "Cần sửa hợp đồng"). Không có giá trị mặc định;
    /// thiếu cấu hình thì mọi yêu cầu quản trị bị từ chối.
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
        var claim = string.IsNullOrWhiteSpace(options.OfficerIdClaim) ? null : result.Principal.FindFirst(options.OfficerIdClaim)?.Value;
        if (!Guid.TryParse(claim, out var officerId))
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid);
        }

        var provider = http.RequestServices.GetRequiredService<IOfficerAccessProvider>();
        var access = await provider.GetAsync(officerId, http.RequestAborted).ConfigureAwait(false);
        if (access is null || !access.Has(permissionCode))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }

        http.User = result.Principal;
        http.Items[AccessItemKey] = access;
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
            http.User.FindFirstValue("sid"));
    }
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
