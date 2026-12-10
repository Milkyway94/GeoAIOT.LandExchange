using System.Text.Json;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Google.Rpc;
using Grpc.Core;
using RpcStatus = Google.Rpc.Status;
using Status = Grpc.Core.Status;

namespace Gddd.Errors;

/// <summary>
/// Chuyển lỗi giữa <see cref="GdddException"/> và <see cref="RpcException"/> cho lời gọi gRPC nội bộ
/// (ADR-006) theo hợp đồng contracts/proto/LOI.md (đề xuất của tài liệu, task T1.C3), cùng cách với
/// libs/go <c>apperr</c>:
/// <list type="bullet">
/// <item>gRPC status theo bảng mã (<see cref="ErrorDefinition.GrpcStatus"/>, LOI.md mục 3), message là câu
/// mặc định của mã (QT-ER2).</item>
/// <item>Chi tiết chuẩn <c>google.rpc.Status</c> trong trailer <c>grpc-status-details-bin</c>, gồm
/// <c>google.rpc.ErrorInfo</c> (reason = mã chương 04, domain = <see cref="Domain"/>, metadata
/// <see cref="DbReasonMetadataKey"/> = reason nguyên văn của cơ sở dữ liệu, QT-ER1) và, khi có lỗi theo
/// trường, <c>google.rpc.BadRequest</c> (field = trường, description = mã vấn đề).</item>
/// <item>Mã truy vết không đi trong lỗi (LOI.md mục 1): truy vết xuyên service bằng ngữ cảnh
/// OpenTelemetry trong metadata gRPC.</item>
/// </list>
/// </summary>
public static class GrpcErrors
{
    /// <summary>ErrorInfo.domain của sàn (cùng giá trị <c>apperr.ErrorDomain</c> bên Go).</summary>
    public const string Domain = "gddd-cantho";

    /// <summary>Khoá ErrorInfo.metadata mang reason nguyên văn của cơ sở dữ liệu.</summary>
    public const string DbReasonMetadataKey = "db_reason";

    /// <summary>Trailer chuẩn của gRPC mang <c>google.rpc.Status</c> đã tuần tự hoá.</summary>
    public const string StatusDetailsKey = "grpc-status-details-bin";

    /// <summary>Dựng <see cref="RpcException"/> từ lỗi nghiệp vụ.</summary>
    public static RpcException ToRpcException(GdddException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        var definition = error.Definition;
        var info = new ErrorInfo { Reason = definition.Code, Domain = Domain };
        if (!string.IsNullOrEmpty(error.Reason))
        {
            info.Metadata.Add(DbReasonMetadataKey, error.Reason);
        }

        var rpcStatus = new RpcStatus { Code = (int)definition.GrpcStatus, Message = definition.DefaultMessage };
        rpcStatus.Details.Add(Any.Pack(info));
        if (error.Details is { Count: > 0 } details)
        {
            var badRequest = new BadRequest();
            foreach (var detail in details)
            {
                badRequest.FieldViolations.Add(new BadRequest.Types.FieldViolation { Field = detail.Field, Description = detail.Issue });
            }

            rpcStatus.Details.Add(Any.Pack(badRequest));
        }

        var trailers = new Metadata { { StatusDetailsKey, rpcStatus.ToByteArray() } };
        return new RpcException(new Status(definition.GrpcStatus, definition.DefaultMessage), trailers);
    }

    /// <summary>
    /// Đọc lại lỗi nghiệp vụ từ <see cref="RpcException"/>. Status mang ErrorInfo của sàn giữ nguyên mã
    /// (mã lạ thành INTERNAL_ERROR; mã nhóm ràng buộc cơ sở dữ liệu thiếu reason thành INTERNAL_ERROR theo
    /// QT-ER1, LOI.md mục 2). Status khác ánh xạ theo <see cref="ErrorCatalog.FromGrpcStatus"/> (LOI.md mục 4).
    /// </summary>
    public static GdddException FromRpcException(RpcException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var rpcStatus = ReadStatus(exception);
        var info = rpcStatus?.Details
            .Where(a => a.Is(ErrorInfo.Descriptor))
            .Select(a => a.Unpack<ErrorInfo>())
            .FirstOrDefault(i => i.Domain == Domain);
        if (info is null)
        {
            return new GdddException(ErrorCatalog.FromGrpcStatus(exception.StatusCode), details: null, innerException: exception);
        }

        var reason = info.Metadata.TryGetValue(DbReasonMetadataKey, out var r) && !string.IsNullOrEmpty(r) ? r : null;
        var code = ErrorCatalog.IsKnown(info.Reason) ? info.Reason : ErrorCodes.InternalError;
        if (ErrorCatalog.Get(code).IsDatabaseConstraint && reason is null)
        {
            code = ErrorCodes.InternalError;
        }

        return new GdddException(code, details: FieldDetails(rpcStatus!), reason: reason, innerException: exception);
    }

    private static RpcStatus? ReadStatus(RpcException exception)
    {
        var bytes = exception.Trailers.GetValueBytes(StatusDetailsKey);
        if (bytes is null)
        {
            return null;
        }

        try
        {
            return RpcStatus.Parser.ParseFrom(bytes);
        }
        catch (InvalidProtocolBufferException)
        {
            return null;
        }
    }

    private static List<ErrorDetail>? FieldDetails(RpcStatus rpcStatus)
    {
        var list = rpcStatus.Details
            .Where(a => a.Is(BadRequest.Descriptor))
            .SelectMany(a => a.Unpack<BadRequest>().FieldViolations)
            .Select(v => new ErrorDetail(v.Field, v.Description, (JsonElement?)null))
            .ToList();
        return list.Count > 0 ? list : null;
    }
}
