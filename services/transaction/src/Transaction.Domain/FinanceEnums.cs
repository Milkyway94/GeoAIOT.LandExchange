namespace Transaction.Domain;

// Enum nhóm tài chính lấy đúng từ db/transaction/migrations/V001__init.sql (mục 8) và V009__party_unique_fee_roles.sql
// (fee_type, fee_payer_role thêm giá trị ở task T3.C2). Không tự đặt giá trị mới.

/// <summary>transaction.fee_type.</summary>
public enum FeeType
{
    /// <summary>Thuế thu nhập cá nhân.</summary>
    PersonalIncomeTax,

    /// <summary>Lệ phí trước bạ.</summary>
    RegistrationFee,

    /// <summary>Phí thẩm định hồ sơ.</summary>
    AppraisalFee,

    /// <summary>Phí đăng ký biến động.</summary>
    ChangeRegistrationFee,

    /// <summary>Phí công chứng.</summary>
    NotaryFee,

    /// <summary>Khoản khác.</summary>
    Other,

    /// <summary>Phí đăng ký thế chấp (transaction V009).</summary>
    MortgageRegistrationFee,
}

/// <summary>transaction.fee_payer_role: trùng vai case_party của bên nộp (transaction V009, trg_fee_item_payer_role).</summary>
public enum FeePayerRole
{
    /// <summary>Bên chuyển nhượng.</summary>
    Transferor,

    /// <summary>Bên nhận chuyển nhượng.</summary>
    Transferee,

    /// <summary>Bên tặng cho.</summary>
    Donor,

    /// <summary>Bên nhận tặng cho.</summary>
    Donee,

    /// <summary>Người thừa kế.</summary>
    Heir,

    /// <summary>Bên thế chấp.</summary>
    Mortgagor,

    /// <summary>Bên nhận thế chấp.</summary>
    Mortgagee,

    /// <summary>Bên cho thuê.</summary>
    Lessor,

    /// <summary>Bên thuê.</summary>
    Lessee,
}

/// <summary>transaction.fee_status.</summary>
public enum FeeStatus
{
    /// <summary>Chưa thu.</summary>
    Unpaid,

    /// <summary>Đã nộp, chờ đối soát Kho bạc.</summary>
    PendingSettlement,

    /// <summary>Đã thu và đã đối soát.</summary>
    Paid,

    /// <summary>Được miễn.</summary>
    Waived,

    /// <summary>Đã huỷ.</summary>
    Cancelled,
}

/// <summary>transaction.payment_method.</summary>
public enum PaymentMethod
{
    /// <summary>Cổng thanh toán Dịch vụ công quốc gia.</summary>
    OnlineGateway,

    /// <summary>Chuyển khoản theo mã hồ sơ.</summary>
    BankTransfer,

    /// <summary>Nộp tại quầy.</summary>
    Counter,
}

/// <summary>transaction.payment_order_status.</summary>
public enum PaymentOrderStatus
{
    /// <summary>Mới tạo.</summary>
    Created,

    /// <summary>Đang chờ tiền về.</summary>
    Pending,

    /// <summary>Nộp thiếu.</summary>
    PartiallyPaid,

    /// <summary>Đã thu đủ và đã đối soát.</summary>
    Paid,

    /// <summary>Hết hạn.</summary>
    Expired,

    /// <summary>Đã huỷ.</summary>
    Cancelled,
}

/// <summary>transaction.payment_txn_status: chỉ chuyển một chiều, succeeded là trạng thái cuối.</summary>
public enum PaymentTxnStatus
{
    /// <summary>Mới tạo.</summary>
    Created,

    /// <summary>Đang chờ kết quả.</summary>
    Pending,

    /// <summary>Thành công.</summary>
    Succeeded,

    /// <summary>Thất bại.</summary>
    Failed,

    /// <summary>Hết hạn.</summary>
    Expired,

    /// <summary>Đã hoàn.</summary>
    Refunded,
}

/// <summary>transaction.escrow_status.</summary>
public enum EscrowStatus
{
    /// <summary>Đã đối soát khớp, đang giữ tại Kho bạc.</summary>
    Holding,

    /// <summary>Kho bạc đã giải ngân cho bên chuyển nhượng.</summary>
    Released,

    /// <summary>Kho bạc đã hoàn trả bên đặt cọc.</summary>
    Refunded,

    /// <summary>Quá hạn giữ mà chưa ký hợp đồng.</summary>
    Overdue,

    /// <summary>Hai bên tranh chấp: giữ nguyên tại Kho bạc, sàn không phán quyết.</summary>
    Disputed,
}

/// <summary>transaction.escrow_movement_type.</summary>
public enum EscrowMovementType
{
    /// <summary>Tiền vào.</summary>
    DepositIn,

    /// <summary>Giải ngân.</summary>
    ReleaseOut,

    /// <summary>Hoàn trả.</summary>
    RefundOut,

    /// <summary>Điều chỉnh.</summary>
    Adjustment,
}

/// <summary>transaction.reconciliation_status.</summary>
public enum ReconciliationStatus
{
    /// <summary>Khớp.</summary>
    Matched,

    /// <summary>Không khớp được mã hồ sơ (ghi sai nội dung chuyển khoản).</summary>
    UnmatchedReference,

    /// <summary>Lệch số tiền.</summary>
    AmountMismatch,

    /// <summary>Sàn có mà Kho bạc không có.</summary>
    MissingInTreasury,

    /// <summary>Kho bạc có mà sàn không có.</summary>
    MissingInPlatform,

    /// <summary>Cán bộ đã xử lý.</summary>
    Resolved,
}
