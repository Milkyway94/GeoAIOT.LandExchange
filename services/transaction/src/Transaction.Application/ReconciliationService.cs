using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Tóm tắt một lần chạy đối soát.</summary>
public sealed record ReconcileSummary(DateTimeOffset From, DateTimeOffset To, int Lines, int Skipped, int Matched, int Mismatched, int MissingInTreasury)
{
    /// <summary>Thân phản hồi của POST /admin/reconciliations/run (chỉ số đếm, không có nội dung hồ sơ).</summary>
    public JsonObject ToJson() => new()
    {
        ["statement_from"] = Json.Day(DateOnly.FromDateTime(Gddd.Time.VietnamTime.ToDisplay(From).DateTime)),
        ["statement_to"] = Json.Day(DateOnly.FromDateTime(Gddd.Time.VietnamTime.ToDisplay(To).DateTime)),
        ["line_count"] = Lines,
        ["already_reconciled_count"] = Skipped,
        ["matched_count"] = Matched,
        ["mismatch_count"] = Mismatched,
        ["missing_in_treasury_count"] = MissingInTreasury,
    };
}

/// <summary>Đầu vào xử lý một dòng đối soát lệch.</summary>
public sealed record ResolveInput(string Action, Guid? PaymentTransactionId, Guid? CaseId, string ResolutionNote);

