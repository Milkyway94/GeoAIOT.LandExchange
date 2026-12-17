using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Đầu vào tạo đơn nộp.</summary>
public sealed record CreateOrderInput(Guid CaseId, IReadOnlyList<Guid> FeeItemIds, PaymentMethod Method, string IdempotencyKey);

/// <summary>Đơn nộp vừa tạo kèm đường chuyển sang cổng (nếu có).</summary>
public sealed record OrderResult(PaymentOrder Order, string? RedirectUrl);

/// <summary>Lần nộp vừa khởi tạo kèm đường chuyển sang cổng.</summary>
public sealed record TransactionResult(PaymentTransaction Transaction, string? RedirectUrl);

/// <summary>Kết quả xử lý một báo kết quả của cổng thanh toán.</summary>
public enum GatewayResultOutcome
{
    /// <summary>Đã ghi nhận thành công: khoản chuyển pending_settlement, chờ đối soát Kho bạc.</summary>
    Succeeded,

    /// <summary>Đã ghi nhận thất bại.</summary>
    Failed,

    /// <summary>provider_txn_ref đã có: chỉ lưu raw_callback, bỏ qua về nghiệp vụ (QT-F7).</summary>
    Duplicate,

    /// <summary>Số tiền cổng báo khác số phải nộp: ghi thất bại PAYMENT_AMOUNT_MISMATCH, không chuyển khoản.</summary>
    AmountMismatch,
}

