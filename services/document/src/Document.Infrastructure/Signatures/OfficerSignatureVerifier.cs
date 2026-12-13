using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;
using Gddd.Document.Application;
using Gddd.Document.Domain;

namespace Gddd.Document.Infrastructure.Signatures;

/// <summary>
/// Kiểm chữ ký số cá nhân của cán bộ (VerifySignature, QT-R7): tra bản ghi chữ ký ở dịch vụ ký từ xa theo
/// signature_id, đối chiếu số sê-ri, giá trị băm, giá trị chữ ký, người ký, rồi kiểm chứng thư bằng bộ kiểm
/// PAdES (<see cref="PadesVerifier.ValidateCertificateAsync"/>: chuỗi, hiệu lực, mục đích dùng khoá, OCSP rồi
/// CRL) tại thời điểm hiện tại. OCSP và CRL đều không phản hồi: INTEGRATION_UNAVAILABLE (CC-148). Chứng thư phải
/// thuộc đúng người gọi theo QT-SIG6 (<see cref="SignerBindingResolver"/>, T2.5g theo hợp đồng T2.C11).
/// </summary>
public sealed class OfficerSignatureVerifier(
    IRemoteSignatureRegistry registry,
    PadesVerifier certificates,
    SignerBindingResolver bindings,
    TimeProvider time) : IOfficerSignatureVerifier
{
    /// <summary>OID thuộc tính UID của chủ thể chứng thư (RFC 4519).</summary>
    public const string OidUserId = SignerBindingResolver.OidUserId;

    /// <inheritdoc />
    public async Task<OfficerSignatureCheck> VerifyAsync(
        string signatureId, string certificateSerial, SignatureSigner signer, ReadOnlyMemory<byte> signedDigest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(signer);
        var now = time.GetUtcNow();
        var item = new JsonObject { ["signature_id"] = signatureId, ["checked_at"] = now.ToString("O") };
        var record = await registry.FindAsync(signatureId, cancellationToken);
        if (record is null)
        {
            return Fail("signature_not_found", item);
        }

        var certificate = record.Signer.Certificate;
        item["key_id"] = record.KeyId;
        item["certificate_serial"] = certificate.SerialNumber.ToLowerInvariant();
        item["certificate_subject"] = certificate.Subject;
        if (!SameSerial(certificate.SerialNumber, certificateSerial))
        {
            return Fail("certificate_serial_mismatch", item);
        }

        if (!record.Hash.AsSpan().SequenceEqual(signedDigest.Span))
        {
            return Fail("digest_mismatch", item);
        }

        if (!VerifyValue(certificate, record.Hash, record.Signature))
        {
            return Fail("signature_mismatch", item);
        }

        // QT-SIG6: chứng thư phải thuộc đúng người gọi (cán bộ: bảng khai; công dân: không phải chứng thư cán bộ, số định danh).
        if (SignerBindingFailures.For(await bindings.ResolveAsync(signer, certificate, item, cancellationToken)) is { } bindingFailure)
        {
            return Fail(bindingFailure, item);
        }

        // Không có dấu thời gian tin cậy cho chữ ký cá nhân: kiểm tại thời điểm hiện tại.
        var outcome = await certificates.ValidateCertificateAsync(certificate, record.Signer.Chain, now, item, cancellationToken);
        return outcome switch
        {
            PdfSignatureOutcome.Valid => new OfficerSignatureCheck(true, null, record.SignedAt, item),
            PdfSignatureOutcome.Expired => Fail("certificate_expired", item),
            _ => Fail(item["reason"]?.GetValue<string>() ?? "certificate_invalid", item),
        };
    }

    /// <summary>So số sê-ri bỏ dấu ':' và khoảng trắng, không phân biệt hoa thường, bỏ số 0 đầu.</summary>
    public static bool SameSerial(string a, string b) => Normalize(a) == Normalize(b);

    private static string Normalize(string serial)
    {
        var hex = new string([.. serial.Where(char.IsAsciiHexDigit)]).ToLowerInvariant().TrimStart('0');
        return hex.Length == 0 ? "0" : hex;
    }

    /// <summary>Giá trị chữ ký khớp giá trị băm theo khoá công khai của chứng thư (RSA PKCS#1 v1.5 hoặc ECDSA).</summary>
    public static bool VerifyValue(X509Certificate2 certificate, byte[] hash, byte[] signature)
    {
        using var rsa = certificate.GetRSAPublicKey();
        if (rsa is not null)
        {
            return rsa.VerifyHash(hash, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }

        using var ecdsa = certificate.GetECDsaPublicKey();
        return ecdsa is not null && ecdsa.VerifyHash(hash, signature, DSASignatureFormat.Rfc3279DerSequence);
    }

    private static OfficerSignatureCheck Fail(string reason, JsonObject item)
    {
        item["result"] = "invalid";
        item["reason"] = reason;
        return new OfficerSignatureCheck(false, reason, null, item);
    }
}
