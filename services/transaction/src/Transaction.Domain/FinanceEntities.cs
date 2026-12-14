using Gddd.DataScope;

namespace Transaction.Domain;

// Nhóm tài chính (db/transaction V001 mục 8). Sàn không giữ tiền: các bảng ghi nhận nghĩa vụ và biến động đã xảy ra ở
// Kho bạc Nhà nước. Mọi bảng là nội dung hồ sơ (ICaseContent): quản trị hệ thống không đọc được (ràng buộc 9); phạm vi
// địa bàn đi theo hồ sơ cha (lớp 1 lọc qua shared.transaction_case, lớp 2 là chính sách hàng EXISTS theo hồ sơ).

/// <summary>Giá trị payment_order.order_kind (transaction V009, chk_order_kind, docs/04 QT-F26).</summary>
public static class PaymentOrderKinds
{
    /// <summary>Đơn nộp nghĩa vụ tài chính (gom fee_item).</summary>
    public const string Fee = "fee";

    /// <summary>Đơn nộp tiền cọc vào tài khoản tạm giữ tại Kho bạc (chỉ chuyển nhượng, BR-089).</summary>
    public const string EscrowDeposit = "escrow_deposit";
}

/// <summary>transaction.payment_order: đơn nộp tiền.</summary>
public sealed class PaymentOrder : ICaseContent
{
    public Guid Id { get; set; }

    public string OrderCode { get; set; } = string.Empty;

    public Guid CaseId { get; set; }

    public Guid PayerPartyId { get; set; }

    public Guid? PayerCitizenId { get; set; }

    public decimal TotalAmountVnd { get; set; }

    public PaymentMethod Method { get; set; }

    public PaymentOrderStatus Status { get; set; }

    public string? TransferMemo { get; set; }

    public string BeneficiaryName { get; set; } = string.Empty;

    public string BeneficiaryAccount { get; set; } = string.Empty;

    /// <summary>fee hoặc escrow_deposit (<see cref="PaymentOrderKinds"/>), ghi khi tạo đơn (QT-F26).</summary>
    public string OrderKind { get; set; } = PaymentOrderKinds.Fee;

    public string IdempotencyKey { get; set; } = string.Empty;

    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTimeOffset? PaidAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public int Version { get; set; } = 1;
}

/// <summary>transaction.fee_item: khoản phải nộp. Số tiền thuế, lệ phí do Chi cục Thuế xác định; sàn không tự tính lại.</summary>
public sealed class FeeItem : ICaseContent
{
    public Guid Id { get; set; }

    public Guid CaseId { get; set; }

    public FeeType FeeType { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? RateDesc { get; set; }

    public string? BudgetSubItem { get; set; }

    public decimal AmountVnd { get; set; }

    public FeePayerRole PayerRole { get; set; }

    public Guid PayerPartyId { get; set; }

    public FeeStatus Status { get; set; }

    public string? DeterminedBy { get; set; }

    public DateTimeOffset? DeterminedAt { get; set; }

    public string? TaxNoticeNo { get; set; }

    public DateTimeOffset? DueAt { get; set; }

    public Guid? PaymentOrderId { get; set; }

    public DateTimeOffset? PaidAt { get; set; }

    public string? WaiveReason { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public int Version { get; set; } = 1;
}

/// <summary>transaction.payment_transaction: một lần nộp tiền.</summary>
public sealed class PaymentTransaction : ICaseContent
{
    public Guid Id { get; set; }

    public Guid PaymentOrderId { get; set; }

    public string? ReceiptNo { get; set; }

    public decimal AmountVnd { get; set; }

    public PaymentMethod Method { get; set; }

    public string? ChannelName { get; set; }

    public PaymentTxnStatus Status { get; set; }

    public string? ProviderCode { get; set; }

    public string? ProviderTxnRef { get; set; }

    public string IdempotencyKey { get; set; } = string.Empty;

    public string? RawCallback { get; set; }

    public bool? CallbackSignatureValid { get; set; }

    public string? ReceiptDocumentKey { get; set; }

    public DateTimeOffset InitiatedAt { get; set; }

    public DateTimeOffset? SettledAt { get; set; }

    public string? FailureCode { get; set; }

    public string? FailureMessage { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public int Version { get; set; } = 1;
}

/// <summary>transaction.escrow_deposit: tiền đặt cọc giữ tại tài khoản Kho bạc Nhà nước.</summary>
public sealed class EscrowDeposit : ICaseContent
{
    public Guid Id { get; set; }

    public Guid CaseId { get; set; }

    public Guid DepositorPartyId { get; set; }

    public decimal AmountVnd { get; set; }

    public string TreasuryAccount { get; set; } = string.Empty;

    public string TreasuryAccountMasked { get; set; } = string.Empty;

    public EscrowStatus Status { get; set; }

    public DateTimeOffset? DepositedAt { get; set; }

    public DateTimeOffset? HoldUntil { get; set; }

    public DateTimeOffset? ReleasedAt { get; set; }

    public DateTimeOffset? RefundedAt { get; set; }

    public DateTimeOffset? DisputeOpenedAt { get; set; }

    public string? DisputeNote { get; set; }

    public string? ResolutionBasis { get; set; }

    /// <summary>Lần đóng tranh chấp gần nhất (transaction V008).</summary>
    public DateTimeOffset? DisputeClosedAt { get; set; }

    /// <summary>parties_agreement_notarized hoặc court_judgment (chk_escrow_dispute_kind).</summary>
    public string? DisputeResolutionKind { get; set; }

    /// <summary>Số văn bản căn cứ.</summary>
    public string? DisputeResolutionDocumentNo { get; set; }

    /// <summary>Ngày văn bản căn cứ.</summary>
    public DateOnly? DisputeResolutionDocumentDate { get; set; }

    /// <summary>SHA-256 tệp văn bản, 32 byte.</summary>
    public byte[]? DisputeResolutionDocumentSha256 { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public int Version { get; set; } = 1;
}

/// <summary>transaction.escrow_movement: biến động tiền cọc đã xảy ra ở Kho bạc. Chỉ INSERT.</summary>
public sealed class EscrowMovement : ICaseContent
{
    public Guid Id { get; set; }

    public Guid EscrowDepositId { get; set; }

    public EscrowMovementType MovementType { get; set; }

    public decimal AmountVnd { get; set; }

    public string TreasuryRef { get; set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; set; }

    public Guid? OrderedByOfficerId { get; set; }

    public string? LegalBasis { get; set; }

    public Guid? ReconciliationId { get; set; }

    public string? Note { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>transaction.treasury_reconciliation: kết quả đối soát Kho bạc. Lệch thì không tự sửa số tiền.</summary>
public sealed class TreasuryReconciliation : ICaseContent
{
    public Guid Id { get; set; }

    public Guid? SyncJobId { get; set; }

    public DateTimeOffset ReconciledAt { get; set; }

    public string? TreasuryRef { get; set; }

    public decimal? TreasuryAmountVnd { get; set; }

    public string? TreasuryMemo { get; set; }

    public DateOnly? TreasuryValueDate { get; set; }

    public Guid? PaymentTransactionId { get; set; }

    public Guid? CaseId { get; set; }

    public decimal? PlatformAmountVnd { get; set; }

    public ReconciliationStatus Status { get; set; }

    public decimal? DifferenceVnd { get; set; }

    public Guid? ResolvedBy { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }

    public string? ResolutionNote { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public int Version { get; set; } = 1;
}
