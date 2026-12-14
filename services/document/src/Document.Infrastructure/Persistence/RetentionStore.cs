using System.Text.Json.Nodes;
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
/// Hiện thực <see cref="IRetentionStore"/>. Phạm vi địa bàn (ràng buộc 10) áp tường minh trong mọi truy vấn danh sách
/// ở đây (lớp 1): cán bộ chỉ thấy mục, cờ thuộc địa bàn phụ trách, mục không có địa bàn chỉ phạm vi toàn thành phố
/// thấy; quản trị hệ thống, ngữ cảnh rỗng, công dân không thấy gì (ràng buộc 9, QT-RT12). Lớp 2 là chính sách hàng
/// p_rdi_scope, p_rdi_system, p_rlh_scope, p_rlh_system (document V007).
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
    public async Task<PageResult<RetentionPolicyVersion>> ListPolicyHistoryAsync(string code, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var query = db.RetentionPolicyHistory.AsNoTracking().Where(h => h.PolicyCode == code);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(h => h.PolicyVersion).Skip(page.Skip).Take(page.PageSize).ToListAsync(cancellationToken);
        return new PageResult<RetentionPolicyVersion>(items, total);
    }

    /// <inheritdoc />
    public void Add(RetentionPolicy policy) => db.RetentionPolicies.Add(policy);

    /// <inheritdoc />
    public async Task<PageResult<RetentionDueItem>> ListDueItemsAsync(
        DataScopeContext scope, DateOnly today, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var query = ItemsInScope(scope).AsNoTracking().Where(i => i.RetentionExpiredAt <= today);
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(i => i.PolicyCode).ThenBy(i => i.AdminUnitCode).ThenBy(i => i.RetentionExpiredAt).ThenBy(i => i.Id)
            .Skip(page.Skip).Take(page.PageSize).ToListAsync(cancellationToken);
        return new PageResult<RetentionDueItem>(items, total);
    }

    /// <inheritdoc />
    public Task<RetentionDueItem?> FindDueItemAsync(DataScopeContext scope, Guid id, CancellationToken cancellationToken) =>
        ItemsInScope(scope).FirstOrDefaultAsync(i => i.Id == id, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<RetentionDueItem>> ListConfirmedAsync(int limit, CancellationToken cancellationToken) =>
        await db.RetentionDueItems
            .Where(i => i.Status == RetentionDueStatus.Confirmed && !i.LegalHold)
            .OrderBy(i => i.ConfirmedAt).Take(limit).ToListAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<RetentionCandidate>> ListUnregisteredCaseDocumentsAsync(int limit, CancellationToken cancellationToken) =>
        await (from d in db.CaseDocuments.AsNoTracking()
               join t in db.DocumentTypes.AsNoTracking() on d.DocumentTypeCode equals t.Code
               where t.RetentionPolicyCode != null
                   && !db.RetentionDueItems.Any(i => i.TargetType == RetentionDueItem.CaseDocumentTarget
                       && i.TargetId == d.Id && i.PolicyCode == t.RetentionPolicyCode)
               orderby d.UploadedAt, d.Id
               select new RetentionCandidate(d.Id, d.CaseId, d.DocumentTypeCode, d.VersionNo, d.UploadedAt, t.RetentionPolicyCode!))
            .Take(limit)
            .ToListAsync(cancellationToken);

    /// <inheritdoc />
    public Task<CaseDocument?> FindCaseDocumentAsync(Guid id, CancellationToken cancellationToken) =>
        db.CaseDocuments.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<RetentionDueItem>> ListCaseItemsAsync(Guid caseId, CancellationToken cancellationToken) =>
        await db.RetentionDueItems
            .Where(i => i.TargetType == RetentionDueItem.CaseDocumentTarget
                && db.CaseDocuments.Any(d => d.Id == i.TargetId && d.CaseId == caseId))
            .ToListAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<RetentionDueItem>> ListHeldItemsAsync(Guid holdId, CancellationToken cancellationToken) =>
        await db.RetentionDueItems.Where(i => i.LegalHoldId == holdId && i.Status == RetentionDueStatus.OnHold).ToListAsync(cancellationToken);

    /// <inheritdoc />
    public Task<RetentionLegalHold?> FindActiveHoldAsync(Guid caseId, CancellationToken cancellationToken) =>
        db.RetentionLegalHolds.AsNoTracking().FirstOrDefaultAsync(h => h.CaseId == caseId && h.ReleasedAt == null, cancellationToken);

    /// <inheritdoc />
    public Task<RetentionLegalHold?> FindHoldAsync(DataScopeContext scope, Guid id, CancellationToken cancellationToken) =>
        HoldsInScope(scope).FirstOrDefaultAsync(h => h.Id == id, cancellationToken);

    /// <inheritdoc />
    public async Task<PageResult<LegalHoldView>> ListHoldsAsync(
        DataScopeContext scope, Guid? caseId, bool active, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var query = HoldsInScope(scope).AsNoTracking().Where(h => active ? h.ReleasedAt == null : h.ReleasedAt != null);
        if (caseId is { } id)
        {
            query = query.Where(h => h.CaseId == id);
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(h => h.SetAt).ThenBy(h => h.Id)
            .Skip(page.Skip).Take(page.PageSize)
            .Select(h => new { Hold = h, Count = db.RetentionDueItems.Count(i => i.LegalHoldId == h.Id && i.Status == RetentionDueStatus.OnHold) })
            .ToListAsync(cancellationToken);
        return new PageResult<LegalHoldView>([.. rows.Select(r => new LegalHoldView(r.Hold, r.Count))], total);
    }

    /// <inheritdoc />
    public Task<int> CountHeldItemsAsync(Guid holdId, CancellationToken cancellationToken) =>
        db.RetentionDueItems.CountAsync(i => i.LegalHoldId == holdId && i.Status == RetentionDueStatus.OnHold, cancellationToken);

    /// <inheritdoc />
    public void Add(RetentionLegalHold hold) => db.RetentionLegalHolds.Add(hold);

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
            // uq_rlh_active_case: hai lần đặt cờ đồng thời cho cùng hồ sơ; uq_rdi_target; trùng mã danh mục.
            throw new GdddException(ErrorCodes.ConflictDuplicate, innerException: ex);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion, innerException: ex);
        }
    }

    private static bool Sees(DataScopeContext scope) =>
        scope.Kind is DataScopeKind.Officer or DataScopeKind.ServiceAccount
        && !scope.RoleCodes.Contains(DataScopeContext.SystemAdminRole, StringComparer.Ordinal);

    private IQueryable<RetentionDueItem> ItemsInScope(DataScopeContext scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (!Sees(scope))
        {
            return db.RetentionDueItems.Where(_ => false);
        }

        if (scope.IsCityWide)
        {
            return db.RetentionDueItems;
        }

        var codes = scope.AdminUnitCodes.ToArray();
        return db.RetentionDueItems.Where(i => i.AdminUnitCode != null && codes.Contains(i.AdminUnitCode));
    }

    private IQueryable<RetentionLegalHold> HoldsInScope(DataScopeContext scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (!Sees(scope))
        {
            return db.RetentionLegalHolds.Where(_ => false);
        }

        if (scope.IsCityWide)
        {
            return db.RetentionLegalHolds;
        }

        var codes = scope.AdminUnitCodes.ToArray();
        return db.RetentionLegalHolds.Where(h => codes.Contains(h.AdminUnitCode));
    }
}
