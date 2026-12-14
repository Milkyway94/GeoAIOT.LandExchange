using Gddd.Document.Domain;
using Gddd.Outbox;

namespace Gddd.Document.Application.Signing;

/// <summary>Lời mời ký nhà cung cấp đã nhận (POST /ca/v1/sign-requests, docs/05 mục 5.16).</summary>
/// <param name="RequestRef">request_id ở nhà cung cấp.</param>
/// <param name="ExpiresAt">Hạn nhà cung cấp trả về.</param>
public sealed record ProviderSignRequest(string RequestRef, DateTimeOffset ExpiresAt);

/// <summary>Trạng thái một lời mời ở nhà cung cấp (GET /ca/v1/sign-requests/{request_id}).</summary>
/// <param name="Status">pending, signed, rejected, expired (giá trị của nhà cung cấp).</param>
/// <param name="SignatureId">Có khi signed.</param>
/// <param name="Reason">Lý do nhà cung cấp trả khi rejected; có thể vắng.</param>
public sealed record ProviderSignStatus(string Status, string? SignatureId, string? Reason);

/// <summary>
/// Đầu nối yêu cầu ký có xác nhận của người ký ở nhà cung cấp ký từ xa (docs/05 mục 5.16, thêm ở T2.C11).
/// Nhà cung cấp không phản hồi: INTEGRATION_UNAVAILABLE. Giao diện của nhà cung cấp thật: CẦN CHỐT: CC-169.
/// </summary>
public interface IRemoteSigningProvider
{
    /// <summary>Mã nhà cung cấp đã cấu hình (provider_code, máy phát triển <c>ca_mock</c>).</summary>
    string ProviderCode { get; }

    /// <summary>Gửi lời mời ký; null khi nhà cung cấp không có tài khoản ký cho <paramref name="signerRef"/> (404).</summary>
    Task<ProviderSignRequest?> CreateAsync(string signerRef, ReadOnlyMemory<byte> digest, string displayText, TimeSpan expiresIn, CancellationToken cancellationToken);

    /// <summary>Hỏi trạng thái lời mời.</summary>
    Task<ProviderSignStatus> GetAsync(string requestRef, CancellationToken cancellationToken);

    /// <summary>Báo huỷ lời mời đã quá hạn phía sàn; nhà cung cấp không hỗ trợ hoặc lỗi thì bỏ qua (tuỳ chọn ở docs/05).</summary>
    Task CancelAsync(string requestRef, CancellationToken cancellationToken);
}

/// <summary>Kết quả kiểm bản ghi chữ ký của nhà cung cấp trước khi trao <c>signature_id</c> cho client (QT-SR6).</summary>
/// <param name="Matches">Mã băm, giá trị chữ ký và người ký (QT-SIG6) đều khớp.</param>
/// <param name="Reason">Lý do lệch (mã máy đọc) khi không khớp.</param>
/// <param name="CertificateSerial">Số sê-ri dạng chuẩn của chứng thư ký.</param>
/// <param name="SignedAt">Thời điểm ký theo nhà cung cấp.</param>
public sealed record SignatureInspection(bool Matches, string? Reason, string? CertificateSerial, DateTimeOffset? SignedAt);

/// <summary>Kiểm bản ghi chữ ký ở nhà cung cấp theo signature_id: mã băm, giá trị chữ ký, gắn người ký (QT-SIG6).</summary>
public interface ISignatureInspector
{
    /// <summary>Kiểm; nhà cung cấp không phản hồi: INTEGRATION_UNAVAILABLE.</summary>
    Task<SignatureInspection> InspectAsync(string signatureId, SignatureSigner signer, ReadOnlyMemory<byte> signedDigest, CancellationToken cancellationToken);
}

