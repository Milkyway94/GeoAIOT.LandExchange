using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Mã quyền nhóm tài chính (docs/06 mục 2.3).</summary>
public static class FinancePermissions
{
    /// <summary>Xem tiền cọc đang giữ.</summary>
    public const string EscrowRead = "escrow.read";

    /// <summary>Ra lệnh (ghi nhận) giải ngân cọc.</summary>
    public const string EscrowReleaseOrder = "escrow.release_order";

    /// <summary>Ra lệnh (ghi nhận) hoàn trả cọc.</summary>
    public const string EscrowRefundOrder = "escrow.refund_order";

    /// <summary>Gán thủ công giao dịch nộp tiền lệch.</summary>
    public const string EscrowManualMatch = "escrow.manual_match";

    /// <summary>Chạy đối soát Kho bạc.</summary>
    public const string ReconcileRun = "treasury.reconcile.run";

    /// <summary>Xem bảng đối soát.</summary>
    public const string ReconcileRead = "treasury.reconcile.read";
}

/// <summary>
/// Tham số tài chính của bản triển khai (mục Finance). Không có giá trị mặc định cho số tài khoản và biểu phí của Hội đồng
/// nhân dân: tài liệu chưa có, không tự đặt số.
/// </summary>
public sealed class FinanceOptions
{
    /// <summary>Tên mục cấu hình.</summary>
    public const string SectionName = "Finance";

    /// <summary>Thuế thu nhập cá nhân chuyển nhượng, phần trăm (docs/01 mục 10.4, docs/05 mục 5.6).</summary>
    public decimal PersonalIncomeTaxPct { get; set; } = 2m;

    /// <summary>Lệ phí trước bạ, phần trăm (docs/01 mục 10.4, docs/05 mục 5.6).</summary>
    public decimal RegistrationFeePct { get; set; } = 0.5m;

    /// <summary>Phí đăng ký biến động. CẦN CHỐT: T3.2-FEE-SCHEDULE — mức của Hội đồng nhân dân thành phố.</summary>
    public long? ChangeRegistrationFeeVnd { get; set; }

    /// <summary>Phí thẩm định hồ sơ. CẦN CHỐT: T3.2-FEE-SCHEDULE — mức của Hội đồng nhân dân thành phố.</summary>
    public long? AppraisalFeeVnd { get; set; }

    /// <summary>Đơn vị thụ hưởng (docs/03 mục 8.2).</summary>
    public string BeneficiaryName { get; set; } = "Kho bạc Nhà nước TP Cần Thơ";

    /// <summary>Số tài khoản thu ngân sách. CẦN CHỐT: CC-15 — Kho bạc cung cấp; thiếu thì không tạo được đơn nộp.</summary>
    public string? RevenueAccount { get; set; }

    /// <summary>Tài khoản tạm giữ tiền đặt cọc. CẦN CHỐT: CC-15 — một tài khoản chung hay mỗi hồ sơ một tài khoản (docs/05 mục 5.5).</summary>
    public string? HoldingAccount { get; set; }

    /// <summary>Thời hạn hiệu lực của đơn nộp trực tuyến. CẦN CHỐT: T3.2-ORDER-EXPIRY — tài liệu chưa nêu.</summary>
    public TimeSpan? OnlineOrderLifetime { get; set; }

    /// <summary>Giờ chạy đối soát tự động (docs/01 mục 10.1: 06:00 và 18:00 giờ Việt Nam).</summary>
    public TimeOnly[] ReconcileTimes { get; set; } = [new(6, 0), new(18, 0)];

    /// <summary>Số ngày sao kê lùi lại mỗi lần đối soát (đọc lại để bắt bút toán đến muộn; bút toán đã đối soát bỏ qua).</summary>
    public int ReconcileLookbackDays { get; set; } = 3;

    /// <summary>Đổi sang tham số tính số tạm tính.</summary>
    public FeeRates Rates() => new(PersonalIncomeTaxPct, RegistrationFeePct, ChangeRegistrationFeeVnd, AppraisalFeeVnd);
}

