using Gddd.Time;

namespace Gddd.Errors;

/// <summary>
/// Lỗi nghiệp vụ mang một mã của docs/04 mục 1.5. Tầng API đổi thành <see cref="ErrorResponse"/>
/// (HTTP) hoặc <see cref="Grpc.Core.RpcException"/> (gRPC).
/// </summary>
public sealed class GdddException : Exception
{
    /// <summary>Tạo lỗi với một mã thuộc bảng mục 1.5.</summary>
    /// <param name="code">Mã lỗi.</param>
    /// <param name="message">Câu hiển thị; bỏ trống thì dùng câu mặc định của mã.</param>
    /// <param name="details">Lỗi theo trường.</param>
    /// <param name="reason">Nguyên văn lý do của cơ sở dữ liệu; bắt buộc với nhóm ràng buộc cơ sở dữ liệu.</param>
    /// <param name="innerException">Lỗi gốc.</param>
    public GdddException(
        string code,
        string? message = null,
        IReadOnlyList<ErrorDetail>? details = null,
        string? reason = null,
        Exception? innerException = null)
        : base(message ?? ErrorCatalog.Get(code).DefaultMessage, innerException)
    {
        Definition = ErrorCatalog.Get(code);
        if (Definition.IsDatabaseConstraint && string.IsNullOrWhiteSpace(reason))
        {
            // QT-ER1: chín mã nhóm ràng buộc cơ sở dữ liệu bắt buộc có reason nguyên văn.
            throw new ArgumentException($"Mã {code} bắt buộc có reason nguyên văn từ cơ sở dữ liệu (QT-ER1).", nameof(reason));
        }

        Details = details;
        Reason = reason;
    }

    /// <summary>Không dùng; luôn cần mã lỗi.</summary>
    public GdddException() : this(ErrorCodes.InternalError)
    {
    }

    /// <summary>
    /// Lỗi với một mã và lỗi gốc. Tham số đầu là <b>mã lỗi</b>, không phải câu hiển thị: lời gọi
    /// <c>new GdddException(ErrorCodes.ConflictDuplicate, innerException: ex)</c> rơi vào hàm dựng này (C# chọn hàm
    /// ít tham số hơn), nên trước T2.12 nó ra INTERNAL_ERROR với câu hiển thị là chuỗi mã.
    /// </summary>
    /// <param name="code">Mã lỗi thuộc bảng mục 1.5.</param>
    /// <param name="innerException">Lỗi gốc.</param>
#pragma warning disable CA1032 // Chữ ký chuẩn (string, Exception) giữ nguyên; tham số đầu là mã lỗi.
    public GdddException(string code, Exception innerException)
        : this(code, message: null, details: null, reason: null, innerException: innerException)
#pragma warning restore CA1032
    {
    }

    /// <summary>Định nghĩa của mã.</summary>
    public ErrorDefinition Definition { get; }

    /// <summary>Mã lỗi.</summary>
    public string Code => Definition.Code;

    /// <summary>Lỗi theo trường.</summary>
    public IReadOnlyList<ErrorDetail>? Details { get; }

    /// <summary>Nguyên văn lý do của cơ sở dữ liệu.</summary>
    public string? Reason { get; }

    /// <summary>Dựng thân phản hồi lỗi chuẩn.</summary>
    public ErrorResponse ToResponse(string requestId, DateTimeOffset occurredAt) =>
        ErrorResponses.Create(Code, requestId, occurredAt, Message, Details, Reason);
}

/// <summary>Dựng <see cref="ErrorResponse"/>.</summary>
public static class ErrorResponses
{
    /// <summary>Tiền tố đường dẫn mô tả mã lỗi (docs/04 mục 1.4, trường doc_url).</summary>
    public const string DocUrlPrefix = "/api/v1/errors/";

    /// <summary>Dựng phản hồi lỗi cho một mã thuộc bảng mục 1.5.</summary>
    public static ErrorResponse Create(
        string code,
        string requestId,
        DateTimeOffset occurredAt,
        string? message = null,
        IReadOnlyList<ErrorDetail>? details = null,
        string? reason = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        var definition = ErrorCatalog.Get(code);
        if (definition.IsDatabaseConstraint && string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException($"Mã {code} bắt buộc có reason nguyên văn từ cơ sở dữ liệu (QT-ER1).", nameof(reason));
        }

        return new ErrorResponse(new ErrorBody
        {
            Code = definition.Code,
            Message = message ?? definition.DefaultMessage,
            Details = details is { Count: > 0 } ? details : null,
            RequestId = requestId,
            OccurredAt = VietnamTime.ToDisplayRfc3339(occurredAt),
            DocUrl = DocUrlPrefix + definition.Code,
            Reason = reason,
        });
    }
}
