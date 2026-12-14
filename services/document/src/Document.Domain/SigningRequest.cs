using System.Security.Cryptography;

namespace Gddd.Document.Domain;

/// <summary>Trạng thái của yêu cầu ký từ xa (chk_sr_status).</summary>
public static class SigningRequestStatus
{
    /// <summary>Đang chờ người ký xác nhận.</summary>
    public const string PendingStatus = "pending";

    /// <summary>Đã ký; có signature_id do nhà cung cấp cấp.</summary>
    public const string SignedStatus = "signed";

    /// <summary>Người ký hoặc nhà cung cấp từ chối, hoặc chữ ký không khớp (không liên quan trạng thái rejected của hồ sơ).</summary>
    public const string RejectedStatus = "rejected";

    /// <summary>Quá hạn mà chưa xác nhận.</summary>
    public const string ExpiredStatus = "expired";
}

/// <summary>Mã lý do status_reason (dạng <c>^[a-z][a-z0-9_]*$</c>, docs/04 QT-SR5, QT-SR6).</summary>
public static class SigningRequestReasons
{
    /// <summary>Người ký từ chối trên ứng dụng ký số.</summary>
    public const string DeclinedBySigner = "declined_by_signer";

    /// <summary>Nhà cung cấp từ chối.</summary>
    public const string ProviderRejected = "provider_rejected";

    /// <summary>Bản ghi chữ ký của nhà cung cấp không khớp mã băm hoặc không thuộc đúng người ký (QT-SIG6).</summary>
    public const string ProviderMismatch = "provider_mismatch";

    /// <summary>
    /// Người ký là công dân, bản ghi chữ ký khớp mã băm nhưng chứng thư không chứng minh được danh tính công dân
    /// (QT-SIG6 bước c, <c>failure_reason = signer_identity_unverifiable</c>); tách khỏi <see cref="ProviderMismatch"/>
    /// theo docs/04 QT-SR6, QT-SR10 (task T2.C13). Cán bộ không bao giờ có mã này.
    /// </summary>
    public const string SignerIdentityUnverifiable = "signer_identity_unverifiable";

    /// <summary>Hết hạn mà nhà cung cấp chưa xác nhận.</summary>
    public const string ExpiredUnconfirmed = "expired_unconfirmed";

    /// <summary>Nhà cung cấp báo lời mời hết hạn vì sàn đã huỷ lời mời quá hạn (QT-SR10, docs/05 mục 5.16, task T2.C12).</summary>
    public const string CancelledByRelyingParty = "cancelled_by_relying_party";
}

/// <summary>
/// Một yêu cầu ký từ xa (bảng document.signing_request, V006, docs/03 mục 6.4c, docs/04 mục 3.6a). Đề xuất của
/// tài liệu, CẦN CHỐT: CC-169 còn mở. Chỉ một chuyển <c>pending</c> → <c>signed</c>, <c>rejected</c> hoặc
/// <c>expired</c>; bất biến sau đó (trg_sr_update). Không có nhánh nào tự đặt <c>signed</c> mà không có
/// <c>signature_id</c> của nhà cung cấp (QT-SR8). canonical_json có thể chứa dữ liệu cá nhân của thân yêu cầu:
/// chỉ chính người ký và tiến trình nền đọc được (p_sr_read).
/// </summary>
public sealed class SigningRequest
{
    /// <summary>Độ dài tối đa của display_text (chk_sr_display_text).</summary>
    public const int MaxDisplayTextLength = 200;

    /// <summary>Cho EF Core.</summary>
    private SigningRequest()
    {
        ProviderCode = string.Empty;
        ProviderRequestRef = string.Empty;
        ActionCode = string.Empty;
        TargetType = string.Empty;
        TargetId = string.Empty;
        CanonicalJson = [];
        SignedDigest = [];
        CanonicalizationVersion = string.Empty;
        Status = SigningRequestStatus.PendingStatus;
    }

    /// <summary>id.</summary>
    public Guid Id { get; private set; }

    /// <summary>officer_id: cán bộ ký; null khi công dân ký.</summary>
    public Guid? OfficerId { get; private set; }

    /// <summary>citizen_id: công dân ký; null khi cán bộ ký.</summary>
    public Guid? CitizenId { get; private set; }

    /// <summary>binding_id: dòng gắn chứng thư dùng gửi lời mời (chỉ cán bộ).</summary>
    public Guid? BindingId { get; private set; }

    /// <summary>provider_code.</summary>
    public string ProviderCode { get; private set; }

    /// <summary>provider_request_ref: mã yêu cầu ở nhà cung cấp.</summary>
    public string ProviderRequestRef { get; private set; }

    /// <summary>action_code.</summary>
    public string ActionCode { get; private set; }

    /// <summary>target_type.</summary>
    public string TargetType { get; private set; }

    /// <summary>target_id.</summary>
    public string TargetId { get; private set; }

    /// <summary>target_version.</summary>
    public string? TargetVersion { get; private set; }

    /// <summary>canonical_json: chuỗi byte JCS của đối tượng được ký.</summary>
    public byte[] CanonicalJson { get; private set; }

    /// <summary>signed_digest = sha256(canonical_json).</summary>
    public byte[] SignedDigest { get; private set; }

    /// <summary>canonicalization_version.</summary>
    public string CanonicalizationVersion { get; private set; }

    /// <summary>display_text.</summary>
    public string? DisplayText { get; private set; }

    /// <summary>status.</summary>
    public string Status { get; private set; }

