using Gddd.DataScope;
using Gddd.Document.Application;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Outbox;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gddd.Document.Infrastructure.Persistence;

/// <summary>
/// Hiện thực <see cref="IDocumentStore"/> trên <see cref="DocumentDbContext"/>. Phạm vi dữ liệu áp ở tầng
/// truy vấn: bộ lọc <see cref="ScopedDbContext.FilterName"/> cho cán bộ, tài khoản dịch vụ; công dân bỏ
/// bộ lọc mặc định (không có địa bàn) và tự lọc theo uploaded_by_citizen_id, đúng chính sách hàng
/// p_case_document_citizen.
/// </summary>
public sealed class DocumentStore(DocumentDbContext db) : IDocumentStore
{
    /// <inheritdoc />
    public Task<DocumentType?> FindDocumentTypeAsync(string code, CancellationToken cancellationToken) =>
        db.DocumentTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Code == code, cancellationToken);

    /// <inheritdoc />
    public Task<DocumentType?> FindDocumentTypeForUpdateAsync(string code, CancellationToken cancellationToken) =>
        db.DocumentTypes.FirstOrDefaultAsync(t => t.Code == code, cancellationToken);

    /// <inheritdoc />
    public Task<bool> RetentionPolicyExistsAsync(string code, CancellationToken cancellationToken) =>
        db.RetentionPolicies.AnyAsync(p => p.Code == code, cancellationToken);

    /// <inheritdoc />
    public async Task<PageResult<DocumentType>> ListDocumentTypesAsync(PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var query = db.DocumentTypes.AsNoTracking();
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(t => t.SortOrder).ThenBy(t => t.Code)
            .Skip(page.Skip).Take(page.PageSize).ToListAsync(cancellationToken);
        return new PageResult<DocumentType>(items, total);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DocumentType>> ListDocumentTypesForAsync(CaseType caseType, CancellationToken cancellationToken)
    {
        var active = await db.DocumentTypes.AsNoTracking().Where(t => t.IsActive)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Code).ToListAsync(cancellationToken);
        return [.. active.Where(t => t.AppliesTo(caseType))];
    }

    /// <inheritdoc />
    public async Task<VersionHead> GetVersionHeadAsync(Guid caseId, string documentTypeCode, CancellationToken cancellationToken)
    {
        // Hàm SECURITY DEFINER (chủ gddd_integrity) đọc mọi dòng của (hồ sơ, loại giấy tờ), không trả cột nội
        // dung; phiên phải có ngữ cảnh người gọi (interceptor của ScopedDbContext đặt app.actor_kind).
        var rows = await db.Database.SqlQuery<VersionHeadRow>($"""
            SELECT latest_id AS "LatestId", latest_version_no AS "LatestVersionNo", next_version_no AS "NextVersionNo"
              FROM document.case_document_version_head({caseId}, {documentTypeCode})
            """).ToListAsync(cancellationToken);
        var row = rows.Count == 1 ? rows[0] : throw new InvalidOperationException("case_document_version_head phải trả đúng một dòng.");
        var head = new VersionHead(row.LatestId, row.LatestVersionNo ?? 0);
        return head.NextVersionNo == row.NextVersionNo
            ? head
            : throw new InvalidOperationException("case_document_version_head trả số phiên bản kế tiếp không nhất quán.");
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CaseDocument>> ListCaseDocumentsAsync(Guid caseId, CancellationToken cancellationToken) =>
        await Visible().AsNoTracking().Where(d => d.CaseId == caseId && d.WithdrawnAt == null)
            .OrderBy(d => d.DocumentTypeCode).ThenByDescending(d => d.VersionNo)
            .ToListAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<CaseDocument>> FindDocumentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var list = ids.ToList();
        return await Visible().Where(d => list.Contains(d.Id)).ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public void Add(CaseDocument document) => db.CaseDocuments.Add(document);

    /// <inheritdoc />
    public Guid RecordAudit(AuditEntry entry, EventActor actor, string? requestId, DateTimeOffset occurredAt) =>
        AuditRecorder.Record(db, entry, actor, requestId, occurredAt);

    /// <inheritdoc />
    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Hai lần tải đồng thời cùng loại giấy tờ: lần sau thử lại sẽ lấy phiên bản kế tiếp.
            throw new GdddException(ErrorCodes.ConflictDuplicate, innerException: ex);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion, innerException: ex);
        }
    }

    // Công dân: lớp 1 không có địa bàn nên bộ lọc mặc định không trả gì; lọc tường minh theo người tải,
    // khớp chính sách hàng p_case_document_citizen (lớp 2 vẫn áp vì interceptor đặt app.actor_kind = citizen).
    private IQueryable<CaseDocument> Visible()
    {
        var scope = db.DataScope;
        if (scope.Kind == DataScopeKind.Citizen && scope.ActorId is { } citizenId)
        {
            return db.CaseDocuments.IgnoreQueryFilters().Where(d => d.UploadedByCitizenId == citizenId);
        }

        return db.CaseDocuments;
    }

    /// <summary>Một dòng của case_document_version_head.</summary>
    private sealed class VersionHeadRow
    {
        public Guid? LatestId { get; init; }

        public int? LatestVersionNo { get; init; }

        public int NextVersionNo { get; init; }
    }
}
