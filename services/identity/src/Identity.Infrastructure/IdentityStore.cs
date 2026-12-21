using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Identity.Application;
using Identity.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Identity.Infrastructure;

/// <summary>Hiện thực <see cref="IIdentityStore"/> bằng EF Core trên schema identity.</summary>
public sealed class IdentityStore(IdentityDbContext db) : IIdentityStore
{
    /// <inheritdoc />
    public Task<Officer?> FindOfficerAsync(Guid officerId, CancellationToken cancellationToken) =>
        db.Officers.FirstOrDefaultAsync(o => o.Id == officerId, cancellationToken);

    /// <inheritdoc />
    public Task<Officer?> FindOfficerByExternalIdAsync(string externalId, CancellationToken cancellationToken) =>
        db.Officers.FirstOrDefaultAsync(o => o.IdentitySource == OfficerIdentitySource.Keycloak && o.ExternalId == externalId, cancellationToken);

    /// <inheritdoc />
    public Task<bool> OfficerExistsAsync(string username, string email, CancellationToken cancellationToken) =>
        db.Officers.AnyAsync(o => o.Username == username || o.Email == email, cancellationToken);

    /// <inheritdoc />
    public async Task<AccessData> LoadAccessDataAsync(Guid officerId, CancellationToken cancellationToken)
    {
        var roles = await db.OfficerRoles.AsNoTracking()
            .Where(r => r.OfficerId == officerId)
            .Join(db.Roles.AsNoTracking(), a => a.RoleCode, r => r.Code, (a, r) => new { a, r })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var roleCodes = roles.Select(x => x.r.Code).Distinct().ToList();
        var permissions = await db.RolePermissions.AsNoTracking().Where(p => roleCodes.Contains(p.RoleCode)).ToListAsync(cancellationToken).ConfigureAwait(false);
        var scopes = await db.DataScopes.AsNoTracking().Where(s => s.OfficerId == officerId).ToListAsync(cancellationToken).ConfigureAwait(false);
        var branchIds = scopes.Where(s => s.RegistryBranchId != null).Select(s => s.RegistryBranchId!.Value).Distinct().ToList();
        var coverage = branchIds.Count == 0
            ? []
            : await db.Coverage.AsNoTracking().Where(c => branchIds.Contains(c.BranchId)).ToListAsync(cancellationToken).ConfigureAwait(false);
        var caseTypes = await db.AssignedCaseTypes.AsNoTracking().Where(c => c.OfficerId == officerId).Select(c => c.CaseType)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new AccessData(roles.Select(x => (x.a, x.r)).ToList(), permissions, scopes, coverage, caseTypes);
    }

