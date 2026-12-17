using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Gddd.Outbox;

/// <summary>Nhóm hành động (enum audit_action_category, db/blockchain/migrations).</summary>
public enum AuditCategory
{
    /// <summary>auth</summary>
    Auth,

    /// <summary>case_decision</summary>
    CaseDecision,

    /// <summary>data_edit</summary>
    DataEdit,

    /// <summary>export</summary>
    Export,

    /// <summary>config_change</summary>
    ConfigChange,

    /// <summary>permission_change</summary>
    PermissionChange,

    /// <summary>integration</summary>
    Integration,

    /// <summary>data_access</summary>
    DataAccess,
}

/// <summary>Kết quả hành động (enum audit_result).</summary>
public enum AuditResult
{
    /// <summary>success</summary>
    Success,

    /// <summary>failure</summary>
    Failure,

    /// <summary>needs_review</summary>
    NeedsReview,
}

/// <summary>Loại bản ghi bắt buộc ghi mốc (enum ledger_record_type, docs/09 mục 9.6).</summary>
public enum LedgerRecordType
{
    /// <summary>case_approval</summary>
    CaseApproval,

    /// <summary>case_rejection</summary>
    CaseRejection,

    /// <summary>case_step_change</summary>
    CaseStepChange,

    /// <summary>legal_data_change</summary>
    LegalDataChange,

    /// <summary>restriction_add</summary>
    RestrictionAdd,

    /// <summary>restriction_remove</summary>
    RestrictionRemove,

    /// <summary>sync_error_resolution</summary>
    SyncErrorResolution,

    /// <summary>retention_destruction</summary>
    RetentionDestruction,

    /// <summary>periodic_report_finalize</summary>
    PeriodicReportFinalize,

    /// <summary>privacy_request_decision (blockchain V006, T4.C0): quyết định trả lời, từ chối yêu cầu của chủ thể dữ liệu.</summary>
    PrivacyRequestDecision,

    /// <summary>
    /// retention_legal_hold (blockchain V007, T4.C1, đề xuất): quyết định đặt hoặc gỡ cờ giữ lại vì lý do pháp lý
    /// của một hồ sơ (docs/04 QT-RT9). Ghi theo lô, không thuộc tập ghi mốc tức thời bắt buộc.
    /// </summary>
    RetentionLegalHold,

    /// <summary>
    /// setting_change (blockchain V008, T4.C2, đề xuất CC-233): thay đổi cấu hình hệ thống có hiệu lực hoặc quyết định
    /// của lãnh đạo về đề nghị thay đổi (docs/04 QT-S6). Ghi theo lô (docs/09 mục 9.6).
    /// </summary>
    SettingChange,

    /// <summary>
    /// complaint_response (blockchain V008, T4.C2, đề xuất CC-233): văn bản trả lời cuối cùng của khiếu nại, tố cáo,
    /// phản ánh (docs/04 QT-K8). Ghi theo lô (docs/09 mục 9.6).
    /// </summary>
    ComplaintResponse,
}

/// <summary>Cách ghi mốc (enum anchor_mode).</summary>
public enum AnchorMode
{
    /// <summary>batch: gom lô Merkle.</summary>
    Batch,

    /// <summary>immediate: ghi mốc ngay.</summary>
    Immediate,
}

/// <summary>Bản ghi phải ghi mốc lên sổ cái (payload.ledger_record của audit.entry_recorded).</summary>
public sealed partial record LedgerRecord
{
    /// <summary>Tạo bản ghi ghi mốc.</summary>
    /// <param name="recordType">Loại bản ghi.</param>
    /// <param name="recordId">Khoá bản ghi nguồn.</param>
    /// <param name="sourceTable">Bảng của bản ghi nguồn, ví dụ case_state_history.</param>
    /// <param name="recordHash">sha256 hex chữ thường của bản tuần tự hoá chuẩn của bản ghi nguồn.</param>
    public LedgerRecord(LedgerRecordType recordType, Guid recordId, string sourceTable, string recordHash)
    {
        if (recordId == Guid.Empty)
        {
            throw new ArgumentException("record_id không được rỗng.", nameof(recordId));
        }

        if (sourceTable is null || !SnakeIdentifier().IsMatch(sourceTable))
        {
            throw new ArgumentException("source_table phải là tên bảng snake_case.", nameof(sourceTable));
        }

        if (recordHash is null || !Sha256Hex().IsMatch(recordHash))
        {
            throw new ArgumentException("record_hash phải là sha256 hex 64 ký tự chữ thường.", nameof(recordHash));
        }

        RecordType = recordType;
        RecordId = recordId;
        SourceTable = sourceTable;
        RecordHash = recordHash;
    }

