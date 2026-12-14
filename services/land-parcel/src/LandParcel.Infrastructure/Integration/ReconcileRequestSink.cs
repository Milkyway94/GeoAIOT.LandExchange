using Gddd.Errors;
using Gddd.Integrationgateway.V1;
using Gddd.Landparcel.V1;
using Google.Protobuf;
using Grpc.Core;
using LandParcel.Application.Commands;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LandParcel.Infrastructure.Integration;

/// <summary>
/// Xếp yêu cầu đối chiếu Giấy chứng nhận của công dân qua <c>gddd.integrationgateway.v1.IlisService/QueueReconcileRequest</c>
/// (docs/04 QT-P5, task T2.C5): integration-gateway là bên duy nhất ghi sync_error_queue. Chỉ trả kết quả khi gateway
/// xác nhận đã vào hàng đợi (phản hồi đủ request_id khớp và trạng thái hợp lệ).
/// <list type="bullet">
/// <item><c>ALREADY_EXISTS</c> (cùng request_id khác băm hoặc khác công dân): 409 IDEMPOTENCY_KEY_REUSED.</item>
/// <item><c>INVALID_ARGUMENT</c>: lỗi theo ErrorInfo của gateway (VALIDATION_FAILED).</item>
/// <item>Mọi lỗi khác (không phản hồi, hết hạn chờ, không ghi được CSDL) và phản hồi không xác nhận được: 502
/// INTEGRATION_UNAVAILABLE, công dân gửi lại cùng Idempotency-Key.</item>
/// </list>
/// Nội dung công dân khai là dữ liệu cá nhân: không ghi vào log kỹ thuật.
/// </summary>
public sealed partial class GrpcReconcileRequestSink(
    IlisService.IlisServiceClient client,
    IOptions<IntegrationGatewayOptions> options,
    ILogger<GrpcReconcileRequestSink> logger) : IReconcileRequestSink
{
    private const int Sha256Length = 32;

    /// <inheritdoc />
    public async Task<ReconcileQueueResult> EnqueueAsync(
        Guid requestId, Guid citizenId, ReconcileRequestInput input, byte[] payloadSha256, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(payloadSha256);
        if (payloadSha256.Length != Sha256Length)
        {
            throw new ArgumentException("payload_sha256 phải đúng 32 byte.", nameof(payloadSha256));
        }

        QueueReconcileRequestResponse response;
        try
        {
            response = await client.QueueReconcileRequestAsync(
                BuildRequest(requestId, citizenId, input, payloadSha256),
                deadline: DateTime.UtcNow.Add(options.Value.CallTimeout),
                cancellationToken: cancellationToken);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.AlreadyExists)
        {
            throw new GdddException(ErrorCodes.IdempotencyKeyReused, innerException: ex);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.InvalidArgument)
        {
            throw GrpcErrors.FromRpcException(ex);
        }
        catch (RpcException ex) when (ex.StatusCode != StatusCode.Cancelled)
        {
            LogUnavailable(logger, requestId, ex.StatusCode);
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Chưa tiếp nhận được yêu cầu đối chiếu. Vui lòng thử lại sau.", innerException: ex);
        }

        var status = StatusText(response.Status);
        if (status is null || !Guid.TryParse(response.RequestId, out var echoed) || echoed != requestId)
        {
            // Gateway trả phản hồi không xác nhận được mục đã vào hàng đợi: không trả 200 (QT-P5).
            LogUnconfirmed(logger, requestId);
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Chưa tiếp nhận được yêu cầu đối chiếu. Vui lòng thử lại sau.");
        }

        return new ReconcileQueueResult(status, Replayed: !response.Created);
    }

    /// <summary>Thông điệp gửi đi; trường tuỳ chọn công dân không khai thì vắng mặt.</summary>
    public static QueueReconcileRequestRequest BuildRequest(Guid requestId, Guid citizenId, ReconcileRequestInput input, byte[] payloadSha256)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(payloadSha256);
        var request = new QueueReconcileRequestRequest
        {
            RequestId = requestId.ToString("D"),
            CitizenId = citizenId.ToString("D"),
            PayloadSha256 = ByteString.CopyFrom(payloadSha256),
            CertificateNo = input.CertificateNo,
        };
        if (input.MapSheetNo is { } mapSheetNo)
        {
            request.MapSheetNo = mapSheetNo;
        }

        if (input.ParcelNo is { } parcelNo)
        {
            request.ParcelNo = parcelNo;
        }

        if (input.AdminUnitCode is { } adminUnitCode)
        {
            request.AdminUnitCode = adminUnitCode;
        }

        if (input.Note is { } note)
        {
            request.Note = note;
        }

        return request;
    }

    /// <summary>Giá trị sync_error_status (db/land_parcel) của enum proto; UNSPECIFIED hay giá trị lạ thì null.</summary>
    public static string? StatusText(SyncErrorStatus status) => status switch
    {
        SyncErrorStatus.Open => "open",
        SyncErrorStatus.Investigating => "investigating",
        SyncErrorStatus.Resolved => "resolved",
        SyncErrorStatus.Ignored => "ignored",
        _ => null,
    };

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "integration-gateway không nhận yêu cầu đối chiếu {RequestId} (gRPC {StatusCode})")]
    private static partial void LogUnavailable(ILogger logger, Guid requestId, StatusCode statusCode);

    [LoggerMessage(Level = LogLevel.Error,
        Message = "integration-gateway trả phản hồi không xác nhận được yêu cầu đối chiếu {RequestId} (request_id lệch hoặc trạng thái không hợp lệ)")]
    private static partial void LogUnconfirmed(ILogger logger, Guid requestId);
}
