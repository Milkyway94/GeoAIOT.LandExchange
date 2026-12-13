using Gddd.Errors;
using Identity.Domain;

namespace Identity.Application;

/// <summary>
/// Danh tính người ký của một công dân (AccessService.GetCitizenSignerIdentity, task T2.C11; docs/04 mục 3.6a QT-SR3,
/// QT-SIG6). Số định danh dạng rõ giải mã từ citizen.national_id_enc: không ghi nhật ký, không đưa vào chi tiết lỗi,
/// <see cref="ToString"/> không in ra.
/// </summary>
public sealed record CitizenSignerIdentity(Guid CitizenId, string NationalId, string FullName, AccountStatus AccountStatus)
{
    /// <summary>Không in số định danh, họ tên (PII, docs/09 mục 9.4).</summary>
    public override string ToString() => $"CitizenSignerIdentity {{ CitizenId = {CitizenId:D}, AccountStatus = {AccountStatus} }}";
}

/// <summary>
/// Bên gọi được phép của các RPC nội bộ trả dữ liệu cá nhân dạng rõ. Tên bên gọi lấy từ chứng thư máy khách mTLS
/// (tên chung CN của chủ thể) khi kết nối có chứng thư.
/// CẦN CHỐT: CC-106 (T0.5-INTERNAL-AUTH) — chưa chốt mTLS hay token tài khoản dịch vụ, cổng gRPC hiện chưa bật TLS nên
/// thường không có chứng thư máy khách. Không xác định được bên gọi thì cho qua như các RPC nội bộ khác (cổng gRPC chỉ
/// mở trong mạng cụm); xác định được mà không đúng bên được phép thì PERMISSION_DENIED.
/// </summary>
public static class InternalCallerPolicy
{
    /// <summary>Tài khoản dịch vụ duy nhất được gọi GetCitizenSignerIdentity (proto, docs/09).</summary>
    public const string DocumentService = "document-service";

    /// <summary>Kiểm bên gọi GetCitizenSignerIdentity; sai bên gọi: PERMISSION_DENIED.</summary>
    public static void EnsureSignerIdentityCaller(string? callerService)
    {
        if (callerService is null)
        {
            // CẦN CHỐT: CC-106 — chưa có cơ chế định danh bên gọi gRPC nội bộ.
            return;
        }

        if (!string.Equals(callerService, DocumentService, StringComparison.Ordinal))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }
    }
}
