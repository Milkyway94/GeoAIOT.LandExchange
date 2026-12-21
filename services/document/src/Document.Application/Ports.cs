using System.Text.Json.Nodes;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Outbox;

namespace Gddd.Document.Application;

/// <summary>Một bên của hồ sơ, chỉ khoá định danh (CasePartyRef của CaseAccessService).</summary>
/// <param name="CitizenId">case_party.citizen_id.</param>
/// <param name="DelegationId">case_party.delegation_id: bên này hành động theo uỷ quyền.</param>
public sealed record CaseParty(Guid? CitizenId, Guid? DelegationId);

/// <summary>Khoá kiểm quyền của một hồ sơ, đọc từ transaction-service (không đọc chéo schema, ADR-001).</summary>
/// <param name="CaseId">transaction_case.id.</param>
/// <param name="CaseCode">transaction_case.case_code.</param>
/// <param name="CaseType">Hình thức giao dịch.</param>
/// <param name="State">Trạng thái.</param>
/// <param name="AdminUnitCode">Phường, xã nơi có thửa đất (AC-001).</param>
/// <param name="CreatedByCitizenId">Công dân lập hồ sơ.</param>
/// <param name="Parties">Các bên.</param>
/// <param name="CompletedAt">Thời điểm hồ sơ vào completed (T4.C1, QT-RT8); null khi chưa hoàn tất.</param>
/// <param name="DecisionIssuedAt">Thời điểm ban hành quyết định về nội dung (T4.C1, QT-RT8); null khi chưa có.</param>
public sealed record CaseAccess(
    Guid CaseId,
    string CaseCode,
    CaseType CaseType,
    CaseState State,
    string AdminUnitCode,
    Guid? CreatedByCitizenId,
    IReadOnlyList<CaseParty> Parties,
    DateTimeOffset? CompletedAt = null,
    DateTimeOffset? DecisionIssuedAt = null,
    Guid? ParcelId = null,
    Guid? CreatedViaDelegationId = null);

/// <summary>Kết quả kiểm uỷ quyền cho một hành động công dân (AccessService.CheckDelegation).</summary>
/// <param name="Allowed">Uỷ quyền đang hiệu lực, đúng phạm vi hành động và thửa.</param>
/// <param name="DelegationId">Dòng uỷ quyền thoả; null khi không cho phép.</param>
public sealed record DelegationCheck(bool Allowed, Guid? DelegationId);

/// <summary>Kiểm uỷ quyền công dân qua identity-service (AccessService.CheckDelegation).</summary>
public interface IDelegationChecker
{
    /// <summary>Kiểm principal uỷ quyền cho agent thực hiện action trên parcel (null: mọi thửa); lỗi gRPC thành INTEGRATION_UNAVAILABLE.</summary>
    Task<DelegationCheck> CheckAsync(
        Guid principalCitizenId, Guid agentCitizenId, string action, Guid? parcelId, CancellationToken cancellationToken);
}

/// <summary>Tra khoá kiểm quyền của hồ sơ qua gRPC CaseAccessService.</summary>
public interface ICaseAccessDirectory
{
    /// <summary>Hồ sơ; null khi transaction-service trả NOT_FOUND.</summary>
    Task<CaseAccess?> FindAsync(Guid caseId, CancellationToken cancellationToken);
}

/// <summary>Thông tin một đối tượng đã lưu (không đọc nội dung).</summary>
/// <param name="Length">Kích thước.</param>
/// <param name="Metadata">Siêu dữ liệu người dùng (x-amz-meta-*), tên chữ thường, giá trị ASCII.</param>
public sealed record StoredObjectInfo(long Length, IReadOnlyDictionary<string, string> Metadata);

/// <summary>Kho đối tượng (MinIO, giao thức S3). Khoá đối tượng không bao giờ rời service (QT-C11).</summary>
public interface IObjectStorage
{
    /// <summary>
    /// Ghi một đối tượng mới kèm siêu dữ liệu. Khoá luôn là khoá mới; không ghi đè đối tượng đã có (QT-C10):
    /// đối tượng đã có thì CONFLICT_DUPLICATE.
    /// </summary>
    Task PutAsync(
        string key,
        Stream content,
        long length,
        string contentType,
        ReadOnlyMemory<byte> sha256,
        IReadOnlyDictionary<string, string>? metadata,
        CancellationToken cancellationToken);

    /// <summary>Thông tin đối tượng; null khi chưa có.</summary>
    Task<StoredObjectInfo?> HeadAsync(string key, CancellationToken cancellationToken);