/// <summary>Kết quả kiểm chứng thư của một tài khoản ký ở nhà cung cấp (QT-SB3).</summary>
/// <param name="FailureReason">Null khi dùng được; ngược lại là mã lý do như failure_reason của VerifySignature.</param>
/// <param name="Certificate">Các trường lấy từ chứng thư khi dùng được.</param>
public sealed record CertificateInspection(string? FailureReason, CertificateFacts? Certificate);

/// <summary>
/// Lấy chứng thư từ nhà cung cấp theo provider_signer_ref, kiểm chuỗi tới gốc tin cậy, hiệu lực, mục đích dùng
/// khoá, thu hồi (OCSP rồi CRL). OCSP và CRL đều không phản hồi, hoặc nhà cung cấp không phản hồi:
/// INTEGRATION_UNAVAILABLE.
/// </summary>
public interface ISignerCertificateSource
{
    /// <summary>Lý do khi nhà cung cấp không có <c>provider_signer_ref</c>.</summary>
    public const string NotFoundAtProvider = "provider_signer_ref_not_found";

    /// <summary>Kiểm chứng thư của tài khoản ký.</summary>
    Task<CertificateInspection> InspectAsync(string providerSignerRef, CancellationToken cancellationToken);
}

/// <summary>Danh tính người ký của công dân (AccessService.GetCitizenSignerIdentity, QT-SR3).</summary>
/// <param name="NationalId">
/// Số định danh cá nhân dạng rõ; không ghi nhật ký, không lưu. Null khi identity-service trả không có số định danh
/// (tài khoản chưa định danh mức 2): không có danh tính ký (QT-SR3 <c>no_signer_identity</c>, QT-SIG6
/// <c>signer_identity_unverifiable</c>, task T2.C12).
/// </param>
/// <param name="IsActive">account_status = ACTIVE.</param>
public sealed record CitizenSignerIdentity(string? NationalId, bool IsActive)
{
    /// <summary>Có số định danh dùng làm danh tính ký.</summary>
    public bool HasNationalId => !string.IsNullOrEmpty(NationalId);

    /// <inheritdoc />
    public override string ToString() => "CitizenSignerIdentity { NationalId = ***, IsActive = " + IsActive + " }";
}

/// <summary>
/// Dòng gắn <c>active</c> của <b>mọi</b> cán bộ theo số sê-ri chứng thư (docs/04 QT-SIG6 nhánh công dân bước a, task
/// T2.C12). Đọc dưới phiên <c>system</c> bất kể phiên của người gọi: phiên công dân không đọc được bảng gắn (p_scb_read),
/// đọc dưới phiên đó thì bước a lặng lẽ không chặn gì.
/// </summary>
public interface IOfficerCertificateRegistry
{
    /// <summary>Dòng active mang số sê-ri dạng chuẩn <paramref name="certificateSerial"/>, của mọi cán bộ.</summary>
    Task<IReadOnlyList<SignerCertificateBinding>> ListActiveBySerialAsync(string certificateSerial, CancellationToken cancellationToken);
}

/// <summary>Tra số định danh của công dân qua identity-service (chỉ document-service được gọi).</summary>
public interface ICitizenSignerDirectory
{
    /// <summary>Danh tính; null khi identity-service trả NOT_FOUND. Không gọi được: INTEGRATION_UNAVAILABLE.</summary>
    Task<CitizenSignerIdentity?> GetAsync(Guid citizenId, CancellationToken cancellationToken);
}

/// <summary>Tên hiển thị của cán bộ (OfficerRef: id, full_name, unit_name).</summary>
/// <param name="Id">officer.id.</param>
/// <param name="FullName">Họ tên; null khi không tra được.</param>
/// <param name="UnitName">Đơn vị; null khi không tra được.</param>
public sealed record OfficerName(Guid Id, string? FullName, string? UnitName);

/// <summary>Tra cán bộ qua identity-service (không đọc bảng officer, ADR-001).</summary>
public interface IOfficerDirectory
{
    /// <summary>Cán bộ tồn tại và ACTIVE (QT-SB2).</summary>
    Task<bool> IsActiveAsync(Guid officerId, CancellationToken cancellationToken);

