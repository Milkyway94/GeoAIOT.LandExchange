using Microsoft.EntityFrameworkCore;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>
/// Nạp hồ sơ theo người gọi. Cán bộ và tiến trình nền đi qua bộ lọc phạm vi lớp 1 (đơn vị hành chính và quyền xem
/// nội dung hồ sơ); công dân bỏ bộ lọc lớp 1 (lớp 1 không biết chủ sở hữu) và lọc tường minh theo người lập hoặc
/// bên tham gia, lớp 2 là chính sách p_transaction_case_citizen.
/// </summary>
public sealed class CaseStore(ITransactionDb db, ActorContext actor)
{
    /// <summary>Hồ sơ trong phạm vi của cán bộ hoặc tiến trình nền; ngoài phạm vi thì NOT_FOUND.</summary>
    public async Task<TransactionCase> ForOfficerAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Cases.FirstOrDefaultAsync(c => c.Id == id, cancellationToken) ?? throw Errors.NotFound();

    /// <summary>Hồ sơ công dân được xem: do mình lập hoặc mình là một bên.</summary>
    public async Task<TransactionCase> ForCitizenReadAsync(Guid id, CancellationToken cancellationToken)
    {
        var citizenId = actor.RequireCitizenId();
        return await CitizenVisible(citizenId).FirstOrDefaultAsync(c => c.Id == id, cancellationToken) ?? throw Errors.NotFound();
    }

    /// <summary>Hồ sơ công dân được sửa: chỉ hồ sơ do mình lập.</summary>
    public async Task<TransactionCase> ForCitizenWriteAsync(Guid id, CancellationToken cancellationToken)
    {
        var citizenId = actor.RequireCitizenId();
        var c = await db.Cases.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id, cancellationToken) ?? throw Errors.NotFound();
        if (c.CreatedByCitizenId != citizenId)
        {
            // Là một bên nhưng không phải người lập: thấy được, không sửa được.
            throw new Gddd.Errors.GdddException(Gddd.Errors.ErrorCodes.PermissionDenied);
        }

        await ResolveActingOrganizationAsync(c.Id, cancellationToken);
        return c;
    }

    /// <summary>
    /// docs/06 AC-060 (task T2.C11): công dân có represented_organization_id thì đối chiếu với bên tổ chức của hồ sơ để ghi
    /// actor_role_code = organization_rep; không có thì không truy vấn.
    /// </summary>
    private async Task ResolveActingOrganizationAsync(Guid caseId, CancellationToken cancellationToken)
    {
        if (actor.RepresentedOrganizationId is not { } org)
        {
            return;
        }

        var organizations = await db.Parties.IgnoreQueryFilters()
            .Where(p => p.CaseId == caseId && p.PartyKind == PartyKind.Organization && p.OrganizationId == org)
            .Select(p => p.OrganizationId!.Value)
            .ToListAsync(cancellationToken);
        actor.ActForOrganizationParty(organizations);
    }

    /// <summary>Truy vấn hồ sơ công dân được xem.</summary>
    public IQueryable<TransactionCase> CitizenVisible(Guid citizenId) =>
        db.Cases.IgnoreQueryFilters().Where(c => c.CreatedByCitizenId == citizenId
            || db.Parties.IgnoreQueryFilters().Any(p => p.CaseId == c.Id && p.CitizenId == citizenId));

    /// <summary>Bảng con của hồ sơ đã được phép xem (đã kiểm quyền đọc hồ sơ cha).</summary>
    public IQueryable<T> Children<T>(DbSet<T> set)
        where T : class => actor.Kind == ActorKind.Citizen ? set.IgnoreQueryFilters() : set;

    /// <summary>Hồ sơ mở (không nháp, không đóng) trên một thửa đất, kể cả hồ sơ ngoài phạm vi (dùng trong phạm vi hệ thống).</summary>
    public static readonly CaseState[] ClosedOrDraft = [CaseState.Draft, CaseState.Completed, CaseState.Rejected, CaseState.Returned, CaseState.Cancelled];
}
