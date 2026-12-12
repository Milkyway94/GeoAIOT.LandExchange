using Microsoft.EntityFrameworkCore;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Truy vấn hồ sơ chưa kết thúc cho lời gọi nội bộ (CaseAccessService.HasOpenCases).</summary>
public static class OpenCaseQueries
{
    /// <summary>
    /// Số hồ sơ chưa kết thúc mà công dân lập hoặc là một bên (case_party.citizen_id). Chưa kết thúc là mọi trạng thái
    /// ngoài trạng thái cuối (completed, rejected, returned, cancelled), theo định nghĩa của RPC; gồm cả draft và suspended.
    /// Chạy dưới phạm vi tài khoản dịch vụ, không trả nội dung hồ sơ.
    /// </summary>
    public static Task<int> CountForCitizenAsync(ITransactionDb db, Guid citizenId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var terminal = CaseStateMachine.TerminalStates.ToArray();
        var asParty = db.Parties.Where(p => p.CitizenId == citizenId).Select(p => p.CaseId);
        return db.Cases.AsNoTracking()
            .Where(c => !terminal.Contains(c.State) && (c.CreatedByCitizenId == citizenId || asParty.Contains(c.Id)))
            .CountAsync(cancellationToken);
    }
}