/// <summary>
/// Lệnh nộp tiền (docs/04 mục 3.9, QT-F1..F8). Sàn không giữ tiền (QT-F5): đơn nộp chỉ hướng người nộp vào tài khoản Kho
/// bạc Nhà nước. Kết quả từ cổng thanh toán không là căn cứ cuối cùng; khoản chỉ sang paid khi đối soát Kho bạc khớp.
/// </summary>
public sealed class PaymentCommands(
    ITransactionDb db,
    ActorContext actor,
    CaseStore store,
    CaseWorkflow workflow,
    IPaymentGateway gateway,
    IOptions<FinanceOptions> finance,
    IOptions<PaymentReturnOptions> returnOptions)
{
    /// <summary>Kênh nộp hợp lệ (chk_txn_channel).</summary>
    public static readonly string[] Channels = ["atm_card", "internet_banking", "qr_code", "e_wallet", "bank_counter", "treasury_counter"];

    /// <summary>POST /payment-orders.</summary>
    public async Task<OrderResult> CreateOrderAsync(CreateOrderInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var me = actor.RequireCitizenId();
        var c = await store.ForCitizenReadAsync(input.CaseId, cancellationToken);
        var ids = input.FeeItemIds.Distinct().ToList();
        var items = await store.Children(db.FeeItems).Where(f => f.CaseId == c.Id && ids.Contains(f.Id)).ToListAsync(cancellationToken);
        if (items.Count != ids.Count)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [Errors.Detail("fee_item_ids", "not_found")]);
        }

        // QT-F1: cùng một người nộp, cùng một hồ sơ, và người nộp là chính người gọi.
        var payerIds = items.Select(f => f.PayerPartyId).Distinct().ToList();
        var payer = payerIds.Count == 1
            ? await store.Children(db.Parties).AsNoTracking().FirstOrDefaultAsync(p => p.Id == payerIds[0] && p.CaseId == c.Id, cancellationToken)
            : null;
        if (payer is null || payer.CitizenId != me)
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }

        if (items.Any(f => f.Status is FeeStatus.Paid or FeeStatus.PendingSettlement))
        {
            throw new GdddException(ErrorCodes.PaymentAlreadySettled);
        }

        if (items.Any(f => f.Status is not FeeStatus.Unpaid || f.AmountVnd <= 0))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [Errors.Detail("fee_item_ids", "not_payable")]);
        }

        // Khoản đang nằm trong một đơn còn mở: không gom lần hai (tránh nộp trùng).
        var openOrderIds = items.Where(f => f.PaymentOrderId != null).Select(f => f.PaymentOrderId!.Value).ToList();
        if (openOrderIds.Count > 0 && await store.Children(db.PaymentOrders).AnyAsync(
                o => openOrderIds.Contains(o.Id) && (o.Status == PaymentOrderStatus.Created || o.Status == PaymentOrderStatus.Pending || o.Status == PaymentOrderStatus.PartiallyPaid),
                cancellationToken))
        {
            throw new GdddException(ErrorCodes.ConflictDuplicate, details: [Errors.Detail("fee_item_ids", "in_open_order")]);
        }

        var account = RequireAccount(finance.Value.RevenueAccount, "revenue_account");
        RequireSetting(finance.Value.TreasuryName, "treasury_name");
        RequireOnlineLifetime(input.Method);
        await using var tx = await Tx.BeginAsync(db, cancellationToken);
        var order = await NewOrderAsync(c, payer, items.Sum(f => f.AmountVnd), input.Method, account, input.IdempotencyKey, cancellationToken);
        foreach (var f in items)
        {
            f.PaymentOrderId = order.Id;
            f.Version++;
        }

        await db.SaveAsync(cancellationToken);
        await Tx.CommitAsync(tx, cancellationToken);
        return new OrderResult(order, null);
    }

    /// <summary>
    /// Tạo đơn nộp (dùng chung cho phí và tiền đặt cọc) và phát payment.order_created. Mã đơn DN-&lt;năm&gt;-&lt;6 chữ số&gt; lấy từ
    /// business_code_sequence trong cùng giao dịch (QT-F22, CC-200); bên gọi phải mở giao dịch. Chuyển khoản, nộp tại quầy:
    /// đơn ở pending tới khi đối soát Kho bạc khớp (QT-F4); cổng trực tuyến: created tới lần nộp.
    /// </summary>
    public async Task<PaymentOrder> NewOrderAsync(
        TransactionCase c, CaseParty payer, decimal amount, PaymentMethod method, string account, string idempotencyKey, CancellationToken cancellationToken,
        string orderKind = PaymentOrderKinds.Fee)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(payer);
        if (db.Context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Cấp mã đơn nộp phải nằm trong giao dịch tạo đơn (business_code_sequence).");
        }

        var treasuryName = RequireSetting(finance.Value.TreasuryName, "treasury_name");
        var lifetime = RequireOnlineLifetime(method);
        var year = Gddd.Time.VietnamTime.ToDisplay(workflow.Now()).Year;
        var sequence = await db.NextBusinessCodeAsync(PaymentCodes.OrderCodeKind, year, cancellationToken);
        // Task T4.24: đơn nộp đặt cọc đang mở "mới nhất" của hồ sơ chọn theo created_at, nên created_at tăng ngặt theo hồ sơ.
        var lastOrder = WriteOrderClock.Max(
            await db.PaymentOrders.IgnoreQueryFilters().Where(o => o.CaseId == c.Id).MaxAsync(o => (DateTimeOffset?)o.CreatedAt, cancellationToken),
            WriteOrderClock.Max(db.PaymentOrders.Local.Where(o => o.CaseId == c.Id).Select(o => (DateTimeOffset?)o.CreatedAt)));
        var now = WriteOrderClock.Next(workflow.Now(), lastOrder);
        var order = new PaymentOrder
        {
            Id = Guid.CreateVersion7(now),
            OrderCode = PaymentCodes.OrderCode(year, sequence),
            CaseId = c.Id,
            PayerPartyId = payer.Id,
            PayerCitizenId = payer.CitizenId,
            TotalAmountVnd = amount,
            Method = method,
            Status = method == PaymentMethod.OnlineGateway ? PaymentOrderStatus.Created : PaymentOrderStatus.Pending,
            TransferMemo = PaymentCodes.TransferMemo(c.CaseCode, payer.NationalIdMasked),
            BeneficiaryName = treasuryName,
            BeneficiaryAccount = account,
            OrderKind = orderKind,
            IdempotencyKey = ScopedKey(idempotencyKey),
            ExpiresAt = lifetime is { } life ? now + life : null,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.PaymentOrders.Add(order);
        workflow.Enqueue("payment.order_created", order.Id, now, new JsonObject
        {
            ["payment_order_id"] = order.Id.ToString("D"),
            ["order_code"] = order.OrderCode,
            ["total_amount_vnd"] = (long)order.TotalAmountVnd,
            ["transfer_memo"] = order.TransferMemo,
        });
        return order;
    }

    /// <summary>
    /// initiated_at của lần nộp mới của đơn (task T4.24): lần nộp chờ "mới nhất" của đơn chọn theo initiated_at (kết quả cổng,
    /// đối soát Kho bạc), nên initiated_at tăng ngặt theo đơn dù đồng hồ treo tường lùi.
    /// </summary>
    private async Task<DateTimeOffset> NextInitiatedAtAsync(Guid orderId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var stored = await db.PaymentTransactions.IgnoreQueryFilters().Where(t => t.PaymentOrderId == orderId)
            .MaxAsync(t => (DateTimeOffset?)t.InitiatedAt, cancellationToken);
        var pending = WriteOrderClock.Max(db.PaymentTransactions.Local.Where(t => t.PaymentOrderId == orderId).Select(t => (DateTimeOffset?)t.InitiatedAt));
        return WriteOrderClock.Next(now, WriteOrderClock.Max(stored, pending));
    }

    /// <summary>POST /payment-orders/{id}/transactions: khởi tạo một lần nộp; cổng trực tuyến trả đường chuyển sang cổng.</summary>
    public async Task<TransactionResult> StartTransactionAsync(Guid orderId, string channel, string? returnUrl, string idempotencyKey, CancellationToken cancellationToken)
    {
        var me = actor.RequireCitizenId();
        if (!Channels.Contains(channel, StringComparer.Ordinal))
        {
            throw Errors.Validation("channel_name", "invalid");
        }

        returnUrl = ResolveReturnUrl(returnUrl);

        var order = await store.Children(db.PaymentOrders).FirstOrDefaultAsync(o => o.Id == orderId && o.PayerCitizenId == me, cancellationToken)
            ?? throw Errors.NotFound();
        if (order.Status == PaymentOrderStatus.Paid)
        {
            throw new GdddException(ErrorCodes.PaymentAlreadySettled);
        }

        var now = workflow.Now();
        if (order.Status is PaymentOrderStatus.Expired or PaymentOrderStatus.Cancelled || order.ExpiresAt is { } exp && exp <= now)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [Errors.Detail("payment_order", "expired_or_cancelled")]);
        }

        if (order.Method == PaymentMethod.OnlineGateway && order.ExpiresAt is null)
        {
            // V3 L1 (task T3.14): đơn trực tuyến lập khi chưa cấu hình thời hạn. Cổng bắt buộc expires_at; không để lỗi validation
            // về trường công dân không gửi lọt ra ngoài. Chưa cấu hình thì 503 như thiếu tài khoản; đã cấu hình thì đặt hạn từ nay.
            order.ExpiresAt = now + RequireOnlineLifetime(order.Method)!.Value;
            order.Version++;
        }

        var c = await store.ForCitizenReadAsync(order.CaseId, cancellationToken);
        var initiatedAt = await NextInitiatedAtAsync(order.Id, now, cancellationToken);
        var txn = new PaymentTransaction
        {
            Id = Guid.CreateVersion7(initiatedAt),
            PaymentOrderId = order.Id,
            AmountVnd = order.TotalAmountVnd,
            Method = order.Method,
            ChannelName = channel,
            Status = PaymentTxnStatus.Pending,
            IdempotencyKey = ScopedKey(idempotencyKey),
            InitiatedAt = initiatedAt,
            CreatedAt = initiatedAt,
            UpdatedAt = initiatedAt,
        };
        string? redirect = null;
        if (order.Method == PaymentMethod.OnlineGateway)
        {
            var session = await gateway.CreatePaymentAsync(new GatewayPaymentRequest(
                txn.Id, order.OrderCode, c.CaseCode, (long)order.TotalAmountVnd, order.TransferMemo ?? c.CaseCode, order.ExpiresAt, channel, returnUrl, txn.IdempotencyKey), cancellationToken);
            redirect = session.RedirectUrl;
            txn.ProviderCode = session.ProviderCode;
            txn.ProviderTxnRef = session.ProviderTxnRef;
        }

        if (order.Status == PaymentOrderStatus.Created)
        {
            order.Status = PaymentOrderStatus.Pending;
            order.Version++;
        }

        db.PaymentTransactions.Add(txn);
        await db.SaveAsync(cancellationToken);
        return new TransactionResult(txn, redirect);
    }

    /// <summary>
    /// Kết quả thanh toán do cổng báo về qua integration-gateway (webhook đã kiểm chữ ký ở đó). Idempotent theo
    /// provider_txn_ref (QT-F7); thành công chỉ đưa khoản sang pending_settlement (QT-F8). Chạy trong phạm vi tiến trình nền.
    /// </summary>
    public async Task<GatewayResultOutcome> RecordGatewayResultAsync(GatewayPaymentResult result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.SignatureValid)
        {
            // QT-F6: chữ ký sai thì không ghi gì về nghiệp vụ.
            throw new GdddException(ErrorCodes.AuthTokenInvalid);
        }

        var duplicate = await db.PaymentTransactions.FirstOrDefaultAsync(t => t.ProviderTxnRef == result.ProviderTxnRef, cancellationToken);
        if (duplicate is not null && duplicate.Status is PaymentTxnStatus.Succeeded or PaymentTxnStatus.Failed or PaymentTxnStatus.Refunded or PaymentTxnStatus.Expired)
        {
            duplicate.RawCallback = result.RawJson;
            duplicate.Version++;
            await db.SaveAsync(cancellationToken);
            return GatewayResultOutcome.Duplicate;
        }

        var order = await db.PaymentOrders.FirstOrDefaultAsync(o => o.OrderCode == result.OrderCode, cancellationToken) ?? throw Errors.NotFound();
        var now = workflow.Now();
        var txn = duplicate ?? await db.PaymentTransactions
            .Where(t => t.PaymentOrderId == order.Id && t.ProviderTxnRef == null && (t.Status == PaymentTxnStatus.Pending || t.Status == PaymentTxnStatus.Created))
            .OrderByDescending(t => t.InitiatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (txn is null)
        {
            var initiatedAt = await NextInitiatedAtAsync(order.Id, now, cancellationToken);
            txn = new PaymentTransaction
            {
                Id = Guid.CreateVersion7(initiatedAt),
                PaymentOrderId = order.Id,
                AmountVnd = result.AmountVnd > 0 ? result.AmountVnd : order.TotalAmountVnd,
                Method = PaymentMethod.OnlineGateway,
                Status = PaymentTxnStatus.Pending,
                IdempotencyKey = "gateway:" + result.ProviderTxnRef,
                InitiatedAt = initiatedAt,
                CreatedAt = initiatedAt,
                UpdatedAt = initiatedAt,
            };
            db.PaymentTransactions.Add(txn);
        }
        else
        {
            txn.Version++;
        }

        txn.ProviderTxnRef = result.ProviderTxnRef;
        txn.RawCallback = result.RawJson;
        txn.CallbackSignatureValid = true;
        if (Channels.Contains(result.Channel ?? string.Empty, StringComparer.Ordinal))
        {
            txn.ChannelName = result.Channel;
        }

        GatewayResultOutcome outcome;
        if (result.Status == "succeeded" && result.AmountVnd != (long)order.TotalAmountVnd)
        {
            Fail(txn, ErrorCodes.PaymentAmountMismatch, "Số tiền cổng thanh toán báo khác số phải nộp của đơn.", now);
            outcome = GatewayResultOutcome.AmountMismatch;
        }
        else if (result.Status == "succeeded")
        {
            txn.Status = PaymentTxnStatus.Succeeded;
            txn.SettledAt = result.PaidAt ?? now;
            txn.ReceiptNo = result.ReceiptNo;
            var items = await db.FeeItems.Where(f => f.PaymentOrderId == order.Id && f.Status == FeeStatus.Unpaid).ToListAsync(cancellationToken);
            foreach (var f in items)
            {
                f.Status = FeeStatus.PendingSettlement;
                f.Version++;
            }

            outcome = GatewayResultOutcome.Succeeded;
        }
        else
        {
            Fail(txn, result.FailureCode ?? "gateway_" + result.Status, result.FailureMessage, now);
            outcome = GatewayResultOutcome.Failed;
        }

        await db.SaveAsync(cancellationToken);
        return outcome;
    }

    private void Fail(PaymentTransaction txn, string code, string? message, DateTimeOffset now)
    {
        txn.Status = PaymentTxnStatus.Failed;
        txn.FailureCode = code;
        txn.FailureMessage = message;
        workflow.Enqueue("payment.failed", txn.Id, now, new JsonObject
        {
            ["payment_transaction_id"] = txn.Id.ToString("D"),
            ["failure_code"] = code,
        });
    }

    /// <summary>Đơn nộp tiền cọc: theo cột payment_order.order_kind (transaction V009, QT-F26), không suy từ tài khoản thụ hưởng.</summary>
    public static bool IsDepositOrder(PaymentOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return order.OrderKind == PaymentOrderKinds.EscrowDeposit;
    }

    /// <summary>Thiếu số tài khoản Kho bạc trong cấu hình: chưa nối được, không tự đặt số (CC-15).</summary>
    public static string RequireAccount(string? account, string field) => RequireSetting(account, field);

    /// <summary>Giá trị cấu hình Finance bắt buộc khi dùng; thiếu thì 503 INTEGRATION_NOT_CONNECTED (field, not_configured).</summary>
    public static string RequireSetting(string? value, string field) =>
        !string.IsNullOrWhiteSpace(value) ? value : throw new GdddException(ErrorCodes.IntegrationNotConnected, details: [Errors.Detail(field, "not_configured")]);

    /// <summary>
    /// Thời hạn đơn nộp trực tuyến (Finance:OnlineOrderLifetime). Cổng thanh toán bắt buộc expires_at (payment_gateway_service.proto),
    /// nên thiếu cấu hình thì đơn trực tuyến chưa nối được: 503 INTEGRATION_NOT_CONNECTED (online_order_lifetime, not_configured),
    /// như thiếu số tài khoản Kho bạc (V3 L1, task T3.14). Không tự đặt số: CẦN CHỐT: T3.2-ORDER-EXPIRY. Cách nộp khác: null.
    /// </summary>
    public TimeSpan? RequireOnlineLifetime(PaymentMethod method)
    {
        if (method != PaymentMethod.OnlineGateway)
        {
            return null;
        }

        return finance.Value.OnlineOrderLifetime is { } life && life > TimeSpan.Zero
            ? life
            : throw new GdddException(ErrorCodes.IntegrationNotConnected, details: [Errors.Detail("online_order_lifetime", "not_configured")]);
    }

    // Cột idempotency_key là UNIQUE toàn bảng: gắn nhãn người gọi để hai người dùng cùng một khoá không va nhau.
    private string ScopedKey(string key) => actor.Label + ":" + key;

    /// <summary>
    /// return_url theo QT-F28: có thì phải khớp tiền tố Payment:AllowedReturnUrlPrefixes (400 VALIDATION_FAILED issue
    /// not_allowed); vắng thì địa chỉ mặc định của cổng web (Payment:DefaultReturnUrl, cũng phải khớp tiền tố).
    /// </summary>
    private string? ResolveReturnUrl(string? returnUrl)
    {
        var options = returnOptions.Value;
        if (returnUrl is null)
        {
            var fallback = options.DefaultReturnUrl;
            return fallback is not null && ReturnUrlPolicy.Check(fallback, options.AllowedReturnUrlPrefixes) is null ? fallback : null;
        }

        return ReturnUrlPolicy.Check(returnUrl, options.AllowedReturnUrlPrefixes) is { } issue
            ? throw Errors.Validation("return_url", issue)
            : returnUrl;
    }
}

