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
public sealed class SystemCaseCommands(ITransactionDb db, CaseWorkflow workflow, OfficerCaseCommands officer, IParcelCaseHold parcelHold)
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

    /// <summary>
    /// restriction.released (QT-R8): land-parcel-service đã đặt thửa về tradable vì không đọc được hồ sơ mở; nếu thửa còn
    /// hồ sơ chưa kết thúc (kể cả đang tạm dừng) thì gọi SetParcelCaseHold đặt lại in_case. Không còn hồ sơ mở thì không
    /// gọi. Trả true khi đã gọi. Không đổi dữ liệu của transaction-service nên không ghi kiểm toán ở đây; land-parcel-service
    /// ghi nhật ký và phát parcel.trade_status_changed khi trạng thái đổi.
    /// </summary>
    public async Task<bool> OnRestrictionReleasedAsync(Guid parcelId, CancellationToken cancellationToken)
    {
        var open = await OpenCaseIdsHoldingParcelAsync(db, parcelId, cancellationToken);
        if (open.Count == 0)
        {
            return false;
        }

        await parcelHold.SetAsync(parcelId, true, open[0], cancellationToken);
        return true;
    }

    /// <summary>
    /// Đồng bộ cờ giữ thửa sau khi hồ sơ rời draft (nộp) hoặc tới trạng thái cuối (QT-R8, SetParcelCaseHold). Chạy từ bộ
    /// tiêu thụ case.state_changed, ngoài giao dịch CSDL của nghiệp vụ: sự kiện đã nằm trong outbox cùng giao dịch chuyển
    /// trạng thái nên không mất khi land-parcel-service tạm lỗi; lỗi gọi thì ném ra để bộ tiêu thụ thử lại. Luôn gửi giá
    /// trị đúng tại thời điểm xử lý (thửa còn hồ sơ mở hay không), không suy từ sự kiện, nên gọi lặp hay đến muộn đều vô
    /// hại. Trả null khi không có hồ sơ.
    /// </summary>
    public async Task<bool?> SyncParcelHoldForCaseAsync(Guid caseId, CancellationToken cancellationToken)
    {
        var parcelId = await db.Cases.AsNoTracking().Where(c => c.Id == caseId).Select(c => (Guid?)c.ParcelId).FirstOrDefaultAsync(cancellationToken);
        if (parcelId is not { } pid)
        {
            return null;
        }

        var open = await OpenCaseIdsHoldingParcelAsync(db, pid, cancellationToken);
        var hasOpen = open.Count > 0;
        await parcelHold.SetAsync(pid, hasOpen, hasOpen && !open.Contains(caseId) ? open[0] : caseId, cancellationToken);
        return hasOpen;
    }

    /// <summary>
    /// parcel.trade_status_changed: transaction-service không giữ bản sao trade_status (đọc trực tiếp land-parcel-service
    /// lúc tạo và nộp hồ sơ, chặn locked, restricted, not_digitized). Việc còn lại là tự chữa lệch cờ giữ thửa: thửa về
    /// tradable mà còn hồ sơ mở thì đặt lại in_case (như restriction.released, ví dụ sau khi mở khoá lệch dữ liệu); thửa ở
    /// in_case mà không còn hồ sơ mở thì bỏ giữ. Trạng thái khác (locked, restricted, not_digitized) ưu tiên cao hơn in_case
    /// nên không làm gì. Trả true khi đã gọi land-parcel-service.
    /// </summary>
    public async Task<bool> ReconcileParcelHoldAsync(Guid parcelId, ParcelTradeStatus toStatus, CancellationToken cancellationToken)
    {
        if (toStatus is not (ParcelTradeStatus.Tradable or ParcelTradeStatus.InCase))
        {
            return false;
        }

        var open = await OpenCaseIdsHoldingParcelAsync(db, parcelId, cancellationToken);
        var hasOpen = open.Count > 0;
        if (hasOpen == (toStatus == ParcelTradeStatus.InCase))
        {
            return false;
        }

        await parcelHold.SetAsync(parcelId, hasOpen, hasOpen ? open[0] : null, cancellationToken);
        return true;
    }

    /// <summary>
    /// Hồ sơ đang giữ thửa ở in_case: trạng thái mở (CaseStateMachine.IsOpen, gồm suspended), cũ nhất trước.
    /// CẦN CHỐT: T2.6b-DRAFT-HOLD — hồ sơ nháp (draft) chưa nộp không giữ thửa (đề xuất của tài liệu: nếu không, bất kỳ ai
    /// lập nháp cũng khoá được thửa).
    /// </summary>
    public static async Task<List<Guid>> OpenCaseIdsHoldingParcelAsync(ITransactionDb db, Guid parcelId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var open = CaseStateMachine.OpenStates.Append(CaseState.Suspended).ToArray();
        return await db.Cases.AsNoTracking()
            .Where(c => c.ParcelId == parcelId && open.Contains(c.State))
            .OrderBy(c => c.CreatedAt).Select(c => c.Id).ToListAsync(cancellationToken);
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
