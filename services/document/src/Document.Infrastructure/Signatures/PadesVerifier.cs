using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;
using Gddd.Document.Application;
using Gddd.Errors;
using Microsoft.Extensions.Options;

namespace Gddd.Document.Infrastructure.Signatures;

/// <summary>
/// Kiểm chữ ký PAdES trên PDF (docs/05 mục 5.16, docs/09 mục 9.3): giá trị chữ ký trên đúng /ByteRange,
/// chuỗi chứng thư tới gốc tin cậy đã cấu hình, hiệu lực tại thời điểm kiểm, mục đích dùng khoá, trạng thái
/// thu hồi qua OCSP (CRL dự phòng). Thời điểm kiểm là thời điểm trong dấu thời gian RFC 3161 nếu có và
/// tin cậy được, không thì là hiện tại (giờ /M do người ký tự khai, không phải bằng chứng).
/// </summary>
public sealed class PadesVerifier(RevocationChecker revocation, IOptions<SignatureOptions> options, TimeProvider time) : IPdfSignatureVerifier
{
    /// <summary>Hai SubFilter nhận: PAdES (ETSI.CAdES.detached) và PKCS#7 tách rời cũ.</summary>
    public static IReadOnlySet<string> AcceptedSubFilters { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "ETSI.CAdES.detached",
        "adbe.pkcs7.detached",
    };

    private const string OidSignatureTimeStamp = "1.2.840.113549.1.9.16.2.14";

    private readonly Lazy<X509Certificate2Collection> _anchors = new(() => options.Value.LoadTrustAnchors());

    /// <inheritdoc />
    public async Task<PdfSignatureVerification> VerifyAsync(ReadOnlyMemory<byte> pdf, CancellationToken cancellationToken)
    {
        var info = new JsonObject { ["format"] = "PAdES", ["checked_at"] = time.GetUtcNow().ToString("O") };
        IReadOnlyList<PdfSignature> signatures;
        try
        {
            signatures = PdfSignatureLocator.Find(pdf.Span);
        }
        catch (Exception ex) when (ex is FormatException or System.Formats.Asn1.AsnContentException)
        {
            info["reason"] = "malformed_signature";
            return new PdfSignatureVerification(PdfSignatureOutcome.Invalid, info);
        }

        if (signatures.Count == 0)
        {
            info["reason"] = "not_signed";
            return new PdfSignatureVerification(PdfSignatureOutcome.NotSigned, info);
        }

        var overall = PdfSignatureOutcome.Valid;
        var items = new JsonArray();
        foreach (var signature in signatures)
        {
            var (outcome, item) = await VerifyOneAsync(signature, pdf, cancellationToken);
            items.Add(item);
            overall = Worse(overall, outcome);
        }

        info["signatures"] = items;
        var covers = signatures.Any(s => s.CoversWholeFile(pdf.Length));
        info["covers_whole_document"] = covers;
        if (!covers)
        {
            // Có nội dung thêm vào sau chữ ký cuối: không chứng minh được tệp là bản đã ký.
            info["reason"] = "modified_after_signing";
            overall = PdfSignatureOutcome.Invalid;
        }

        return new PdfSignatureVerification(overall, info);
    }

    private static PdfSignatureOutcome Worse(PdfSignatureOutcome a, PdfSignatureOutcome b) =>
        a == PdfSignatureOutcome.Invalid || b == PdfSignatureOutcome.Invalid ? PdfSignatureOutcome.Invalid
        : a == PdfSignatureOutcome.Expired || b == PdfSignatureOutcome.Expired ? PdfSignatureOutcome.Expired
        : PdfSignatureOutcome.Valid;

    private async Task<(PdfSignatureOutcome, JsonObject)> VerifyOneAsync(PdfSignature signature, ReadOnlyMemory<byte> pdf, CancellationToken cancellationToken)
    {
        var item = new JsonObject
        {
            ["sub_filter"] = signature.SubFilter,
            ["claimed_signing_time"] = signature.ClaimedSigningTime,
        };
        if (signature.SubFilter is null || !AcceptedSubFilters.Contains(signature.SubFilter))
        {
            return Invalid(item, "unsupported_sub_filter");
        }

        var cms = new SignedCms(new ContentInfo(signature.SignedContent(pdf.Span)), detached: true);
        try
        {
            cms.Decode(signature.Cms);
            cms.CheckSignature(verifySignatureOnly: true);
        }
        catch (CryptographicException)
        {
            return Invalid(item, "signature_mismatch");
        }

        var signer = cms.SignerInfos[0];
        if (signer.Certificate is not { } certificate)
        {
            return Invalid(item, "signer_certificate_missing");
        }

        Describe(item, certificate, signer);
        var validationTime = ReadTrustedTimestamp(signer, cms.Certificates, item) ?? time.GetUtcNow();
        item["validation_time"] = validationTime.ToString("O");
        return (await ValidateCertificateAsync(certificate, cms.Certificates, validationTime, item, cancellationToken), item);
    }

