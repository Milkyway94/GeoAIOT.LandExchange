using Gddd.DataScope;
using Gddd.Document.Application;
using Gddd.Document.Application.Retention;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Outbox;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gddd.Document.Infrastructure.Persistence;

/// <summary>
/// Hiện thực <see cref="IRetentionStore"/>. retention_due_item có admin_unit_code có thể rỗng và không có chính sách
/// hàng, nên phạm vi địa bàn (ràng buộc 10) áp tường minh trong mọi truy vấn ở đây: cán bộ chỉ thấy mục thuộc địa
/// bàn phụ trách, mục không có địa bàn chỉ phạm vi toàn thành phố thấy; ngữ cảnh rỗng, công dân không thấy gì.
/// </summary>
public sealed class RetentionStore(DocumentDbContext db) : IRetentionStore
{
    /// <inheritdoc />
    public async Task<PageResult<RetentionPolicy>> ListPoliciesAsync(PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var query = db.RetentionPolicies.AsNoTracking();
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(p => p.Code).Skip(page.Skip).Take(page.PageSize).ToListAsync(cancellationToken);
        return new PageResult<RetentionPolicy>(items, total);
    }

    /// <inheritdoc />
    public Task<RetentionPolicy?> FindPolicyAsync(string code, CancellationToken cancellationToken) =>
        db.RetentionPolicies.FirstOrDefaultAsync(p => p.Code == code, cancellationToken);

    /// <inheritdoc />
    public async Task<PageResult<RetentionDueItem>> ListDueItemsAsync(
        DataScopeContext scope, bool seeAll, DateOnly today, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var query = InScope(scope, seeAll).AsNoTracking().Where(i => i.RetentionExpiredAt <= today);
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(i => i.PolicyCode).ThenBy(i => i.AdminUnitCode).ThenBy(i => i.RetentionExpiredAt).ThenBy(i => i.Id)
            .Skip(page.Skip).Take(page.PageSize).ToListAsync(cancellationToken);
        return new PageResult<RetentionDueItem>(items, total);
    }

    /// <inheritdoc />
    public Task<RetentionDueItem?> FindDueItemAsync(DataScopeContext scope, Guid id, CancellationToken cancellationToken) =>
        InScope(scope, seeAll: false).FirstOrDefaultAsync(i => i.Id == id, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<RetentionDueItem>> ListConfirmedAsync(int limit, CancellationToken cancellationToken) =>
        await db.RetentionDueItems
            .Where(i => i.Status == RetentionDueStatus.Confirmed && !i.LegalHold)
            .OrderBy(i => i.ConfirmedAt).Take(limit).ToListAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<RetentionCandidate>> ListUnregisteredCaseDocumentsAsync(
        IReadOnlyDictionary<string, string> policyByType, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(policyByType);
        var result = new List<RetentionCandidate>();
        foreach (var (type, policyCode) in policyByType.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var rows = await db.CaseDocuments.AsNoTracking()
                .Where(d => d.DocumentTypeCode == type
                    && !db.RetentionDueItems.Any(i => i.TargetType == RetentionDueItem.CaseDocumentTarget && i.TargetId == d.Id && i.PolicyCode == policyCode))
                .OrderBy(d => d.UploadedAt)
                .Take(limit - result.Count)
                .Select(d => new RetentionCandidate(d.Id, d.CaseId, d.DocumentTypeCode, d.VersionNo, d.UploadedAt))
                .ToListAsync(cancellationToken);
            result.AddRange(rows);
            if (result.Count >= limit)
            {
                break;
            }
        }

        return result;
    }

    /// <inheritdoc />
    public Task<CaseDocument?> FindCaseDocumentAsync(Guid id, CancellationToken cancellationToken) =>
        db.CaseDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    /// <inheritdoc />
    public void Add(RetentionDueItem item) => db.RetentionDueItems.Add(item);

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
            throw new GdddException(ErrorCodes.ConflictDuplicate, innerException: ex);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion, innerException: ex);
        }
    }

    private IQueryable<RetentionDueItem> InScope(DataScopeContext scope, bool seeAll)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (scope.Kind is not (DataScopeKind.Officer or DataScopeKind.ServiceAccount))
        {
            return db.RetentionDueItems.Where(_ => false);
        }

        if (seeAll || scope.IsCityWide)
        {
            return db.RetentionDueItems;
        }

        var codes = scope.AdminUnitCodes.ToArray();
        return db.RetentionDueItems.Where(i => i.AdminUnitCode != null && codes.Contains(i.AdminUnitCode));
    }
}
