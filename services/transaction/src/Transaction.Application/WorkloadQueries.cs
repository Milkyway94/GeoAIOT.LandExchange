using System.Text.Json.Nodes;
using Gddd.Errors;
using Microsoft.EntityFrameworkCore;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Bộ lọc của GET /admin/workload.</summary>
public sealed record WorkloadFilter(IReadOnlyList<string> AdminUnitCodes, Guid? RegistryBranchId);

/// <summary>
/// GET /admin/workload (docs/04 mục 3.6, WorkloadReport). Mã quyền case.bulk_assign (docs/06 mục 2.1 "Phân công hàng loạt,
/// cân đối tải", chỉ unit_leader, phạm vi). Chỉ đếm hồ sơ trong phạm vi dữ liệu người gọi: db.Cases đã lọc phạm vi ở tầng
/// truy vấn (ScopedDbContext, RLS), lọc admin_unit_code chỉ thu hẹp trong phạm vi được phép.
/// </summary>
public sealed class WorkloadQueries(ITransactionDb db, ActorContext actor, IOfficerDirectory officers, TimeProvider time)
{
    /// <summary>Số bước của quy trình (chương 01 mục 3.1).</summary>
    public const int StepCount = 8;

    /// <summary>Dựng WorkloadReport.</summary>
    public async Task<JsonObject> ReportAsync(WorkloadFilter filter, IReadOnlySet<string>? allowedUnits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        actor.Require(Permissions.CaseBulkAssign);

        var open = CaseStateMachine.OpenStates.Append(CaseState.Suspended).ToArray();
        var cases = db.Cases.AsNoTracking().Where(c => open.Contains(c.State));
        if (filter.AdminUnitCodes.Count > 0)
        {
            var units = allowedUnits is null ? filter.AdminUnitCodes.ToList() : filter.AdminUnitCodes.Where(allowedUnits.Contains).ToList();
            cases = cases.Where(c => units.Contains(c.AdminUnitCode));
        }

        if (filter.RegistryBranchId is { } branch)
        {
            cases = cases.Where(c => c.RegistryBranchId == branch);
        }

        var rows = await db.Assignments.AsNoTracking()
            .Where(a => a.ReleasedAt == null)
            .Join(cases, a => a.CaseId, c => c.Id, (a, c) => new { a.OfficerId, a.RoleCode, c.SlaBreached })
            .GroupBy(x => new { x.OfficerId, x.RoleCode })
            .Select(g => new { g.Key.OfficerId, g.Key.RoleCode, Open = g.Count(), Breached = g.Count(x => x.SlaBreached) })
            .ToListAsync(cancellationToken);

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var names = await NamesAsync([.. rows.Select(r => r.OfficerId).Distinct()], cancellationToken);
        var officerNodes = rows
            .OrderByDescending(r => r.Open).ThenBy(r => r.OfficerId).ThenBy(r => r.RoleCode, StringComparer.Ordinal)
            .Select(r => (JsonNode)new JsonObject
            {
                ["officer"] = OfficerRef(r.OfficerId, names),
                ["role_code"] = r.RoleCode,
                ["open_case_count"] = r.Open,
                ["breached_case_count"] = r.Breached,

                // CẦN CHỐT: T4.1-AVG-PROCESSING — cách tính số ngày làm việc trung bình (hồ sơ nào, kỳ nào, mốc bắt đầu và kết
                // thúc theo bước) chưa có trong tài liệu; trả null ("chưa có hồ sơ nào để tính"), không đoán số.
                ["avg_processing_days"] = null,
                ["case_load_limit"] = settings.OfficerCaseLoadLimit,
            });

        var steps = Enumerable.Range(1, StepCount).Select(step => (JsonNode)new JsonObject
        {
            ["step_no"] = step,

            // CẦN CHỐT: T4.1-AVG-PROCESSING (như trên).
            ["avg_days"] = null,
            ["limit_days"] = StepLimit(step, settings),
        });

        return new JsonObject
        {
            ["officers"] = new JsonArray([.. officerNodes]),
            ["steps"] = new JsonArray([.. steps]),
            ["computed_at"] = Json.Time(time.GetUtcNow()),
        };
    }

    /// <summary>Hạn của bước theo system_setting sla_step*_days; bước không có khoá thì null.</summary>
    public static int? StepLimit(int stepNo, CaseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return stepNo switch
        {
            2 => settings.ReceiveDays,
            3 => settings.VerifyDays,
            4 => settings.PublishDays,
            7 => settings.RegisterDays,
            _ => null,
        };
    }

    /// <summary>OfficerRef kèm full_name khi tra được (common.yaml: không lấy được thì chỉ trả id).</summary>
    public static JsonObject OfficerRef(Guid id, IReadOnlyDictionary<Guid, string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var node = new JsonObject { ["id"] = id.ToString("D") };
        if (names.TryGetValue(id, out var name) && !string.IsNullOrEmpty(name))
        {
            node["full_name"] = name;
        }

        return node;
    }

    private async Task<IReadOnlyDictionary<Guid, string>> NamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        try
        {
            return await officers.GetOfficerNamesAsync(ids, cancellationToken);
        }
        catch (GdddException ex) when (ex.Definition.Code == ErrorCodes.IntegrationUnavailable)
        {
            // Họ tên chỉ để hiển thị; identity-service không trả lời thì chỉ trả id (OfficerRef, common.yaml).
            return new Dictionary<Guid, string>();
        }
    }
}