    /// <summary>Tên của nhiều cán bộ; tra không được thì chỉ có id (OfficerRef, common.yaml).</summary>
    Task<IReadOnlyDictionary<Guid, OfficerName>> GetNamesAsync(IReadOnlyCollection<Guid> officerIds, CancellationToken cancellationToken);
}

/// <summary>Vi phạm chỉ mục duy nhất khi lưu (tên chỉ mục của V006).</summary>
public sealed class UniqueConstraintException : Exception
{
    /// <summary>Tạo lỗi.</summary>
    public UniqueConstraintException(string constraintName, Exception innerException)
        : base("Vi phạm chỉ mục duy nhất " + constraintName + ".", innerException) => ConstraintName = constraintName;

    /// <summary>Không dùng.</summary>
    public UniqueConstraintException() : base("Vi phạm chỉ mục duy nhất.") => ConstraintName = string.Empty;

    /// <summary>Không dùng.</summary>
    public UniqueConstraintException(string message) : base(message) => ConstraintName = string.Empty;

    /// <summary>Tên chỉ mục, ví dụ uq_sr_pending_digest.</summary>
    public string ConstraintName { get; }
}

/// <summary>
/// Đọc ghi signing_request và signer_certificate_binding (V006). Phạm vi áp ở tầng truy vấn: mọi đọc yêu cầu ký
/// lọc theo người ký; chính sách hàng p_sr_read, p_scb_read là lớp 2.
/// </summary>
public interface ISigningStore
{
    /// <summary>Yêu cầu ký của đúng người ký; null khi không có hoặc của người khác.</summary>
    Task<SigningRequest?> FindRequestAsync(Guid id, SignatureSigner signer, CancellationToken cancellationToken);

    /// <summary>Yêu cầu pending của người ký cho cùng mã băm (uq_sr_pending_digest).</summary>
    Task<SigningRequest?> FindPendingAsync(SignatureSigner signer, byte[] signedDigest, CancellationToken cancellationToken);

    /// <summary>Yêu cầu pending đã quá hạn (tiến trình nền, phiên system).</summary>
    Task<IReadOnlyList<SigningRequest>> ListOverdueAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken);

    /// <summary>Thêm yêu cầu.</summary>
    void AddRequest(SigningRequest request);

    /// <summary>Một dòng gắn; null khi không có hoặc phiên không đọc được.</summary>
    Task<SignerCertificateBinding?> FindBindingAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Dòng gắn active của cán bộ.</summary>
    /// <summary>Dòng active mang số sê-ri <paramref name="certificateSerial"/> (mọi cán bộ; kiểm trùng trước khi khai).</summary>
    Task<IReadOnlyList<SignerCertificateBinding>> ListActiveBindingsBySerialAsync(string certificateSerial, CancellationToken cancellationToken);

    Task<IReadOnlyList<SignerCertificateBinding>> ListActiveBindingsAsync(Guid officerId, CancellationToken cancellationToken);

    /// <summary>Danh sách gắn, mới nhất trước.</summary>
    Task<PageResult<SignerCertificateBinding>> ListBindingsAsync(Guid? officerId, string? status, PageRequest page, CancellationToken cancellationToken);

    /// <summary>Thêm dòng gắn.</summary>
    void AddBinding(SignerCertificateBinding binding);

    /// <summary>Ghi bản ghi kiểm toán vào outbox cùng giao dịch.</summary>
    Guid RecordAudit(AuditEntry entry, EventActor actor, string? requestId, DateTimeOffset occurredAt);

    /// <summary>
    /// Lưu trong một giao dịch. Vi phạm chỉ mục duy nhất: <see cref="UniqueConstraintException"/>; xung đột
    /// version: CONFLICT_STALE_VERSION.
    /// </summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Bỏ theo dõi mọi thay đổi chưa lưu (sau khi lưu lỗi).</summary>
    void DiscardChanges();
}
