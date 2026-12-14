using Gddd.Document.Domain;
using Gddd.Errors;

namespace Gddd.Document.Application.Queries;

/// <summary>Truy vấn giấy tờ và danh mục loại giấy tờ.</summary>
public sealed class DocumentQueries(IDocumentStore store, ActorContext actor)
{
    /// <summary>Danh mục loại giấy tờ cho cổng quản trị (GET /admin/document-types).</summary>
    public Task<PageResult<DocumentType>> ListDocumentTypesAsync(PageRequest page, CancellationToken cancellationToken)
    {
        actor.RequireAnyRole(Roles.DocumentTypeReaders);
        return store.ListDocumentTypesAsync(page, cancellationToken);
    }

    /// <summary>
    /// Thành phần hồ sơ theo hình thức giao dịch cho cổng công dân (GET /document-types, công khai, T2.C3):
    /// loại giấy tờ is_active áp cho <paramref name="caseType"/>, theo sort_order. Danh mục không phải nội dung
    /// hồ sơ, không có địa bàn; không có giấy tờ nhân thân (lấy từ VNeID, ràng buộc 8).
    /// </summary>
    public Task<IReadOnlyList<DocumentType>> ListPublicDocumentTypesAsync(string? caseType, CancellationToken cancellationToken)
    {
        var parsed = EnumText.TryParseCaseType(caseType)
            ?? throw new GdddException(ErrorCodes.ValidationFailed,
                details: [new ErrorDetail("case_type", string.IsNullOrWhiteSpace(caseType) ? "required" : "invalid_value")]);
        return store.ListDocumentTypesForAsync(parsed, cancellationToken);
    }

    /// <summary>Loại giấy tờ áp cho một hình thức giao dịch (gRPC ListDocumentTypes).</summary>
    public Task<IReadOnlyList<DocumentType>> ListDocumentTypesForAsync(CaseType caseType, CancellationToken cancellationToken) =>
        store.ListDocumentTypesForAsync(caseType, cancellationToken);

    /// <summary>
    /// Giấy tờ của hồ sơ (gRPC ListCaseDocuments). <paramref name="includeSuperseded"/> false thì chỉ bản
    /// mới nhất mỗi loại; true thì đủ các phiên bản (QT-C10). Thứ tự: loại giấy tờ, rồi phiên bản mới trước.
    /// </summary>
    public async Task<IReadOnlyList<CaseDocument>> ListCaseDocumentsAsync(Guid caseId, bool includeSuperseded, CancellationToken cancellationToken)
    {
        if (caseId == Guid.Empty)
        {
            throw new GdddException(ErrorCodes.ValidationFailed);
        }

        var all = await store.ListCaseDocumentsAsync(caseId, cancellationToken).ConfigureAwait(false);
        var ordered = all.OrderBy(d => d.DocumentTypeCode, StringComparer.Ordinal).ThenByDescending(d => d.VersionNo);
        return includeSuperseded
            ? [.. ordered]
            : [.. ordered.GroupBy(d => d.DocumentTypeCode, StringComparer.Ordinal).Select(g => g.First())];
    }

    /// <summary>Một giấy tờ (gRPC GetCaseDocument); không thấy thì NOT_FOUND.</summary>
    public async Task<CaseDocument> GetCaseDocumentAsync(Guid documentId, CancellationToken cancellationToken)
    {
        var found = await store.FindDocumentsAsync([documentId], cancellationToken).ConfigureAwait(false);
        return found.Count == 1 ? found[0] : throw new GdddException(ErrorCodes.NotFound);
    }
}
