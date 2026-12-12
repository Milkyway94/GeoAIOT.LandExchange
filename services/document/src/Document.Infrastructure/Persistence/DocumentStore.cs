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
    public Task<CaseDocument?> FindLatestVersionAsync(Guid caseId, string documentTypeCode, CancellationToken cancellationToken) =>
        Visible().Where(d => d.CaseId == caseId && d.DocumentTypeCode == documentTypeCode)
            .OrderByDescending(d => d.VersionNo)
            .FirstOrDefaultAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<CaseDocument>> ListCaseDocumentsAsync(Guid caseId, CancellationToken cancellationToken) =>
        await Visible().AsNoTracking().Where(d => d.CaseId == caseId)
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
}
