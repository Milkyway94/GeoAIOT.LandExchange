using System.Text.Json.Nodes;
using Gddd.Document.Application;
using Gddd.Document.Application.Signing;
using Gddd.Document.Domain;

namespace Gddd.Document.Infrastructure.Signatures;

/// <summary>
/// Kiểm chứng thư của một tài khoản ký trước khi khai (docs/04 QT-SB3): lấy chứng thư từ nhà cung cấp theo
/// provider_signer_ref (giả lập: <c>GET /ca/v1/keys/{key_id}</c>), kiểm chuỗi tới gốc tin cậy, hiệu lực, mục đích
/// dùng khoá, thu hồi (OCSP rồi CRL) bằng cùng bộ kiểm của VerifySignature; các trường ghi vào bảng lấy từ chứng
/// thư. OCSP và CRL đều không phản hồi: INTEGRATION_UNAVAILABLE (502).
/// </summary>
public sealed class ProviderCertificateSource(RemoteSigningClient client, PadesVerifier verifier, TimeProvider time) : ISignerCertificateSource
{
    /// <inheritdoc />
    public async Task<CertificateInspection> InspectAsync(string providerSignerRef, CancellationToken cancellationToken)
    {
        var signing = await client.FindCertificateAsync(providerSignerRef, cancellationToken).ConfigureAwait(false);
        if (signing is null)
        {
            return new CertificateInspection(ISignerCertificateSource.NotFoundAtProvider, null);
        }

        var certificate = signing.Certificate;
        var evidence = new JsonObject();
        var outcome = await verifier.ValidateCertificateAsync(certificate, signing.Chain, time.GetUtcNow(), evidence, cancellationToken).ConfigureAwait(false);
        return outcome switch
        {
            PdfSignatureOutcome.Valid => new CertificateInspection(null, new CertificateFacts(
                CertificateNames.Serial(certificate),
                CertificateNames.Issuer(certificate),
                CertificateNames.Subject(certificate),
                new DateTimeOffset(certificate.NotBefore.ToUniversalTime(), TimeSpan.Zero),
                new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero))),
            PdfSignatureOutcome.Expired => new CertificateInspection("certificate_expired", null),
            _ => new CertificateInspection(evidence["reason"]?.GetValue<string>() ?? "certificate_invalid", null),
        };
    }
}

/// <summary>
/// Kiểm bản ghi chữ ký của nhà cung cấp trước khi trao <c>signature_id</c> cho client (docs/04 QT-SR6): bản ghi có,
/// mã băm bằng signed_digest, giá trị chữ ký đúng khoá công khai của chứng thư, chứng thư thuộc đúng người ký
/// (QT-SIG6). Không kiểm thu hồi ở bước này: thao tác nghiệp vụ vẫn gọi VerifySignature (QT-SR7).
/// </summary>
public sealed class RemoteSignatureInspector(IRemoteSignatureRegistry registry, SignerBindingResolver bindings) : ISignatureInspector
{
    /// <inheritdoc />
    public async Task<SignatureInspection> InspectAsync(
        string signatureId, SignatureSigner signer, ReadOnlyMemory<byte> signedDigest, CancellationToken cancellationToken)
    {
        var record = await registry.FindAsync(signatureId, cancellationToken).ConfigureAwait(false);
        if (record is null)
        {
            return new SignatureInspection(false, "signature_not_found", null, null);
        }

        if (!record.Hash.AsSpan().SequenceEqual(signedDigest.Span))
        {
            return new SignatureInspection(false, "digest_mismatch", null, null);
        }

        var certificate = record.Signer.Certificate;
        if (!OfficerSignatureVerifier.VerifyValue(certificate, record.Hash, record.Signature))
        {
            return new SignatureInspection(false, "signature_mismatch", null, null);
        }

        var outcome = await bindings.ResolveAsync(signer, certificate, new JsonObject(), cancellationToken).ConfigureAwait(false);
        if (SignerBindingFailures.For(outcome) is { } bindingFailure)
        {
            return new SignatureInspection(false, bindingFailure, null, null);
        }

        return new SignatureInspection(true, null, CertificateNames.Serial(certificate), record.SignedAt);
    }
}