/// <summary>
/// Đối soát Kho bạc (docs/01 mục 10.1, docs/03 mục 8.6, docs/05 mục 5.5). Khớp thì đơn nộp sang paid, khoản sang paid, tiền
/// cọc sang holding; lệch thì ghi treasury_reconciliation để cán bộ xử lý, không tự hoà giải, không sửa số tiền.
/// </summary>
public sealed partial class ReconciliationService(
    ITransactionDb db,
    ActorContext actor,
    CaseWorkflow workflow,
    FinanceRecorder recorder,
    ITreasuryStatementSource treasury,
    ITreasuryMismatchRegistry mismatchQueue,
    ISystemScope system,
    IOptions<FinanceOptions> finance,
    ILogger<ReconciliationService> logger)
{
    /// <summary>Tên tiến trình nền đối soát.</summary>
    public const string ProcessName = "treasury_reconcile";

    /// <summary>Hành động xử lý dòng lệch (hợp đồng resolution_action).</summary>
    public static readonly string[] Actions = ["manual_assign", "no_action", "confirm_external", "confirm_platform"];

    /// <summary>
    /// POST /admin/reconciliations/run: cán bộ có treasury.reconcile.run chạy ngay. Việc đối soát chạy bằng tài khoản dịch vụ
    /// (toàn thành phố, vì một bút toán chưa biết thuộc hồ sơ nào); phản hồi chỉ có số đếm.
    /// </summary>
    public async Task<ReconcileSummary> RunNowAsync(CancellationToken cancellationToken)
    {
        actor.Require(FinancePermissions.ReconcileRun);
        actor.RequireOfficerId();
        return await system.RunAsync(ProcessName, sp => sp.GetRequiredService<ReconciliationService>().RunAsync(cancellationToken));
    }

    /// <summary>Một lần đối soát (tiến trình nền, phạm vi tài khoản dịch vụ). Bút toán đã đối soát bỏ qua (idempotent).</summary>
    public async Task<ReconcileSummary> RunAsync(CancellationToken cancellationToken)
    {
        var now = workflow.Now();
        var from = now.AddDays(-Math.Max(1, finance.Value.ReconcileLookbackDays));
        var lines = await treasury.ListAsync(from, now, cancellationToken);
        var summary = await ReconcileLinesAsync(lines, from, now, true, cancellationToken);
        await QueueOpenMismatchesAsync(cancellationToken);
        return summary;
    }

    /// <summary>
    /// Đối soát sớm một bút toán do Kho bạc báo (sự kiện treasury.statement_entry_received; tiến trình nền). Lần đối soát
    /// 06:00, 18:00 vẫn là nguồn đủ (CC-15). Bút toán đã đối soát bỏ qua. Trả true khi bút toán mới được ghi.
    /// </summary>
    public async Task<bool> ReconcileEntryAsync(TreasuryStatementLine line, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(line);
        var now = workflow.Now();
        var summary = await ReconcileLinesAsync([line], line.OccurredAt, now, false, cancellationToken);
        await QueueOpenMismatchesAsync(cancellationToken);
        return summary.Skipped == 0;
    }

    private async Task<ReconcileSummary> ReconcileLinesAsync(
        IReadOnlyList<TreasuryStatementLine> lines, DateTimeOffset from, DateTimeOffset now, bool checkMissing, CancellationToken cancellationToken)
    {
        await using var tx = await db.Context.Database.BeginTransactionAsync(cancellationToken);
        // Hai lần chạy đồng thời (lịch, lệnh tay, sự kiện) không ghi trùng: khoá mức giao dịch theo tên tiến trình.
        await db.Context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtext('transaction.treasury_reconcile'))", cancellationToken);
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var jobId = Guid.CreateVersion7();
        var refs = lines.Select(l => l.TreasuryRef).ToList();
        var seen = (await db.Reconciliations.Where(r => r.TreasuryRef != null && refs.Contains(r.TreasuryRef)).Select(r => r.TreasuryRef!).ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);
        int skipped = 0, matched = 0, mismatched = 0;
        foreach (var line in lines.OrderBy(l => l.OccurredAt))
        {
            if (!seen.Add(line.TreasuryRef))
            {
                skipped++;
                continue;
            }

            var ok = line.Direction == "debit"
                ? await DebitAsync(line, jobId, now, cancellationToken)
                : await CreditAsync(line, jobId, now, settings, cancellationToken);
            if (ok)
            {
                matched++;
            }
            else
            {
                mismatched++;
            }
        }

        var missing = checkMissing ? await MissingInTreasuryAsync(from, jobId, now, cancellationToken) : 0;
        await db.SaveAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return new ReconcileSummary(from, now, lines.Count, skipped, matched, mismatched, missing);
    }

    /// <summary>
    /// Xếp mọi dòng lệch còn mở có mã Kho bạc vào hàng đợi e_treasury_ref qua integration-gateway (QT-F21). Gọi sau khi chốt
    /// giao dịch; idempotent theo treasury_reconciliation_id nên gọi lại ở lần đối soát sau là đường thử lại khi
    /// integration-gateway tạm lỗi.
    /// </summary>
    private async Task QueueOpenMismatchesAsync(CancellationToken cancellationToken)
    {
        var open = await (from r in db.Reconciliations.AsNoTracking()
                          where r.TreasuryRef != null && r.TreasuryAmountVnd != null
                              && r.Status != ReconciliationStatus.Matched && r.Status != ReconciliationStatus.Resolved
                          join c in db.Cases on r.CaseId equals (Guid?)c.Id into cases
                          from c in cases.DefaultIfEmpty()
                          select new { Row = r, AdminUnitCode = c == null ? null : c.AdminUnitCode })
            .OrderBy(x => x.Row.ReconciledAt).Take(MaxQueuePerRun).ToListAsync(cancellationToken);
        foreach (var x in open)
        {
            var r = x.Row;
            try
            {
                await mismatchQueue.QueueAsync(new TreasuryMismatch(
                    r.Id, r.TreasuryRef!, (long)r.TreasuryAmountVnd!.Value, r.TreasuryMemo, r.TreasuryValueDate ?? DateOnly.FromDateTime(r.ReconciledAt.UtcDateTime),
                    r.Status, r.PaymentTransactionId, r.CaseId, x.AdminUnitCode), cancellationToken);
            }
            catch (GdddException ex) when (ex.Code is ErrorCodes.IntegrationUnavailable or ErrorCodes.IntegrationNotConnected)
            {
                // Không làm hỏng đối soát đã chốt; lần chạy sau gọi lại (idempotent).
                LogQueueFailed(logger, r.Id, ex.Code);
                return;
            }
        }
    }

    /// <summary>Số dòng lệch tối đa đẩy sang hàng đợi mỗi lần chạy.</summary>
    public const int MaxQueuePerRun = 500;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Chưa xếp được dòng đối soát {ReconciliationId} vào hàng đợi e_treasury_ref ({Code}); thử lại ở lần đối soát sau")]
    private static partial void LogQueueFailed(ILogger logger, Guid reconciliationId, string code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Chưa đóng được mục e_treasury_ref của dòng đối soát {ReconciliationId} ({Code})")]
    private static partial void LogCloseFailed(ILogger logger, Guid reconciliationId, string code);

    /// <summary>
    /// POST /admin/reconciliations/{id}/resolve (escrow.manual_match). Đề xuất của tài liệu (CẦN CHỐT: CC-175 — ma trận hành
    /// động): manual_assign chỉ cho dòng unmatched_reference, missing_in_platform với số tiền đúng bằng đơn được gán; các hành
    /// động còn lại chỉ ghi nhận kết luận. amount_mismatch không sửa số tiền: cán bộ ghi nhận và chuyển cơ quan thuế.
    /// </summary>
    public async Task<TreasuryReconciliation> ResolveAsync(Guid id, ResolveInput input, int? expectedVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        actor.Require(FinancePermissions.EscrowManualMatch);
        var officerId = actor.RequireOfficerId();
        if (!Actions.Contains(input.Action, StringComparer.Ordinal))
        {
            throw Errors.Validation("resolution_action", "invalid");
        }

        if (string.IsNullOrWhiteSpace(input.ResolutionNote) || input.ResolutionNote.Trim().Length < 10)
        {
            throw Errors.Validation("resolution_note", "too_short");
        }

        var cityWide = db.DataScope.IsCityWide;
        var row = await db.Reconciliations.FirstOrDefaultAsync(
            r => r.Id == id && (r.CaseId == null ? cityWide : db.Cases.Any(c => c.Id == r.CaseId)), cancellationToken) ?? throw Errors.NotFound();
        if (expectedVersion is { } v && v != row.Version)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion);
        }

        if (row.Status is ReconciliationStatus.Matched or ReconciliationStatus.Resolved)
        {
            throw new GdddException(ErrorCodes.PaymentAlreadySettled);
        }

        var now = workflow.Now();
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        await using var tx = await Tx.BeginAsync(db, cancellationToken);
        TransactionCase? c = null;
        if (input.Action == "manual_assign")
        {
            c = await ManualAssignAsync(row, input, now, settings, cancellationToken);
        }
        else if (row.CaseId is { } caseId)
        {
            c = await db.Cases.FirstOrDefaultAsync(x => x.Id == caseId, cancellationToken);
        }

        row.Status = ReconciliationStatus.Resolved;
        row.ResolvedBy = officerId;
        row.ResolvedAt = now;
        row.ResolutionNote = input.ResolutionNote.Trim();
        row.Version++;
        // docs/09 mục 9.6: record_id của sync_error_resolution là id dòng nhật ký kiểm toán quyết định, cũng là
        // resolution_audit_log_id gửi integration-gateway (QT-I9).
        var auditId = Guid.CreateVersion7();
        var recordedAuditId = recorder.Record(AuditCategory.CaseDecision, "treasury.reconcile_resolve", "Xử lý dòng đối soát Kho bạc lệch",
            "treasury_reconciliation", row.Id, row.TreasuryRef, c?.AdminUnitCode,
            new JsonObject { ["resolution_action"] = input.Action, ["case_code"] = c?.CaseCode, ["difference_vnd"] = Json.Money(row.DifferenceVnd) },
            FinanceRecorder.Ledger(LedgerRecordType.SyncErrorResolution, auditId, "treasury_reconciliation", FinanceViews.ReconciliationRecord(row, input.Action)),
            settings, now, auditId);
        await db.SaveAsync(cancellationToken);
        await Tx.CommitAsync(tx, cancellationToken);

        // QT-F21: đóng mục e_treasury_ref sau khi quyết định đã chốt (chỉ chép quyết định, không quyết gì ở gateway).
        try
        {
            await mismatchQueue.CloseAsync(new TreasuryMismatchResolution(row.Id, input.Action, officerId, now, row.ResolutionNote, recordedAuditId), cancellationToken);
        }
        catch (GdddException ex) when (ex.Code is ErrorCodes.IntegrationUnavailable or ErrorCodes.IntegrationNotConnected)
        {
            LogCloseFailed(logger, row.Id, ex.Code);
        }

        return row;
    }

    private async Task<TransactionCase> ManualAssignAsync(TreasuryReconciliation row, ResolveInput input, DateTimeOffset now, CaseSettings settings, CancellationToken cancellationToken)
    {
        if (row.Status == ReconciliationStatus.AmountMismatch)
        {
            // Lệch số tiền: không gán, không sửa số; cán bộ ghi nhận và chuyển cơ quan thuế (docs/04 mục 3.9).
            throw new GdddException(ErrorCodes.PaymentAmountMismatch);
        }

        if (row.Status is not (ReconciliationStatus.UnmatchedReference or ReconciliationStatus.MissingInPlatform) || row.TreasuryAmountVnd is not { } amount)
        {
            throw Errors.Validation("resolution_action", "not_assignable");
        }

        var c = input.CaseId is { } caseId
            ? await db.Cases.FirstOrDefaultAsync(x => x.Id == caseId, cancellationToken) ?? throw Errors.NotFound()
            : null;
        PaymentOrder? order = null;
        PaymentTransaction? txn = null;
        if (input.PaymentTransactionId is { } txnId)
        {
            txn = await db.PaymentTransactions.FirstOrDefaultAsync(t => t.Id == txnId, cancellationToken) ?? throw Errors.NotFound();
            order = await db.PaymentOrders.FirstOrDefaultAsync(o => o.Id == txn.PaymentOrderId && db.Cases.Any(x => x.Id == o.CaseId), cancellationToken)
                ?? throw Errors.NotFound();
        }
        else if (c is not null)
        {
            var open = await db.PaymentOrders.Where(o => o.CaseId == c.Id && o.TotalAmountVnd == amount
                    && (o.Status == PaymentOrderStatus.Created || o.Status == PaymentOrderStatus.Pending || o.Status == PaymentOrderStatus.PartiallyPaid))
                .ToListAsync(cancellationToken);
            order = open.Count == 1 ? open[0] : throw Errors.Validation("case_id", open.Count == 0 ? "no_open_order_with_amount" : "ambiguous_order");
        }
        else
        {
            throw Errors.Validation("payment_transaction_id", "required");
        }

        if (order.Status == PaymentOrderStatus.Paid)
        {
            throw new GdddException(ErrorCodes.PaymentAlreadySettled);
        }

        if (order.TotalAmountVnd != amount)
        {
            // Không tự sửa số tiền (docs/04 mục 3.9).
            throw new GdddException(ErrorCodes.PaymentAmountMismatch);
        }

        c ??= await db.Cases.FirstAsync(x => x.Id == order.CaseId, cancellationToken);
        if (c.Id != order.CaseId)
        {
            throw Errors.Validation("case_id", "order_of_other_case");
        }

        if (await DepositBlockedAsync(order, cancellationToken))
        {
            throw Errors.Validation("case_id", "escrow_exists");
        }

        row.CaseId = c.Id;
        row.PlatformAmountVnd = order.TotalAmountVnd;
        row.DifferenceVnd = amount - order.TotalAmountVnd;
        await SettleAsync(order, txn, row, new TreasuryStatementLine(row.TreasuryRef ?? row.Id.ToString("N"), null, "credit", (long)amount, row.TreasuryMemo,
            row.TreasuryValueDate ?? DateOnly.FromDateTime(now.UtcDateTime), now), c, now, settings, cancellationToken);
        return c;
    }

    private async Task<bool> CreditAsync(TreasuryStatementLine line, Guid jobId, DateTimeOffset now, CaseSettings settings, CancellationToken cancellationToken)
    {
        var open = await (from o in db.PaymentOrders
                          join k in db.Cases on o.CaseId equals k.Id
                          where o.Status == PaymentOrderStatus.Created || o.Status == PaymentOrderStatus.Pending || o.Status == PaymentOrderStatus.PartiallyPaid
                          select new OpenOrder(o.Id, o.CaseId, k.CaseCode, o.OrderCode, o.TotalAmountVnd)).ToListAsync(cancellationToken);
        var match = TreasuryMatcher.MatchCredit(line.Memo, line.AmountVnd, open);
        var row = NewRow(line, jobId, now, match.Status);
        row.CaseId = match.CaseId;
        row.PlatformAmountVnd = match.PlatformAmountVnd;
        row.DifferenceVnd = match.PlatformAmountVnd is { } p ? line.AmountVnd - p : null;
        db.Reconciliations.Add(row);
        if (match.Status != ReconciliationStatus.Matched || match.Order is null)
        {
            Mismatch(row, now);
            return false;
        }

        var order = await db.PaymentOrders.FirstAsync(o => o.Id == match.Order.OrderId, cancellationToken);
        if (await DepositBlockedAsync(order, cancellationToken))
        {
            // escrow_deposit.case_id là UNIQUE: tiền cọc thứ hai của cùng hồ sơ để cán bộ xử lý, không ghi nhận tự động.
            row.Status = ReconciliationStatus.MissingInPlatform;
            Mismatch(row, now);
            return false;
        }

        var c = await db.Cases.FirstAsync(x => x.Id == order.CaseId, cancellationToken);
        await SettleAsync(order, null, row, line, c, now, settings, cancellationToken);
        return true;
    }

    // Bút toán tiền ra (giải ngân, hoàn trả cọc): khớp khi cán bộ đã ghi nhận biến động cùng mã Kho bạc.
    private async Task<bool> DebitAsync(TreasuryStatementLine line, Guid jobId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var movement = await db.EscrowMovements.FirstOrDefaultAsync(m => m.TreasuryRef == line.TreasuryRef, cancellationToken);
        var deposit = movement is null ? null : await db.EscrowDeposits.FirstOrDefaultAsync(d => d.Id == movement.EscrowDepositId, cancellationToken);
        var status = movement is null ? ReconciliationStatus.MissingInPlatform
            : movement.AmountVnd == line.AmountVnd ? ReconciliationStatus.Matched : ReconciliationStatus.AmountMismatch;
        var row = NewRow(line, jobId, now, status);
        row.CaseId = deposit?.CaseId;
        row.PlatformAmountVnd = movement?.AmountVnd;
        row.DifferenceVnd = movement is null ? null : line.AmountVnd - movement.AmountVnd;
        db.Reconciliations.Add(row);
        if (status != ReconciliationStatus.Matched)
        {
            Mismatch(row, now);
            return false;
        }

        return true;
    }

    // Cổng thanh toán báo thành công nhưng sau cả cửa sổ sao kê vẫn không thấy tiền về Kho bạc.
    private async Task<int> MissingInTreasuryAsync(DateTimeOffset windowStart, Guid jobId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var stale = await (from t in db.PaymentTransactions
                           join o in db.PaymentOrders on t.PaymentOrderId equals o.Id
                           where t.Status == PaymentTxnStatus.Succeeded && t.SettledAt < windowStart && o.Status != PaymentOrderStatus.Paid
                               && !db.Reconciliations.Any(r => r.PaymentTransactionId == t.Id)
                           select new { Txn = t, o.CaseId }).ToListAsync(cancellationToken);
        foreach (var s in stale)
        {
            var row = new TreasuryReconciliation
            {
                Id = Guid.CreateVersion7(),
                SyncJobId = jobId,
                ReconciledAt = now,
                PaymentTransactionId = s.Txn.Id,
                CaseId = s.CaseId,
                PlatformAmountVnd = s.Txn.AmountVnd,
                Status = ReconciliationStatus.MissingInTreasury,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.Reconciliations.Add(row);
            Mismatch(row, now);
        }

        return stale.Count;
    }

    /// <summary>
    /// Khớp: đơn sang paid, khoản sang paid, lần nộp thành công; đơn tiền cọc sinh escrow_deposit holding kèm deposit_in và
    /// chuyển hồ sơ published sang deposit_held.
    /// </summary>
    private async Task SettleAsync(
        PaymentOrder order, PaymentTransaction? txn, TreasuryReconciliation row, TreasuryStatementLine line, TransactionCase c, DateTimeOffset now, CaseSettings settings,
        CancellationToken cancellationToken)
    {
        txn ??= await db.PaymentTransactions
            .Where(t => t.PaymentOrderId == order.Id && (t.Status == PaymentTxnStatus.Succeeded || t.Status == PaymentTxnStatus.Pending || t.Status == PaymentTxnStatus.Created))
            .OrderByDescending(t => t.Status == PaymentTxnStatus.Succeeded).ThenByDescending(t => t.InitiatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (txn is null)
        {
            txn = new PaymentTransaction
            {
                Id = Guid.CreateVersion7(),
                PaymentOrderId = order.Id,
                AmountVnd = line.AmountVnd,
                Method = order.Method,
                ChannelName = order.Method == PaymentMethod.Counter ? "treasury_counter" : null,
                Status = PaymentTxnStatus.Pending,
                IdempotencyKey = "treasury:" + line.TreasuryRef,
                InitiatedAt = line.OccurredAt,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.PaymentTransactions.Add(txn);
        }
        else
        {
            txn.Version++;
        }

        if (txn.Status != PaymentTxnStatus.Succeeded)
        {
            txn.Status = PaymentTxnStatus.Succeeded;
            txn.SettledAt = line.OccurredAt;
        }

        // V3 G-15 (task T3.14): lần nộp đã đối soát khớp phải có số biên lai. Biên lai do bên thu tiền cấp (docs/03 mục 8.3: nguồn
        // kho bạc): lần nộp qua cổng giữ số cổng đã báo; chuyển khoản, nộp tại quầy không qua cổng nên lấy mã giao dịch Kho bạc của
        // bút toán khớp (duy nhất, do Kho bạc cấp), không tự sinh số. CẦN CHỐT: T3.14-TREASURY-RECEIPT — sao kê Kho bạc chưa có
        // trường số biên lai điện tử riêng (dạng BL-<năm>-<5 chữ số> của docs/03 mục 2.2).
        txn.ReceiptNo ??= line.TreasuryRef;
        row.PaymentTransactionId = txn.Id;
        order.Status = PaymentOrderStatus.Paid;
        order.PaidAt = line.OccurredAt;
        order.Version++;

        var items = await db.FeeItems.Where(f => f.PaymentOrderId == order.Id).ToListAsync(cancellationToken);
        foreach (var f in items.Where(f => f.Status is FeeStatus.Unpaid or FeeStatus.PendingSettlement))
        {
            f.Status = FeeStatus.Paid;
            f.PaidAt = line.OccurredAt;
            f.Version++;
        }

        if (items.Count > 0)
        {
            workflow.Enqueue("payment.settled", order.Id, now, new JsonObject
            {
                ["payment_order_id"] = order.Id.ToString("D"),
                ["payment_transaction_id"] = txn.Id.ToString("D"),
                ["fee_item_ids"] = new JsonArray([.. items.Select(f => (JsonNode)JsonValue.Create(f.Id.ToString("D")))]),
                ["receipt_no"] = txn.ReceiptNo,
                ["settled_at"] = FinanceRecorder.Utc(line.OccurredAt),
            });
        }

        if (PaymentCommands.IsDepositOrder(order))
        {
            await DepositArrivedAsync(order, row, line, c, now, settings, cancellationToken);
        }
    }

    private async Task DepositArrivedAsync(
        PaymentOrder order, TreasuryReconciliation row, TreasuryStatementLine line, TransactionCase c, DateTimeOffset now, CaseSettings settings, CancellationToken cancellationToken)
    {
        var deposit = new EscrowDeposit
        {
            Id = Guid.CreateVersion7(),
            CaseId = c.Id,
            DepositorPartyId = order.PayerPartyId,
            AmountVnd = line.AmountVnd,
            TreasuryAccount = order.BeneficiaryAccount,
            TreasuryAccountMasked = EscrowRules.MaskAccount(order.BeneficiaryAccount),
            Status = EscrowStatus.Holding,
            DepositedAt = now,
            // docs/01 bước 5: giữ 30 ngày kể từ ngày đối soát khớp (system_setting escrow_hold_days, ngày lịch).
            HoldUntil = now.AddDays(settings.EscrowHoldDays),
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.EscrowDeposits.Add(deposit);
        var movement = new EscrowMovement
        {
            Id = Guid.CreateVersion7(),
            EscrowDepositId = deposit.Id,
            MovementType = EscrowMovementType.DepositIn,
            AmountVnd = line.AmountVnd,
            TreasuryRef = line.TreasuryRef,
            OccurredAt = Gddd.Time.VietnamTime.TruncateToMicroseconds(line.OccurredAt),
            ReconciliationId = row.Id,
            Note = "Đối soát Kho bạc khớp mã hồ sơ và số tiền.",
            CreatedAt = now,
        };
        db.EscrowMovements.Add(movement);
        workflow.Enqueue("escrow.deposited", deposit.Id, now, new JsonObject
        {
            ["escrow_deposit_id"] = deposit.Id.ToString("D"),
            ["case_id"] = c.Id.ToString("D"),
            ["amount_vnd"] = (long)deposit.AmountVnd,
            ["hold_until"] = FinanceRecorder.Utc(deposit.HoldUntil.Value),
        });

        if (c.State != CaseState.Published)
        {
            // Hồ sơ đã rời published (tạm dừng, thu hồi...): tiền vẫn giữ tại Kho bạc, không chuyển bước, không tự hoàn trả.
            return;
        }

        var history = await workflow.TransitionAsync(c, CaseState.DepositHeld, "deposit", settings,
            new TransitionInput { ReasonText = "Đối soát Kho bạc khớp tiền đặt cọc." }, cancellationToken);
        var listing = await db.Listings.FirstOrDefaultAsync(l => l.CaseId == c.Id && l.DeletedAt == null, cancellationToken);
        if (listing is { Status: ListingStatus.Published })
        {
            listing.Status = ListingStatus.Deposited;
            listing.Version++;
        }

        workflow.RecordDecision(c, history, "case.deposit_held", "Ghi nhận tiền đặt cọc đã về Kho bạc", LedgerRecordType.CaseStepChange, settings,
            new JsonObject { ["escrow_deposit_id"] = deposit.Id.ToString("D"), ["amount_vnd"] = (long)deposit.AmountVnd, ["treasury_ref"] = line.TreasuryRef });
    }

    private async Task<bool> DepositBlockedAsync(PaymentOrder order, CancellationToken cancellationToken) =>
        PaymentCommands.IsDepositOrder(order)
        && await db.EscrowDeposits.AnyAsync(d => d.CaseId == order.CaseId, cancellationToken);

    private static TreasuryReconciliation NewRow(TreasuryStatementLine line, Guid jobId, DateTimeOffset now, ReconciliationStatus status) => new()
    {
        Id = Guid.CreateVersion7(),
        SyncJobId = jobId,
        ReconciledAt = now,
        TreasuryRef = line.TreasuryRef,
        TreasuryAmountVnd = line.AmountVnd,
        TreasuryMemo = line.Memo,
        TreasuryValueDate = line.ValueDate,
        Status = status,
        CreatedAt = now,
        UpdatedAt = now,
    };

    // Lệch: phát payment.reconciliation_mismatch; hàng đợi e_treasury_ref ở integration-gateway (QueueOpenMismatchesAsync).
    private void Mismatch(TreasuryReconciliation row, DateTimeOffset now) =>
        workflow.Enqueue("payment.reconciliation_mismatch", row.Id, now, new JsonObject
        {
            ["reconciliation_id"] = row.Id.ToString("D"),
            ["status"] = EnumText.Of(row.Status),
            ["difference_vnd"] = Json.Money(row.DifferenceVnd),
            ["treasury_ref"] = row.TreasuryRef,
        });
}
