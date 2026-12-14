using Gddd.DataScope;
using Gddd.Document.Domain;
using Gddd.Outbox;

namespace Gddd.Document.Application.Retention;

/// <summary>Mã quyền của nhóm thời hạn lưu trữ (docs/06 mục 2.7, docs/04 mục 3.22).</summary>
public static class RetentionPermissions
{
    /// <summary>Xem danh mục và danh sách đến hạn: verif, leader theo phạm vi; admin toàn bộ.</summary>
    public const string Read = "retention.read";

    /// <summary>Sửa danh mục: admin.</summary>
    public const string PolicyUpdate = "retention.policy.update";

    /// <summary>Xác nhận tiêu huỷ: leader (bước duyệt).</summary>
    public const string DestroyConfirm = "retention.destroy.confirm";
}

/// <summary>
/// Cấu hình lập mục đến hạn (mục <c>Retention</c>). Không chứa thời hạn: số tháng là dữ liệu của retention_policy
/// (docs/10 mục 10.5, QT-RT6).
/// </summary>
public sealed class RetentionOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Retention";

    /// <summary>
    /// Loại giấy tờ (document_type_code) áp dòng danh mục nào (retention_policy.code). CẦN CHỐT: T4.3-RETENTION-MAPPING —
    /// lược đồ không có cột nối document_type với retention_policy (document_group là chuỗi tự do); tới khi chốt, ánh
    /// xạ nằm ở cấu hình và mặc định rỗng: không loại giấy tờ nào được lập mục, không gì bị đề nghị tiêu huỷ.
    /// Người trả lời: Sở Nông nghiệp và Môi trường (bộ phận lưu trữ) cùng contract-owner.
    /// </summary>
    public Dictionary<string, string> CaseDocumentPolicies { get; } = new(StringComparer.Ordinal);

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
public sealed record RetentionCandidate(Guid Id, Guid CaseId, string DocumentTypeCode, int VersionNo, DateTimeOffset UploadedAt);

/// <summary>Đọc ghi retention_policy, retention_due_item trong một đơn vị công việc.</summary>
public interface IRetentionStore
{
    /// <summary>Danh mục theo mã.</summary>
    Task<PageResult<RetentionPolicy>> ListPoliciesAsync(PageRequest page, CancellationToken cancellationToken);

    /// <summary>Một dòng danh mục (theo dõi thay đổi); null khi không có.</summary>
    Task<RetentionPolicy?> FindPolicyAsync(string code, CancellationToken cancellationToken);

    /// <summary>
    /// Mục đã đến hạn (retention_expired_at ≤ <paramref name="today"/>) trong phạm vi <paramref name="scope"/>: cán bộ
    /// theo địa bàn, toàn thành phố và tiến trình nền thấy hết, <paramref name="seeAll"/> cho quản trị hệ thống.
    /// </summary>
    Task<PageResult<RetentionDueItem>> ListDueItemsAsync(
        DataScopeContext scope, bool seeAll, DateOnly today, PageRequest page, CancellationToken cancellationToken);

    /// <summary>Một mục trong phạm vi (theo dõi thay đổi); ngoài phạm vi như không có.</summary>
    Task<RetentionDueItem?> FindDueItemAsync(DataScopeContext scope, Guid id, CancellationToken cancellationToken);

    /// <summary>Mục đã xác nhận, tệp chưa xoá xong.</summary>
    Task<IReadOnlyList<RetentionDueItem>> ListConfirmedAsync(int limit, CancellationToken cancellationToken);

    /// <summary>
    /// Giấy tờ thuộc <paramref name="documentTypeCodes"/> chưa có mục cho dòng danh mục đã ánh xạ, cũ nhất trước.
    /// </summary>
    Task<IReadOnlyList<RetentionCandidate>> ListUnregisteredCaseDocumentsAsync(
        IReadOnlyDictionary<string, string> policyByType, int limit, CancellationToken cancellationToken);

    /// <summary>Khoá lưu trữ của giấy tờ (đọc bằng ngữ cảnh được xem nội dung hồ sơ); null khi không có.</summary>
    Task<CaseDocument?> FindCaseDocumentAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Thêm mục.</summary>
    void Add(RetentionDueItem item);

    /// <summary>Ghi bản ghi kiểm toán vào outbox, cùng giao dịch.</summary>
    Guid RecordAudit(AuditEntry entry, EventActor actor, string? requestId, DateTimeOffset occurredAt);

    /// <summary>Lưu. Trùng (target_type, target_id, policy_code): CONFLICT_DUPLICATE; phiên bản cũ: CONFLICT_STALE_VERSION.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
