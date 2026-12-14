using System.Text.Json.Nodes;
using Gddd.Time;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Dựng thân JSON nhóm tài chính theo lược đồ trong contracts/openapi/transaction-service.openapi.yaml.</summary>
public static class FinanceViews
{
    /// <summary>Ghi chú cố định của CaseFees (docs/04 mục 3.9).</summary>
    public const string OfficialNotice =
        "Hồ sơ chỉ chuyển bước khi cả hai bên hoàn thành nghĩa vụ tài chính. Số tiền do Chi cục Thuế xác định; sàn không tự tính lại.";

    /// <summary>Ghi chú của số tạm tính.</summary>
    public const string EstimateNotice =
        "Số tạm tính theo giá vừa khai, chỉ để tham khảo. Số chính thức do Chi cục Thuế xác định trong thông báo nghĩa vụ tài chính; sàn không tự tính lại.";

    /// <summary>Báo thiếu cấu hình mức phí của Hội đồng nhân dân thành phố (QT-F25, CC-51).</summary>
    public const string FeeScheduleMissingNotice =
        "Mức phí đăng ký biến động hoặc phí thẩm định hồ sơ theo nghị quyết của Hội đồng nhân dân thành phố chưa được cấu hình nên chưa có trong số tạm tính.";

    /// <summary>Ghi chú khi hình thức giao dịch chưa có biểu tạm tính.</summary>
    public const string NoEstimateNotice =
        "Hình thức giao dịch này chưa có biểu tạm tính trên sàn. Số chính thức do Chi cục Thuế xác định trong thông báo nghĩa vụ tài chính.";

    /// <summary>FeeItem. is_mine: bên nộp gắn với chính công dân đang đăng nhập (QT-F23); phiên cán bộ luôn false.</summary>
    public static JsonObject FeeItem(FeeItem f, string? payerName, string? receiptNo, bool isMine) => new()
    {
        ["id"] = f.Id.ToString("D"),
        ["fee_type"] = EnumText.Of(f.FeeType),
        ["name"] = f.Name,
        ["rate_desc"] = f.RateDesc,
        ["budget_sub_item"] = f.BudgetSubItem,
        ["amount_vnd"] = (long)f.AmountVnd,
        ["payer_role"] = EnumText.Of(f.PayerRole),
        ["payer_party_id"] = f.PayerPartyId.ToString("D"),
        ["is_mine"] = isMine,
        ["payer_name"] = payerName ?? string.Empty,
        ["status"] = EnumText.Of(f.Status),
        // QT-CD4 (task T4.C0): nguyên văn fee_item.waive_reason khi waived, null với trạng thái khác.
        ["waive_reason"] = f.Status == FeeStatus.Waived ? f.WaiveReason : null,
        ["due_at"] = Json.Time(f.DueAt),
        ["paid_at"] = Json.Time(f.PaidAt),
        ["receipt_no"] = receiptNo,
        ["version"] = f.Version,
    };

    /// <summary>Một khoản tạm tính (chưa có id, chưa lưu).</summary>
    public static JsonObject EstimateItem(FeeEstimateLine line, CaseParty? payer, bool isMine) => new()
    {
        ["fee_type"] = EnumText.Of(line.FeeType),
        ["name"] = line.Name,
        ["rate_desc"] = line.RateDesc,
        ["budget_sub_item"] = null,
        ["amount_vnd"] = line.AmountVnd,
        ["payer_role"] = EnumText.Of(line.PayerRole),
        ["payer_party_id"] = payer?.Id.ToString("D"),
        ["is_mine"] = isMine,
        ["payer_name"] = payer?.FullName ?? string.Empty,
        ["status"] = EnumText.Of(FeeStatus.Unpaid),
        ["waive_reason"] = null,
        ["due_at"] = null,
        ["paid_at"] = null,
        ["receipt_no"] = null,
    };