    /// <summary>
    /// Kiểm chứng thư ký tại <paramref name="validationTime"/>: chuỗi tới gốc tin cậy, hiệu lực, mục đích dùng
    /// khoá, thu hồi (OCSP rồi CRL). Ghi bằng chứng và lý do vào <paramref name="item"/>. Dùng chung cho chữ ký
    /// PAdES trên tệp và chữ ký số cá nhân của cán bộ (VerifySignature). OCSP và CRL đều không phản hồi:
    /// INTEGRATION_UNAVAILABLE.
    /// </summary>
    public async Task<PdfSignatureOutcome> ValidateCertificateAsync(
        X509Certificate2 certificate, X509Certificate2Collection extra, DateTimeOffset validationTime, JsonObject item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        ArgumentNullException.ThrowIfNull(item);
        using var chain = BuildChain(certificate, extra, validationTime);
        var chainOutcome = ChainOutcome(chain, item);
        if (chainOutcome != PdfSignatureOutcome.Valid)
        {
            return chainOutcome;
        }

        if (!HasSigningUsage(certificate))
        {
            return Invalid(item, "key_usage_not_signing").Item1;
        }

        var elements = chain.ChainElements.Select(e => e.Certificate).ToList();
        var revoked = await revocation.CheckAsync(elements, validationTime, cancellationToken);
        item["revocation"] = revoked.Evidence;
        return revoked.Outcome switch
        {
            ChainRevocationOutcome.Good => PdfSignatureOutcome.Valid,
            ChainRevocationOutcome.Revoked => Invalid(item, "certificate_revoked").Item1,
            ChainRevocationOutcome.NoRevocationInfo => Invalid(item, "no_revocation_info").Item1,
            // CẦN CHỐT: T2.5-REVOCATION-UNAVAILABLE — OCSP và CRL đều không phản hồi: từ chối nhận tệp (503,
            // công dân tải lại sau) hay nhận tạm với trạng thái chờ kiểm. Lược đồ chưa có giá trị "chờ kiểm"
            // trong document_signature_status. Người trả lời: Văn phòng Đăng ký đất đai cùng contract-owner.
            _ => throw new GdddException(ErrorCodes.IntegrationUnavailable, "Chưa kiểm được trạng thái thu hồi chứng thư số; vui lòng tải lại sau."),
        };
    }

    private static (PdfSignatureOutcome, JsonObject) Invalid(JsonObject item, string reason)
    {
        item["result"] = "invalid";
        item["reason"] = reason;
        return (PdfSignatureOutcome.Invalid, item);
    }

    private static void Describe(JsonObject item, X509Certificate2 certificate, SignerInfo signer)
    {
        item["certificate_serial"] = certificate.SerialNumber.ToLowerInvariant();
        item["certificate_subject"] = certificate.Subject;
        item["certificate_issuer"] = certificate.Issuer;
        item["certificate_not_before"] = new DateTimeOffset(certificate.NotBefore.ToUniversalTime()).ToString("O");
        item["certificate_not_after"] = new DateTimeOffset(certificate.NotAfter.ToUniversalTime()).ToString("O");
        item["digest_algorithm"] = signer.DigestAlgorithm.Value;
    }

    // Dấu thời gian chữ ký (unsigned attribute id-aa-signatureTimeStampToken) chỉ dùng khi chữ ký TSA hợp lệ
    // và chứng thư TSA tới gốc tin cậy tại thời điểm trong token.
    private DateTimeOffset? ReadTrustedTimestamp(SignerInfo signer, X509Certificate2Collection extra, JsonObject item)
    {
        foreach (var attribute in signer.UnsignedAttributes)
        {
            if (attribute.Oid.Value != OidSignatureTimeStamp || attribute.Values.Count == 0)
            {
                continue;
            }

            var timestamp = new JsonObject { ["trusted"] = false };
            item["timestamp"] = timestamp;
            if (!Rfc3161TimestampToken.TryDecode(attribute.Values[0].RawData, out var token, out _)
                || !token.VerifySignatureForSignerInfo(signer, out var tsaCertificate, extra))
            {
                return null;
            }

            var genTime = token.TokenInfo.Timestamp;
            timestamp["gen_time"] = genTime.ToString("O");
            timestamp["tsa_subject"] = tsaCertificate?.Subject;
            if (tsaCertificate is null)
            {
                return null;
            }

            using var chain = BuildChain(tsaCertificate, extra, genTime);
            if (!chain.Build(tsaCertificate))
            {
                return null;
            }

            timestamp["trusted"] = true;
            return genTime;
        }

        return null;
    }

    private X509Chain BuildChain(X509Certificate2 certificate, X509Certificate2Collection extra, DateTimeOffset validationTime)
    {
        var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.AddRange(_anchors.Value);
        chain.ChainPolicy.ExtraStore.AddRange(extra);
        // Thu hồi kiểm riêng ở RevocationChecker để giữ bằng chứng và theo thứ tự OCSP rồi CRL.
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationTime = validationTime.UtcDateTime;
        chain.ChainPolicy.VerificationTimeIgnored = false;
        chain.ChainPolicy.DisableCertificateDownloads = true;
        chain.Build(certificate);
        return chain;
    }

    private static PdfSignatureOutcome ChainOutcome(X509Chain chain, JsonObject item)
    {
        var flags = chain.ChainStatus.Select(s => s.Status).Aggregate(X509ChainStatusFlags.NoError, (a, b) => a | b);
        item["chain_length"] = chain.ChainElements.Count;
        if (flags == X509ChainStatusFlags.NoError)
        {
            return PdfSignatureOutcome.Valid;
        }

        item["chain_status"] = flags.ToString();
        var timeOnly = X509ChainStatusFlags.NotTimeValid | X509ChainStatusFlags.NotTimeNested;
        if ((flags & ~timeOnly) == X509ChainStatusFlags.NoError)
        {
            item["result"] = "expired";
            item["reason"] = "certificate_expired";
            return PdfSignatureOutcome.Expired;
        }

        item["result"] = "invalid";
        item["reason"] = (flags & (X509ChainStatusFlags.UntrustedRoot | X509ChainStatusFlags.PartialChain)) != 0
            ? "untrusted_chain"
            : "chain_invalid";
        return PdfSignatureOutcome.Invalid;
    }

    private static bool HasSigningUsage(X509Certificate2 certificate)
    {
        var usage = certificate.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault();
        return usage is null
            || (usage.KeyUsages & (X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation)) != 0;
    }
}
