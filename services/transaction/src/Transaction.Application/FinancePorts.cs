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

    /// <summary>Ghi nhận mở và đóng tranh chấp tiền cọc (identity V005, docs/06 mục 2.3; CẦN CHỐT: CC-198).</summary>
    public const string EscrowDisputeRecord = "escrow.dispute.record";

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

    /// <summary>
    /// Tên Kho bạc thụ hưởng ghi trên đơn nộp (payment_order.beneficiary_name, docs/03 mục 8.2). Giá trị riêng của từng bản
    /// triển khai (docs/10 mục 10.8.4 NB-04, V4 L4), không có mặc định trong mã; thiếu thì cảnh báo lúc khởi động và lệnh tạo
    /// đơn nộp trả 503 INTEGRATION_NOT_CONNECTED (treasury_name, not_configured), như thiếu số tài khoản.
    /// </summary>
    public string? TreasuryName { get; set; }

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

    /// <summary>
    /// Kiểm cấu hình lúc khởi động (task T3.14 — V3 L1). Trả các mục thiếu để ghi cảnh báo: thiếu số tài khoản hoặc thời hạn đơn
    /// thì service vẫn chạy, các lệnh cần mục đó trả 503 INTEGRATION_NOT_CONNECTED (không tự đặt số: CC-15, T3.2-ORDER-EXPIRY).
    /// Giá trị có mà sai (thời hạn ≤ 0, danh sách giờ đối soát rỗng) là lỗi cấu hình: ném InvalidOperationException để dừng
    /// khởi động (fail fast).
    /// </summary>
    public IReadOnlyList<string> MissingSettings()
    {
        if (OnlineOrderLifetime is { } life && life <= TimeSpan.Zero)
        {
            throw new InvalidOperationException($"{SectionName}:{nameof(OnlineOrderLifetime)} phải lớn hơn 0 (đang là {life}).");
        }

        if (ReconcileTimes is null || ReconcileTimes.Length == 0)
        {
            throw new InvalidOperationException($"{SectionName}:{nameof(ReconcileTimes)} rỗng.");
        }

        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(RevenueAccount))
        {
            missing.Add($"{SectionName}:{nameof(RevenueAccount)} (CẦN CHỐT: CC-15) — chưa tạo được đơn nộp thuế, phí: POST /payment-orders trả 503 INTEGRATION_NOT_CONNECTED");
        }

        if (string.IsNullOrWhiteSpace(TreasuryName))
        {
            missing.Add($"{SectionName}:{nameof(TreasuryName)} — chưa tạo được đơn nộp thuế, phí và đặt cọc: POST /payment-orders, POST /cases/{{id}}/escrow trả 503 INTEGRATION_NOT_CONNECTED");
        }

        if (string.IsNullOrWhiteSpace(HoldingAccount))
        {
            missing.Add($"{SectionName}:{nameof(HoldingAccount)} (CẦN CHỐT: CC-15) — chưa nhận đặt cọc được: POST /cases/{{id}}/escrow trả 503 INTEGRATION_NOT_CONNECTED");
        }

        if (OnlineOrderLifetime is null)
        {
            missing.Add($"{SectionName}:{nameof(OnlineOrderLifetime)} (CẦN CHỐT: T3.2-ORDER-EXPIRY) — chưa nộp trực tuyến được: đơn online_gateway trả 503 INTEGRATION_NOT_CONNECTED");
        }

        return missing;
    }

    /// <summary>
    /// Đổi sang tham số tính số tạm tính. Mức phí của Hội đồng nhân dân đọc từ system_setting.fee_schedule_hdnd (QT-F25), không
    /// từ appsettings.
    /// </summary>
    public FeeRates Rates(FeeScheduleHdnd schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        return new(PersonalIncomeTaxPct, RegistrationFeePct, schedule.ChangeRegistrationFeeVnd, schedule.AppraisalFeeVnd, schedule.MortgageRegistrationFeeVnd);
    }
}

