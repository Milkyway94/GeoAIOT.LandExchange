using System.Security.Cryptography;
using Gddd.DataScope;

namespace Gddd.Document.Domain;

/// <summary>
/// Một lần kiểm chữ ký số cá nhân của cán bộ có đối tượng được ký (bảng
/// document.officer_signature_verification, db/document/migrations/V004__officer_signature_verification.sql,
/// docs/03 mục 6.4a, docs/09 mục 9.4a). Lưu chuỗi JCS kèm chữ ký; bất biến sau khi ghi. Chuỗi JCS là nội
/// dung thao tác nghiệp vụ: quản trị hệ thống không đọc (ràng buộc 9; bộ lọc <see cref="ICaseContent"/> và
/// chính sách hàng p_osv_read). Thời hạn lưu: CẦN CHỐT: CC-188 (docs/12) — tới khi chốt không tiêu huỷ tự động.
/// </summary>
public sealed class OfficerSignatureVerification : ICaseContent
{
    /// <summary>Độ dài SHA-256.</summary>
    public const int DigestLength = 32;

    /// <summary>Cho EF Core.</summary>
    private OfficerSignatureVerification()
    {
        SignatureId = string.Empty;
        CertificateSerial = string.Empty;
        ActionCode = string.Empty;
        TargetType = string.Empty;
        TargetId = string.Empty;
        SignedDigest = [];
        CanonicalJson = [];
        CanonicalSha256 = [];
        CanonicalizationVersion = string.Empty;
        Evidence = "{}";
    }

    /// <summary>id.</summary>
    public Guid Id { get; private set; }

    /// <summary>signature_id.</summary>
    public string SignatureId { get; private set; }

    /// <summary>certificate_serial (như bên gọi khai).</summary>
    public string CertificateSerial { get; private set; }

    /// <summary>officer_id: cán bộ ký theo token của bên gọi.</summary>
    public Guid OfficerId { get; private set; }

    /// <summary>action_code.</summary>
    public string ActionCode { get; private set; }

    /// <summary>target_type.</summary>
    public string TargetType { get; private set; }

    /// <summary>target_id.</summary>
    public string TargetId { get; private set; }

    /// <summary>target_version: số thập phân dạng ngắn nhất; null khi không dùng khoá lạc quan.</summary>
    public string? TargetVersion { get; private set; }

    /// <summary>signed_digest: SHA-256 bên gọi gửi.</summary>
    public byte[] SignedDigest { get; private set; }

    /// <summary>canonical_json: chuỗi byte JCS (RFC 8785) của đối tượng được ký.</summary>
    public byte[] CanonicalJson { get; private set; }

    /// <summary>canonical_sha256 = sha256(canonical_json).</summary>
    public byte[] CanonicalSha256 { get; private set; }

    /// <summary>canonicalization_version.</summary>
    public string CanonicalizationVersion { get; private set; }

    /// <summary>is_valid.</summary>
    public bool IsValid { get; private set; }

    /// <summary>failure_reason: bắt buộc khi không hợp lệ.</summary>
    public string? FailureReason { get; private set; }

    /// <summary>evidence: bằng chứng kiểm dạng JSON đối tượng.</summary>
    public string Evidence { get; private set; }

    /// <summary>signed_at theo dịch vụ ký.</summary>
    public DateTimeOffset? SignedAt { get; private set; }

    /// <summary>checked_at.</summary>
    public DateTimeOffset CheckedAt { get; private set; }

    /// <summary>
    /// Dựng bản ghi đúng các ràng buộc của bảng: canonical_sha256 tính từ <paramref name="canonicalJson"/>,
    /// lần hợp lệ phải có canonical_sha256 = signed_digest và không có lý do, lần không hợp lệ phải có lý do.
    /// Vi phạm là lỗi lập trình (<see cref="ArgumentException"/>), không phải lỗi đầu vào.
    /// </summary>
    public static OfficerSignatureVerification Record(
        string signatureId,
        string certificateSerial,
        Guid officerId,
        SignedObjectKeys target,
        byte[] signedDigest,
        byte[] canonicalJson,
        string canonicalizationVersion,
        bool isValid,
        string? failureReason,
        string evidenceJson,
        DateTimeOffset? signedAt,
        DateTimeOffset checkedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signatureId);
        ArgumentException.ThrowIfNullOrWhiteSpace(certificateSerial);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(signedDigest);
        ArgumentNullException.ThrowIfNull(canonicalJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalizationVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(evidenceJson);
        if (officerId == Guid.Empty)
        {
            throw new ArgumentException("Thiếu cán bộ ký.", nameof(officerId));
        }

        if (signedDigest.Length != DigestLength)
        {
            throw new ArgumentException("signed_digest phải đúng 32 byte.", nameof(signedDigest));
        }

        if (target.TargetVersion is { } version && !IsShortestDecimal(version))
        {
            throw new ArgumentException("target_version phải là số thập phân dạng ngắn nhất.", nameof(target));
        }

        var canonicalSha256 = SHA256.HashData(canonicalJson);
        if (isValid && (failureReason is not null || !CryptographicOperations.FixedTimeEquals(canonicalSha256, signedDigest)))
        {
            throw new ArgumentException("Lần kiểm hợp lệ phải có mã băm JCS bằng signed_digest và không có lý do.", nameof(isValid));
        }

        if (!isValid && string.IsNullOrWhiteSpace(failureReason))
        {
            throw new ArgumentException("Lần kiểm không hợp lệ phải có lý do.", nameof(failureReason));
        }

        return new OfficerSignatureVerification
        {
            Id = Guid.CreateVersion7(checkedAt),
            SignatureId = signatureId,
            CertificateSerial = certificateSerial,
            OfficerId = officerId,
            ActionCode = target.ActionCode,
            TargetType = target.TargetType,
            TargetId = target.TargetId,
            TargetVersion = target.TargetVersion,
            SignedDigest = [.. signedDigest],
            CanonicalJson = [.. canonicalJson],
            CanonicalSha256 = canonicalSha256,
            CanonicalizationVersion = canonicalizationVersion,
            IsValid = isValid,
            FailureReason = isValid ? null : failureReason,
            Evidence = evidenceJson,
            SignedAt = signedAt,
            CheckedAt = checkedAt,
        };
    }

    /// <summary>
    /// Số thập phân dạng ngắn nhất (docs/09 mục 9.4a, chk_osv_target_version): <c>0</c> hoặc chữ số ASCII
    /// không bắt đầu bằng <c>0</c>.
    /// </summary>
    public static bool IsShortestDecimal(string value) =>
        value is { Length: > 0 } && value.All(char.IsAsciiDigit) && (value.Length == 1 || value[0] != '0');
}

/// <summary>Ba khoá và phiên bản của đối tượng được ký (docs/09 mục 9.4a).</summary>
/// <param name="ActionCode">Mã thao tác.</param>
/// <param name="TargetType">Loại đối tượng.</param>
/// <param name="TargetId">Mã đối tượng.</param>
/// <param name="TargetVersion">Phiên bản; null khi không dùng khoá lạc quan.</param>
public sealed record SignedObjectKeys(string ActionCode, string TargetType, string TargetId, string? TargetVersion);