    /// <summary>PaymentOrder.</summary>
    public static JsonObject Order(PaymentOrder o, string? redirectUrl = null) => new()
    {
        ["id"] = o.Id.ToString("D"),
        ["order_kind"] = o.OrderKind,
        ["order_code"] = o.OrderCode,
        ["case_id"] = o.CaseId.ToString("D"),
        ["total_amount_vnd"] = (long)o.TotalAmountVnd,
        ["method"] = EnumText.Of(o.Method),
        ["status"] = EnumText.Of(o.Status),
        ["transfer_memo"] = o.TransferMemo,
        ["beneficiary_name"] = o.BeneficiaryName,
        ["beneficiary_account"] = o.BeneficiaryAccount,
        ["gateway_redirect_url"] = redirectUrl,
        ["expires_at"] = Json.Time(o.ExpiresAt),
        ["paid_at"] = Json.Time(o.PaidAt),
        ["version"] = o.Version,
    };

    /// <summary>PaymentTransaction.</summary>
    public static JsonObject Transaction(PaymentTransaction t, string? redirectUrl = null) => new()
    {
        ["id"] = t.Id.ToString("D"),
        ["payment_order_id"] = t.PaymentOrderId.ToString("D"),
        ["receipt_no"] = t.ReceiptNo,
        ["amount_vnd"] = (long)t.AmountVnd,
        ["method"] = EnumText.Of(t.Method),
        ["channel_name"] = t.ChannelName,
        ["status"] = EnumText.Of(t.Status),
        ["provider_txn_ref"] = t.ProviderTxnRef,
        ["gateway_redirect_url"] = redirectUrl,
        // Biên lai tải qua /me/receipts/{id}/download (presigned URL ngắn hạn), không đưa khoá lưu ra ngoài.
        ["receipt_download_url"] = null,
        ["initiated_at"] = VietnamTime.ToDisplayRfc3339(t.InitiatedAt),
        ["settled_at"] = Json.Time(t.SettledAt),
        ["failure_code"] = t.FailureCode,
        ["failure_message"] = t.FailureMessage,
        ["version"] = t.Version,
    };

    /// <summary>EscrowMovement. ordered_by là OfficerRef (kiểu object): không có cán bộ (deposit_in) thì bỏ trường.</summary>
    public static JsonObject Movement(EscrowMovement m)
    {
        var node = new JsonObject
        {
            ["id"] = m.Id.ToString("D"),
            ["movement_type"] = EnumText.Of(m.MovementType),
            ["amount_vnd"] = (long)m.AmountVnd,
            ["treasury_ref"] = m.TreasuryRef,
            ["occurred_at"] = VietnamTime.ToDisplayRfc3339(m.OccurredAt),
            ["legal_basis"] = m.LegalBasis,
            ["note"] = m.Note,
        };
        if (m.OrderedByOfficerId is { } officer)
        {
            node["ordered_by"] = Views.OfficerRef(officer);
        }

        return node;
    }

    /// <summary>EscrowDeposit.</summary>
    public static JsonObject Deposit(EscrowDeposit d, string caseCode, string? depositorName, IEnumerable<EscrowMovement> movements) => new()
    {
        ["id"] = d.Id.ToString("D"),
        ["case_id"] = d.CaseId.ToString("D"),
        ["case_code"] = caseCode,
        ["depositor_name"] = depositorName ?? string.Empty,
        ["amount_vnd"] = (long)d.AmountVnd,
        ["treasury_account_masked"] = d.TreasuryAccountMasked,
        ["status"] = EnumText.Of(d.Status),
        ["deposited_at"] = Json.Time(d.DepositedAt),
        ["hold_until"] = Json.Time(d.HoldUntil),
        ["released_at"] = Json.Time(d.ReleasedAt),
        ["refunded_at"] = Json.Time(d.RefundedAt),
        ["dispute_opened_at"] = Json.Time(d.DisputeOpenedAt),
        ["dispute_note"] = d.DisputeNote,
        ["resolution_basis"] = d.ResolutionBasis,
        ["dispute_closed_at"] = Json.Time(d.DisputeClosedAt),
        ["dispute_resolution_kind"] = d.DisputeResolutionKind,
        ["dispute_resolution_document_no"] = d.DisputeResolutionDocumentNo,
        ["dispute_resolution_document_date"] = Json.Day(d.DisputeResolutionDocumentDate),
        ["movements"] = new JsonArray([.. movements.OrderBy(m => m.OccurredAt).Select(m => (JsonNode)Movement(m))]),
        ["version"] = d.Version,
    };