    /// <inheritdoc />
    public Task<bool> PermissionExistsAsync(string permissionCode, CancellationToken cancellationToken) =>
        db.Permissions.AnyAsync(p => p.Code == permissionCode, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ExistingRoleCodesAsync(CancellationToken cancellationToken) =>
        await db.Roles.AsNoTracking().Select(r => r.Code).ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public Task<bool> BranchExistsAsync(Guid branchId, CancellationToken cancellationToken) =>
        db.Branches.AnyAsync(b => b.Id == branchId, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ActiveIpAllowlistAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Database.SqlQuery<string>(
                $"SELECT cidr_range::text AS \"Value\" FROM identity.admin_ip_allowlist WHERE is_active AND effective_from <= {now} AND (effective_to IS NULL OR effective_to > {now})")
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public Task<bool> IsOfficerInScopeAsync(Guid officerId, OfficerListScope scope, CancellationToken cancellationToken) =>
        OfficerScopeQuery.Apply(db, scope).AnyAsync(o => o.Id == officerId, cancellationToken);

    /// <inheritdoc />
    public void AddOfficer(Officer officer) => db.Officers.Add(officer);

    /// <inheritdoc />
    public async Task<IReadOnlyList<OfficerRole>> OpenRolesAsync(Guid officerId, CancellationToken cancellationToken) =>
        await db.OfficerRoles.Where(r => r.OfficerId == officerId && r.ValidTo == null).ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public void AddOfficerRole(OfficerRole role) => db.OfficerRoles.Add(role);

    /// <inheritdoc />
    public async Task<IReadOnlyList<OfficerDataScope>> OpenScopesAsync(Guid officerId, CancellationToken cancellationToken) =>
        await db.DataScopes.Where(s => s.OfficerId == officerId && s.ValidTo == null).ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public void AddDataScope(OfficerDataScope scope) => db.DataScopes.Add(scope);

    /// <inheritdoc />
    public void RemoveDataScope(OfficerDataScope scope) => db.DataScopes.Remove(scope);

    /// <inheritdoc />
    public async Task<IReadOnlyList<OfficerAssignedCaseType>> AssignedCaseTypesAsync(Guid officerId, CancellationToken cancellationToken) =>
        await db.AssignedCaseTypes.Where(c => c.OfficerId == officerId).ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public void AddAssignedCaseType(OfficerAssignedCaseType row) => db.AssignedCaseTypes.Add(row);

    /// <inheritdoc />
    public void RemoveAssignedCaseType(OfficerAssignedCaseType row) => db.AssignedCaseTypes.Remove(row);

    /// <inheritdoc />
    public Task<OfficerSession?> FindSessionAsync(string sid, CancellationToken cancellationToken) =>
        db.Sessions.FirstOrDefaultAsync(s => s.Sid == sid, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<OfficerSession>> OpenSessionsAsync(Guid officerId, CancellationToken cancellationToken) =>
        await db.Sessions.Where(s => s.OfficerId == officerId && s.EndedAt == null).OrderByDescending(s => s.LastSeenAt)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public Task<bool> HasSeenIpAsync(Guid officerId, string clientIpMasked, CancellationToken cancellationToken) =>
        db.Sessions.AnyAsync(s => s.OfficerId == officerId && s.ClientIpMasked == clientIpMasked, cancellationToken);

    /// <inheritdoc />
    public void AddSession(OfficerSession session) => db.Sessions.Add(session);

    /// <inheritdoc />
    public async Task<IReadOnlyList<OfficerSecondFactor>> ActiveSecondFactorsAsync(Guid officerId, CancellationToken cancellationToken) =>
        await db.SecondFactors.Where(f => f.OfficerId == officerId && f.Status == SecondFactorStatus.Active).ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public void AddSecondFactor(OfficerSecondFactor factor) => db.SecondFactors.Add(factor);

    /// <inheritdoc />
    public Task<Citizen?> FindCitizenAsync(Guid citizenId, CancellationToken cancellationToken) =>
        db.Citizens.FirstOrDefaultAsync(c => c.Id == citizenId, cancellationToken);

    /// <inheritdoc />
    public Task<Citizen?> FindCitizenByVneidAsync(string vneidSubjectId, CancellationToken cancellationToken) =>
        db.Citizens.FirstOrDefaultAsync(c => c.VneidSubjectId == vneidSubjectId, cancellationToken);

    /// <inheritdoc />
    public void AddCitizen(Citizen citizen) => db.Citizens.Add(citizen);
    /// <inheritdoc />
    public Task<Citizen?> FindCitizenByNationalIdHashAsync(byte[] nationalIdHash, CancellationToken cancellationToken) =>
        db.Citizens.FirstOrDefaultAsync(c => c.NationalIdHash == nationalIdHash, cancellationToken);

    /// <inheritdoc />
    public Task<Delegation?> FindDelegationAsync(Guid delegationId, CancellationToken cancellationToken) =>
        db.Delegations.FirstOrDefaultAsync(d => d.Id == delegationId, cancellationToken);

    /// <inheritdoc />
    public void AddDelegation(Delegation delegation) => db.Delegations.Add(delegation);

    /// <inheritdoc />
    public async Task<(IReadOnlyList<DelegationListRow> Items, int Total)> ListDelegationsAsync(
        Guid citizenId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.Delegations.AsNoTracking().Where(d => d.PrincipalCitizenId == citizenId || d.AgentCitizenId == citizenId);
        var total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var delegations = await query.OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken).ConfigureAwait(false);
        var counterpartIds = delegations.Select(d => d.PrincipalCitizenId == citizenId ? d.AgentCitizenId : d.PrincipalCitizenId)
            .Distinct().ToList();
        var citizens = await db.Citizens.AsNoTracking().Where(c => counterpartIds.Contains(c.Id)).ToListAsync(cancellationToken).ConfigureAwait(false);
        var byId = citizens.ToDictionary(c => c.Id);
        var items = delegations.Select(d =>
        {
            var granted = d.PrincipalCitizenId == citizenId;
            var otherId = granted ? d.AgentCitizenId : d.PrincipalCitizenId;
            var other = byId.GetValueOrDefault(otherId);
            return new DelegationListRow(d, granted, other?.FullName ?? string.Empty, other?.NationalIdMasked ?? string.Empty);
        }).ToList();
        return (items, total);
    }

    /// <inheritdoc />
    public async Task ExpireDelegationsAsync(DateOnly today, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var expired = await db.Delegations
            .Where(d => d.Status != DelegationStatus.Revoked && d.Status != DelegationStatus.Expired && d.ValidTo <= today)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (expired.Count == 0)
        {
            return;
        }

        foreach (var delegation in expired)
        {
            delegation.MarkExpired(today, now);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }


    /// <inheritdoc />
    public Task<Organization?> FindOrganizationAsync(Guid organizationId, CancellationToken cancellationToken) =>
        db.Organizations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == organizationId, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<Consent>> ConsentsAsync(Guid citizenId, CancellationToken cancellationToken) =>
        await db.Consents.Where(c => c.CitizenId == citizenId).OrderByDescending(c => c.GrantedAt).ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public void AddConsent(Consent consent) => db.Consents.Add(consent);

    /// <inheritdoc />
    public async Task<IReadOnlyList<RoleWithPermissions>> ListRolesAsync(CancellationToken cancellationToken)
    {
        var roles = await db.Roles.AsNoTracking().OrderBy(r => r.Code).ToListAsync(cancellationToken).ConfigureAwait(false);
        var grants = await db.RolePermissions.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        return roles.Select(r => new RoleWithPermissions(r, grants.Where(g => g.RoleCode == r.Code).Select(g => g.PermissionCode).Order(StringComparer.Ordinal).ToList()))
            .ToList();
    }

    /// <inheritdoc />
    public async Task<(IReadOnlyList<BranchWithCoverage> Items, int Total)> ListBranchesAsync(DateOnly today, int page, int pageSize, CancellationToken cancellationToken)
    {
        var total = await db.Branches.CountAsync(cancellationToken).ConfigureAwait(false);
        var branches = await db.Branches.AsNoTracking().OrderBy(b => b.RegionNo).ThenBy(b => b.BranchCode)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken).ConfigureAwait(false);
        var ids = branches.Select(b => b.Id).ToList();
        var coverage = await db.Coverage.AsNoTracking()
            .Where(c => ids.Contains(c.BranchId) && c.ValidFrom <= today && (c.ValidTo == null || c.ValidTo > today))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return (branches.Select(b => new BranchWithCoverage(b, coverage.Where(c => c.BranchId == b.Id).Select(c => c.AdminUnitCode).Order(StringComparer.Ordinal).ToList())).ToList(), total);
    }

    /// <inheritdoc />
    public Task<RegistryBranch?> FindBranchAsync(Guid branchId, CancellationToken cancellationToken) =>
        db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId, cancellationToken);

    /// <inheritdoc />
    public void AddAccessReview(AccessReview review) => db.AccessReviews.Add(review);

    /// <inheritdoc />
    public Task<AccessReview?> FindAccessReviewAsync(Guid reviewId, CancellationToken cancellationToken) =>
        db.AccessReviews.FirstOrDefaultAsync(r => r.Id == reviewId, cancellationToken);

    /// <inheritdoc />
    public Guid RecordAudit(
        AuditEntry entry, EventActor actor, string? requestId, DateTimeOffset occurredAt, IReadOnlySet<LedgerRecordType>? additionalImmediateTypes = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        // audit.entry_recorded.source_service (T2.C2): service đã thực hiện hành động.
        return AuditRecorder.Record(db, entry with { SourceService = SourceService }, actor, requestId, occurredAt, additionalImmediateTypes);
    }

    /// <summary>Tên service trong contracts/events/catalog.yaml, ghi vào audit.entry_recorded.source_service.</summary>
    public const string SourceService = "identity-service";

    /// <inheritdoc />
    public void Enqueue(string eventName, string aggregateId, EventActor actor, string? requestId, DateTimeOffset occurredAt, JsonObject payload) =>
        OutboxWriter.Enqueue(db, eventName, aggregateId, actor, requestId, occurredAt, payload);

    /// <inheritdoc />
    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion, innerException: ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new GdddException(ErrorCodes.ConflictDuplicate, innerException: ex);
        }
    }
}