    /// <summary>Xoá đối tượng mồ côi khi giao dịch cơ sở dữ liệu không thành.</summary>
    Task DeleteAsync(string key, CancellationToken cancellationToken);

    /// <summary>Đọc lại nội dung đối tượng (kiểm toàn vẹn, kiểm thử).</summary>
    Task<byte[]> GetAsync(string key, CancellationToken cancellationToken);

    /// <summary>Liên kết tải có thời hạn (presigned GET).</summary>
    Uri PresignGet(string key, TimeSpan lifetime, DateTimeOffset now);

    /// <summary>Kho sẵn sàng (bucket tồn tại, đăng nhập được).</summary>
    Task<bool> IsReadyAsync(CancellationToken cancellationToken);
}

/// <summary>Kết luận kiểm chữ ký trên tệp PDF.</summary>
public enum PdfSignatureOutcome
{
    /// <summary>Mọi chữ ký hợp lệ, chuỗi tin cậy, chưa bị thu hồi.</summary>
    Valid,

    /// <summary>Có chữ ký không hợp lệ.</summary>
    Invalid,

    /// <summary>Chứng thư hết hạn tại thời điểm kiểm và không có dấu thời gian tin cậy.</summary>
    Expired,

    /// <summary>Tệp không có chữ ký số.</summary>
    NotSigned,
}

/// <summary>Kết quả kiểm chữ ký PDF.</summary>
/// <param name="Outcome">Kết luận.</param>
/// <param name="Info">Bằng chứng kiểm (ghi vào signature_info): chứng thư, thời điểm, kết quả OCSP hoặc CRL.</param>
public sealed record PdfSignatureVerification(PdfSignatureOutcome Outcome, JsonObject Info);

/// <summary>
/// Kiểm chữ ký PAdES trên tệp PDF: chuỗi chứng thư tới gốc tin cậy, hiệu lực, mục đích dùng khoá, thu hồi
/// qua OCSP với CRL làm dự phòng (docs/05 mục 5.16). Không kiểm được thu hồi (OCSP và CRL đều không phản
/// hồi) thì ném INTEGRATION_UNAVAILABLE.
/// </summary>
public interface IPdfSignatureVerifier
{
    /// <summary>Kiểm mọi chữ ký trong tệp.</summary>
    Task<PdfSignatureVerification> VerifyAsync(ReadOnlyMemory<byte> pdf, CancellationToken cancellationToken);
}

/// <summary>Yêu cầu phân trang (docs/04 mục 1.2).</summary>
/// <param name="Page">Trang, từ 1.</param>
/// <param name="PageSize">Cỡ trang, 1–100.</param>
public sealed record PageRequest(int Page, int PageSize)
{
    /// <summary>Cỡ trang mặc định.</summary>
    public const int DefaultPageSize = 20;

    /// <summary>Cỡ trang lớn nhất.</summary>
    public const int MaxPageSize = 100;

    /// <summary>Số dòng bỏ qua.</summary>
    public int Skip => (Page - 1) * PageSize;

    /// <summary>Tạo từ tham số truy vấn; ngoài miền thì VALIDATION_FAILED.</summary>
    public static PageRequest From(int? page, int? pageSize)
    {
        var p = page ?? 1;
        var s = pageSize ?? DefaultPageSize;
        if (p < 1)
        {
            throw new Gddd.Errors.GdddException(Gddd.Errors.ErrorCodes.ValidationFailed, details: [new Gddd.Errors.ErrorDetail("page", "out_of_range")]);
        }

        if (s is < 1 or > MaxPageSize)
        {
            throw new Gddd.Errors.GdddException(Gddd.Errors.ErrorCodes.ValidationFailed, details: [new Gddd.Errors.ErrorDetail("page_size", "out_of_range")]);
        }

        return new PageRequest(p, s);
    }
}

/// <summary>Một trang kết quả.</summary>
/// <typeparam name="T">Kiểu phần tử.</typeparam>
/// <param name="Items">Phần tử.</param>
/// <param name="TotalItems">Tổng số.</param>
public sealed record PageResult<T>(IReadOnlyList<T> Items, int TotalItems);

/// <summary>
/// Đọc ghi schema document trong một đơn vị công việc. Mọi truy vấn đi qua DbContext có bộ lọc phạm vi
/// (Gddd.DataScope): ngữ cảnh không xem được nội dung hồ sơ (system_admin) không thấy case_document nào,
/// công dân chỉ thấy tệp mình tải (chính sách p_case_document_citizen).
/// </summary>
public interface IDocumentStore
{
    /// <summary>Loại giấy tờ theo mã; null khi không có.</summary>
    Task<DocumentType?> FindDocumentTypeAsync(string code, CancellationToken cancellationToken);

