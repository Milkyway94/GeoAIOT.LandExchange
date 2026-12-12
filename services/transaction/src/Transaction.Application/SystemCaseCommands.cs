using System.Text.Json.Nodes;
using Gddd.Outbox;
using Gddd.Time;
using Microsoft.EntityFrameworkCore;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>
/// Việc của tiến trình nền (người gọi system, phạm vi tài khoản dịch vụ): tạm dừng theo văn bản ngăn chặn và theo
/// khoá thửa do lệch dữ liệu iLIS, trả lại hồ sơ quá hạn bổ sung, đánh dấu quá hạn xử lý.
/// </summary>
public sealed class SystemCaseCommands(ITransactionDb db, CaseWorkflow workflow, OfficerCaseCommands officer)
{
    /// <summary>
    /// restriction.created: tự tìm hồ sơ mở trên thửa theo parcel_id (không dựa affected_case_ids) và chuyển suspended
    /// (auto_suspend_on_restriction). Không hoàn cọc (QD-COC-01). Trả số hồ sơ đã tạm dừng.
    /// </summary>
    public async Task<int> OnRestrictionCreatedAsync(Guid parcelId, Guid restrictionId, string restrictionType, string impact, CancellationToken cancellationToken)
    {
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        if (!settings.AutoSuspendOnRestriction)
        {
            return 0;
        }

        var cases = await OpenCasesAsync(parcelId, cancellationToken);
        var count = 0;
        foreach (var c in cases)
        {
            var blocks = impact != "informational" || (restrictionType == "mortgage" && c.CaseType is CaseType.Transfer or CaseType.Gift);
            if (!blocks)
            {
                continue;
            }

            await officer.SuspendCoreAsync(c, "restriction", "Thửa đất phát sinh văn bản ngăn chặn; hồ sơ tự động tạm dừng.", restrictionId, settings, cancellationToken);
            count++;
        }

        await db.SaveAsync(cancellationToken);
        return count;
    }

    /// <summary>parcel.locked: lệch dữ liệu với VNPT iLIS, tạm dừng hồ sơ mở trên thửa (ràng buộc 3, không tự hoà giải).</summary>
    public async Task<int> OnParcelLockedAsync(Guid parcelId, CancellationToken cancellationToken)
    {
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var cases = await OpenCasesAsync(parcelId, cancellationToken);
        foreach (var c in cases)
        {
            await officer.SuspendCoreAsync(c, "data_mismatch", "Dữ liệu thửa đất lệch với hệ thống đăng ký đất đai; hồ sơ tạm dừng chờ cán bộ xử lý.", null, settings, cancellationToken);
        }

        await db.SaveAsync(cancellationToken);
        return cases.Count;
    }

    /// <summary>Hết hạn bổ sung: hồ sơ chuyển returned (không phải rejected), phát case.supplement_expired.</summary>
    public async Task<int> ExpireSupplementsAsync(CancellationToken cancellationToken)
    {
        var now = workflow.Now();
        var due = await db.Supplements.Where(s => s.Status == SupplementStatus.Open && s.DueAt < now)
            .OrderBy(s => s.DueAt).Take(100).ToListAsync(cancellationToken);
        if (due.Count == 0)
        {
            return 0;
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        foreach (var s in due)
        {
            s.Status = SupplementStatus.Expired;
            s.SlaPauseSeconds = (long)(now - (s.SlaPauseStartedAt ?? s.RequestedAt)).TotalSeconds;
            s.Version++;
            var c = await db.Cases.FirstOrDefaultAsync(x => x.Id == s.CaseId, cancellationToken);
            if (c is null || c.State != CaseState.AwaitingSupplement)
            {
                continue;
            }

            var history = await workflow.TransitionAsync(c, CaseState.Returned, "return", settings,
                new TransitionInput { ReasonText = "Quá hạn bổ sung hồ sơ; hồ sơ được trả lại, công dân nộp hồ sơ mới." }, cancellationToken);
            workflow.Enqueue("case.supplement_expired", c.Id, now, new JsonObject
            {
                ["case_id"] = c.Id.ToString("D"),
                ["supplement_request_id"] = s.Id.ToString("D"),
            });
            workflow.RecordDecision(c, history, "case.return", "Trả lại hồ sơ quá hạn bổ sung", LedgerRecordType.CaseStepChange, settings);
        }

        await db.SaveAsync(cancellationToken);
        return due.Count;
    }

    /// <summary>Đánh dấu quá hạn xử lý của bước hiện tại (BR-050..BR-053), phát case.sla_breached một lần mỗi hồ sơ.</summary>
    public async Task<int> MarkSlaBreachesAsync(CancellationToken cancellationToken)
    {
        var now = workflow.Now();
        var running = CaseStateMachine.OpenStates.Where(s => !CaseStateMachine.PausesSla(s)).ToArray();
        var cases = await db.Cases
            .Where(c => running.Contains(c.State) && !c.SlaBreached && c.CurrentStepDueAt != null && c.CurrentStepDueAt < now)
            .OrderBy(c => c.CurrentStepDueAt).Take(200).ToListAsync(cancellationToken);
        if (cases.Count == 0)
        {
            return 0;
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        foreach (var c in cases)
        {
            var dueDay = DateOnly.FromDateTime(VietnamTime.ToDisplay(c.CurrentStepDueAt!.Value).DateTime);
            var days = Math.Max(1, settings.Calendar.WorkingDaysBetween(dueDay, RiskFlagEvaluator.Today(now)));
            c.SlaBreached = true;
            c.SlaBreachDays = days;
            c.Version++;
            workflow.Enqueue("case.sla_breached", c.Id, now, new JsonObject
            {
                ["case_id"] = c.Id.ToString("D"),
                ["case_code"] = c.CaseCode,
                ["step_no"] = (int)c.StepNo,
                ["due_at"] = VietnamTime.ToUtcRfc3339(c.CurrentStepDueAt.Value),
                ["breach_days"] = days,
            });
        }

        await db.SaveAsync(cancellationToken);
        return cases.Count;
    }

    private async Task<List<TransactionCase>> OpenCasesAsync(Guid parcelId, CancellationToken cancellationToken)
    {
        var open = CaseStateMachine.OpenStates.ToArray();
        return await db.Cases.Where(c => c.ParcelId == parcelId && open.Contains(c.State)).ToListAsync(cancellationToken);
    }
}
