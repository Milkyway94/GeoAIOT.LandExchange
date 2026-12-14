using Gddd.DataScope;
using Gddd.Errors;

namespace Gddd.Document.Domain;

/// <summary>
/// Giấy tờ kèm theo hồ sơ (bảng document.case_document, docs/03 mục 6.4). Là nội dung hồ sơ nghiệp vụ:
/// quản trị hệ thống không đọc được (ràng buộc 9; bộ lọc <see cref="ICaseContent"/> và chính sách hàng
/// p_case_document_content). Tải lại cùng loại giấy tờ tạo phiên bản mới, không ghi đè (QT-C10).
/// </summary>
public sealed class CaseDocument : ICaseContent
{
    /// <summary>Độ dài tối đa của tên tệp lưu lại.</summary>
    public const int MaxFileNameLength = 255;

    /// <summary>Cho EF Core.</summary>
    private CaseDocument()
    {
        DocumentTypeCode = string.Empty;
        FileName = string.Empty;
        StorageKey = string.Empty;
        MimeType = string.Empty;
        Sha256 = [];
        SignatureInfo = "{}";
    }

    private CaseDocument(
        Guid id,
        Guid caseId,
        string documentTypeCode,
        int versionNo,
        Guid? supersedesId,
        StoredFile file,
        SignatureCheck signature,
        Guid? supplementRequestId,
        Guid? uploadedByCitizenId,
        Guid? uploadedByOfficerId,
        DateTimeOffset uploadedAt)
    {
        Id = id;
        CaseId = caseId;
        DocumentTypeCode = documentTypeCode;
        VersionNo = versionNo;
        SupersedesId = supersedesId;
        FileName = file.FileName;
        StorageKey = file.StorageKey;
        MimeType = file.MimeType;
        SizeBytes = file.SizeBytes;
        Sha256 = [.. file.Sha256];
        SignatureStatus = signature.Status;
        SignatureInfo = signature.InfoJson;
        // QT-C12: chứng thư hết hạn thì yêu cầu nộp lại.
        ReviewStatus = signature.Status == DocumentSignatureStatus.Expired
            ? DocumentReviewStatus.ResubmitRequired
            : DocumentReviewStatus.Pending;
        SupplementRequestId = supplementRequestId;
        UploadedByCitizenId = uploadedByCitizenId;
        UploadedByOfficerId = uploadedByOfficerId;
        UploadedAt = uploadedAt;
    }

    /// <summary>id.</summary>
    public Guid Id { get; private set; }

    /// <summary>case_id.</summary>
    public Guid CaseId { get; private set; }

    /// <summary>document_type_code.</summary>
    public string DocumentTypeCode { get; private set; }

    /// <summary>version_no: phiên bản nghiệp vụ v1, v2...</summary>
    public int VersionNo { get; private set; }

    /// <summary>supersedes_id: bản bị phiên bản này thay.</summary>
    public Guid? SupersedesId { get; private set; }

    /// <summary>file_name.</summary>
    public string FileName { get; private set; }

    /// <summary>storage_key: khoá đối tượng MinIO; không bao giờ trả ra ngoài service (QT-C11).</summary>
    public string StorageKey { get; private set; }

    /// <summary>mime_type (theo nội dung tệp, không theo khai báo của trình duyệt).</summary>
    public string MimeType { get; private set; }

    /// <summary>size_bytes.</summary>
    public long SizeBytes { get; private set; }

    /// <summary>sha256 (32 byte).</summary>
    public byte[] Sha256 { get; private set; }

    /// <summary>signature_status.</summary>
    public DocumentSignatureStatus SignatureStatus { get; private set; }

    /// <summary>signature_info (jsonb).</summary>
    public string SignatureInfo { get; private set; }

    /// <summary>ocr_confidence: giai đoạn 1 luôn null (QT-C13a).</summary>
    public decimal? OcrConfidence { get; private set; }

    /// <summary>review_status.</summary>
    public DocumentReviewStatus ReviewStatus { get; private set; }

    /// <summary>review_note.</summary>
    public string? ReviewNote { get; private set; }

    /// <summary>reviewed_by.</summary>
    public Guid? ReviewedBy { get; private set; }

    /// <summary>reviewed_at.</summary>
    public DateTimeOffset? ReviewedAt { get; private set; }

    /// <summary>supplement_request_id.</summary>
    public Guid? SupplementRequestId { get; private set; }

    /// <summary>uploaded_by_citizen_id.</summary>
    public Guid? UploadedByCitizenId { get; private set; }

    /// <summary>uploaded_by_officer_id.</summary>
    public Guid? UploadedByOfficerId { get; private set; }

