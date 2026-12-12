using Gddd.Errors;

namespace Gddd.Document.Application.Queries;

/// <summary>Kiểm chữ ký số cá nhân của cán bộ (gRPC VerifySignature, QT-R7).</summary>
/// <param name="SignatureId">Mã chữ ký của luồng ký từ xa.</param>
/// <param name="CertificateSerial">Số sê-ri chứng thư bên gọi khai.</param>
/// <param name="OfficerId">Cán bộ theo token của bên gọi.</param>
/// <param name="SignedDigest">SHA-256 của nội dung đã ký, 32 byte.</param>
public sealed record VerifyOfficerSignatureQuery(string? SignatureId, string? CertificateSerial, Guid OfficerId, byte[] SignedDigest);

/// <summary>Kiểm đầu vào rồi giao cho <see cref="IOfficerSignatureVerifier"/>.</summary>
public sealed class VerifyOfficerSignatureHandler(IOfficerSignatureVerifier verifier)
{
    /// <summary>Độ dài tối đa của signature_id, certificate_serial.</summary>
    public const int MaxReferenceLength = 200;

    /// <summary>Chạy truy vấn.</summary>
    public Task<OfficerSignatureCheck> HandleAsync(VerifyOfficerSignatureQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var details = new List<ErrorDetail>();
        if (string.IsNullOrWhiteSpace(query.SignatureId) || query.SignatureId.Length > MaxReferenceLength)
        {
            details.Add(new ErrorDetail("signature_id", "required"));
        }

        if (string.IsNullOrWhiteSpace(query.CertificateSerial) || query.CertificateSerial.Length > MaxReferenceLength)
        {
            details.Add(new ErrorDetail("certificate_serial", "required"));
        }

        if (query.OfficerId == Guid.Empty)
        {
            details.Add(new ErrorDetail("officer_id", "invalid_uuid"));
        }

        if (query.SignedDigest is not { Length: 32 })
        {
            details.Add(new ErrorDetail("signed_digest", "invalid_length"));
        }

        if (details.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: details);
        }

        return verifier.VerifyAsync(query.SignatureId!.Trim(), query.CertificateSerial!.Trim(), query.OfficerId, query.SignedDigest, cancellationToken);
    }
}