/// <summary>Yêu cầu thu gửi Cổng thanh toán Dịch vụ công quốc gia (docs/05 mục 5.4).</summary>
public sealed record GatewayPaymentRequest(
    Guid PaymentTransactionId, string OrderCode, string CaseCode, long AmountVnd, string TransferMemo,
    DateTimeOffset? ExpiresAt, string? ChannelName, string? ReturnUrl, string IdempotencyKey);

/// <summary>Phiên thanh toán cổng trả về.</summary>
public sealed record GatewayPaymentSession(string RedirectUrl, string? ProviderCode, string? ProviderTxnRef);

/// <summary>
/// Cổng thanh toán Dịch vụ công quốc gia qua integration-gateway (gddd.integrationgateway.v1.PaymentGatewayService,
/// task T3.C1). Kết quả thanh toán về qua sự kiện payment.gateway_result_received.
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

/// <summary>Sao kê Kho bạc qua integration-gateway (TreasuryService.ListStatementEntries, task T3.C1).</summary>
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

/// <summary>Một dòng đối soát lệch gửi sang hàng đợi e_treasury_ref (docs/04 QT-F21).</summary>
/// <param name="ReconciliationId">treasury_reconciliation.id.</param>
/// <param name="TreasuryRef">Mã giao dịch Kho bạc.</param>
/// <param name="AmountVnd">Số tiền bút toán.</param>
/// <param name="Memo">Nội dung chuyển khoản.</param>
/// <param name="ValueDate">Ngày giá trị.</param>
/// <param name="Status">reconciliation_status.</param>
/// <param name="PaymentTransactionId">Lần nộp đã đoán được.</param>
/// <param name="CaseId">Hồ sơ đã đoán được.</param>
/// <param name="AdminUnitCode">Phường, xã của hồ sơ.</param>
public sealed record TreasuryMismatch(
    Guid ReconciliationId, string TreasuryRef, long AmountVnd, string? Memo, DateOnly ValueDate, ReconciliationStatus Status,
    Guid? PaymentTransactionId, Guid? CaseId, string? AdminUnitCode);

/// <summary>Quyết định xử lý dòng lệch gửi để đóng mục e_treasury_ref (TreasuryService.CloseTreasuryRefMismatch).</summary>
public sealed record TreasuryMismatchResolution(
    Guid ReconciliationId, string ResolutionAction, Guid ResolvedByOfficerId, DateTimeOffset ResolvedAt, string ResolutionNote, Guid AuditLogId);

/// <summary>
/// Hàng đợi e_treasury_ref của integration-gateway (bên duy nhất ghi sync_error_queue; docs/04 QT-F21). Idempotent theo
/// treasury_reconciliation_id.
/// </summary>
public interface ITreasuryMismatchRegistry
{
    /// <summary>QueueTreasuryRefMismatch; trả true khi tạo mục mới.</summary>
    Task<bool> QueueAsync(TreasuryMismatch mismatch, CancellationToken cancellationToken);

    /// <summary>CloseTreasuryRefMismatch; mục chưa có (chưa từng xếp hàng) thì trả false.</summary>
    Task<bool> CloseAsync(TreasuryMismatchResolution resolution, CancellationToken cancellationToken);
}

/// <summary>Kết quả kiểm Điều 55 gửi kèm hồ sơ công chứng: bốn khoản và kiểm bổ sung thứ năm, không gộp.</summary>
public sealed record NotaryArticle55(string Clause1, string Clause2, string Clause3, string Clause4, string NotRestricted);

/// <summary>Hồ sơ gửi tổ chức công chứng (NotaryService.SubmitNotaryDossier). Chỉ tham chiếu, không gửi dữ liệu cá nhân.</summary>
public sealed record NotaryDossierRequest(
    string DossierRef, string CaseCode, CaseType CaseType, string ParcelRef, long PriceVnd, NotaryArticle55 Article55,
    DateTimeOffset RestrictionRecheckAt, IReadOnlyList<Guid> PartyRefs);