    /// <summary>uploaded_at.</summary>
    public DateTimeOffset UploadedAt { get; private set; }

    /// <summary>version (khoá lạc quan, khác version_no).</summary>
    public int Version { get; private set; } = 1;

    /// <summary>withdrawn_at: công dân đã rút giấy tờ (xoá mềm, T2.C2). Dòng và tệp giữ lại.</summary>
    public DateTimeOffset? WithdrawnAt { get; private set; }

    /// <summary>withdrawn_by_citizen_id.</summary>
    public Guid? WithdrawnByCitizenId { get; private set; }

    /// <summary>Đã rút.</summary>
    public bool IsWithdrawn => WithdrawnAt is not null;

    /// <summary>destroyed_at (V007, QT-RT11): tệp đã tiêu huỷ theo quyết định ở retention_due_item; dòng giữ lại.</summary>
    public DateTimeOffset? DestroyedAt { get; private set; }

    /// <summary>destroyed_by_due_item_id: mục đến hạn mang quyết định tiêu huỷ.</summary>
    public Guid? DestroyedByDueItemId { get; private set; }

    /// <summary>Tệp đã tiêu huỷ.</summary>
    public bool IsDestroyed => DestroyedAt is not null;

    /// <summary>
    /// Ghi dấu đã tiêu huỷ (QT-RT11) sau khi tệp đã xoá khỏi kho đối tượng, cùng giao dịch chuyển mục sang destroyed.
    /// Đã đặt thì không đổi (trg_case_document_destroyed).
    /// </summary>
    public void MarkDestroyed(Guid dueItemId, DateTimeOffset at)
    {
        if (dueItemId == Guid.Empty)
        {
            throw new ArgumentException("Mã mục đến hạn không được rỗng.", nameof(dueItemId));
        }

        if (IsDestroyed)
        {
            return;
        }

        DestroyedAt = at;
        DestroyedByDueItemId = dueItemId;
        Version++;
    }

    /// <summary>
    /// Tạo phiên bản tải lên của công dân. <paramref name="head"/> là đầu chuỗi phiên bản của (hồ sơ, loại
    /// giấy tờ) đọc qua hàm document.case_document_version_head, tính cả bản do bên khác của hồ sơ tải và bản
    /// đã rút: bản mới lấy version_no kế tiếp và trỏ supersedes_id về bản mới nhất; bản cũ giữ nguyên để truy
    /// vết (QT-C10). Số phiên bản không bao giờ dùng lại.
    /// </summary>
    public static CaseDocument UploadByCitizen(
        Guid id,
        Guid caseId,
        DocumentType type,
        VersionHead head,
        StoredFile file,
        SignatureCheck signature,
        Guid? supplementRequestId,
        Guid citizenId,
        DateTimeOffset uploadedAt)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(head);
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(signature);
        if (id == Guid.Empty || caseId == Guid.Empty || citizenId == Guid.Empty)
        {
            throw new ArgumentException("Mã giấy tờ, hồ sơ, công dân không được rỗng.");
        }

        if (!type.RequiresDigitalSignature && signature.Status != DocumentSignatureStatus.NotApplicable)
        {
            throw new ArgumentException("Loại giấy tờ không yêu cầu ký số thì trạng thái chữ ký là not_applicable.", nameof(signature));
        }

        if (type.RequiresDigitalSignature && signature.Status == DocumentSignatureStatus.NotApplicable)
        {
            throw new ArgumentException("Loại giấy tờ yêu cầu ký số phải có kết quả kiểm chữ ký.", nameof(signature));
        }

