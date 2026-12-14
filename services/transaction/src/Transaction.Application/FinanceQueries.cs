using System.Text.Json.Nodes;
using Gddd.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Bộ lọc của GET /admin/escrow.</summary>
/// <param name="Statuses">escrow_status, rỗng là mọi trạng thái.</param>
/// <param name="CaseCode">Mã hồ sơ, khớp đúng hoặc tiền tố.</param>
/// <param name="DepositedFrom">Ngày nộp cọc từ (tính cả).</param>
/// <param name="DepositedTo">Ngày nộp cọc đến (tính cả).</param>
public sealed record EscrowFilter(IReadOnlyList<EscrowStatus> Statuses, string? CaseCode, DateOnly? DepositedFrom, DateOnly? DepositedTo);

/// <summary>
/// Truy vấn nhóm tài chính. Công dân: chỉ hồ sơ mình lập hoặc là một bên (CaseStore), lớp 2 là chính sách hàng EXISTS theo
/// hồ sơ. Cán bộ: bảng tài chính lọc qua hồ sơ cha trong phạm vi (bộ lọc địa bàn của shared.transaction_case nằm trong
/// truy vấn con), quản trị hệ thống không đọc được vì các bảng là nội dung hồ sơ (ràng buộc 9).
/// </summary>
public sealed class FinanceQueries(ITransactionDb db, ActorContext actor, CaseStore store, IOptions<FinanceOptions> finance, IDocumentDirectory documents)
{
    private static readonly PaymentOrderStatus[] OpenOrderStatuses = [PaymentOrderStatus.Created, PaymentOrderStatus.Pending, PaymentOrderStatus.PartiallyPaid];

    /// <summary>GET /cases/{id}/fees.</summary>
    public async Task<JsonObject> FeesAsync(Guid caseId, CancellationToken cancellationToken)
    {
        var c = await store.ForCitizenReadAsync(caseId, cancellationToken);
        var me = actor.RequireCitizenId();
        return await BuildFeesAsync(c, me, cancellationToken);
    }

    /// <summary>
    /// Khối fees của OfficerCaseDetail (GET /admin/cases/{id}, task T3.14 — V3 L2): cùng lược đồ CaseFees như phía công dân,
    /// is_mine luôn false và mọi khoản chưa nộp tính vào other_party_payable_vnd. Bên gọi đã nạp hồ sơ qua bộ lọc phạm vi của
    /// cán bộ (CaseStore.ForOfficerAsync) và kiểm quyền đọc hồ sơ.
    /// </summary>
    public Task<JsonObject> OfficerFeesAsync(TransactionCase c, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(c);
        return BuildFeesAsync(c, null, cancellationToken);
    }

