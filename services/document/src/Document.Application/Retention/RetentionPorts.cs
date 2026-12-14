using Gddd.DataScope;
using Gddd.Document.Domain;
using Gddd.Outbox;

namespace Gddd.Document.Application.Retention;

/// <summary>Mã quyền của nhóm thời hạn lưu trữ (docs/06 mục 2.7, docs/04 mục 3.22).</summary>
public static class RetentionPermissions
{
    /// <summary>Xem danh mục (verif, leader, admin) và danh sách đến hạn, cờ giữ lại (verif, leader theo phạm vi).</summary>
    public const string Read = "retention.read";

    /// <summary>Thêm, sửa danh mục: admin.</summary>
    public const string PolicyUpdate = "retention.policy.update";

    /// <summary>
    /// Xác nhận tiêu huỷ, đặt và gỡ cờ giữ lại: leader (QT-RT9 dùng chung mã này; mã riêng cho cờ giữ lại: CẦN CHỐT
    /// CC-226).
    /// </summary>
    public const string DestroyConfirm = "retention.destroy.confirm";
}

/// <summary>
/// Cấu hình tiến trình nền của nhóm thời hạn lưu trữ (mục <c>Retention</c>). Không chứa thời hạn: số tháng là dữ liệu
/// của retention_policy (docs/10 mục 10.5, QT-RT6); loại giấy tờ áp dòng nào là document_type.retention_policy_code
/// (QT-RT5a, thay ánh xạ cấu hình CẦN CHỐT T4.3-RETENTION-MAPPING của T4.3).
/// </summary>
public sealed class RetentionOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Retention";

    /// <summary>Nhịp chạy tiến trình lập mục và thực hiện tiêu huỷ đã xác nhận.</summary>
    public TimeSpan SweepInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Số đối tượng xử lý mỗi lượt.</summary>
    public int BatchSize { get; set; } = 200;
}

/// <summary>Giấy tờ ứng viên lập mục: chỉ khoá và siêu dữ liệu, không nội dung.</summary>
/// <param name="Id">case_document.id.</param>
/// <param name="CaseId">case_document.case_id.</param>
/// <param name="DocumentTypeCode">Loại giấy tờ.</param>
/// <param name="VersionNo">Phiên bản.</param>
/// <param name="UploadedAt">Thời điểm tải.</param>
/// <param name="PolicyCode">document_type.retention_policy_code của loại giấy tờ.</param>
public sealed record RetentionCandidate(Guid Id, Guid CaseId, string DocumentTypeCode, int VersionNo, DateTimeOffset UploadedAt, string PolicyCode);

/// <summary>Cờ giữ lại kèm số mục đang on_hold vì cờ đó.</summary>
/// <param name="Hold">Cờ.</param>
/// <param name="HeldItemCount">held_item_count.</param>
public sealed record LegalHoldView(RetentionLegalHold Hold, int HeldItemCount);

/// <summary>
/// Đọc ghi retention_policy, retention_policy_history, retention_due_item, retention_legal_hold trong một đơn vị công
/// việc. Phạm vi địa bàn áp ở tầng truy vấn (lớp 1) cùng chính sách hàng p_rdi_*, p_rlh_* (lớp 2, V007).
/// </summary>
public interface IRetentionStore
{
    /// <summary>Danh mục theo mã.</summary>
    Task<PageResult<RetentionPolicy>> ListPoliciesAsync(PageRequest page, CancellationToken cancellationToken);

    /// <summary>Một dòng danh mục (theo dõi thay đổi); null khi không có.</summary>
    Task<RetentionPolicy?> FindPolicyAsync(string code, CancellationToken cancellationToken);

    /// <summary>Lịch sử phiên bản của một dòng, mới nhất trước.</summary>
    Task<PageResult<RetentionPolicyVersion>> ListPolicyHistoryAsync(string code, PageRequest page, CancellationToken cancellationToken);

    /// <summary>Thêm dòng danh mục.</summary>
    void Add(RetentionPolicy policy);

    /// <summary>
    /// Mục đã đến hạn (retention_expired_at ≤ <paramref name="today"/>) trong phạm vi <paramref name="scope"/>; quản trị
    /// hệ thống không thấy mục nào (QT-RT12, CC-227).
    /// </summary>
    Task<PageResult<RetentionDueItem>> ListDueItemsAsync(DataScopeContext scope, DateOnly today, PageRequest page, CancellationToken cancellationToken);

    /// <summary>Một mục trong phạm vi (theo dõi thay đổi); ngoài phạm vi như không có.</summary>
    Task<RetentionDueItem?> FindDueItemAsync(DataScopeContext scope, Guid id, CancellationToken cancellationToken);

    /// <summary>Mục đã xác nhận, tệp chưa xoá xong.</summary>
    Task<IReadOnlyList<RetentionDueItem>> ListConfirmedAsync(int limit, CancellationToken cancellationToken);

    /// <summary>
    /// Giấy tờ có loại đã gắn dòng danh mục (document_type.retention_policy_code) mà chưa có mục cho dòng đó, cũ nhất
    /// trước.
    /// </summary>
    Task<IReadOnlyList<RetentionCandidate>> ListUnregisteredCaseDocumentsAsync(int limit, CancellationToken cancellationToken);

    /// <summary>Giấy tờ theo mã (theo dõi thay đổi; đọc bằng ngữ cảnh được xem nội dung hồ sơ); null khi không có.</summary>
    Task<CaseDocument?> FindCaseDocumentAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Mục của mọi giấy tờ thuộc hồ sơ (theo dõi thay đổi).</summary>
    Task<IReadOnlyList<RetentionDueItem>> ListCaseItemsAsync(Guid caseId, CancellationToken cancellationToken);

    /// <summary>Mục đang on_hold vì cờ <paramref name="holdId"/> (theo dõi thay đổi).</summary>
    Task<IReadOnlyList<RetentionDueItem>> ListHeldItemsAsync(Guid holdId, CancellationToken cancellationToken);

    /// <summary>Cờ đang hiệu lực của hồ sơ; null khi không có hoặc ngoài phạm vi phiên.</summary>
    Task<RetentionLegalHold?> FindActiveHoldAsync(Guid caseId, CancellationToken cancellationToken);

    /// <summary>Một cờ trong phạm vi (theo dõi thay đổi); ngoài phạm vi như không có.</summary>
    Task<RetentionLegalHold?> FindHoldAsync(DataScopeContext scope, Guid id, CancellationToken cancellationToken);

    /// <summary>Cờ trong phạm vi, mới nhất trước; quản trị hệ thống không thấy cờ nào (QT-RT12).</summary>
    Task<PageResult<LegalHoldView>> ListHoldsAsync(
        DataScopeContext scope, Guid? caseId, bool active, PageRequest page, CancellationToken cancellationToken);

    /// <summary>Số mục đang on_hold vì cờ.</summary>
    Task<int> CountHeldItemsAsync(Guid holdId, CancellationToken cancellationToken);

    /// <summary>Thêm cờ.</summary>
    void Add(RetentionLegalHold hold);

    /// <summary>Thêm mục.</summary>
    void Add(RetentionDueItem item);

    /// <summary>Ghi bản ghi kiểm toán vào outbox, cùng giao dịch.</summary>
    Guid RecordAudit(AuditEntry entry, EventActor actor, string? requestId, DateTimeOffset occurredAt);

    /// <summary>Lưu. Trùng khoá: CONFLICT_DUPLICATE; phiên bản cũ: CONFLICT_STALE_VERSION.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
