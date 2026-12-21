using System.Data;
using Gddd.Time;
using Identity.Application;
using Identity.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Identity.Infrastructure;

/// <summary>Điều kiện "cán bộ thuộc phạm vi" dùng chung, đặt trong câu truy vấn (ràng buộc 10).</summary>
internal static class OfficerScopeQuery
{
    /// <summary>
    /// Toàn thành phố; hoặc thuộc chi nhánh trong phạm vi (officer.registry_branch_id hay dòng phạm vi branch); hoặc có
    /// dòng phạm vi admin_unit thuộc phường, xã trong phạm vi.
    /// </summary>
    public static IQueryable<Officer> Apply(IdentityDbContext db, OfficerListScope scope)
    {
        if (scope.CityWide)
        {
            return db.Officers;
        }

        var branchIds = scope.BranchIds.ToList();
        var units = scope.AdminUnitCodes.ToList();
        return db.Officers.Where(o =>
            (o.RegistryBranchId != null && branchIds.Contains(o.RegistryBranchId.Value))
            || db.DataScopes.Any(s => s.OfficerId == o.Id && s.ValidTo == null
                && ((s.ScopeKind == ScopeKinds.AdminUnit && units.Contains(s.AdminUnitCode!))
                    || (s.ScopeKind == ScopeKinds.Branch && s.RegistryBranchId != null && branchIds.Contains(s.RegistryBranchId.Value)))));
    }
}

