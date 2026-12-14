using System.Text.Json.Nodes;
using Gddd.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>
/// Gắn bên giao dịch với tài khoản công dân (docs/01 mục 3.6, docs/04 QT-C19, transaction V008). Đề xuất của tài liệu, chờ
/// CC-204. Chạy trong ngữ cảnh hệ thống (tài khoản dịch vụ) vì chính sách hàng chưa cho công dân thấy hồ sơ mình chưa được
/// gắn. Băm số định danh lấy từ identity-service (AccessService.ResolveCitizenBySubject), không nhận từ client.
/// </summary>
public sealed partial class PartyLinker(ITransactionDb db, ActorContext actor, CaseWorkflow workflow, FinanceRecorder recorder, ILogger<PartyLinker> logger)
{
    /// <summary>Tên tiến trình nền ghi vào kiểm toán.</summary>
    public const string ProcessName = "party-link";

    /// <summary>citizen_link_method của người lập hồ sơ.</summary>
    public const string CreatorMethod = "creator";

    /// <summary>citizen_link_method khi băm số định danh khớp.</summary>
    public const string HashMatchMethod = "national_id_hash_match";

    private static readonly CaseState[] Terminal = [.. CaseStateMachine.TerminalStates];

    /// <summary>
    /// Gắn mọi dòng case_party chưa gắn, party_kind = citizen, cùng băm, thuộc hồ sơ chưa kết thúc. Dòng đã gắn công dân
    /// khác không bị ghi đè (chỉ ghi nhật ký kỹ thuật). Mỗi dòng gắn ghi một bản kiểm toán trong cùng giao dịch. Trả số dòng
    /// vừa gắn.
    /// </summary>
    public async Task<int> LinkAsync(Guid citizenId, byte[] nationalIdHash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(nationalIdHash);
        if (actor.Kind != ActorKind.System || nationalIdHash.Length != 32)
        {
            return 0;
        }

        var rows = await (from p in db.Parties
                          join c in db.Cases on p.CaseId equals c.Id
                          where p.CitizenId == null && p.PartyKind == PartyKind.Citizen && p.NationalIdHash == nationalIdHash
                              && !Terminal.Contains(c.State)
                          select new { Party = p, Case = c }).ToListAsync(cancellationToken);
        var foreign = await (from p in db.Parties.AsNoTracking()
                             join c in db.Cases on p.CaseId equals c.Id
                             where p.CitizenId != null && p.CitizenId != citizenId && p.NationalIdHash == nationalIdHash
                                 && !Terminal.Contains(c.State)
                             select p.Id).CountAsync(cancellationToken);
        if (foreign > 0)
        {
            // Không ghi đè dòng đã gắn công dân khác; không ghi giá trị băm hay mã công dân vào nhật ký.
            LogForeignLink(logger, foreign);
        }

        if (rows.Count == 0)
        {
            return 0;
        }

        var now = workflow.Now();
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        foreach (var row in rows)
        {
            row.Party.CitizenId = citizenId;
            row.Party.CitizenLinkedAt = now;
            row.Party.CitizenLinkMethod = HashMatchMethod;
            row.Party.Version++;
            // docs/04 QT-C19 (sửa ở T3.C2): category = data_edit, action_code = case.party_link.
            recorder.Record(AuditCategory.DataEdit, "case.party_link", "Gắn bên giao dịch với tài khoản công dân", "transaction_case", row.Case.Id,
                row.Case.CaseCode, row.Case.AdminUnitCode,
                new JsonObject
                {
                    ["case_party_id"] = row.Party.Id.ToString("D"),
                    ["role"] = EnumText.Of(row.Party.Role),
                    ["citizen_id"] = citizenId.ToString("D"),
                    ["citizen_link_method"] = HashMatchMethod,
                },
                null, settings, now);

            // QT-C19 (task T3.C2): case.party_linked cùng giao dịch; notification-service tạo thông báo trong ứng dụng.
            workflow.Enqueue("case.party_linked", row.Case.Id, now, new JsonObject
            {
                ["case_id"] = row.Case.Id.ToString("D"),
                ["case_code"] = row.Case.CaseCode,
                ["case_type"] = EnumText.Of(row.Case.CaseType),
                ["case_party_id"] = row.Party.Id.ToString("D"),
                ["party_role"] = EnumText.Of(row.Party.Role),
                ["citizen_id"] = citizenId.ToString("D"),
                ["linked_at"] = Gddd.Time.VietnamTime.ToUtcRfc3339(now),
                ["admin_unit_code"] = row.Case.AdminUnitCode,
            });
        }

        await db.SaveAsync(cancellationToken);
        return rows.Count;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Có {Count} dòng case_party cùng băm số định danh đã gắn công dân khác; không ghi đè (QT-C19)")]
    private static partial void LogForeignLink(ILogger logger, int count);
}