/// <summary>Tổ chức công chứng qua integration-gateway (task T3.C1). Kết quả về qua sự kiện notary.result_received.</summary>
public interface INotaryGateway
{
    /// <summary>Gửi hồ sơ (idempotent theo dossier_ref); trả dossier_id và trạng thái tiếp nhận.</summary>
    Task<(string DossierId, string Status)> SubmitAsync(NotaryDossierRequest request, CancellationToken cancellationToken);
}

/// <summary>Tờ khai gửi cơ quan thuế (TaxService.SubmitTaxDeclaration). Bên giao dịch chỉ là tham chiếu case_party.id.</summary>
public sealed record TaxDeclarationRequest(
    Guid CaseId, Guid DeclarationRef, string CaseCode, CaseType CaseType, string ParcelRef, long DeclaredPriceVnd, long ReferencePriceVnd,
    IReadOnlyList<(FeePayerRole Role, Guid PartyId)> Parties);

/// <summary>Cơ quan thuế qua integration-gateway (task T3.C1). Thông báo nghĩa vụ về qua sự kiện tax.notice_received.</summary>
public interface ITaxGateway
{
    /// <summary>Nộp tờ khai (idempotent theo declaration_ref); trả declaration_id và trạng thái.</summary>
    Task<(string DeclarationId, string Status)> SubmitAsync(TaxDeclarationRequest request, CancellationToken cancellationToken);
}

/// <summary>Phân loại lỗi của integration-gateway theo contracts/proto/LOI.md mục 7.</summary>
public static class IntegrationErrors
{
    /// <summary>Trường chi tiết mang integration_error_class.</summary>
    public const string ClassField = "integration_error_class";

    /// <summary>Trường chi tiết mang partner_reason.</summary>
    public const string PartnerReasonField = "partner_reason";

    /// <summary>Đối tác từ chối có chủ đích: không thử lại.</summary>
    public const string Business = "business";

    /// <summary>Lỗi không nên thử lại: đối tác từ chối có chủ đích hoặc đầu nối chưa kết nối.</summary>
    public static bool IsFinal(Gddd.Errors.GdddException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.Code == Gddd.Errors.ErrorCodes.IntegrationNotConnected || IsBusiness(exception);
    }

    /// <summary>Lỗi do đối tác từ chối có chủ đích (integration_error_class = business).</summary>
    public static bool IsBusiness(Gddd.Errors.GdddException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.Details?.Any(d => d.Field == ClassField && d.Issue == Business) == true;
    }

    /// <summary>partner_reason nếu có.</summary>
    public static string? PartnerReason(Gddd.Errors.GdddException exception) =>
        exception?.Details?.FirstOrDefault(d => d.Field == PartnerReasonField)?.Issue;
}

/// <summary>Cấu hình địa chỉ quay về sau khi nộp qua Cổng thanh toán (mục Payment; docs/04 QT-F28).</summary>
public sealed class PaymentReturnOptions
{
    /// <summary>Tên mục cấu hình.</summary>
    public const string SectionName = "Payment";

    /// <summary>
    /// Tiền tố được nhận của return_url: cổng web "&lt;origin cổng công dân&gt;/ho-so/", ứng dụng "&lt;lược đồ ứng dụng của bản triển khai&gt;://ho-so/"
    /// (CẦN CHỐT: CC-229). Rỗng thì mọi return_url bị từ chối not_allowed.
    /// </summary>
    public List<string> AllowedReturnUrlPrefixes { get; set; } = [];

    /// <summary>
    /// Địa chỉ quay về mặc định của cổng web khi thân không có return_url (QT-F28). Vắng thì không gửi, Cổng thanh toán dùng
    /// địa chỉ đã đăng ký của mình. Phải khớp một tiền tố trong <see cref="AllowedReturnUrlPrefixes"/>.
    /// </summary>
    public string? DefaultReturnUrl { get; set; }
}
