using System.Text;
using Grpc.Core;

namespace Gddd.Errors;

/// <summary>
/// Chuyển lỗi giữa <see cref="GdddException"/> và <see cref="RpcException"/> cho lời gọi gRPC nội bộ
/// (ADR-006). Mã lỗi chương 04 đi trong trailer để bên gọi giữ nguyên mã khi trả tiếp ra HTTP.
/// </summary>
public static class GrpcErrors
{
    /// <summary>Trailer mang mã lỗi docs/04 mục 1.5.</summary>
    public const string CodeKey = "gddd-error-code";

    /// <summary>Trailer mang mã truy vết.</summary>
    public const string RequestIdKey = "gddd-request-id";

    /// <summary>Trailer nhị phân (UTF-8) mang reason nguyên văn của cơ sở dữ liệu.</summary>
    public const string ReasonKey = "gddd-error-reason-bin";

    /// <summary>Dựng <see cref="RpcException"/> từ lỗi nghiệp vụ.</summary>
    public static RpcException ToRpcException(GdddException error, string? requestId)
    {
        ArgumentNullException.ThrowIfNull(error);
        var trailers = new Metadata { { CodeKey, error.Code } };
        if (!string.IsNullOrEmpty(requestId))
        {
            trailers.Add(RequestIdKey, requestId);
        }

        if (error.Reason is not null)
        {
            trailers.Add(ReasonKey, Encoding.UTF8.GetBytes(error.Reason));
        }

        return new RpcException(new Status(error.Definition.GrpcStatus, error.Message), trailers);
    }

    /// <summary>
    /// Đọc lại lỗi nghiệp vụ từ <see cref="RpcException"/>. Lỗi không mang mã chương 04 (lỗi mạng,
    /// hết hạn chờ) ánh xạ theo gRPC status: UNAVAILABLE và DEADLINE_EXCEEDED thành
    /// INTEGRATION_UNAVAILABLE, còn lại INTERNAL_ERROR.
    /// </summary>
    public static GdddException FromRpcException(RpcException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var code = exception.Trailers.GetValue(CodeKey);
        var reasonBytes = exception.Trailers.GetValueBytes(ReasonKey);
        var reason = reasonBytes is null ? null : Encoding.UTF8.GetString(reasonBytes);

        if (code is not null && ErrorCatalog.IsKnown(code))
        {
            var definition = ErrorCatalog.Get(code);
            if (!definition.IsDatabaseConstraint || !string.IsNullOrWhiteSpace(reason))
            {
                return new GdddException(code, exception.Status.Detail, reason: reason, innerException: exception);
            }
        }

        var fallback = exception.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded
            ? ErrorCodes.IntegrationUnavailable
            : ErrorCodes.InternalError;
        return new GdddException(fallback, reason: reason, innerException: exception);
    }
}
