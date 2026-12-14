using System.Security.Cryptography.X509Certificates;
using Grpc.Core;

namespace Identity.Api.Grpc;

/// <summary>Tên tài khoản dịch vụ của bên gọi gRPC nội bộ; null khi không xác định được.</summary>
public interface IGrpcCallerResolver
{
    /// <summary>Tên bên gọi (ví dụ document-service) hoặc null.</summary>
    string? Resolve(ServerCallContext context);
}

/// <summary>
/// Bên gọi theo chứng thư máy khách mTLS: tên chung (CN) của chủ thể. Kết nối không có chứng thư máy khách thì null.
/// CẦN CHỐT: CC-106 (T0.5-INTERNAL-AUTH) — mTLS hay token tài khoản dịch vụ chưa chốt.
/// </summary>
public sealed class ClientCertificateCallerResolver : IGrpcCallerResolver
{
    /// <inheritdoc />
    public string? Resolve(ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var certificate = context.GetHttpContext().Connection.ClientCertificate;
        if (certificate is null)
        {
            return null;
        }

        var name = certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
        return string.IsNullOrWhiteSpace(name) ? string.Empty : name;
    }
}
