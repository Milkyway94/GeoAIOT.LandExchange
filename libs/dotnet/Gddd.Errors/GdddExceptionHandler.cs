using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Gddd.Errors;

/// <summary>
/// Đổi mọi ngoại lệ chưa bắt thành phản hồi lỗi chuẩn docs/04 mục 1.4. Mã truy vết lấy từ
/// <see cref="HttpContext.TraceIdentifier"/> (Gddd.Observability gán bằng X-Request-Id).
/// Ngoại lệ lạ trả INTERNAL_ERROR, không lộ dấu vết kỹ thuật ra phản hồi.
/// </summary>
public sealed partial class GdddExceptionHandler(ILogger<GdddExceptionHandler> logger, TimeProvider timeProvider) : IExceptionHandler
{
    /// <inheritdoc />
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var requestId = httpContext.TraceIdentifier;
        var now = timeProvider.GetUtcNow();

        ErrorResponse response;
        int status;
        // Lỗi quyền của lớp 2 ở cơ sở dữ liệu (42501) không lộ ra 500 (docs/06 mục 3.3); lỗi ràng buộc và tuần
        // tự hoá (23000, 23503, 23505, 23514, 40001) đổi sang mã của danh mục (QT-ER3).
        if (exception is not GdddException
            && (DatabaseErrors.TryTranslate(exception, out var translated)
                || DatabaseConstraintErrors.TryTranslate(exception, out translated)))
        {
            exception = translated;
        }

        if (exception is GdddException known)
        {
            response = known.ToResponse(requestId, now);
            status = known.Definition.HttpStatus;
            if (known.Definition.IsDatabaseConstraint)
            {
                // QT-ER4: ghi nhật ký kỹ thuật kèm request_id và reason; không ghi audit_log.
                LogDatabaseConstraint(logger, known.Code, requestId, known.Reason);
            }
            else if (known.Code == ErrorCodes.InternalError)
            {
                LogUnhandled(logger, known.InnerException ?? known, requestId);
            }
        }
        else
        {
            response = ErrorResponses.Create(ErrorCodes.InternalError, requestId, now);
            status = 500;
            LogUnhandled(logger, exception, requestId);
        }

        httpContext.Response.StatusCode = status;
        await httpContext.Response.WriteAsJsonAsync(response, ErrorJsonContext.Default.ErrorResponse, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cơ sở dữ liệu chặn thao tác: {ErrorCode}, request_id {RequestId}, reason {Reason}")]
    private static partial void LogDatabaseConstraint(ILogger logger, string errorCode, string requestId, string? reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Lỗi không lường trước, request_id {RequestId}")]
    private static partial void LogUnhandled(ILogger logger, Exception exception, string requestId);
}

/// <summary>Đăng ký bộ xử lý lỗi.</summary>
public static class GdddErrorsServiceCollectionExtensions
{
    /// <summary>Đăng ký <see cref="GdddExceptionHandler"/>; ứng dụng gọi thêm <c>app.UseExceptionHandler()</c>.</summary>
    public static IServiceCollection AddGdddErrors(this IServiceCollection services)
    {
        services.AddExceptionHandler<GdddExceptionHandler>();
        services.AddProblemDetails();
        services.TryAddSingleton(TimeProvider.System);
        return services;
    }
}
