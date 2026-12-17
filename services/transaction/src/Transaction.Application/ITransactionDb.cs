using Microsoft.EntityFrameworkCore;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>
/// Truy cập dữ liệu của transaction-service. Hiện thực là DbContext kế thừa Gddd.DataScope.ScopedDbContext: lớp 1
/// lọc phạm vi bằng bộ lọc truy vấn, lớp 2 là chính sách hàng trong PostgreSQL qua biến phiên app.*.
/// </summary>
public interface ITransactionDb
{
    /// <summary>shared.transaction_case.</summary>
    DbSet<TransactionCase> Cases { get; }

    /// <summary>transaction.case_party.</summary>
    DbSet<CaseParty> Parties { get; }

    /// <summary>transaction.supplement_request.</summary>
    DbSet<SupplementRequest> Supplements { get; }

    /// <summary>transaction.case_mortgage_detail.</summary>
    DbSet<CaseMortgageDetail> MortgageDetails { get; }

    /// <summary>transaction.case_lease_detail.</summary>
    DbSet<CaseLeaseDetail> LeaseDetails { get; }

    /// <summary>transaction.case_inheritance_detail.</summary>
    DbSet<CaseInheritanceDetail> InheritanceDetails { get; }

    /// <summary>transaction.case_state_history.</summary>
    DbSet<CaseStateHistory> History { get; }

    /// <summary>transaction.case_assignment.</summary>
    DbSet<CaseAssignment> Assignments { get; }

    /// <summary>transaction.verification_check.</summary>
    DbSet<VerificationCheck> Verifications { get; }

    /// <summary>transaction.supplementary_check (kiểm bổ sung thứ năm, V005).</summary>
    DbSet<SupplementaryCheck> SupplementaryChecks { get; }

    /// <summary>transaction.case_risk_flag.</summary>
    DbSet<CaseRiskFlag> RiskFlags { get; }

    /// <summary>transaction.listing.</summary>
    DbSet<Listing> Listings { get; }

    /// <summary>transaction.reject_reason.</summary>
    DbSet<RejectReason> RejectReasons { get; }

    /// <summary>shared.transaction_type_compatibility.</summary>
    DbSet<TransactionTypeCompatibility> Compatibility { get; }

    /// <summary>transaction.system_setting.</summary>
    DbSet<SystemSetting> Settings { get; }

    /// <summary>shared.land_parcel (chỉ đọc).</summary>
    DbSet<LandParcelRow> Parcels { get; }

    /// <summary>transaction.public_listing (view công khai).</summary>
    DbSet<PublicListingRow> PublicListings { get; }

    /// <summary>shared.public_land_parcel (view công khai).</summary>
    DbSet<PublicLandParcelRow> PublicParcels { get; }

    /// <summary>transaction.payment_order.</summary>
    DbSet<PaymentOrder> PaymentOrders { get; }

    /// <summary>transaction.fee_item.</summary>
    DbSet<FeeItem> FeeItems { get; }

    /// <summary>transaction.payment_transaction.</summary>
    DbSet<PaymentTransaction> PaymentTransactions { get; }

    /// <summary>transaction.escrow_deposit.</summary>
    DbSet<EscrowDeposit> EscrowDeposits { get; }

    /// <summary>transaction.escrow_movement (chỉ INSERT).</summary>
    DbSet<EscrowMovement> EscrowMovements { get; }

    /// <summary>transaction.treasury_reconciliation.</summary>
    DbSet<TreasuryReconciliation> Reconciliations { get; }

    /// <summary>transaction.complaint (task T4.5).</summary>
    DbSet<Complaint> Complaints { get; }

    /// <summary>transaction.complaint_response (task T4.5).</summary>
    DbSet<ComplaintResponse> ComplaintResponses { get; }

    /// <summary>transaction.system_setting_history (task T4.5, chỉ INSERT).</summary>
    DbSet<SystemSettingHistory> SettingHistory { get; }

    /// <summary>Ngữ cảnh phạm vi hiện hành (bản ghi đối soát chưa gắn hồ sơ chỉ phạm vi toàn thành phố thấy).</summary>
    Gddd.DataScope.DataScopeContext DataScope { get; }

    /// <summary>DbContext để ghi outbox và mở giao dịch.</summary>
    DbContext Context { get; }

    /// <summary>
    /// Lấy số thứ tự tiếp theo của mã hồ sơ cho tổ hợp (phường xã, tờ bản đồ) bằng UPDATE ... RETURNING trong
    /// giao dịch đang mở (chương 03 mục 6.10).
    /// </summary>
    Task<int> NextCaseSequenceAsync(string adminUnitCode, string mapSheetNo, CancellationToken cancellationToken);

    /// <summary>
    /// Số thứ tự mã nghiệp vụ toàn thành phố theo năm (transaction V008, bảng business_code_sequence) trong giao dịch đang
    /// mở: rollback thì không nhảy số.
    /// </summary>
    Task<long> NextBusinessCodeAsync(string codeKind, int codeYear, CancellationToken cancellationToken);

    /// <summary>
    /// Lưu thay đổi; lỗi ràng buộc cơ sở dữ liệu được dịch sang mã lỗi nhóm ràng buộc kèm reason nguyên văn (QT-ER1),
    /// xung đột phiên bản sang CONFLICT_STALE_VERSION.
    /// </summary>
    Task SaveAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Khoá dòng hồ sơ (SELECT ... FOR UPDATE) trong giao dịch đang mở, để tuần tự hoá việc ghi lịch sử theo hồ sơ
    /// (docs/03 mục 2.8). <see cref="SaveAsync"/> tự gọi khi có dòng case_state_history, case_assignment mới.
    /// </summary>
    Task LockCasesAsync(IEnumerable<Guid> caseIds, CancellationToken cancellationToken);

    /// <summary>Khoá dòng system_setting theo key (SELECT ... FOR UPDATE) trong giao dịch đang mở (docs/03 mục 2.8).</summary>
    Task LockSettingAsync(string key, CancellationToken cancellationToken);

    /// <summary>Khoá dòng complaint theo id (SELECT ... FOR UPDATE) trong giao dịch đang mở (docs/03 mục 2.8).</summary>
    Task LockComplaintAsync(Guid complaintId, CancellationToken cancellationToken);
}
