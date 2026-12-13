using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Gddd.Document.Application.Signing;
using Gddd.Document.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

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

    /// <summary>
    /// Công dân, chứng thư không mang số định danh nhận ra được, cấu hình <c>when_present</c>: không kiểm gắn
    /// (<c>not_checked_cc189</c>).
    /// </summary>
    NotChecked,

    /// <summary>
    /// Công dân, không chứng minh được chứng thư là của người gọi: chứng thư không mang số định danh (cấu hình
    /// <c>required</c>) hoặc tài khoản không có số định danh (<c>signer_identity_unverifiable</c>, task T2.C12).
    /// </summary>
    Unverifiable,
}

/// <summary>Mã <c>failure_reason</c> theo kết luận gắn (danh mục ở docs/04 sau QT-SIG6).</summary>
public static class SignerBindingFailures
{
    /// <summary>Chứng thư không thuộc người gọi.</summary>
    public const string SignerMismatch = "signer_mismatch";

    /// <summary>Không chứng minh được chứng thư là của công dân đang đăng nhập (T2.C12).</summary>
    public const string SignerIdentityUnverifiable = "signer_identity_unverifiable";

    /// <summary>Mã lỗi của kết luận; null khi kết luận không làm chữ ký sai.</summary>
    public static string? For(SignerBindingOutcome outcome) => outcome switch
    {
        SignerBindingOutcome.Mismatch => SignerMismatch,
        SignerBindingOutcome.Unverifiable => SignerIdentityUnverifiable,
        _ => null,
    };
}

/// <summary>
/// Kiểm chứng thư thuộc đúng người gọi (docs/04 QT-SIG6, đề xuất của tài liệu từ T2.C11, nhánh công dân sửa ở T2.C12;
/// CẦN CHỐT: CC-176, CC-189, CC-192 còn mở). Cán bộ: chứng thư phải trùng (certificate_issuer, certificate_serial) của
/// một dòng signer_certificate_binding active của chính cán bộ. Công dân, theo thứ tự: (a) chứng thư trùng một dòng
/// active của <b>bất kỳ</b> cán bộ nào thì <c>signer_mismatch</c>, không tham số nào bỏ được bước này; (b) chứng thư
/// mang số định danh thì so với số định danh lấy qua AccessService.GetCitizenSignerIdentity; (c) chứng thư không mang
/// số định danh: theo <see cref="SignatureOptions.CitizenCertificateIdentity"/> (<c>required</c> mặc định thì
/// <c>signer_identity_unverifiable</c>, <c>when_present</c> thì <c>not_checked_cc189</c>). Áp cho mọi chữ ký, kể cả
/// chữ ký không đi qua signing_request.
/// </summary>
public sealed partial class SignerBindingResolver(
    ISigningStore store,
    IOfficerCertificateRegistry officerCertificates,
    ICitizenSignerDirectory citizens,
    IOptions<SignatureOptions> options)
{
    /// <summary>OID thuộc tính UID của chủ thể chứng thư (RFC 4519).</summary>
    public const string OidUserId = "0.9.2342.19200300.100.1.1";

    /// <summary>OID thuộc tính serialNumber (X.520).</summary>
    public const string OidSerialNumber = "2.5.4.5";

    private readonly CitizenCertificateIdentityMode _citizenMode =
        SignatureOptions.ParseCitizenCertificateIdentity(options?.Value.CitizenCertificateIdentity);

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

        return await ResolveCitizenAsync(signer.CitizenId!.Value, certificate, evidence, cancellationToken).ConfigureAwait(false);
    }

    private async Task<SignerBindingOutcome> ResolveCitizenAsync(
        Guid citizenId, X509Certificate2 certificate, JsonObject evidence, CancellationToken cancellationToken)
    {
        // (a) Chứng thư cán bộ dùng cho thao tác công vụ, không làm chữ ký của công dân (V2 lần 3 G-SEC1). Không có cấu
        // hình nào bỏ bước này.
        if (await IsOfficerCertificateAsync(certificate, cancellationToken).ConfigureAwait(false))
        {
            return SignerBindingOutcome.Mismatch;
        }

        var inCertificate = NationalIds(certificate);
        if (inCertificate.Count == 0)
        {
            // (c) CẦN CHỐT: CC-189, CC-192 — chứng thư không mang số định danh nhận ra được. Mặc định required: từ chối;
            // when_present (chỉ khi chủ đầu tư chốt CC-189 theo hướng đó): giữ cách của T2.C10, không kiểm gắn.
            if (_citizenMode == CitizenCertificateIdentityMode.WhenPresent)
            {
                evidence["signer_binding"] = SignatureSigner.CitizenBindingNotChecked;
                return SignerBindingOutcome.NotChecked;
            }

            return SignerBindingOutcome.Unverifiable;
        }

        // (b) So với số định danh từ VNeID.
        var identity = await citizens.GetAsync(citizenId, cancellationToken).ConfigureAwait(false);
        if (identity is null)
        {
            return SignerBindingOutcome.Mismatch;
        }

        if (!identity.HasNationalId)
        {
            return SignerBindingOutcome.Unverifiable;
        }

        if (!inCertificate.Contains(identity.NationalId!, StringComparer.Ordinal))
        {
            return SignerBindingOutcome.Mismatch;
        }

        evidence["signer_binding"] = SignatureSigner.CitizenBindingNationalId;
        return SignerBindingOutcome.Bound;
    }

    private async Task<bool> IsOfficerCertificateAsync(X509Certificate2 certificate, CancellationToken cancellationToken)
    {
        var bindings = await officerCertificates.ListActiveBySerialAsync(CertificateNames.Serial(certificate), cancellationToken).ConfigureAwait(false);
        return bindings.Any(b => DistinguishedName.Matches(b.CertificateIssuer, certificate.IssuerName));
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

/// <summary>
/// Đọc dòng gắn của mọi cán bộ trong một phạm vi DI riêng dưới phiên <c>system</c> (tài khoản dịch vụ
/// <see cref="ProcessName"/>), để bước a của QT-SIG6 chạy đúng cả khi người gọi là công dân (thăm dò yêu cầu ký, QT-SR6).
/// </summary>
public sealed class SystemOfficerCertificateRegistry(IServiceScopeFactory scopes) : IOfficerCertificateRegistry
{
    /// <summary>Tên tiến trình của phiên system.</summary>
    public const string ProcessName = "signer-binding-check";

    /// <inheritdoc />
    public async Task<IReadOnlyList<SignerCertificateBinding>> ListActiveBySerialAsync(string certificateSerial, CancellationToken cancellationToken)
    {
        var scope = SystemScopes.Create(scopes, ProcessName);
        await using (scope.ConfigureAwait(false))
        {
            return await scope.ServiceProvider.GetRequiredService<ISigningStore>()
                .ListActiveBindingsBySerialAsync(certificateSerial, cancellationToken).ConfigureAwait(false);
        }
    }
}
