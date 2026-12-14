using Gddd.Document.Application;
using Gddd.Document.Application.Templates;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Outbox;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gddd.Document.Infrastructure.Persistence;

/// <summary>Hiện thực <see cref="ITemplateStore"/> trên <see cref="DocumentDbContext"/>.</summary>
public sealed class TemplateStore(DocumentDbContext db) : ITemplateStore
{
    /// <inheritdoc />
    public async Task<PageResult<DocumentTemplate>> ListFormsAsync(PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var query = db.DocumentTemplates.AsNoTracking().Where(t => t.Kind == DocumentTemplateKind.AdministrativeForm);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(t => t.Code).Skip(page.Skip).Take(page.PageSize).ToListAsync(cancellationToken);
        return new PageResult<DocumentTemplate>(items, total);
    }

    /// <inheritdoc />
    public Task<DocumentTemplate?> FindTemplateAsync(string code, CancellationToken cancellationToken) =>
        db.DocumentTemplates.FirstOrDefaultAsync(t => t.Code == code, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<DocumentTemplateVersion>> ListVersionsAsync(string code, CancellationToken cancellationToken) =>
        await db.DocumentTemplateVersions.Where(v => v.TemplateCode == code).OrderByDescending(v => v.VersionNo).ToListAsync(cancellationToken);

    /// <inheritdoc />
    public void Add(DocumentTemplate head) => db.DocumentTemplates.Add(head);

    /// <inheritdoc />
    public void Add(DocumentTemplateVersion templateVersion) => db.DocumentTemplateVersions.Add(templateVersion);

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
            // Hai lần tạo bản nháp đồng thời: uq_dtv_open_draft hoặc uq_dtv_version (QT-TP6).
            throw new GdddException(ErrorCodes.ConflictDuplicate, innerException: ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.CheckViolation, ConstraintName: "chk_dtv_no_self_publish" })
        {
            // Lớp 2 của QT-TP2: CSDL chặn người phát hành trùng người soạn.
            throw new GdddException(ErrorCodes.PublishSelfApprovalForbidden, innerException: ex);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion, innerException: ex);
        }
    }
}