/// <summary>Ghi kiểm toán nhóm tài chính (đối tượng là hồ sơ hoặc dòng đối soát).</summary>
public sealed class FinanceRecorder(ITransactionDb db, ActorContext actor)
{
    /// <summary>Ghi kiểm toán có hoặc không có bản ghi ghi mốc, cùng giao dịch với thao tác.</summary>
    public Guid Record(
        AuditCategory category, string actionCode, string actionLabel, string targetType, Guid targetId, string? targetLabel, string? adminUnitCode,
        JsonObject details, LedgerRecord? ledger, CaseSettings settings, DateTimeOffset occurredAt, Guid? auditId = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var entry = new AuditEntry
        {
            Category = category,
            ActionCode = actionCode,
            ActionLabel = actionLabel,
            ActorRoleCode = actor.ActorRoleCode,
            TargetType = targetType,
            TargetId = targetId,
            TargetLabel = targetLabel,
            AdminUnitCode = adminUnitCode,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = AuditSource.ServiceName,
            Details = details,
            LedgerRecord = ledger,
        };
        return AuditRecorder.Record(db.Context, entry, actor.ToEventActor(), actor.RequestId, occurredAt, settings.AnchorImmediate, auditId);
    }

    /// <summary>Bản ghi ghi mốc của một dòng nguồn: băm bản tuần tự hoá chuẩn.</summary>
    public static LedgerRecord Ledger(LedgerRecordType type, Guid recordId, string sourceTable, JsonObject canonical) =>
        new(type, recordId, sourceTable, RecordHash.Of(canonical));

    /// <summary>Mốc giờ UTC theo RFC 3339 cho payload sự kiện.</summary>
    public static string Utc(DateTimeOffset value) => VietnamTime.ToUtcRfc3339(value);
}