    /// <summary>Loại giấy tờ theo mã, có theo dõi thay đổi để sửa (QT-RT6b); null khi không có.</summary>
    Task<DocumentType?> FindDocumentTypeForUpdateAsync(string code, CancellationToken cancellationToken);

    /// <summary>Mã dòng danh mục thời hạn lưu trữ có trong retention_policy không (QT-RT6b).</summary>
    Task<bool> RetentionPolicyExistsAsync(string code, CancellationToken cancellationToken);

    /// <summary>Danh mục loại giấy tờ theo sort_order.</summary>
    Task<PageResult<DocumentType>> ListDocumentTypesAsync(PageRequest page, CancellationToken cancellationToken);

    /// <summary>Loại giấy tờ đang dùng áp cho một hình thức giao dịch, theo sort_order.</summary>
    Task<IReadOnlyList<DocumentType>> ListDocumentTypesForAsync(CaseType caseType, CancellationToken cancellationToken);

    /// <summary>
    /// Đầu chuỗi phiên bản của (hồ sơ, loại giấy tờ) qua hàm document.case_document_version_head: tính bản
    /// của mọi bên và bản đã rút, dù ngữ cảnh hiện hành (công dân) không thấy các dòng đó (T2.C2, CC-151).
    /// </summary>
    Task<VersionHead> GetVersionHeadAsync(Guid caseId, string documentTypeCode, CancellationToken cancellationToken);

    /// <summary>Giấy tờ chưa rút của hồ sơ mà ngữ cảnh hiện hành thấy được, mới nhất trước.</summary>
    Task<IReadOnlyList<CaseDocument>> ListCaseDocumentsAsync(Guid caseId, CancellationToken cancellationToken);

    /// <summary>Giấy tờ theo mã.</summary>
    Task<IReadOnlyList<CaseDocument>> FindDocumentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>Thêm giấy tờ mới.</summary>
    void Add(CaseDocument document);

    /// <summary>Ghi bản ghi kiểm toán vào outbox, cùng giao dịch với thay đổi nghiệp vụ.</summary>
    Guid RecordAudit(AuditEntry entry, EventActor actor, string? requestId, DateTimeOffset occurredAt);

    /// <summary>Lưu trong một giao dịch. Trùng (case_id, document_type_code, version_no) thì CONFLICT_DUPLICATE.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>Kết quả ký PAdES phiếu quyết định.</summary>
/// <param name="SignedPdf">Tệp đã ký, đã gắn dấu thời gian.</param>
/// <param name="KeyId">Hồ sơ khoá ở dịch vụ ký.</param>
/// <param name="CertificateSerial">Số sê-ri chứng thư ký (hex chữ thường).</param>
/// <param name="CertificateSubject">Chủ thể chứng thư ký.</param>
/// <param name="TimestampedAt">Thời điểm trong dấu thời gian RFC 3161.</param>
/// <param name="TsaSubject">Chủ thể chứng thư TSA.</param>
public sealed record DecisionSignature(
    byte[] SignedPdf,
    string KeyId,
    string CertificateSerial,
    string CertificateSubject,
    DateTimeOffset TimestampedAt,
    string? TsaSubject);

/// <summary>
/// Ký PAdES (B-T: chữ ký kèm dấu thời gian RFC 3161) phiếu quyết định qua dịch vụ ký từ xa. Khoá bí mật
/// không rời dịch vụ ký. Dịch vụ ký hay TSA không phản hồi: INTEGRATION_UNAVAILABLE.
/// </summary>
public interface IDecisionDocumentSigner
{
    /// <summary>Ký <paramref name="pdf"/>; <paramref name="reason"/> ghi vào /Reason của chữ ký.</summary>
    Task<DecisionSignature> SignAsync(byte[] pdf, string reason, CancellationToken cancellationToken);
}

/// <summary>Kết quả kiểm một chữ ký số cá nhân của cán bộ.</summary>
/// <param name="Valid">Hợp lệ.</param>
/// <param name="FailureReason">Lý do khi không hợp lệ.</param>
/// <param name="SignedAt">Thời điểm ký theo dịch vụ ký.</param>
/// <param name="Evidence">Bằng chứng kiểm (chứng thư, thu hồi); không chứa khoá hay mã PIN.</param>
public sealed record OfficerSignatureCheck(bool Valid, string? FailureReason, DateTimeOffset? SignedAt, JsonObject Evidence)
{
    /// <summary>
    /// Mã lỗi chương 04 của kết quả: null khi hợp lệ, <see cref="ErrorCodes.AuthSignatureInvalid"/> khi chữ ký sai,
    /// chứng thư hết hạn, bị thu hồi, không thuộc người ký hoặc không khớp bản băm dạng chuẩn (docs/09 mục 9.4a).
    /// Không kiểm được thu hồi thì không có kết quả này mà là INTEGRATION_UNAVAILABLE (CC-148).
    /// </summary>
    public string? ErrorCode => Valid ? null : ErrorCodes.AuthSignatureInvalid;

