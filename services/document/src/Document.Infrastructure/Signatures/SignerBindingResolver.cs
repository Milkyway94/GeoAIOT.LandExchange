using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Gddd.Document.Application.Signing;
using Gddd.Document.Domain;

namespace Gddd.Document.Infrastructure.Signatures;

/// <summary>Tên phân biệt của chứng thư dùng để lưu và so (certificate_issuer, certificate_subject của V006).</summary>
public static class CertificateNames
{
    /// <summary>
    /// Tổ chức cấp, dạng RFC 4514 không khoảng trắng sau dấu phẩy (<see cref="DistinguishedName.Canonical"/>, cùng dạng
    /// dev seed của infra). So với dòng đã lưu bằng <see cref="DistinguishedName.Matches"/>, không so chuỗi.
    /// </summary>
    public static string Issuer(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        return DistinguishedName.Canonical(certificate.IssuerName);
    }

    /// <summary>Chủ thể, cùng dạng với <see cref="Issuer"/>.</summary>
    public static string Subject(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        return DistinguishedName.Canonical(certificate.SubjectName);
    }

    /// <summary>Số sê-ri dạng chuẩn (chk_scb_serial).</summary>
    public static string Serial(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        return SignerCertificateBinding.CanonicalSerial(certificate.SerialNumber);
    }
}

/// <summary>Kết luận kiểm chứng thư thuộc đúng người ký (QT-SIG6).</summary>
public enum SignerBindingOutcome
{
    /// <summary>Đã gắn đúng người ký.</summary>
    Bound,

    /// <summary>Không thuộc người ký: <c>signer_mismatch</c>.</summary>
    Mismatch,

    /// <summary>Công dân, chứng thư không mang số định danh nhận ra được: không kiểm gắn (<c>not_checked_cc189</c>).</summary>
    NotChecked,
}

/// <summary>
/// Kiểm chứng thư thuộc đúng người gọi (docs/04 QT-SIG6, đề xuất của tài liệu từ T2.C11; thay
/// cách gắn tạm của task T2.5b; CẦN CHỐT: CC-176 và CC-189 còn mở). Cán bộ: chứng thư phải trùng
/// (certificate_issuer, certificate_serial) của một dòng signer_certificate_binding active của chính cán bộ; không
/// còn đường UID trong chứng thư bằng officer.id hay cấu hình <c>Signatures:SignerBindings</c>. Công dân: số định
/// danh trong chủ thể chứng thư so với số định danh lấy qua AccessService.GetCitizenSignerIdentity. Áp cho mọi chữ
/// ký, kể cả chữ ký không đi qua signing_request. Thêm cách gắn khác (ví dụ so số định danh của cán bộ) là thêm
/// nhánh ở đây, không đổi API.
/// </summary>
public sealed partial class SignerBindingResolver(ISigningStore store, ICitizenSignerDirectory citizens)
{
    /// <summary>OID thuộc tính UID của chủ thể chứng thư (RFC 4519).</summary>
    public const string OidUserId = "0.9.2342.19200300.100.1.1";

    /// <summary>OID thuộc tính serialNumber (X.520).</summary>
    public const string OidSerialNumber = "2.5.4.5";

    /// <summary>
    /// Kiểm gắn và ghi bằng chứng vào <paramref name="evidence"/>: <c>signer_binding</c> (<c>registry</c>,
    /// <c>national_id</c>, <c>not_checked_cc189</c>) và <c>binding_id</c> khi cán bộ. Không ghi số định danh.
    /// identity-service không phản hồi: INTEGRATION_UNAVAILABLE.
    /// </summary>
    public async Task<SignerBindingOutcome> ResolveAsync(
        SignatureSigner signer, X509Certificate2 certificate, JsonObject evidence, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(signer);
        ArgumentNullException.ThrowIfNull(certificate);
        ArgumentNullException.ThrowIfNull(evidence);
        if (signer.OfficerId is { } officerId)
        {
            var serial = CertificateNames.Serial(certificate);
            var bindings = await store.ListActiveBindingsAsync(officerId, cancellationToken).ConfigureAwait(false);
            // Tổ chức cấp so theo dãy RDN đã chuẩn hoá: dòng có thể ghi dạng Go (",") hay .NET (", ").
            var bound = bindings.FirstOrDefault(b => b.CertificateSerial == serial && DistinguishedName.Matches(b.CertificateIssuer, certificate.IssuerName));
            if (bound is null)
            {
                return SignerBindingOutcome.Mismatch;
            }

            evidence["signer_binding"] = SignatureSigner.OfficerBindingRegistry;
            evidence["binding_id"] = bound.Id.ToString("D");
            return SignerBindingOutcome.Bound;
        }

        var inCertificate = NationalIds(certificate);
        if (inCertificate.Count == 0)
        {
            // CẦN CHỐT: CC-189, CC-192 — chứng thư không mang số định danh nhận ra được: giữ cách của T2.C10.
            evidence["signer_binding"] = SignatureSigner.CitizenBindingNotChecked;
            return SignerBindingOutcome.NotChecked;
        }

        var identity = await citizens.GetAsync(signer.CitizenId!.Value, cancellationToken).ConfigureAwait(false);
        if (identity is null || !inCertificate.Contains(identity.NationalId, StringComparer.Ordinal))
        {
            return SignerBindingOutcome.Mismatch;
        }

        evidence["signer_binding"] = SignatureSigner.CitizenBindingNationalId;
        return SignerBindingOutcome.Bound;
    }

    /// <summary>
    /// Số định danh ghi trong chủ thể chứng thư: thuộc tính UID hoặc serialNumber dạng <c>CCCD:&lt;12 chữ số&gt;</c>
    /// hoặc <c>CMND:&lt;9 hoặc 12 chữ số&gt;</c>. CẦN CHỐT: CC-192 — chỗ và dạng chính xác theo từng tổ chức cấp;
    /// hiện nhận cả hai thuộc tính với hai tiền tố, so nguyên chuỗi chữ số với số định danh từ VNeID (CMND 9 chữ số
    /// vì thế không bao giờ khớp số định danh 12 chữ số).
    /// </summary>
    public static IReadOnlyList<string> NationalIds(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        var result = new List<string>();
        foreach (var rdn in certificate.SubjectName.EnumerateRelativeDistinguishedNames())
        {
            if (rdn.HasMultipleElements)
            {
                continue;
            }

            var oid = rdn.GetSingleElementType().Value;
            if ((oid == OidUserId || oid == OidSerialNumber) && rdn.GetSingleElementValue() is { } value
                && NationalIdPattern().Match(value.Trim()) is { Success: true } match)
            {
                result.Add(match.Groups["digits"].Value);
            }
        }

        return result;
    }

    [GeneratedRegex(@"^(?:CCCD:(?<digits>[0-9]{12})|CMND:(?<digits>[0-9]{9}|[0-9]{12}))$", RegexOptions.CultureInvariant)]
    private static partial Regex NationalIdPattern();
}
