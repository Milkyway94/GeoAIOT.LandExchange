using System.Text.Json.Nodes;
using Gddd.Document.Domain;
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
public sealed record CaseAccess(
    Guid CaseId,
    string CaseCode,
    CaseType CaseType,
    CaseState State,
    string AdminUnitCode,
    Guid? CreatedByCitizenId,
    IReadOnlyList<CaseParty> Parties);

/// <summary>Tra khoá kiểm quyền của hồ sơ qua gRPC CaseAccessService.</summary>
public interface ICaseAccessDirectory
{
    /// <summary>Hồ sơ; null khi transaction-service trả NOT_FOUND.</summary>
    Task<CaseAccess?> FindAsync(Guid caseId, CancellationToken cancellationToken);
}

/// <summary>Kho đối tượng (MinIO, giao thức S3). Khoá đối tượng không bao giờ rời service (QT-C11).</summary>
public interface IObjectStorage
{
    /// <summary>Ghi một đối tượng mới. Khoá luôn là khoá mới; không ghi đè đối tượng đã có (QT-C10).</summary>
    Task PutAsync(string key, Stream content, long length, string contentType, ReadOnlyMemory<byte> sha256, CancellationToken cancellationToken);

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

    /// <summary>Danh mục loại giấy tờ theo sort_order.</summary>
    Task<PageResult<DocumentType>> ListDocumentTypesAsync(PageRequest page, CancellationToken cancellationToken);

    /// <summary>Loại giấy tờ đang dùng áp cho một hình thức giao dịch, theo sort_order.</summary>
    Task<IReadOnlyList<DocumentType>> ListDocumentTypesForAsync(CaseType caseType, CancellationToken cancellationToken);

    /// <summary>Bản mới nhất của một loại giấy tờ trong hồ sơ mà ngữ cảnh hiện hành thấy được.</summary>
    Task<CaseDocument?> FindLatestVersionAsync(Guid caseId, string documentTypeCode, CancellationToken cancellationToken);

    /// <summary>Giấy tờ của hồ sơ, mới nhất trước.</summary>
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