    /// <summary>Loại bản ghi.</summary>
    public LedgerRecordType RecordType { get; }

    /// <summary>Khoá bản ghi nguồn.</summary>
    public Guid RecordId { get; }

    /// <summary>Bảng nguồn.</summary>
    public string SourceTable { get; }

    /// <summary>sha256 hex.</summary>
    public string RecordHash { get; }

    [GeneratedRegex("^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    internal static partial Regex SnakeIdentifier();

    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Sha256Hex();
}

/// <summary>
/// Một bản ghi kiểm toán, đi blockchain-service qua sự kiện audit.entry_recorded
/// (contracts/events/schemas/audit.entry_recorded.v1.schema.json). Không có trường nào bỏ được việc
/// ghi kiểm toán hay ghi mốc: <see cref="AnchorMode"/> do <see cref="AuditRecorder"/> tính, không do
/// bên gọi chọn.
/// </summary>
public sealed record AuditEntry
{
    /// <summary>Nhóm hành động.</summary>
    public required AuditCategory Category { get; init; }

    /// <summary>Mã hành động dạng <c>miền.việc</c>, ví dụ case.approve.</summary>
    public required string ActionCode { get; init; }

    /// <summary>Nhãn tiếng Việt hiển thị.</summary>
    public required string ActionLabel { get; init; }

    /// <summary>Vai trò lúc thao tác.</summary>
    public string? ActorRoleCode { get; init; }

    /// <summary>Loại đối tượng (tên bảng).</summary>
    public string? TargetType { get; init; }

    /// <summary>Khoá đối tượng.</summary>
    public Guid? TargetId { get; init; }

    /// <summary>Nhãn đối tượng, ví dụ mã hồ sơ.</summary>
    public string? TargetLabel { get; init; }

    /// <summary>Kết quả.</summary>
    public AuditResult Result { get; init; } = AuditResult.Success;

    /// <summary>Mã phường, xã liên quan.</summary>
    public string? AdminUnitCode { get; init; }

    /// <summary>Địa chỉ IP nguồn. CẦN CHỐT: EV-03 (dữ liệu cá nhân trong sự kiện).</summary>
    public IPAddress? ClientIp { get; init; }

    /// <summary>Chuỗi trình duyệt.</summary>
    public string? UserAgent { get; init; }

    /// <summary>sid của phiên.</summary>
    public string? SessionId { get; init; }

    /// <summary>Chi tiết; dữ liệu cá nhân ở dạng che một phần (QT-E3).</summary>
    public JsonObject? Details { get; init; }

    /// <summary>Thao tác nhạy cảm.</summary>
    public bool IsSensitive { get; init; }

    /// <summary>
    /// Service đã thực hiện hành động (payload <c>source_service</c> của audit.entry_recorded, thêm ở T2.C2).
    /// Đúng một phần tử của <see cref="EventCatalog.Services"/>. Schema v1 cho vắng mặt để bên phát cũ
    /// vẫn hợp lệ (QT-E4), nhưng bên phát mới phải gửi; vắng mặt thì blockchain-service ghi 'unknown'.
    /// CẦN CHỐT: T2.3-AUDIT-SOURCE-SERVICE.
    /// </summary>
    public string? SourceService { get; init; }

    /// <summary>
    /// Bản ghi phải ghi mốc. Bắt buộc với <see cref="AuditCategory.CaseDecision"/> (schema chặn null);
    /// bắt buộc với mọi hành động thuộc danh sách ghi mốc ở docs/09 mục 9.6.
    /// </summary>
    public LedgerRecord? LedgerRecord { get; init; }
}
