using Gddd.Document.Application;
using Gddd.Document.Domain;
using Microsoft.Extensions.Logging;

namespace Gddd.Document.Infrastructure.Persistence;

/// <summary>
/// Ghi document.officer_signature_verification qua <see cref="DocumentDbContext"/> (V004). Phiên CSDL mang ngữ
/// cảnh người gọi hiện hành (interceptor của ScopedDbContext): gRPC nội bộ là <c>system</c>, khớp p_osv_insert.
/// Bảng bất biến: chỉ thêm, không sửa, không xoá.
/// </summary>
public sealed partial class SignatureVerificationLog(DocumentDbContext db, ILogger<SignatureVerificationLog> logger) : ISignatureVerificationLog
{
    /// <inheritdoc />
    public async Task RecordAsync(OfficerSignatureVerification verification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(verification);
        db.OfficerSignatureVerifications.Add(verification);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Không ghi chuỗi JCS hay mã đối tượng vào nhật ký (có thể chứa dữ liệu cá nhân).
            LogRecordFailed(logger, ex, verification.SignatureId);
            db.Entry(verification).State = Microsoft.EntityFrameworkCore.EntityState.Detached;
            throw;
        }
    }

    [LoggerMessage(EventId = 5301, Level = LogLevel.Error, Message = "Không ghi được lần kiểm chữ ký {SignatureId} vào officer_signature_verification.")]
    private static partial void LogRecordFailed(ILogger logger, Exception exception, string signatureId);
}
