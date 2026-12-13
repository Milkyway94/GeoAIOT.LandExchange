using Gddd.Errors;
using Gddd.Time;
using LandParcel.Application;
using Microsoft.AspNetCore.Diagnostics;

namespace LandParcel.Api;

/// <summary>
/// Trả 403 AUTH_SIGNATURE_INVALID (docs/04 mục 1.5, task T2.C3) cho <see cref="SignatureInvalidException"/>,
/// đúng vỏ lỗi chuẩn của Gddd.Errors. Chỉ cần khi Gddd.Errors chưa có mã này: có rồi thì
/// <see cref="SignatureErrors.Invalid"/> ném <see cref="GdddException"/> và bộ xử lý chung của thư viện trả lời.
/// Đăng ký TRƯỚC <c>AddGdddErrors</c> để chạy trước bộ xử lý chung.
/// </summary>
internal sealed class SignatureInvalidExceptionHandler(TimeProvider timeProvider) : IExceptionHandler
{
    private const int Forbidden = 403;

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not SignatureInvalidException invalid)
        {
            return false;
        }

        var response = new ErrorResponse(new ErrorBody
        {
            Code = SignatureErrors.AuthSignatureInvalid,
            Message = SignatureErrors.DefaultMessage,
            Details = [new ErrorDetail("signature", string.IsNullOrWhiteSpace(invalid.Reason) ? "invalid" : invalid.Reason)],
            RequestId = httpContext.TraceIdentifier,
            OccurredAt = VietnamTime.ToDisplayRfc3339(timeProvider.GetUtcNow()),
            DocUrl = ErrorResponses.DocUrlPrefix + SignatureErrors.AuthSignatureInvalid,
        });
        httpContext.Response.StatusCode = Forbidden;
        await httpContext.Response.WriteAsJsonAsync(response, ErrorJsonContext.Default.ErrorResponse, cancellationToken: cancellationToken);
        return true;
    }
}
