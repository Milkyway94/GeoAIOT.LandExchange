using System.Text.RegularExpressions;
using Gddd.Errors;

namespace Gddd.Document.Domain;

/// <summary>
/// Các trường của chứng thư lấy từ nhà cung cấp ký từ xa (không do người khai gõ tay, docs/04 QT-SB3).
/// </summary>
/// <param name="Serial">Số sê-ri dạng chuẩn: chữ thường hệ 16, không dấu ':', không số 0 đứng đầu.</param>
/// <param name="Issuer">Tên phân biệt của tổ chức cấp.</param>
/// <param name="Subject">Tên phân biệt của chủ thể.</param>
/// <param name="ValidFrom">Hiệu lực từ.</param>
/// <param name="ValidTo">Hiệu lực đến.</param>
public sealed record CertificateFacts(string Serial, string Issuer, string Subject, DateTimeOffset ValidFrom, DateTimeOffset ValidTo);

/// <summary>
/// Gắn tài khoản cán bộ với một chứng thư cá nhân ở nhà cung cấp ký từ xa (bảng
/// document.signer_certificate_binding, db/document/migrations/V006__remote_signing.sql, docs/03 mục 6.4b).
/// Đề xuất của tài liệu, CẦN CHỐT: CC-176 (gắn chứng thư với cán bộ) còn mở. Chỉ một chuyển trạng thái
/// <c>active</c> → <c>revoked</c>; không xoá (trg_scb_update, trg_scb_no_delete). Dữ liệu tài khoản cán bộ, không
/// phải nội dung hồ sơ nghiệp vụ (ràng buộc 9 không chặn quản trị hệ thống đọc).
/// </summary>
public sealed partial class SignerCertificateBinding
{
    /// <summary>Trạng thái đang hiệu lực.</summary>
    public const string StatusActive = "active";

    /// <summary>Trạng thái đã thu hồi.</summary>
    public const string StatusRevoked = "revoked";

    /// <summary>Độ dài tối đa của định danh người ký ở nhà cung cấp (SignerBindingCreate.provider_signer_ref).</summary>
    public const int MaxSignerRefLength = 200;

    /// <summary>Độ dài tối đa của lý do khai, thu hồi.</summary>
    public const int MaxReasonLength = 500;

    /// <summary>Cho EF Core.</summary>
    private SignerCertificateBinding()
    {
        ProviderCode = string.Empty;
        ProviderSignerRef = string.Empty;
        CertificateSerial = string.Empty;
        CertificateIssuer = string.Empty;
        CertificateSubject = string.Empty;
        Status = StatusActive;
        DeclareReason = string.Empty;
    }

    /// <summary>id.</summary>
    public Guid Id { get; private set; }

    /// <summary>officer_id: cán bộ dùng chứng thư.</summary>
    public Guid OfficerId { get; private set; }

    /// <summary>provider_code.</summary>
    public string ProviderCode { get; private set; }

    /// <summary>provider_signer_ref: tài khoản ký ở nhà cung cấp (giả lập: key_id).</summary>
    public string ProviderSignerRef { get; private set; }

    /// <summary>certificate_serial dạng chuẩn.</summary>
    public string CertificateSerial { get; private set; }

    /// <summary>certificate_issuer.</summary>
    public string CertificateIssuer { get; private set; }

    /// <summary>certificate_subject.</summary>
    public string CertificateSubject { get; private set; }

    /// <summary>certificate_valid_from.</summary>
    public DateTimeOffset CertificateValidFrom { get; private set; }

    /// <summary>certificate_valid_to.</summary>
    public DateTimeOffset CertificateValidTo { get; private set; }

    /// <summary>status: active hoặc revoked.</summary>
    public string Status { get; private set; }

    /// <summary>declared_by: quản trị hệ thống khai.</summary>
    public Guid DeclaredBy { get; private set; }

    /// <summary>declared_at.</summary>
    public DateTimeOffset DeclaredAt { get; private set; }

    /// <summary>declare_reason.</summary>
    public string DeclareReason { get; private set; }

    /// <summary>revoked_by.</summary>
    public Guid? RevokedBy { get; private set; }

    /// <summary>revoked_at.</summary>
    public DateTimeOffset? RevokedAt { get; private set; }

    /// <summary>revoke_reason.</summary>
    public string? RevokeReason { get; private set; }

