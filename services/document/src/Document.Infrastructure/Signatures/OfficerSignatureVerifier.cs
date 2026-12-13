using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;
using Gddd.Document.Application;
using Gddd.Document.Domain;
using Microsoft.Extensions.Options;

namespace Gddd.Document.Infrastructure.Signatures;

/// <summary>
/// Kiểm chữ ký số cá nhân của cán bộ (VerifySignature, QT-R7): tra bản ghi chữ ký ở dịch vụ ký từ xa theo
/// signature_id, đối chiếu số sê-ri, giá trị băm, giá trị chữ ký, người ký, rồi kiểm chứng thư bằng bộ kiểm
/// PAdES (<see cref="PadesVerifier.ValidateCertificateAsync"/>: chuỗi, hiệu lực, mục đích dùng khoá, OCSP rồi
/// CRL) tại thời điểm hiện tại. OCSP và CRL đều không phản hồi: INTEGRATION_UNAVAILABLE (CC-148).
/// </summary>
public sealed class OfficerSignatureVerifier(
    IRemoteSignatureRegistry registry,
    PadesVerifier certificates,
    IOptions<SignatureOptions> options,
    TimeProvider time) : IOfficerSignatureVerifier
{
    /// <summary>OID thuộc tính UID của chủ thể chứng thư (RFC 4519).</summary>
    public const string OidUserId = "0.9.2342.19200300.100.1.1";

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

        if (signer.CitizenId is not null)
        {
            // CẦN CHỐT: CC-189 — quy tắc gắn chứng thư với công dân chưa chốt: không kiểm chứng thư thuộc đúng công
            // dân, chỉ kiểm chuỗi, hiệu lực, thu hồi và mã băm; ghi rõ trong bằng chứng (proto VerifySignatureRequest).
            item["signer_binding"] = SignatureSigner.CitizenBindingNotChecked;
        }
        else if (signer.OfficerId is not { } officerId || !IsBoundTo(certificate, record.KeyId, officerId))
        {
            return Fail("signer_mismatch", item);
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

    private static bool VerifyValue(X509Certificate2 certificate, byte[] hash, byte[] signature)
    {
        using var rsa = certificate.GetRSAPublicKey();
        if (rsa is not null)
        {
            return rsa.VerifyHash(hash, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }

        using var ecdsa = certificate.GetECDsaPublicKey();
        return ecdsa is not null && ecdsa.VerifyHash(hash, signature, DSASignatureFormat.Rfc3279DerSequence);
    }

    // CẦN CHỐT: T2.5b-SIGNER-BINDING — chứng thư mang UID bằng officer.id, hoặc cấu hình gắn officer.id với hồ sơ khoá.
    private bool IsBoundTo(X509Certificate2 certificate, string keyId, Guid officerId)
    {
        var officer = officerId.ToString("D");
        foreach (var rdn in certificate.SubjectName.EnumerateRelativeDistinguishedNames())
        {
            if (!rdn.HasMultipleElements && rdn.GetSingleElementType().Value == OidUserId
                && string.Equals(rdn.GetSingleElementValue(), officer, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return options.Value.SignerBindings.TryGetValue(officer, out var keys)
            && keys.Contains(keyId, StringComparer.Ordinal);
    }

    private static OfficerSignatureCheck Fail(string reason, JsonObject item)
    {
        item["result"] = "invalid";
        item["reason"] = reason;
        return new OfficerSignatureCheck(false, reason, null, item);
    }
}