        return new CaseDocument(
            id,
            caseId,
            type.Code,
            head.NextVersionNo,
            head.LatestId,
            file,
            signature,
            supplementRequestId,
            citizenId,
            null,
            uploadedAt);
    }

    /// <summary>
    /// Công dân rút giấy tờ mình đã tải (DELETE /cases/{id}/documents/{doc_id}, T2.C2): chỉ người tải, chỉ
    /// bản chưa rút, chỉ bản cán bộ chưa xem xét (bản hệ thống tự đánh dấu resubmit_required vì chứng thư hết
    /// hạn vẫn rút được). Không xoá dòng, không xoá tệp; trigger
    /// trg_case_document_withdrawn chặn bỏ rút ở tầng cơ sở dữ liệu. Trạng thái hồ sơ (nháp, chờ bổ sung) do
    /// lệnh kiểm qua transaction-service.
    /// </summary>
    public void Withdraw(Guid citizenId, DateTimeOffset at)
    {
        if (citizenId == Guid.Empty || UploadedByCitizenId != citizenId)
        {
            // Không lộ sự tồn tại của giấy tờ người khác tải (docs/06 mục 7.1).
            throw new GdddException(ErrorCodes.NotFound);
        }

        if (IsWithdrawn)
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        if (IsDestroyed)
        {
            // QT-RT11: mọi thao tác trên tệp đã tiêu huỷ trả 410 DOCUMENT_DESTROYED.
            throw new GdddException(ErrorCodes.DocumentDestroyed);
        }

        if (ReviewedBy is not null || ReviewStatus is DocumentReviewStatus.Accepted or DocumentReviewStatus.Rejected)
        {
            // CẦN CHỐT: T2.5b-WITHDRAW-REVIEWED — giấy tờ cán bộ đã xem xét là bằng chứng của bước thẩm định,
            // tạm không cho rút. Người trả lời: Văn phòng Đăng ký đất đai.
            throw new GdddException(ErrorCodes.CaseInvalidTransition, "Giấy tờ đã được cán bộ xem xét, không rút được.");
        }

        WithdrawnAt = at;
        WithdrawnByCitizenId = citizenId;
        Version++;
    }

    /// <summary>
    /// Gắn giấy tờ vào một yêu cầu bổ sung (LinkSupplementDocuments). Idempotent với đúng yêu cầu đã gắn;
    /// đã gắn yêu cầu khác thì không đổi.
    /// </summary>
    /// <returns>true khi có thay đổi.</returns>
    public bool LinkSupplement(Guid supplementRequestId)
    {
        if (supplementRequestId == Guid.Empty)
        {
            throw new GdddException(ErrorCodes.ValidationFailed);
        }

        if (IsWithdrawn)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, "Giấy tờ đã rút.");
        }

        if (SupplementRequestId == supplementRequestId)
        {
            return false;
        }

        if (SupplementRequestId is not null)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, "Giấy tờ đã gắn với một yêu cầu bổ sung khác.");
        }

        SupplementRequestId = supplementRequestId;
        Version++;
        return true;
    }
}

/// <summary>Tệp đã lưu ở kho đối tượng.</summary>
/// <param name="FileName">Tên tệp gốc đã làm sạch.</param>
/// <param name="StorageKey">Khoá đối tượng.</param>
/// <param name="MimeType">Kiểu nội dung xác định theo nội dung tệp.</param>
/// <param name="SizeBytes">Kích thước.</param>
/// <param name="Sha256">Băm SHA-256 nội dung (32 byte).</param>
public sealed record StoredFile(string FileName, string StorageKey, string MimeType, long SizeBytes, IReadOnlyList<byte> Sha256)
{
    /// <summary>Băm dạng hex chữ thường.</summary>
    public string Sha256Hex => Convert.ToHexStringLower([.. Sha256]);
}

/// <summary>Kết quả kiểm chữ ký lưu vào case_document.</summary>
/// <param name="Status">signature_status.</param>
/// <param name="InfoJson">signature_info dạng JSON.</param>
public sealed record SignatureCheck(DocumentSignatureStatus Status, string InfoJson)
{
    /// <summary>Loại giấy tờ không yêu cầu ký số.</summary>
    public static SignatureCheck NotApplicable { get; } = new(DocumentSignatureStatus.NotApplicable, "{}");
}

/// <summary>
/// Đầu chuỗi phiên bản của một loại giấy tờ trong hồ sơ (hàm document.case_document_version_head, T2.C2).
/// Tính mọi bản của mọi bên và cả bản đã rút; không mang cột nội dung nào.
/// </summary>
public sealed record VersionHead
{
    /// <summary>Chưa có bản nào.</summary>
    public static VersionHead Empty { get; } = new(null, 0);

    /// <summary>Tạo đầu chuỗi.</summary>
    /// <param name="latestId">Mã bản mới nhất; null khi chưa có.</param>
    /// <param name="latestVersionNo">Số phiên bản của bản mới nhất; 0 khi chưa có.</param>
    public VersionHead(Guid? latestId, int latestVersionNo)
    {
        if (latestVersionNo < 0 || (latestId is null) != (latestVersionNo == 0))
        {
            throw new ArgumentException("Đầu chuỗi phiên bản không nhất quán.", nameof(latestVersionNo));
        }

        LatestId = latestId;
        LatestVersionNo = latestVersionNo;
    }

    /// <summary>Mã bản mới nhất (supersedes_id của bản kế tiếp).</summary>
    public Guid? LatestId { get; }

    /// <summary>Số phiên bản của bản mới nhất.</summary>
    public int LatestVersionNo { get; }

    /// <summary>Số phiên bản kế tiếp.</summary>
    public int NextVersionNo => LatestVersionNo + 1;
}