    /// <summary>
    /// Khối escrow của OfficerCaseDetail (task T3.14 — V3 L2): khoản cọc đã về Kho bạc, hoặc khoản đang chờ kèm đơn nộp còn mở;
    /// hồ sơ chưa có gì về tiền cọc thì null (bên gọi bỏ trường). Bên gọi đã nạp hồ sơ qua bộ lọc phạm vi của cán bộ.
    /// </summary>
    public async Task<JsonObject?> OfficerEscrowAsync(TransactionCase c, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(c);
        var deposit = await db.EscrowDeposits.AsNoTracking().FirstOrDefaultAsync(d => d.CaseId == c.Id, cancellationToken);
        if (deposit is not null)
        {
            var movements = await db.EscrowMovements.AsNoTracking().Where(m => m.EscrowDepositId == deposit.Id).ToListAsync(cancellationToken);
            var depositor = await db.Parties.AsNoTracking().Where(p => p.Id == deposit.DepositorPartyId).Select(p => p.FullName).FirstOrDefaultAsync(cancellationToken);
            return FinanceViews.Deposit(deposit, c.CaseCode, depositor, movements);
        }

        var order = await db.PaymentOrders.AsNoTracking()
            .Where(o => o.CaseId == c.Id && o.OrderKind == PaymentOrderKinds.EscrowDeposit && OpenOrderStatuses.Contains(o.Status))
            .OrderByDescending(o => o.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (order is null)
        {
            return null;
        }

        var payer = await db.Parties.AsNoTracking().Where(p => p.Id == order.PayerPartyId).Select(p => p.FullName).FirstOrDefaultAsync(cancellationToken);
        return FinanceViews.PendingDeposit(c, order, payer, EscrowRules.MaskAccount(order.BeneficiaryAccount));
    }

    // CaseFees của một hồ sơ đã kiểm quyền đọc. me null: phiên cán bộ (không có khoản "của tôi").
    private async Task<JsonObject> BuildFeesAsync(TransactionCase c, Guid? me, CancellationToken cancellationToken)
    {
        var parties = await store.Children(db.Parties).AsNoTracking().Where(p => p.CaseId == c.Id).ToListAsync(cancellationToken);
        var items = await store.Children(db.FeeItems).AsNoTracking().Where(f => f.CaseId == c.Id)
            .OrderBy(f => f.PayerRole).ThenBy(f => f.FeeType).ToListAsync(cancellationToken);
        var orderIds = items.Where(f => f.PaymentOrderId != null).Select(f => f.PaymentOrderId!.Value).Distinct().ToList();
        var receipts = await store.Children(db.PaymentTransactions).AsNoTracking()
            .Where(t => orderIds.Contains(t.PaymentOrderId) && t.Status == PaymentTxnStatus.Succeeded && t.ReceiptNo != null)
            .Select(t => new { t.PaymentOrderId, t.ReceiptNo })
            .ToListAsync(cancellationToken);
        var mine = me is { } citizenId ? parties.Where(p => p.CitizenId == citizenId).Select(p => p.Id).ToHashSet() : [];

        var nodes = new JsonArray();
        foreach (var f in items)
        {
            var receipt = f.PaymentOrderId is { } o ? receipts.FirstOrDefault(r => r.PaymentOrderId == o)?.ReceiptNo : null;
            nodes.Add((JsonNode)FinanceViews.FeeItem(f, parties.FirstOrDefault(p => p.Id == f.PayerPartyId)?.FullName, f.Status == FeeStatus.Paid ? receipt : null, mine.Contains(f.PayerPartyId)));
        }

        var taxNotice = items.Where(f => f.DeterminedBy == "tax_office" && f.TaxNoticeNo != null).OrderByDescending(f => f.DeterminedAt).FirstOrDefault();
        var payable = items.Where(f => f.Status is FeeStatus.Unpaid or FeeStatus.PendingSettlement or FeeStatus.Paid).ToList();
        return new JsonObject
        {
            ["case_code"] = c.CaseCode,
            ["tax_notice"] = taxNotice is null ? null : new JsonObject
            {
                ["tax_notice_no"] = taxNotice.TaxNoticeNo,
                ["determined_at"] = Json.Time(taxNotice.DeterminedAt),
                ["determined_by"] = taxNotice.DeterminedBy,
            },
            ["due_at"] = Json.Time(items.Where(f => f.Status == FeeStatus.Unpaid && f.DueAt != null).Min(f => f.DueAt)),
            ["items"] = nodes,
            ["totals"] = Totals(payable.Select(f => (mine.Contains(f.PayerPartyId), (long)f.AmountVnd, f.Status == FeeStatus.Paid))),
            ["notice"] = FinanceViews.OfficialNotice,
        };
    }

    /// <summary>
    /// GET /cases/{id}/fee-estimate: số tạm tính theo giá vừa khai (docs/01 mục 10.4), tính lại mỗi lần gọi, không lưu.
    /// </summary>
    public async Task<JsonObject> FeeEstimateAsync(Guid caseId, CancellationToken cancellationToken)
    {
        var c = await store.ForCitizenReadAsync(caseId, cancellationToken);
        var me = actor.RequireCitizenId();
        var parties = await store.Children(db.Parties).AsNoTracking().Where(p => p.CaseId == c.Id).ToListAsync(cancellationToken);
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var lines = FeeEstimator.Estimate(c.CaseType, c.DeclaredPriceVnd is { } p ? (long)p : null, finance.Value.Rates(settings.FeeSchedule));

        var nodes = new JsonArray();
        var totals = new List<(bool Mine, long Amount, bool Paid)>();
        foreach (var line in lines)
        {
            var payer = PayerParty(parties, line.PayerRole, me);
            nodes.Add((JsonNode)FinanceViews.EstimateItem(line, payer, payer is not null && payer.CitizenId == me));
            totals.Add((payer?.CitizenId == me, line.AmountVnd, false));
        }

        return new JsonObject
        {
            ["case_code"] = c.CaseCode,
            ["tax_notice"] = null,
            ["due_at"] = null,
            ["items"] = nodes,
            ["totals"] = Totals(totals),
            ["notice"] = lines.Count == 0 ? FinanceViews.NoEstimateNotice
                : FeeEstimator.ScheduleLines(c.CaseType, finance.Value.Rates(settings.FeeSchedule)).Count < FeeEstimator.ScheduleFeeTypes(c.CaseType).Count
                    ? FinanceViews.EstimateNotice + " " + FinanceViews.FeeScheduleMissingNotice
                    : FinanceViews.EstimateNotice,
        };
    }

    /// <summary>GET /payment-orders/{id}: chỉ người nộp của đơn.</summary>
    public async Task<JsonObject> OrderAsync(Guid id, CancellationToken cancellationToken)
    {
        var me = actor.RequireCitizenId();
        var order = await store.Children(db.PaymentOrders).AsNoTracking().FirstOrDefaultAsync(o => o.Id == id && o.PayerCitizenId == me, cancellationToken)
            ?? throw Errors.NotFound();
        return FinanceViews.Order(order);
    }

    /// <summary>GET /cases/{id}/escrow: khoản cọc của hồ sơ; chưa có tiền về thì khoản đang chờ kèm đơn nộp; không có gì thì 404.</summary>
    public async Task<JsonObject> CitizenEscrowAsync(Guid caseId, CancellationToken cancellationToken)
    {
        var c = await store.ForCitizenReadAsync(caseId, cancellationToken);
        var parties = await store.Children(db.Parties).AsNoTracking().Where(p => p.CaseId == c.Id).ToListAsync(cancellationToken);
        var deposit = await store.Children(db.EscrowDeposits).AsNoTracking().FirstOrDefaultAsync(d => d.CaseId == c.Id, cancellationToken);
        if (deposit is not null)
        {
            var movements = await store.Children(db.EscrowMovements).AsNoTracking().Where(m => m.EscrowDepositId == deposit.Id).ToListAsync(cancellationToken);
            return FinanceViews.Deposit(deposit, c.CaseCode, parties.FirstOrDefault(p => p.Id == deposit.DepositorPartyId)?.FullName, movements);
        }

        var order = await store.Children(db.PaymentOrders).AsNoTracking()
            .Where(o => o.CaseId == c.Id && o.OrderKind == PaymentOrderKinds.EscrowDeposit && OpenOrderStatuses.Contains(o.Status))
            .OrderByDescending(o => o.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken) ?? throw Errors.NotFound();
        return FinanceViews.PendingDeposit(c, order, parties.FirstOrDefault(p => p.Id == order.PayerPartyId)?.FullName, EscrowRules.MaskAccount(order.BeneficiaryAccount));
    }

    /// <summary>GET /me/receipts: biên lai của các lần nộp thành công mà mình là người nộp.</summary>
    public async Task<PageResult> ReceiptsAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var me = actor.RequireCitizenId();
        var orders = store.Children(db.PaymentOrders).Where(o => o.PayerCitizenId == me);
        var query = store.Children(db.PaymentTransactions).AsNoTracking()
            .Where(t => t.Status == PaymentTxnStatus.Succeeded && t.ReceiptNo != null && t.SettledAt != null && orders.Any(o => o.Id == t.PaymentOrderId));
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(t => t.SettledAt).ThenBy(t => t.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var orderIds = rows.Select(t => t.PaymentOrderId).Distinct().ToList();
        var orderCases = await orders.AsNoTracking().Where(o => orderIds.Contains(o.Id)).Select(o => new { o.Id, o.CaseId }).ToListAsync(cancellationToken);
        var caseIds = orderCases.Select(o => o.CaseId).Distinct().ToList();
        var codes = await store.CitizenVisible(me).AsNoTracking().Where(c => caseIds.Contains(c.Id)).Select(c => new { c.Id, c.CaseCode }).ToListAsync(cancellationToken);
        var fees = await store.Children(db.FeeItems).AsNoTracking().Where(f => f.PaymentOrderId != null && orderIds.Contains(f.PaymentOrderId.Value))
            .Select(f => new { f.PaymentOrderId, f.FeeType }).ToListAsync(cancellationToken);

        var items = rows.Select(t =>
        {
            var caseId = orderCases.FirstOrDefault(o => o.Id == t.PaymentOrderId)?.CaseId;
            return (JsonNode)new JsonObject
            {
                ["id"] = t.Id.ToString("D"),
                ["receipt_no"] = t.ReceiptNo,
                ["case_code"] = codes.FirstOrDefault(c => c.Id == caseId)?.CaseCode,
                ["fee_types"] = Json.Strings(fees.Where(f => f.PaymentOrderId == t.PaymentOrderId).Select(f => EnumText.Of(f.FeeType)).Distinct()),
                ["amount_vnd"] = (long)t.AmountVnd,
                ["method"] = EnumText.Of(t.Method),
                ["settled_at"] = Json.Time(t.SettledAt),
                ["has_document"] = t.ReceiptDocumentKey != null,
            };
        }).ToList();
        return new PageResult(items, total);
    }

    /// <summary>GET /me/receipts/{id}/download: presigned URL ngắn hạn qua document-service; chưa có tệp biên lai thì 404.</summary>
    public async Task<JsonObject> ReceiptDownloadAsync(Guid id, CancellationToken cancellationToken)
    {
        var me = actor.RequireCitizenId();
        var row = await (from t in store.Children(db.PaymentTransactions).AsNoTracking()
                         join o in store.Children(db.PaymentOrders).AsNoTracking() on t.PaymentOrderId equals o.Id
                         where t.Id == id && o.PayerCitizenId == me && t.Status == PaymentTxnStatus.Succeeded
                         select new { t.ReceiptDocumentKey, o.CaseId }).FirstOrDefaultAsync(cancellationToken) ?? throw Errors.NotFound();
        if (row.ReceiptDocumentKey is not { } key)
        {
            throw new GdddException(ErrorCodes.NotFound, details: [Errors.Detail("receipt", "not_generated")]);
        }

        var link = await documents.GetDownloadUrlAsync(row.CaseId, key, cancellationToken)
            ?? throw new GdddException(ErrorCodes.NotFound, details: [Errors.Detail("receipt", "not_generated")]);
        return new JsonObject
        {
            ["download_url"] = link.DownloadUrl,
            ["expires_at"] = Json.Time(link.ExpiresAt),
            ["file_name"] = link.FileName,
        };
    }

    /// <summary>
    /// GET /admin/escrow (escrow.read). Lọc trạng thái, mã hồ sơ (khớp đúng hoặc tiền tố), ngày nộp cọc theo giờ Việt Nam
    /// (QT-F24). Phạm vi địa bàn lọc ở truy vấn qua hồ sơ cha.
    /// </summary>
    public async Task<PageResult> AdminEscrowAsync(EscrowFilter filter, int page, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        actor.Require(FinancePermissions.EscrowRead);
        if (filter.DepositedFrom is { } df && filter.DepositedTo is { } dt && dt < df)
        {
            throw Errors.Validation("deposited_to", "before_from");
        }

        var scoped = ScopedDeposits();
        var query = filter.Statuses.Count == 0 ? scoped : scoped.Where(d => filter.Statuses.Contains(d.Status));
        if (filter.CaseCode is { Length: > 0 } code)
        {
            query = query.Where(d => db.Cases.Any(c => c.Id == d.CaseId && c.CaseCode.StartsWith(code)));
        }

        if (filter.DepositedFrom is { } from)
        {
            var at = StartOfDay(from);
            query = query.Where(d => d.DepositedAt >= at);
        }

        if (filter.DepositedTo is { } to)
        {
            var at = StartOfDay(to.AddDays(1));
            query = query.Where(d => d.DepositedAt < at);
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderBy(d => d.HoldUntil).ThenBy(d => d.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var ids = rows.Select(d => d.Id).ToList();
        var caseIds = rows.Select(d => d.CaseId).ToList();
        var movements = await db.EscrowMovements.AsNoTracking().Where(m => ids.Contains(m.EscrowDepositId)).ToListAsync(cancellationToken);
        var codes = await db.Cases.AsNoTracking().Where(c => caseIds.Contains(c.Id)).Select(c => new { c.Id, c.CaseCode }).ToListAsync(cancellationToken);
        var partyIds = rows.Select(d => d.DepositorPartyId).ToList();
        var names = await db.Parties.AsNoTracking().Where(p => partyIds.Contains(p.Id)).Select(p => new { p.Id, p.FullName }).ToListAsync(cancellationToken);
        var items = rows.Select(d => (JsonNode)FinanceViews.Deposit(d, codes.First(c => c.Id == d.CaseId).CaseCode,
            names.FirstOrDefault(n => n.Id == d.DepositorPartyId)?.FullName, movements.Where(m => m.EscrowDepositId == d.Id))).ToList();

        var holding = await scoped.Where(d => d.Status == EscrowStatus.Holding).GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Total = g.Sum(d => d.AmountVnd) }).FirstOrDefaultAsync(cancellationToken);
        var meta = new JsonObject
        {
            ["holding_count"] = holding?.Count ?? 0,
            ["holding_total_vnd"] = (long)(holding?.Total ?? 0m),
            ["pending_reconciliation_count"] = await ScopedOrders().CountAsync(o => OpenOrderStatuses.Contains(o.Status), cancellationToken),
            ["mismatch_count"] = await ScopedReconciliations().CountAsync(r => r.Status != ReconciliationStatus.Matched && r.Status != ReconciliationStatus.Resolved, cancellationToken),
            ["last_reconciled_at"] = Json.Time(await ScopedReconciliations().MaxAsync(r => (DateTimeOffset?)r.ReconciledAt, cancellationToken)),
        };
        if (finance.Value.HoldingAccount is { Length: > 0 } account)
        {
            meta["treasury_account_masked"] = EscrowRules.MaskAccount(account);
        }

        return new PageResult(items, total) { ExtraMeta = meta };
    }

    /// <summary>
    /// GET /admin/escrow/summary (escrow.read): số dư đang giữ theo trạng thái, thu ngân sách đã đối soát trong kỳ, số chờ
    /// đối soát, số lệch. Kỳ mặc định là tháng hiện hành theo giờ Việt Nam.
    /// </summary>
    public async Task<JsonObject> AdminEscrowSummaryAsync(DateOnly? from, DateOnly? to, DateTimeOffset now, CancellationToken cancellationToken)
    {
        actor.Require(FinancePermissions.EscrowRead);
        var today = DateOnly.FromDateTime(Gddd.Time.VietnamTime.ToDisplay(now).DateTime);
        var start = from ?? new DateOnly(today.Year, today.Month, 1);
        var end = to ?? today;
        if (end < start)
        {
            throw Errors.Validation("to", "before_from");
        }

        var startAt = StartOfDay(start);
        var endAt = StartOfDay(end.AddDays(1));
        var byStatus = await ScopedDeposits().GroupBy(d => d.Status)
            .Select(g => new { Status = g.Key, Count = g.Count(), Total = g.Sum(d => d.AmountVnd) }).ToListAsync(cancellationToken);
        var revenue = await ScopedFees().Where(f => f.Status == FeeStatus.Paid && f.PaidAt >= startAt && f.PaidAt < endAt)
            .SumAsync(f => (decimal?)f.AmountVnd, cancellationToken) ?? 0m;
        var statuses = new JsonObject();
        foreach (var s in Enum.GetValues<EscrowStatus>())
        {
            var row = byStatus.FirstOrDefault(x => x.Status == s);
            statuses[EnumText.Of(s)] = new JsonObject { ["count"] = row?.Count ?? 0, ["total_vnd"] = (long)(row?.Total ?? 0m) };
        }

        return new JsonObject
        {
            ["treasury_account_masked"] = finance.Value.HoldingAccount is { Length: > 0 } holdingAccount ? EscrowRules.MaskAccount(holdingAccount) : null,
            ["escrow_by_status"] = statuses,
            ["holding_total_vnd"] = (long)(byStatus.FirstOrDefault(x => x.Status == EscrowStatus.Holding)?.Total ?? 0m),
            ["revenue_period"] = new JsonObject { ["from"] = Json.Day(start), ["to"] = Json.Day(end), ["collected_vnd"] = (long)revenue },
            ["pending_reconciliation_count"] = await ScopedOrders().CountAsync(o => OpenOrderStatuses.Contains(o.Status), cancellationToken),
            ["mismatch_count"] = await ScopedReconciliations().CountAsync(r => r.Status != ReconciliationStatus.Matched && r.Status != ReconciliationStatus.Resolved, cancellationToken),
            ["last_reconciled_at"] = Json.Time(await ScopedReconciliations().MaxAsync(r => (DateTimeOffset?)r.ReconciledAt, cancellationToken)),
        };
    }

    /// <summary>GET /admin/reconciliations (treasury.reconcile.read).</summary>
    public async Task<PageResult> ReconciliationsAsync(
        IReadOnlyList<ReconciliationStatus> statuses, DateOnly? from, DateOnly? to, int page, int pageSize, CancellationToken cancellationToken)
    {
        actor.Require(FinancePermissions.ReconcileRead);
        var query = ScopedReconciliations().AsNoTracking();
        if (statuses.Count > 0)
        {
            query = query.Where(r => statuses.Contains(r.Status));
        }

        if (from is { } f)
        {
            var at = StartOfDay(f);
            query = query.Where(r => r.ReconciledAt >= at);
        }

        if (to is { } t)
        {
            var at = StartOfDay(t.AddDays(1));
            query = query.Where(r => r.ReconciledAt < at);
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(r => r.ReconciledAt).ThenBy(r => r.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var caseIds = rows.Where(r => r.CaseId != null).Select(r => r.CaseId!.Value).Distinct().ToList();
        var codes = await db.Cases.AsNoTracking().Where(c => caseIds.Contains(c.Id)).Select(c => new { c.Id, c.CaseCode }).ToListAsync(cancellationToken);
        return new PageResult([.. rows.Select(r => (JsonNode)FinanceViews.Reconciliation(r, codes.FirstOrDefault(c => c.Id == r.CaseId)?.CaseCode))], total);
    }

    /// <summary>Khoản cọc của hồ sơ trong phạm vi (lớp 1 qua hồ sơ cha).</summary>
    public IQueryable<EscrowDeposit> ScopedDeposits() => db.EscrowDeposits.Where(d => db.Cases.Any(c => c.Id == d.CaseId));

    /// <summary>Đơn nộp của hồ sơ trong phạm vi.</summary>
    public IQueryable<PaymentOrder> ScopedOrders() => db.PaymentOrders.Where(o => db.Cases.Any(c => c.Id == o.CaseId));

    /// <summary>Khoản phải nộp của hồ sơ trong phạm vi.</summary>
    public IQueryable<FeeItem> ScopedFees() => db.FeeItems.Where(f => db.Cases.Any(c => c.Id == f.CaseId));

    /// <summary>
    /// Đối soát trong phạm vi: dòng gắn hồ sơ theo hồ sơ; dòng chưa gắn hồ sơ chỉ phạm vi toàn thành phố (cùng điều kiện
    /// với chính sách p_treasury_reconciliation_officer).
    /// </summary>
    public IQueryable<TreasuryReconciliation> ScopedReconciliations()
    {
        var cityWide = db.DataScope.IsCityWide;
        return db.Reconciliations.Where(r => r.CaseId == null ? cityWide : db.Cases.Any(c => c.Id == r.CaseId));
    }

    /// <summary>
    /// Bên nộp ứng với vai trò của bên trong hồ sơ: fee_payer_role trùng tên vai case_party (transaction V009, QT-F26); vai
    /// không nộp khoản nào (người để lại di sản, đồng sở hữu...) null.
    /// </summary>
    public static FeePayerRole? PayerRoleOf(CasePartyRole role) => FeeEstimator.PayerRole(role);

    /// <summary>
    /// Dòng bên nộp của một vai: ưu tiên dòng của công dân <paramref name="preferredCitizenId"/> (người thừa kế đang xem), không
    /// có thì dòng khai trước nhất. CẦN CHỐT: T3.4-HEIR-PAYER — nhiều người cùng vai.
    /// </summary>
    public static CaseParty? PayerParty(IReadOnlyList<CaseParty> parties, FeePayerRole role, Guid? preferredCitizenId = null)
    {
        ArgumentNullException.ThrowIfNull(parties);
        var partyRole = FeeEstimator.PartyRole(role);
        var candidates = parties.Where(p => p.Role == partyRole).OrderBy(p => p.CreatedAt).ToList();
        return candidates.FirstOrDefault(p => preferredCitizenId is not null && p.CitizenId == preferredCitizenId)
            ?? candidates.FirstOrDefault(p => p.CitizenLinkMethod == "creator")
            ?? candidates.FirstOrDefault();
    }

    /// <summary>Đầu ngày theo giờ Việt Nam.</summary>
    public static DateTimeOffset StartOfDay(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, Gddd.Time.VietnamTime.Zone.GetUtcOffset(local));
    }

    private static JsonObject Totals(IEnumerable<(bool Mine, long Amount, bool Paid)> lines)
    {
        long myPayable = 0, myPaid = 0, other = 0, all = 0;
        foreach (var (mine, amount, paid) in lines)
        {
            all += amount;
            if (!mine)
            {
                other += paid ? 0 : amount;
            }
            else if (paid)
            {
                myPaid += amount;
            }
            else
            {
                myPayable += amount;
            }
        }

        return new JsonObject
        {
            ["my_payable_vnd"] = myPayable,
            ["my_paid_vnd"] = myPaid,
            ["other_party_payable_vnd"] = other,
            ["all_parties_total_vnd"] = all,
        };
    }
}
