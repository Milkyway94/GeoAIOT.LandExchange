using Gddd.Document.Application;
using Gddd.Document.Application.Signing;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Outbox;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gddd.Document.Infrastructure.Persistence;

/// <summary>
/// Hiện thực <see cref="ISigningStore"/> trên <see cref="DocumentDbContext"/> (V006). Mọi đọc signing_request lọc
/// theo người ký ở truy vấn (lớp 1); phiên CSDL mang ngữ cảnh người gọi nên p_sr_read, p_scb_read áp thêm (lớp 2):
/// quản trị hệ thống không đọc yêu cầu ký của người khác (ràng buộc 9).
/// </summary>
public sealed class SigningStore(DocumentDbContext db) : ISigningStore
{
    /// <inheritdoc />
    public Task<SigningRequest?> FindRequestAsync(Guid id, SignatureSigner signer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(signer);
        return BySigner(signer).FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
    }

    /// <inheritdoc />
    public Task<SigningRequest?> FindPendingAsync(SignatureSigner signer, byte[] signedDigest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(signer);
        return BySigner(signer)
            .FirstOrDefaultAsync(r => r.Status == SigningRequestStatus.PendingStatus && r.SignedDigest == signedDigest, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SigningRequest>> ListOverdueAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken) =>
        await db.SigningRequests
            .Where(r => r.Status == SigningRequestStatus.PendingStatus && r.ExpiresAt <= now)
            .OrderBy(r => r.ExpiresAt)
            .Take(limit)
            .ToListAsync(cancellationToken);

    /// <inheritdoc />
    public void AddRequest(SigningRequest request) => db.SigningRequests.Add(request);

    /// <inheritdoc />
    public Task<SignerCertificateBinding?> FindBindingAsync(Guid id, CancellationToken cancellationToken) =>
        db.SignerCertificateBindings.FirstOrDefaultAsync(b => b.Id == id, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<SignerCertificateBinding>> ListActiveBindingsAsync(Guid officerId, CancellationToken cancellationToken) =>
        await db.SignerCertificateBindings.AsNoTracking()
            .Where(b => b.OfficerId == officerId && b.Status == SignerCertificateBinding.StatusActive)
            .ToListAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<SignerCertificateBinding>> ListActiveBindingsBySerialAsync(string certificateSerial, CancellationToken cancellationToken) =>
        await db.SignerCertificateBindings.AsNoTracking()
            .Where(b => b.CertificateSerial == certificateSerial && b.Status == SignerCertificateBinding.StatusActive)
            .ToListAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<PageResult<SignerCertificateBinding>> ListBindingsAsync(
        Guid? officerId, string? status, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var query = db.SignerCertificateBindings.AsNoTracking();
        if (officerId is { } officer)
        {
            query = query.Where(b => b.OfficerId == officer);
        }

        if (status is not null)
        {
            query = query.Where(b => b.Status == status);
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(b => b.DeclaredAt).ThenBy(b => b.Id)
            .Skip(page.Skip).Take(page.PageSize).ToListAsync(cancellationToken);
        return new PageResult<SignerCertificateBinding>(items, total);
    }

    /// <inheritdoc />
    public void AddBinding(SignerCertificateBinding binding) => db.SignerCertificateBindings.Add(binding);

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
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            throw new UniqueConstraintException(pg.ConstraintName ?? string.Empty, ex);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion, innerException: ex);
        }
    }

    /// <inheritdoc />
    public void DiscardChanges() => db.ChangeTracker.Clear();

    // Lớp 1: chỉ yêu cầu của chính người ký (khác người: không thấy, trả 404 ở tầng trên).
    private IQueryable<SigningRequest> BySigner(SignatureSigner signer) => signer.OfficerId is { } officer
        ? db.SigningRequests.Where(r => r.OfficerId == officer)
        : db.SigningRequests.Where(r => r.CitizenId == signer.CitizenId);
}
