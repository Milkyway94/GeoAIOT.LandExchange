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

    /// <summary>
    /// Tạo phiên bản tải lên của công dân. <paramref name="previous"/> là bản mới nhất cùng hồ sơ, cùng
    /// loại giấy tờ (null khi tải lần đầu): bản mới lấy version_no kế tiếp và trỏ supersedes_id về bản cũ;
    /// bản cũ giữ nguyên để truy vết (QT-C10).
    /// </summary>
    public static CaseDocument UploadByCitizen(
        Guid id,
        Guid caseId,
        DocumentType type,
        CaseDocument? previous,
        StoredFile file,
        SignatureCheck signature,
        Guid? supplementRequestId,
        Guid citizenId,
        DateTimeOffset uploadedAt)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(signature);
        if (id == Guid.Empty || caseId == Guid.Empty || citizenId == Guid.Empty)
        {
            throw new ArgumentException("Mã giấy tờ, hồ sơ, công dân không được rỗng.");
        }

        if (previous is not null && (previous.CaseId != caseId || previous.DocumentTypeCode != type.Code))
        {
            throw new ArgumentException("Bản trước phải cùng hồ sơ và cùng loại giấy tờ.", nameof(previous));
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
            previous is null ? 1 : previous.VersionNo + 1,
            previous?.Id,
            file,
            signature,
            supplementRequestId,
            citizenId,
            null,
            uploadedAt);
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