    /// <summary>Không hợp lệ thì ném <see cref="ErrorCodes.AuthSignatureInvalid"/> kèm lý do ở trường signature.</summary>
    public void ThrowIfInvalid()
    {
        if (!Valid)
        {
            throw new GdddException(ErrorCodes.AuthSignatureInvalid, details: [new ErrorDetail("signature", FailureReason ?? "invalid")]);
        }
    }
}

/// <summary>
/// Kiểm chữ ký số cá nhân của cán bộ theo signature_id của luồng ký từ xa (QT-R7): lấy bản ghi chữ ký từ
/// dịch vụ ký, kiểm giá trị chữ ký trên đúng giá trị băm, chuỗi chứng thư, mục đích dùng khoá, thu hồi, đúng
/// số sê-ri và đúng người ký theo docs/04 QT-SIG6 (T2.5g theo hợp đồng T2.C11): cán bộ phải có dòng
/// signer_certificate_binding active trùng tổ chức cấp và số sê-ri (evidence <c>signer_binding = registry</c>,
/// <c>binding_id</c>); công dân (nhánh sửa ở T2.C12): chứng thư đã gắn cho một cán bộ thì <c>signer_mismatch</c>, có số
/// định danh thì so với số lấy qua GetCitizenSignerIdentity (<c>national_id</c>), không có thì theo
/// <c>Signatures:CitizenCertificateIdentity</c> (<c>signer_identity_unverifiable</c> mặc định, hoặc
/// <c>not_checked_cc189</c>) (CẦN CHỐT: CC-176, CC-189, CC-192). Không kiểm được thu hồi: INTEGRATION_UNAVAILABLE (CC-148).
/// </summary>
public interface IOfficerSignatureVerifier
{
    /// <summary>Kiểm chữ ký.</summary>
    Task<OfficerSignatureCheck> VerifyAsync(
        string signatureId, string certificateSerial, SignatureSigner signer, ReadOnlyMemory<byte> signedDigest, CancellationToken cancellationToken);
}

/// <summary>
/// Sổ các lần kiểm chữ ký số cá nhân có đối tượng được ký (document.officer_signature_verification, V004,
/// docs/03 mục 6.4a). Ghi trong giao dịch riêng của lần kiểm, trước khi trả phản hồi.
/// </summary>
public interface ISignatureVerificationLog
{
    /// <summary>Ghi một lần kiểm; lỗi CSDL (kể cả chính sách hàng chặn) ném nguyên ngoại lệ cho bên gọi xử lý.</summary>
    Task RecordAsync(OfficerSignatureVerification verification, CancellationToken cancellationToken);
}

/// <summary>
/// Giới hạn kích thước tệp nhận qua gRPC nội bộ. CẦN CHỐT: T2.7-SCAN-STORAGE (CC-163) — mặc định là giới hạn
/// thông điệp mặc định của gRPC (4 MB) mà CC-163 nêu, đổi trong cấu hình mục <c>Documents</c>.
/// </summary>
public sealed class InternalFileLimits
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Documents";

    /// <summary>Giới hạn thông điệp mặc định của gRPC.</summary>
    public const long GrpcDefaultMessageBytes = 4L * 1024 * 1024;

    /// <summary>Kích thước lớn nhất của bản scan văn bản ngăn chặn (StoreRestrictionScan).</summary>
    public long RestrictionScanMaxBytes { get; set; } = GrpcDefaultMessageBytes;

    /// <summary>Kích thước lớn nhất của phiếu quyết định chưa ký (SignDocument).</summary>
    public long DecisionPdfMaxBytes { get; set; } = GrpcDefaultMessageBytes;

    /// <summary>Kích thước lớn nhất của văn bản uỷ quyền công chứng (StoreDelegationDeed). Đề xuất của service: 4 MiB.</summary>
    public long DelegationDeedMaxBytes { get; set; } = GrpcDefaultMessageBytes;
}