    /// <summary>status_reason.</summary>
    public string? StatusReason { get; private set; }

    /// <summary>signature_id (khi signed).</summary>
    public string? SignatureId { get; private set; }

    /// <summary>certificate_serial dạng chuẩn (khi signed).</summary>
    public string? CertificateSerial { get; private set; }

    /// <summary>signed_at theo nhà cung cấp.</summary>
    public DateTimeOffset? SignedAt { get; private set; }

    /// <summary>expires_at.</summary>
    public DateTimeOffset ExpiresAt { get; private set; }

    /// <summary>created_at.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>completed_at.</summary>
    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>version.</summary>
    public int Version { get; private set; }

    /// <summary>Đang chờ.</summary>
    public bool IsPending => Status == SigningRequestStatus.PendingStatus;

    /// <summary>Người ký của yêu cầu.</summary>
    public SignatureSigner Signer => OfficerId is { } officer ? SignatureSigner.Officer(officer) : SignatureSigner.Citizen(CitizenId!.Value);

    /// <summary>
    /// Tạo yêu cầu sau khi nhà cung cấp đã nhận lời mời. Cán bộ phải có <paramref name="bindingId"/>, công dân
    /// không có (chk_sr_binding). Vi phạm ràng buộc của bảng là lỗi lập trình.
    /// </summary>
    public static SigningRequest Create(
        SignatureSigner signer,
        Guid? bindingId,
        string providerCode,
        string providerRequestRef,
        SignedObjectKeys target,
        byte[] canonicalJson,
        string canonicalizationVersion,
        string? displayText,
        DateTimeOffset createdAt,
        DateTimeOffset expiresAt)
    {
        ArgumentNullException.ThrowIfNull(signer);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(canonicalJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerRequestRef);
        if (!signer.IsWellFormed || signer.IsCitizen == bindingId.HasValue)
        {
            throw new ArgumentException("Cán bộ ký phải có binding_id, công dân thì không (chk_sr_signer, chk_sr_binding).", nameof(bindingId));
        }

        if (!SignerCertificateBinding.IsProviderCode(providerCode))
        {
            throw new ArgumentException("provider_code sai dạng.", nameof(providerCode));
        }

        if (expiresAt <= createdAt)
        {
            throw new ArgumentException("expires_at phải sau created_at (chk_sr_expiry).", nameof(expiresAt));
        }

        return new SigningRequest
        {
            Id = Guid.CreateVersion7(createdAt),
            OfficerId = signer.OfficerId,
            CitizenId = signer.CitizenId,
            BindingId = bindingId,
            ProviderCode = providerCode,
            ProviderRequestRef = providerRequestRef,
            ActionCode = target.ActionCode,
            TargetType = target.TargetType,
            TargetId = target.TargetId,
            TargetVersion = target.TargetVersion,
            CanonicalJson = [.. canonicalJson],
            SignedDigest = SHA256.HashData(canonicalJson),
            CanonicalizationVersion = canonicalizationVersion,
            DisplayText = displayText,
            Status = SigningRequestStatus.PendingStatus,
            ExpiresAt = expiresAt,
            CreatedAt = createdAt,
            Version = 1,
        };
    }

    /// <summary>Đã quá hạn tại <paramref name="now"/>.</summary>
    public bool IsOverdueAt(DateTimeOffset now) => now >= ExpiresAt;

    /// <summary>
    /// Nhà cung cấp đã ký và bản ghi chữ ký đã khớp mã băm, người ký (QT-SR6). <paramref name="signatureId"/> là
    /// mã do nhà cung cấp cấp, không bao giờ do service sinh (QT-SR8).
    /// </summary>
    public void MarkSigned(string signatureId, string certificateSerial, DateTimeOffset? signedAt, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signatureId);
        if (!SignerCertificateBinding.IsCanonicalSerial(certificateSerial))
        {
            throw new ArgumentException("certificate_serial phải ở dạng chuẩn (chk_sr_serial).", nameof(certificateSerial));
        }

        Complete(SigningRequestStatus.SignedStatus, null, now);
        SignatureId = signatureId;
        CertificateSerial = certificateSerial;
        SignedAt = signedAt;
    }

    /// <summary>Từ chối với mã lý do.</summary>
    public void Reject(string reason, DateTimeOffset now) => Complete(SigningRequestStatus.RejectedStatus, reason, now);

    /// <summary>Hết hạn mà chưa xác nhận (QT-SR5).</summary>
    public void Expire(DateTimeOffset now) => Expire(now, SigningRequestReasons.ExpiredUnconfirmed);

    /// <summary>Hết hạn với mã lý do <paramref name="reason"/> (<c>expired_unconfirmed</c> hoặc <c>cancelled_by_relying_party</c>, QT-SR10).</summary>
    public void Expire(DateTimeOffset now, string reason)
    {
        if (reason is not (SigningRequestReasons.ExpiredUnconfirmed or SigningRequestReasons.CancelledByRelyingParty))
        {
            throw new ArgumentException("Mã lý do hết hạn không thuộc danh mục QT-SR10.", nameof(reason));
        }

        Complete(SigningRequestStatus.ExpiredStatus, reason, now);
    }

    private void Complete(string status, string? reason, DateTimeOffset now)
    {
        if (!IsPending)
        {
            throw new InvalidOperationException("Yêu cầu ký đã kết thúc, không đổi trạng thái nữa (trg_sr_update).");
        }

        Status = status;
        StatusReason = reason;
        CompletedAt = now;
        Version++;
    }
}
