using System.Security.Cryptography;
using Gddd.DataScope;

namespace Gddd.Document.Domain;

/// <summary>
/// Một lần kiểm chữ ký số cá nhân có đối tượng được ký (bảng document.officer_signature_verification,
/// db/document/migrations/V004__officer_signature_verification.sql, docs/03 mục 6.4a, docs/09 mục 9.4a). Từ
/// V005 (task T2.C10) bảng lưu cả chữ ký của công dân khi nộp hồ sơ: đúng một trong <see cref="OfficerId"/>,
/// <see cref="CitizenId"/> có giá trị (chk_osv_signer). Lưu chuỗi JCS kèm chữ ký; bất biến sau khi ghi. Chuỗi JCS là nội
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

    /// <summary>officer_id: cán bộ ký theo token của bên gọi; null khi người ký là công dân (V005).</summary>
    public Guid? OfficerId { get; private set; }

    /// <summary>citizen_id: công dân ký khi nộp hồ sơ (V005, T2.C10); null khi người ký là cán bộ.</summary>
    public Guid? CitizenId { get; private set; }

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
        SignatureSigner signer,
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
        ArgumentNullException.ThrowIfNull(signer);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(signedDigest);
        ArgumentNullException.ThrowIfNull(canonicalJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalizationVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(evidenceJson);
        if (!signer.IsWellFormed)
        {
            throw new ArgumentException("Phải có đúng một người ký: cán bộ hoặc công dân (chk_osv_signer).", nameof(signer));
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
            OfficerId = signer.OfficerId,
            CitizenId = signer.CitizenId,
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

/// <summary>
/// Người ký của một lần kiểm (proto VerifySignatureRequest officer_id, citizen_id; V005 chk_osv_signer): đúng
/// một trong hai có giá trị. Dựng bằng <see cref="Officer"/> hoặc <see cref="Citizen"/>.
/// </summary>
public sealed record SignatureSigner
{
    /// <summary>
    /// Giá trị evidence.signer_binding khi người ký là công dân và chứng thư không mang số định danh nhận ra được:
    /// không kiểm chứng thư thuộc đúng công dân (docs/04 QT-SIG6). CẦN CHỐT: CC-189 (chữ ký của công dân),
    /// CC-192 (chỗ và dạng số định danh trong chứng thư).
    /// </summary>
    public const string CitizenBindingNotChecked = "not_checked_cc189";

    /// <summary>
    /// evidence.signer_binding khi cán bộ ký: chứng thư trùng (tổ chức cấp, số sê-ri) của một dòng
    /// signer_certificate_binding đang active của chính cán bộ (QT-SIG6; CẦN CHỐT: CC-176 còn mở).
    /// </summary>
    public const string OfficerBindingRegistry = "registry";

    /// <summary>
    /// evidence.signer_binding khi công dân ký và số định danh trong chứng thư khớp số định danh lấy từ VNeID qua
    /// AccessService.GetCitizenSignerIdentity (QT-SIG6; CẦN CHỐT: CC-189, CC-192).
    /// </summary>
    public const string CitizenBindingNationalId = "national_id";

    private SignatureSigner(Guid? officerId, Guid? citizenId)
    {
        OfficerId = officerId;
        CitizenId = citizenId;
    }

    /// <summary>Cán bộ ký; null khi người ký là công dân.</summary>
    public Guid? OfficerId { get; }

    /// <summary>Công dân ký; null khi người ký là cán bộ.</summary>
    public Guid? CitizenId { get; }

    /// <summary>Người ký là công dân.</summary>
    public bool IsCitizen => CitizenId is not null;

    /// <summary>Đúng một mã người ký có giá trị và khác rỗng.</summary>
    public bool IsWellFormed => (OfficerId, CitizenId) switch
    {
        ({ } officer, null) => officer != Guid.Empty,
        (null, { } citizen) => citizen != Guid.Empty,
        _ => false,
    };

    /// <summary>Cán bộ ký.</summary>
    public static SignatureSigner Officer(Guid officerId) => new(officerId, null);

    /// <summary>Công dân ký.</summary>
    public static SignatureSigner Citizen(Guid citizenId) => new(null, citizenId);
}
