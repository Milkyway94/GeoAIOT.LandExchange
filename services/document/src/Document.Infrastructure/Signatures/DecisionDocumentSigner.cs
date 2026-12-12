using Gddd.Document.Application;
using Gddd.Errors;
using Microsoft.Extensions.Options;

namespace Gddd.Document.Infrastructure.Signatures;

/// <summary>
/// Ký PAdES B-T phiếu quyết định (QT-AC12): ký từ xa bằng hồ sơ khoá <see cref="SignatureOptions.DecisionSigningKeyId"/>
/// (CẦN CHỐT: CC-150) rồi gắn dấu thời gian RFC 3161. Thời điểm ký trả về là thời điểm trong dấu thời gian.
/// </summary>
public sealed class DecisionDocumentSigner(
    PadesSigner signer,
    ITimestampAuthority tsa,
    IOptions<SignatureOptions> options,
    TimeProvider time) : IDecisionDocumentSigner
{
    /// <inheritdoc />
    public async Task<DecisionSignature> SignAsync(byte[] pdf, string reason, CancellationToken cancellationToken)
    {
        var keyId = options.Value.DecisionSigningKeyId;
        if (string.IsNullOrWhiteSpace(keyId))
        {
            throw new InvalidOperationException("Thiếu Signatures:DecisionSigningKeyId (CẦN CHỐT: CC-150).");
        }

        PadesSignResult result;
        try
        {
            result = await signer.SignAsync(pdf, keyId, reason, time.GetUtcNow(), tsa, cancellationToken);
        }
        catch (PdfNotSignableException ex)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("pdf", "not_signable")], innerException: ex);
        }

        var token = result.Timestamp ?? throw new InvalidOperationException("Chữ ký phiếu quyết định phải có dấu thời gian.");
        var certificate = result.Signer.Certificate;
        return new DecisionSignature(
            result.Pdf,
            keyId,
            certificate.SerialNumber.ToLowerInvariant(),
            certificate.Subject,
            token.TokenInfo.Timestamp,
            result.TsaCertificate?.Subject);
    }
}