    /// <summary>
    /// Khoản cọc chưa có tiền về: docs/01 mục 10.2 không tạo escrow_deposit trước khi đối soát khớp, nên không có id,
    /// status; trạng thái nộp tiền nằm ở payment_order kèm theo (trường payment_order là phần mở rộng, ghi ở báo cáo T3.2).
    /// </summary>
    public static JsonObject PendingDeposit(TransactionCase c, PaymentOrder order, string? depositorName, string holdingAccountMasked) => new()
    {
        ["case_id"] = c.Id.ToString("D"),
        ["case_code"] = c.CaseCode,
        ["depositor_name"] = depositorName ?? string.Empty,
        ["amount_vnd"] = (long)order.TotalAmountVnd,
        ["treasury_account_masked"] = holdingAccountMasked,
        ["deposited_at"] = null,
        ["hold_until"] = null,
        ["movements"] = new JsonArray(),
        ["payment_order"] = Order(order),
    };

    /// <summary>TreasuryReconciliation. resolved_by là OfficerRef: chưa xử lý thì bỏ trường.</summary>
    public static JsonObject Reconciliation(TreasuryReconciliation r, string? caseCode)
    {
        var node = new JsonObject
        {
            ["id"] = r.Id.ToString("D"),
            ["reconciled_at"] = VietnamTime.ToDisplayRfc3339(r.ReconciledAt),
            ["treasury_ref"] = r.TreasuryRef,
            ["treasury_amount_vnd"] = Json.Money(r.TreasuryAmountVnd),
            ["treasury_memo"] = r.TreasuryMemo,
            ["treasury_value_date"] = Json.Day(r.TreasuryValueDate),
            ["payment_transaction_id"] = Json.Id(r.PaymentTransactionId),
            ["case_code"] = caseCode,
            ["platform_amount_vnd"] = Json.Money(r.PlatformAmountVnd),
            ["status"] = EnumText.Of(r.Status),
            ["difference_vnd"] = Json.Money(r.DifferenceVnd),
            ["resolved_at"] = Json.Time(r.ResolvedAt),
            ["resolution_note"] = r.ResolutionNote,
            ["version"] = r.Version,
        };
        if (r.ResolvedBy is { } officer)
        {
            node["resolved_by"] = Views.OfficerRef(officer);
        }

        return node;
    }

    /// <summary>Bản tuần tự hoá chuẩn của một dòng escrow_movement để ghi mốc (canonicalization_version 1).</summary>
    public static JsonObject MovementRecord(EscrowMovement m, EscrowDeposit d, TransactionCase c) => new()
    {
        ["id"] = m.Id.ToString("D"),
        ["escrow_deposit_id"] = d.Id.ToString("D"),
        ["case_id"] = c.Id.ToString("D"),
        ["case_code"] = c.CaseCode,
        ["movement_type"] = EnumText.Of(m.MovementType),
        ["amount_vnd"] = (long)m.AmountVnd,
        ["treasury_ref"] = m.TreasuryRef,
        ["occurred_at"] = VietnamTime.ToUtcRfc3339(m.OccurredAt),
        ["ordered_by_officer_id"] = Json.Id(m.OrderedByOfficerId),
        ["legal_basis"] = m.LegalBasis,
        ["reconciliation_id"] = Json.Id(m.ReconciliationId),
        ["canonicalization_version"] = RecordHash.CanonicalizationVersion,
    };

    /// <summary>Bản tuần tự hoá chuẩn của một lần xử lý đối soát lệch.</summary>
    public static JsonObject ReconciliationRecord(TreasuryReconciliation r, string action) => new()
    {
        ["id"] = r.Id.ToString("D"),
        ["treasury_ref"] = r.TreasuryRef,
        ["treasury_amount_vnd"] = Json.Money(r.TreasuryAmountVnd),
        ["platform_amount_vnd"] = Json.Money(r.PlatformAmountVnd),
        ["case_id"] = Json.Id(r.CaseId),
        ["payment_transaction_id"] = Json.Id(r.PaymentTransactionId),
        ["status"] = EnumText.Of(r.Status),
        ["resolution_action"] = action,
        ["resolved_by"] = Json.Id(r.ResolvedBy),
        ["resolved_at"] = r.ResolvedAt is { } at ? VietnamTime.ToUtcRfc3339(at) : null,
        ["resolution_note"] = r.ResolutionNote,
        ["canonicalization_version"] = RecordHash.CanonicalizationVersion,
    };
}
