using Gddd.Errors;
using LandParcel.Application.Commands;
using Microsoft.Extensions.Logging;

namespace LandParcel.Infrastructure.Integration;

/// <summary>
/// Chưa có kênh ghi hàng chờ đối chiếu của integration-gateway: hợp đồng (contracts/proto
/// gddd.integrationgateway.v1.IlisService, contracts/events/catalog.yaml) chưa có RPC hay sự kiện nào để
/// land-parcel-service xếp một mục e_cert_not_found, và svc_land_parcel chỉ có quyền SELECT trên
/// sync_error_queue. Báo trong mục "Cần sửa hợp đồng" của task T2.7c; tới khi có kênh, đường dẫn trả
/// INTERNAL_ERROR (lỗi cấu hình hệ thống, không phải lỗi hệ thống ngoài) và không ghi gì.
/// </summary>
public sealed partial class UnavailableReconcileRequestSink(ILogger<UnavailableReconcileRequestSink> logger) : IReconcileRequestSink
{
    /// <inheritdoc />
    public Task<ReconcileQueueResult> EnqueueAsync(
        Guid requestId, Guid citizenId, ReconcileRequestInput input, string payloadSha256, CancellationToken cancellationToken)
    {
        LogUnavailable(logger, requestId);
        throw new GdddException(ErrorCodes.InternalError, "Chưa tiếp nhận được yêu cầu đối chiếu. Vui lòng thử lại sau.");
    }

    [LoggerMessage(Level = LogLevel.Error,
        Message = "Không có kênh ghi hàng chờ đối chiếu của integration-gateway; yêu cầu {RequestId} không được xếp (Cần sửa hợp đồng, T2.7c)")]
    private static partial void LogUnavailable(ILogger logger, Guid requestId);
}