/// <summary>Yêu cầu thu gửi Cổng thanh toán Dịch vụ công quốc gia (docs/05 mục 5.4).</summary>
public sealed record GatewayPaymentRequest(
    Guid PaymentTransactionId, string OrderCode, string CaseCode, long AmountVnd, string TransferMemo,
    DateTimeOffset? ExpiresAt, string? ChannelName, string? ReturnUrl, string IdempotencyKey);

/// <summary>Phiên thanh toán cổng trả về.</summary>
public sealed record GatewayPaymentSession(string RedirectUrl, string? ProviderCode, string? ProviderTxnRef);

/// <summary>
/// Cổng thanh toán, gọi qua integration-gateway. CHỜ HỢP ĐỒNG: contracts/proto/gddd/integrationgateway chưa có dịch vụ
/// thanh toán (báo cáo T3.2, mục "Cần sửa hợp đồng"); hiện thực hạ tầng trả INTEGRATION_NOT_CONNECTED.
/// </summary>
public interface IPaymentGateway
{
    /// <summary>Tạo yêu cầu thu, trả đường chuyển người nộp sang cổng.</summary>
    Task<GatewayPaymentSession> CreatePaymentAsync(GatewayPaymentRequest request, CancellationToken cancellationToken);
}

/// <summary>Một bút toán trên sao kê Kho bạc (docs/05 mục 5.5, đề xuất theo giả lập).</summary>
/// <param name="TreasuryRef">Mã giao dịch Kho bạc.</param>
/// <param name="AccountNo">Tài khoản.</param>
/// <param name="Direction">credit (tiền vào) hoặc debit (tiền ra).</param>
/// <param name="AmountVnd">Số tiền, đồng.</param>
/// <param name="Memo">Nội dung chuyển khoản.</param>
/// <param name="ValueDate">Ngày giá trị (giờ Việt Nam).</param>
/// <param name="OccurredAt">Thời điểm bút toán.</param>
public sealed record TreasuryStatementLine(string TreasuryRef, string? AccountNo, string Direction, long AmountVnd, string? Memo, DateOnly ValueDate, DateTimeOffset OccurredAt);

/// <summary>
/// Sao kê Kho bạc qua integration-gateway. CHỜ HỢP ĐỒNG như <see cref="IPaymentGateway"/>; hiện thực hạ tầng trả
/// INTEGRATION_NOT_CONNECTED.
/// </summary>
public interface ITreasuryStatementSource
{
    /// <summary>Bút toán trong khoảng thời gian.</summary>
    Task<IReadOnlyList<TreasuryStatementLine>> ListAsync(DateTimeOffset windowStart, DateTimeOffset windowEnd, CancellationToken cancellationToken);
}

/// <summary>Kết quả thanh toán cổng báo về (webhook đã được integration-gateway xác minh chữ ký, docs/04 QT-F6..F8).</summary>
public sealed record GatewayPaymentResult(
    string ProviderTxnRef, string OrderCode, long AmountVnd, string Status, DateTimeOffset? PaidAt, string? Channel,
    string? ReceiptNo, bool SignatureValid, string RawJson, string? FailureCode = null, string? FailureMessage = null);

/// <summary>Kết quả của tổ chức công chứng (docs/05 mục 5.7).</summary>
public sealed record NotarizationResult(
    bool Notarized, string? ContractNo, DateTimeOffset? NotarizedAt, string OrganizationName, string? SignedDocumentKey, string? RefusalReason);

/// <summary>Một khoản trên thông báo nghĩa vụ tài chính của cơ quan thuế (docs/05 mục 5.6).</summary>
public sealed record TaxNoticeLine(FeeType FeeType, FeePayerRole PayerRole, long AmountVnd, string? RateDesc, string? BudgetSubItem, string? WaiveReason = null);

/// <summary>Thông báo nghĩa vụ tài chính.</summary>
public sealed record TaxNotice(string TaxNoticeNo, DateTimeOffset DeterminedAt, DateTimeOffset? DueAt, IReadOnlyList<TaxNoticeLine> Lines);