    /// <summary>version.</summary>
    public int Version { get; private set; }

    /// <summary>Đang hiệu lực.</summary>
    public bool IsActive => Status == StatusActive;

    /// <summary>Dùng được để gửi lời mời ký tại <paramref name="now"/> (QT-SR2): active và chứng thư chưa hết hạn.</summary>
    public bool IsUsableAt(DateTimeOffset now) => IsActive && CertificateValidTo > now;

    /// <summary>
    /// Khai một chứng thư cho cán bộ (QT-SB2–QT-SB4). Không khai cho chính mình: PERMISSION_DENIED (CSDL chặn
    /// thêm bằng chk_scb_not_self_declared).
    /// </summary>
    public static SignerCertificateBinding Declare(
        Guid officerId, string providerCode, string providerSignerRef, CertificateFacts certificate, Guid declaredBy, string reason, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        if (officerId == declaredBy)
        {
            throw new GdddException(ErrorCodes.PermissionDenied, "Không được tự khai chứng thư số cho chính mình.");
        }

        if (!IsProviderCode(providerCode) || string.IsNullOrWhiteSpace(providerSignerRef) || string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("Mã nhà cung cấp, định danh người ký và lý do là bắt buộc.");
        }

        if (!IsCanonicalSerial(certificate.Serial) || certificate.ValidTo <= certificate.ValidFrom)
        {
            throw new ArgumentException("Chứng thư không đúng dạng chk_scb_serial, chk_scb_validity.", nameof(certificate));
        }

        return new SignerCertificateBinding
        {
            Id = Guid.CreateVersion7(now),
            OfficerId = officerId,
            ProviderCode = providerCode,
            ProviderSignerRef = providerSignerRef,
            CertificateSerial = certificate.Serial,
            CertificateIssuer = certificate.Issuer,
            CertificateSubject = certificate.Subject,
            CertificateValidFrom = certificate.ValidFrom,
            CertificateValidTo = certificate.ValidTo,
            Status = StatusActive,
            DeclaredBy = declaredBy,
            DeclaredAt = now,
            DeclareReason = reason.Trim(),
            Version = 1,
        };
    }

    /// <summary>409 CONFLICT_DUPLICATE, details status/already_revoked (QT-SB5, task T2.C12).</summary>
    public static GdddException AlreadyRevoked() =>
        new(ErrorCodes.ConflictDuplicate, "Chứng thư đã được thu hồi trước đó.", details: [new ErrorDetail("status", "already_revoked")]);

    /// <summary>
    /// Thu hồi (QT-SB5): chỉ active → revoked, có lý do, version tăng đúng 1. Đã thu hồi: CONFLICT_DUPLICATE
    /// (không mở lại; khai dòng mới).
    /// </summary>
    public void Revoke(Guid revokedBy, string reason, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("Lý do thu hồi là bắt buộc.", nameof(reason));
        }

        if (!IsActive)
        {
            throw AlreadyRevoked();
        }

        Status = StatusRevoked;
        RevokedBy = revokedBy;
        RevokedAt = now;
        RevokeReason = reason.Trim();
        Version++;
    }

    /// <summary>Mã nhà cung cấp dạng <c>^[a-z][a-z0-9_]*$</c> (chk_scb_provider_code).</summary>
    public static bool IsProviderCode(string? value) => value is not null && ProviderCodePattern().IsMatch(value);

    /// <summary>Số sê-ri dạng chuẩn (chk_scb_serial).</summary>
    public static bool IsCanonicalSerial(string? value) => value is not null && SerialPattern().IsMatch(value);

    /// <summary>
    /// Đưa số sê-ri về dạng chuẩn của chk_scb_serial: bỏ ký tự không phải hệ 16 (dấu ':', khoảng trắng), chữ
    /// thường, bỏ số 0 đứng đầu. Cùng cách so của kiểm chữ ký.
    /// </summary>
    public static string CanonicalSerial(string serial)
    {
        ArgumentNullException.ThrowIfNull(serial);
        var hex = new string([.. serial.Where(char.IsAsciiHexDigit)]).ToLowerInvariant().TrimStart('0');
        return hex.Length == 0 ? "0" : hex;
    }

    [GeneratedRegex("^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex ProviderCodePattern();

    [GeneratedRegex("^(0|[1-9a-f][0-9a-f]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex SerialPattern();
}
