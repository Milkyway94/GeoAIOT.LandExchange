using System.Text.Json.Serialization;
using Gddd.Document.Application;
using Gddd.Document.Domain;

namespace Gddd.Document.Api.Contracts;

/// <summary>Bao dữ liệu một đối tượng: <c>{ "data": ... }</c>.</summary>
public sealed record DataEnvelope<T>(T Data);

/// <summary>Bao danh sách phân trang: <c>{ "data": [...], "meta": PageMeta }</c>.</summary>
public sealed record PageEnvelope<T>(IReadOnlyList<T> Data, PageMeta Meta);

/// <summary>common.yaml#/components/schemas/PageMeta.</summary>
public sealed record PageMeta(int Page, int PageSize, int TotalItems, int TotalPages)
{
    /// <summary>Dựng từ yêu cầu và tổng số.</summary>
    public static PageMeta From(PageRequest request, int totalItems) =>
        new(request.Page, request.PageSize, totalItems, totalItems == 0 ? 0 : (int)Math.Ceiling(totalItems / (double)request.PageSize));
}

/// <summary>Loại giấy tờ rút gọn trong CaseDocument.</summary>
public sealed record DocumentTypeRef(string Code, string Name);

/// <summary>
/// common.yaml#/components/schemas/CaseDocument. Không có storage_key, sha256, signature_info: khoá lưu trữ
/// không bao giờ trả về client; tệp tải qua presigned URL thời hạn 5 phút.
/// </summary>
public sealed record CaseDocumentDto(
    Guid Id,
    DocumentTypeRef DocumentType,
    string FileName,
    int VersionNo,
    long SizeBytes,
    string MimeType,
    string SignatureStatus,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] decimal? OcrConfidence,
    string ReviewStatus,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? ReviewNote,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? DownloadUrl,
    DateTimeOffset DownloadUrlExpiresAt,
    DateTimeOffset UploadedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? DestroyedAt,
    int Version)
{
    /// <summary>Dựng từ kết quả lệnh tải lên.</summary>
    public static CaseDocumentDto From(CaseDocumentView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var d = view.Document;
        return new CaseDocumentDto(
            d.Id,
            new DocumentTypeRef(d.DocumentTypeCode, view.TypeName),
            d.FileName,
            d.VersionNo,
            d.SizeBytes,
            d.MimeType,
            EnumText.ToText(d.SignatureStatus),
            // Giai đoạn 1 luôn null (common.yaml CaseDocument.ocr_confidence).
            null,
            EnumText.ToText(d.ReviewStatus),
            d.ReviewNote,
            // QT-RT11: giấy tờ đã tiêu huỷ không có liên kết tải.
            d.IsDestroyed ? null : view.DownloadUrl.AbsoluteUri,
            view.DownloadUrlExpiresAt,
            d.UploadedAt,
            d.DestroyedAt,
            d.Version);
    }
}

/// <summary>Một loại giấy tờ trong danh mục quản trị (GET /admin/document-types; hợp đồng để mở phần tử).</summary>
public sealed record DocumentTypeDto(
    string Code,
    string Name,
    IReadOnlyList<string> AppliesToCaseTypes,
    bool IsRequired,
    bool RequiresDigitalSignature,
    bool RequiresNotarization,
    int MaxFileSizeMb,
    IReadOnlyList<string> AllowedMimeTypes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? LegalBasis,
    int SortOrder,
    bool IsActive,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? RetentionPolicyCode,
    int Version)
{
    /// <summary>Dựng từ thực thể.</summary>
    public static DocumentTypeDto From(DocumentType type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return new DocumentTypeDto(
            type.Code,
            type.Name,
            [.. type.AppliesToCaseTypes.Select(t => EnumText.ToText(t))],
            type.IsRequired,
            type.RequiresDigitalSignature,
            type.RequiresNotarization,
            type.MaxFileSizeMb,
            type.AllowedMimeTypes,
            type.LegalBasis,
            type.SortOrder,
            type.IsActive,
            type.RetentionPolicyCode,
            type.Version);
    }
}

/// <summary>Kết quả rút giấy tờ (DELETE /cases/{id}/documents/{doc_id}; hợp đồng để mở <c>data</c>).</summary>
public sealed record WithdrawnDocumentDto(Guid Id, DateTimeOffset WithdrawnAt);

/// <summary>Trạng thái sống, sẵn sàng.</summary>
public sealed record HealthDto(string Status);

/// <summary>Bộ tuần tự hoá sinh sẵn, tên trường snake_case theo hợp đồng.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(DataEnvelope<CaseDocumentDto>))]
[JsonSerializable(typeof(DataEnvelope<DocumentTypeDto>))]
[JsonSerializable(typeof(PageEnvelope<DocumentTypeDto>))]
[JsonSerializable(typeof(DataEnvelope<IReadOnlyList<DocumentTypeDto>>))]
[JsonSerializable(typeof(DataEnvelope<WithdrawnDocumentDto>))]
[JsonSerializable(typeof(HealthDto))]
[JsonSerializable(typeof(DataEnvelope<SigningRequestDto>))]
[JsonSerializable(typeof(DataEnvelope<SignerBindingDto>))]
[JsonSerializable(typeof(PageEnvelope<SignerBindingDto>))]
[JsonSerializable(typeof(DataEnvelope<RetentionPolicyDto>))]
[JsonSerializable(typeof(PageEnvelope<RetentionPolicyDto>))]
[JsonSerializable(typeof(DataEnvelope<RetentionDueItemDto>))]
[JsonSerializable(typeof(PageEnvelope<RetentionDueItemDto>))]
[JsonSerializable(typeof(PageEnvelope<RetentionPolicyVersionDto>))]
[JsonSerializable(typeof(DataEnvelope<RetentionLegalHoldDto>))]
[JsonSerializable(typeof(PageEnvelope<RetentionLegalHoldDto>))]
[JsonSerializable(typeof(DataEnvelope<DocumentTemplateDto>))]
[JsonSerializable(typeof(PageEnvelope<DocumentTemplateDto>))]
[JsonSerializable(typeof(DataEnvelope<DocumentTemplateVersionDto>))]
[JsonSerializable(typeof(DataEnvelope<DocumentTemplatePreviewDto>))]
public sealed partial class DocumentJsonContext : JsonSerializerContext;