/// <summary>Hiện thực <see cref="IDirectoryQueries"/> bằng EF Core trên schema identity.</summary>
public sealed class DirectoryQueries(IdentityDbContext db) : IDirectoryQueries
{
    /// <inheritdoc />
    public async Task<OfficerListResult> ListOfficersAsync(
        OfficerListScope scope, OfficerListFilter filter, DateOnly today, DateOnly reviewCutoff, int page, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(filter);
        var baseQuery = OfficerScopeQuery.Apply(db, scope).AsNoTracking();
        if (!string.IsNullOrWhiteSpace(filter.Query))
        {
            var pattern = "%" + EscapeLike(filter.Query.Trim()) + "%";
            baseQuery = baseQuery.Where(o => EF.Functions.ILike(o.FullName, pattern, "\\")
                || EF.Functions.ILike(o.Username, pattern, "\\")
                || EF.Functions.ILike(o.Email, pattern, "\\"));
        }

        if (filter.RoleCodes is { Count: > 0 } roleCodes)
        {
            var roles = roleCodes.ToList();
            baseQuery = baseQuery.Where(o => db.OfficerRoles.Any(r => r.OfficerId == o.Id && roles.Contains(r.RoleCode)
                && r.ValidFrom <= today && (r.ValidTo == null || r.ValidTo > today)));
        }

        if (filter.RegistryBranchId is { } branchId)
        {
            baseQuery = baseQuery.Where(o => o.RegistryBranchId == branchId);
        }

        // Số tổng hợp tính trước khi lọc account_status và access_review_overdue (OfficerListMeta).
        var grouped = await baseQuery.GroupBy(o => o.AccountStatus).Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var counts = Enum.GetValues<AccountStatus>().ToDictionary(s => s, s => grouped.FirstOrDefault(g => g.Key == s)?.Count ?? 0);
        var overdue = Overdue(baseQuery, reviewCutoff);
        var overdueCount = await overdue.CountAsync(cancellationToken).ConfigureAwait(false);

        var query = baseQuery;
        if (filter.Statuses is { Count: > 0 } statuses)
        {
            var wanted = statuses.ToList();
            query = query.Where(o => wanted.Contains(o.AccountStatus));
        }

        if (filter.AccessReviewOverdue == true)
        {
            query = Overdue(query, reviewCutoff);
        }

        var total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var officers = await query.OrderBy(o => o.Username).Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var ids = officers.Select(o => o.Id).ToList();
        var openRoles = await db.OfficerRoles.AsNoTracking().Where(r => ids.Contains(r.OfficerId) && r.ValidTo == null)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var items = officers.Select(o => new OfficerSummary(
            o, openRoles.Where(r => r.OfficerId == o.Id).Select(r => r.RoleCode).Order(StringComparer.Ordinal).ToList())).ToList();
        return new OfficerListResult(items, total, new OfficerListStats(counts, overdueCount));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Officer>> OfficersForAssignmentAsync(
        string roleCode, string adminUnitCode, CaseType? caseType, DateOnly today, CancellationToken cancellationToken)
    {
        var query = db.Officers.AsNoTracking().Where(o => o.AccountStatus == AccountStatus.Active
            && (o.AccountValidTo == null || o.AccountValidTo >= today)
            && db.OfficerRoles.Any(r => r.OfficerId == o.Id && r.RoleCode == roleCode && r.ValidFrom <= today && (r.ValidTo == null || r.ValidTo > today))
            && !db.OfficerRoles.Any(r => r.OfficerId == o.Id && r.RoleCode == RoleCodes.SystemAdmin && r.ValidFrom <= today && (r.ValidTo == null || r.ValidTo > today))
            && db.DataScopes.Any(s => s.OfficerId == o.Id && s.ValidFrom <= today && (s.ValidTo == null || s.ValidTo > today)
                && (s.ScopeKind == ScopeKinds.City
                    || (s.ScopeKind == ScopeKinds.AdminUnit && s.AdminUnitCode == adminUnitCode)
                    || (s.ScopeKind == ScopeKinds.Branch && db.Coverage.Any(c => c.BranchId == s.RegistryBranchId && c.AdminUnitCode == adminUnitCode
                        && c.ValidFrom <= today && (c.ValidTo == null || c.ValidTo > today))))));
        if (caseType is { } type)
        {
            query = query.Where(o => db.AssignedCaseTypes.Any(a => a.OfficerId == o.Id && a.CaseType == type));
        }

        return await query.OrderBy(o => o.FullName).ThenBy(o => o.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Officer>> CityWideOfficersByRoleAsync(string roleCode, DateOnly today, CancellationToken cancellationToken) =>
        await db.Officers.AsNoTracking().Where(o => o.AccountStatus == AccountStatus.Active
            && (o.AccountValidTo == null || o.AccountValidTo >= today)
            && db.OfficerRoles.Any(r => r.OfficerId == o.Id && r.RoleCode == roleCode && r.ValidFrom <= today && (r.ValidTo == null || r.ValidTo > today))
            && !db.OfficerRoles.Any(r => r.OfficerId == o.Id && r.RoleCode == RoleCodes.SystemAdmin && r.ValidFrom <= today && (r.ValidTo == null || r.ValidTo > today))
            && db.DataScopes.Any(s => s.OfficerId == o.Id && s.ScopeKind == ScopeKinds.City && s.ValidFrom <= today && s.ValidTo == null))
            .OrderBy(o => o.FullName).ThenBy(o => o.Id).ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<IReadOnlyList<Officer>> OfficersByIdsAsync(IReadOnlyCollection<Guid> officerIds, CancellationToken cancellationToken)
    {
        var ids = officerIds.Distinct().ToList();
        return ids.Count == 0
            ? []
            : await db.Officers.AsNoTracking().Where(o => ids.Contains(o.Id)).OrderBy(o => o.FullName).ThenBy(o => o.Id)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<bool> RoleExistsAsync(string roleCode, CancellationToken cancellationToken) =>
        db.Roles.AnyAsync(r => r.Code == roleCode, cancellationToken);

    /// <inheritdoc />
    public async Task<DelegationMatch?> FindActiveDelegationAsync(
        Guid principalCitizenId, Guid agentCitizenId, string action, Guid? parcelId, DateOnly onDate, CancellationToken cancellationToken)
    {
        // Bảng delegation chưa ánh xạ thực thể (chỉ đọc ở task này); câu SQL cố định, mọi giá trị đi bằng tham số.
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;
        if (opened)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT id, valid_to FROM identity.delegation
                WHERE principal_citizen_id = @principal AND agent_citizen_id = @agent
                  AND status = 'active' AND valid_from <= @on AND valid_to > @on
                  AND @action = ANY (scope_actions)
                  AND (@parcel IS NULL OR scope_parcel_id IS NULL OR scope_parcel_id = @parcel)
                ORDER BY valid_to DESC, id
                LIMIT 1
                """;
            command.Parameters.Add(new NpgsqlParameter("principal", NpgsqlDbType.Uuid) { Value = principalCitizenId });
            command.Parameters.Add(new NpgsqlParameter("agent", NpgsqlDbType.Uuid) { Value = agentCitizenId });
            command.Parameters.Add(new NpgsqlParameter("on", NpgsqlDbType.Date) { Value = onDate });
            command.Parameters.Add(new NpgsqlParameter("action", NpgsqlDbType.Text) { Value = action });
            command.Parameters.Add(new NpgsqlParameter("parcel", NpgsqlDbType.Uuid) { Value = parcelId is { } p ? p : DBNull.Value });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                ? new DelegationMatch(reader.GetGuid(0), reader.GetFieldValue<DateOnly>(1))
                : null;
        }
        finally
        {
            if (opened)
            {
                await connection.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public Task<Citizen?> FindCitizenByNationalIdHashAsync(byte[] nationalIdHash, CancellationToken cancellationToken) =>
        db.Citizens.AsNoTracking().FirstOrDefaultAsync(c => c.NationalIdHash == nationalIdHash, cancellationToken);

    /// <inheritdoc />
    public async Task<DelegationInfo?> GetDelegationAsync(Guid delegationId, CancellationToken cancellationToken)
    {
        var row = await (from d in db.Delegations.AsNoTracking()
                         join p in db.Citizens.AsNoTracking() on d.PrincipalCitizenId equals p.Id
                         where d.Id == delegationId
                         select new { d, p }).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return row is null
            ? null
            : new DelegationInfo(
                row.d.Id, row.d.PrincipalCitizenId, row.d.AgentCitizenId, row.d.ScopeActions, row.d.ScopeParcelId,
                EnumText.Of(row.d.Status), row.d.ValidFrom, row.d.ValidTo, row.p.FullName, row.p.NationalIdHash, row.p.NationalIdMasked);
    }

    /// <inheritdoc />
    public Task<RegistryBranch?> CurrentBranchForUnitAsync(string adminUnitCode, CancellationToken cancellationToken) =>
        db.Branches.AsNoTracking()
            .Where(b => db.Coverage.Any(c => c.BranchId == b.Id && c.AdminUnitCode == adminUnitCode && c.ValidTo == null))
            .FirstOrDefaultAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, int>> ActiveOfficerCountByRoleAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var rows = await db.OfficerRoles.AsNoTracking()
            .Where(r => r.ValidFrom <= today && (r.ValidTo == null || r.ValidTo > today)
                && db.Officers.Any(o => o.Id == r.OfficerId && o.AccountStatus == AccountStatus.Active))
            .GroupBy(r => r.RoleCode)
            .Select(g => new { g.Key, Count = g.Select(r => r.OfficerId).Distinct().Count() })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.ToDictionary(r => r.Key, r => r.Count, StringComparer.Ordinal);
    }

    /// <inheritdoc />
    public async Task<(IReadOnlyList<AccessReviewView> Items, int Total)> ListAccessReviewsAsync(
        OfficerListScope scope, string? status, DateOnly today, int page, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var query = db.AccessReviews.AsNoTracking();
        if (!scope.CityWide)
        {
            // Người xem không toàn thành phố chỉ thấy đợt của chi nhánh trong phạm vi.
            var branchIds = scope.BranchIds.ToList();
            query = query.Where(r => r.ScopeKind == AccessReview.ScopeBranch && r.RegistryBranchId != null && branchIds.Contains(r.RegistryBranchId.Value));
        }

        if (status is not null)
        {
            query = query.Where(r => r.Status == status);
        }

        var total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var reviews = await query.OrderByDescending(r => r.OpenedAt).ThenBy(r => r.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var items = new List<AccessReviewView>(reviews.Count);
        foreach (var review in reviews)
        {
            items.Add(await DescribeAccessReviewAsync(review, today, cancellationToken).ConfigureAwait(false));
        }

        return (items, total);
    }

    /// <inheritdoc />
    public Task<bool> HasOpenAccessReviewAsync(string scopeKind, Guid? registryBranchId, CancellationToken cancellationToken) =>
        db.AccessReviews.AnyAsync(r => r.Status == AccessReview.StatusOpen && r.ScopeKind == scopeKind && r.RegistryBranchId == registryBranchId, cancellationToken);

    /// <inheritdoc />
    public async Task<AccessReviewView> DescribeAccessReviewAsync(AccessReview review, DateOnly today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(review);
        var (branch, scope) = await ReviewScopeAsync(review, today, cancellationToken).ConfigureAwait(false);
        var openedOn = DateOnly.FromDateTime(VietnamTime.ToDisplay(review.OpenedAt).DateTime);
        var active = OfficerScopeQuery.Apply(db, scope).AsNoTracking().Where(o => o.AccountStatus == AccountStatus.Active);
        var accounts = await active.CountAsync(cancellationToken).ConfigureAwait(false);
        var reviewed = await active.CountAsync(o => o.LastAccessReviewAt != null && o.LastAccessReviewAt >= openedOn, cancellationToken).ConfigureAwait(false);
        var openedBy = await db.Officers.AsNoTracking().FirstOrDefaultAsync(o => o.Id == review.OpenedBy, cancellationToken).ConfigureAwait(false);
        var closedBy = review.ClosedBy is { } closer
            ? await db.Officers.AsNoTracking().FirstOrDefaultAsync(o => o.Id == closer, cancellationToken).ConfigureAwait(false)
            : null;
        return new AccessReviewView(review, branch, openedBy, accounts, reviewed, closedBy);
    }

    /// <inheritdoc />
    public async Task<bool> IsOfficerInAccessReviewAsync(AccessReview review, Guid officerId, DateOnly today, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(review);
        var (_, scope) = await ReviewScopeAsync(review, today, cancellationToken).ConfigureAwait(false);
        return await OfficerScopeQuery.Apply(db, scope).AsNoTracking().AnyAsync(o => o.Id == officerId, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<bool> IsSubjectVisibleDataFieldAsync(string code, CancellationToken cancellationToken) =>
        db.PersonalDataFields.AsNoTracking().AnyAsync(f => f.Code == code && f.ShownToSubject, cancellationToken);

    /// <summary>Phạm vi cán bộ của một đợt: chi nhánh kèm địa bàn đang hiệu lực, hoặc toàn thành phố.</summary>
    private async Task<(RegistryBranch? Branch, OfficerListScope Scope)> ReviewScopeAsync(AccessReview review, DateOnly today, CancellationToken cancellationToken)
    {
        if (review.ScopeKind != AccessReview.ScopeBranch || review.RegistryBranchId is not { } branchId)
        {
            return (null, new OfficerListScope(true, [], []));
        }

        var branch = await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId, cancellationToken).ConfigureAwait(false);
        var units = await db.Coverage.AsNoTracking()
            .Where(c => c.BranchId == branchId && c.ValidFrom <= today && (c.ValidTo == null || c.ValidTo > today))
            .Select(c => c.AdminUnitCode).ToListAsync(cancellationToken).ConfigureAwait(false);
        return (branch, new OfficerListScope(false, [branchId], units));
    }

    private static IQueryable<Officer> Overdue(IQueryable<Officer> query, DateOnly cutoff) =>
        query.Where(o => o.AccountStatus == AccountStatus.Active && (o.LastAccessReviewAt == null || o.LastAccessReviewAt < cutoff));

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
}
