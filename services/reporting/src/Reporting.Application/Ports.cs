using System.Net;
using Gddd.DataScope;
using Gddd.Outbox;
using Gddd.Reporting.Domain;
using Gddd.Signing;

namespace Gddd.Reporting.Application;

/// <summary>
/// Người gọi của một yêu cầu cán bộ: định danh, vai trò, mã quyền (đọc từ identity-service mỗi yêu cầu, AC-005) và
/// thông tin ghi nhật ký kiểm toán.
/// </summary>
/// <param name="OfficerId">identity.officer.id.</param>
/// <param name="RoleCodes">Vai trò đang hiệu lực.</param>
/// <param name="PermissionCodes">Mã quyền đang hiệu lực.</param>
/// <param name="AllowPersonalData">Có dòng officer_data_scope với allow_personal_data = true (QT-RP5).</param>
/// <param name="RequestId">X-Request-Id.</param>
/// <param name="ClientIp">Địa chỉ IP nguồn.</param>
/// <param name="UserAgent">Chuỗi trình duyệt.</param>
/// <param name="SessionId">sid.</param>
/// <param name="FullName">Họ tên cho nhãn actor_label (QT-AA1); null khi không tra được.</param>
public sealed record OfficerActor(
    Guid OfficerId,
    IReadOnlyList<string> RoleCodes,
    IReadOnlySet<string> PermissionCodes,
    bool AllowPersonalData,
    string? RequestId,
    IPAddress? ClientIp,
    string? UserAgent,
    string? SessionId,
    string? FullName)
{
    /// <summary>Vai trò cán bộ thống kê (docs/06 mục 1.3; vai trò dự kiến, CẦN CHỐT ở docs/03 mục 5.4).</summary>
    public const string StatisticsOfficerRole = "statistics_officer";

    /// <summary>Thứ tự chọn vai trò thẩm quyền (AC-060).</summary>
    public static IReadOnlyList<string> AuthorityOrder { get; } =
        ["receiving_officer", "verification_officer", "unit_leader", "statistics_officer", "system_admin"];

    /// <summary>Có mã quyền.</summary>
    public bool Has(string permissionCode) => PermissionCodes.Contains(permissionCode);

    /// <summary>Có vai trò.</summary>
    public bool HasRole(string roleCode) => RoleCodes.Contains(roleCode, StringComparer.Ordinal);

    /// <summary>
    /// Vai trò ghi vào actor_role_code (AC-060): một vai trò thì ghi vai trò đó; nhiều vai trò thì vai trò đầu tiên theo
    /// thứ tự cố định mà tài khoản có (không tra được mã quyền theo vai trò ở đây; đề xuất của service).
    /// </summary>
    public string? AuthorityRole =>
        RoleCodes.Count == 1 ? RoleCodes[0] : AuthorityOrder.FirstOrDefault(r => RoleCodes.Contains(r, StringComparer.Ordinal));

    /// <summary>Tác nhân của sự kiện.</summary>
    public EventActor ToEventActor() => EventActor.Officer(OfficerId, ActorLabels.Officer(FullName, AuthorityRole));
}

/// <summary>Mã quyền dùng ở reporting-service (docs/06 mục 2.5 và 2.7, bảng identity.permission).</summary>
public static class ReportingPermissions
{
    /// <summary>Xem báo cáo thống kê.</summary>
    public const string ReportRead = "report.read";

    /// <summary>Kết xuất tới ngưỡng phê duyệt.</summary>
    public const string ExportSmall = "export.small";

    /// <summary>Kết xuất vượt ngưỡng (cần phê duyệt).</summary>
    public const string ExportLarge = "export.large";

    /// <summary>Phê duyệt yêu cầu kết xuất lớn.</summary>
    public const string ExportApprove = "export.approve";

    /// <summary>Đọc danh sách hồ sơ (điều kiện thêm của case_list, docs/04 mục 3.12).</summary>
    public const string CaseList = "case.list";

    /// <summary>Đọc bảng đối soát Kho bạc (điều kiện thêm của treasury_reconciliation).</summary>
    public const string TreasuryReconcileRead = "treasury.reconcile.read";

    /// <summary>Kết xuất nhật ký gọi kết nối (integration_call_log).</summary>
    public const string IntegrationLogExport = "integration.log.export";

    /// <summary>Xem kỳ báo cáo định kỳ.</summary>
    public const string PeriodicRead = "periodic_report.read";

    /// <summary>Lập số liệu kỳ.</summary>
    public const string PeriodicPrepare = "periodic_report.prepare";

    /// <summary>Chốt kỳ.</summary>
    public const string PeriodicFinalize = "periodic_report.finalize";

    /// <summary>Sửa cấu hình kỳ.</summary>
    public const string PeriodicScheduleUpdate = "periodic_report.schedule.update";

    /// <summary>Xem chất lượng dữ liệu.</summary>
    public const string DataQualityRead = "data_quality.read";

    /// <summary>Xử lý bản ghi lệch.</summary>
    public const string DataQualityResolve = "data_quality.resolve";

    /// <summary>Cấu hình ngưỡng.</summary>
    public const string DataQualityThresholdUpdate = "data_quality.threshold.update";
}

/// <summary>Yêu cầu phân trang (docs/04 mục 1.2).</summary>
/// <param name="Page">Trang, từ 1.</param>
/// <param name="PageSize">Cỡ trang, 1–100.</param>
public sealed record PageRequest(int Page, int PageSize)
{
    /// <summary>Cỡ trang mặc định.</summary>
    public const int DefaultPageSize = 20;

    /// <summary>Cỡ trang lớn nhất.</summary>
    public const int MaxPageSize = 100;

    /// <summary>Số dòng bỏ qua.</summary>
    public int Skip => (Page - 1) * PageSize;

    /// <summary>Tổng số trang.</summary>
    public int TotalPages(long totalItems) => totalItems == 0 ? 0 : (int)((totalItems + PageSize - 1) / PageSize);
}

/// <summary>Một trang kết quả.</summary>
/// <typeparam name="T">Kiểu phần tử.</typeparam>
/// <param name="Items">Phần tử.</param>
/// <param name="TotalItems">Tổng số.</param>
public sealed record PageResult<T>(IReadOnlyList<T> Items, int TotalItems);

/// <summary>
/// Kho dữ liệu nghiệp vụ của reporting-service trên PostgreSQL (schema reporting). Đọc có phạm vi dữ liệu (lớp 1 của
/// Gddd.DataScope áp ở tầng truy vấn). Mọi thay đổi cùng bản ghi kiểm toán ghi trong một lần
/// <see cref="SaveAsync"/> (một giao dịch CSDL, AC-053).
/// </summary>
public interface IReportingRepository
{
    /// <summary>Yêu cầu kết xuất theo id.</summary>
    Task<ExportRequest?> FindExportAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Yêu cầu kết xuất đã duyệt còn chờ sinh tệp, cũ nhất trước. Yêu cầu chờ duyệt không bao giờ được sinh tệp ở đây,
    /// kể cả khi ngưỡng đã đổi sau lúc tạo.
    /// </summary>
    Task<IReadOnlyList<ExportRequest>> ListGeneratableExportsAsync(int limit, CancellationToken cancellationToken);

    /// <summary>Thêm yêu cầu kết xuất.</summary>
    void AddExport(ExportRequest request);

    /// <summary>Kỳ báo cáo theo id, trong phạm vi.</summary>
    Task<PeriodicReport?> FindPeriodicReportAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Danh sách kỳ trong phạm vi, hạn nộp gần nhất trước.</summary>
    Task<PageResult<PeriodicReport>> ListPeriodicReportsAsync(PageRequest page, CancellationToken cancellationToken);

    /// <summary>Kỳ chưa chốt đã quá hạn (cho tác vụ nền).</summary>
    Task<IReadOnlyList<PeriodicReport>> ListPastDueOpenReportsAsync(DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Bản điều chỉnh chưa chốt của kỳ gốc <paramref name="originalId"/> (QT-PP9: nhiều nhất một bản đang lập).</summary>
    Task<PeriodicReport?> FindOpenAdjustmentAsync(Guid originalId, CancellationToken cancellationToken);

    /// <summary>Ghi một sự kiện nghiệp vụ vào outbox trong cùng giao dịch của lần <see cref="SaveAsync"/> kế tiếp.</summary>
    void Enqueue(string eventName, string aggregateId, EventActor actor, string? requestId, DateTimeOffset occurredAt, System.Text.Json.Nodes.JsonObject payload);

    /// <summary>Đã có kỳ gốc cho lịch, nhãn kỳ và phạm vi chưa (uq_pr_period).</summary>
    Task<bool> PeriodExistsAsync(string scheduleCode, string periodLabel, string? adminUnitCode, Guid? registryBranchId, CancellationToken cancellationToken);

    /// <summary>Thêm kỳ báo cáo.</summary>
    void AddPeriodicReport(PeriodicReport report);

    /// <summary>Lịch theo mã.</summary>
    Task<PeriodicReportSchedule?> FindScheduleAsync(string code, CancellationToken cancellationToken);

    /// <summary>Danh sách lịch.</summary>
    Task<PageResult<PeriodicReportSchedule>> ListSchedulesAsync(PageRequest page, CancellationToken cancellationToken);

    /// <summary>Lịch đang hiệu lực (cho tác vụ nền).</summary>
    Task<IReadOnlyList<PeriodicReportSchedule>> ListActiveSchedulesAsync(CancellationToken cancellationToken);

    /// <summary>Ngưỡng theo mã.</summary>
    Task<DataQualityThreshold?> FindThresholdAsync(string code, CancellationToken cancellationToken);

    /// <summary>Danh sách ngưỡng.</summary>
    Task<PageResult<DataQualityThreshold>> ListThresholdsAsync(PageRequest page, CancellationToken cancellationToken);

    /// <summary>Toàn bộ ngưỡng (để ánh xạ severity theo mã lỗi khi đọc chất lượng dữ liệu).</summary>
    Task<IReadOnlyList<DataQualityThreshold>> ListAllThresholdsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Ghi một bản ghi kiểm toán vào outbox (sự kiện audit.entry_recorded) trong cùng giao dịch với thay đổi nghiệp vụ
    /// của lần <see cref="SaveAsync"/> kế tiếp. Không có tham số nào bỏ qua được bước này (ràng buộc 6).
    /// </summary>
    Guid RecordAudit(AuditEntry entry, EventActor actor, string? requestId, DateTimeOffset occurredAt);

    /// <summary>Cam kết mọi thay đổi và bản ghi kiểm toán trong một giao dịch. Lệch version trả CONFLICT_STALE_VERSION.</summary>
    Task SaveAsync(CancellationToken cancellationToken);

    /// <summary>Đặt giá trị version gốc để so khoá lạc quan với If-Match (thực thể đã nạp).</summary>
    void ExpectVersion(object entity, int expectedVersion);
}

/// <summary>Kho tệp kết xuất (MinIO).</summary>
public interface IExportFileStorage
{
    /// <summary>Ghi tệp mới (không ghi đè).</summary>
    Task PutAsync(string key, byte[] content, string contentType, CancellationToken cancellationToken);

    /// <summary>Presigned URL tải tệp, sống <paramref name="lifetime"/>.</summary>
    Uri PresignGet(string key, TimeSpan lifetime, DateTimeOffset now, string downloadFileName);
}

/// <summary>Tệp case_list do transaction-service dựng qua CaseExportService.ExportCaseList.</summary>
/// <param name="Content">Nội dung tệp XLSX.</param>
/// <param name="FileName">Tên tệp nguồn trả về.</param>
/// <param name="ContentType">Kiểu nội dung.</param>
/// <param name="RowCount">Số dòng thực tế trong tệp.</param>
public sealed record CaseListExportFile(byte[] Content, string FileName, string ContentType, int RowCount);

/// <summary>
/// Kênh lấy số bản ghi và tệp XLSX của kết xuất case_list từ transaction-service (gRPC CaseExportService).
/// reporting-service không đọc schema transaction; quyền case.list, phạm vi dữ liệu và bộ lọc được kiểm ở nguồn.
/// </summary>
public interface ICaseListExportSource
{
    /// <summary>Gọi count_only = true: kiểm quyền, bộ lọc, phạm vi và trả số bản ghi; không sinh tệp.</summary>
    Task<int> CountAsync(Guid officerId, Guid exportRequestId, string format, string filtersJson, CancellationToken cancellationToken);

    /// <summary>Gọi count_only = false: dựng tệp XLSX (tối đa 5000 bản ghi) và trả nội dung.</summary>
    Task<CaseListExportFile> ExportAsync(Guid officerId, Guid exportRequestId, string format, string filtersJson, CancellationToken cancellationToken);
}

/// <summary>Đọc khoá cấu hình hệ thống (system_setting của transaction-service qua gRPC SettingService).</summary>
public interface ISystemSettings
{
    /// <summary>Giá trị số nguyên của các khoá; khoá không có hoặc không phải số nguyên thì vắng mặt.</summary>
    Task<IReadOnlyDictionary<string, int>> GetIntsAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken);
}

/// <summary>Khối chữ ký số trong thân yêu cầu (common.yaml Signature).</summary>
/// <param name="SignatureId">signature_id.</param>
/// <param name="CertificateSerial">certificate_serial.</param>
public sealed record SignatureBlock(string SignatureId, string CertificateSerial);

/// <summary>Kết quả kiểm chữ ký.</summary>
/// <param name="Valid">Hợp lệ.</param>
/// <param name="FailureReason">Lý do khi không hợp lệ.</param>
/// <param name="SignedAt">Thời điểm ký.</param>
public sealed record SignatureCheck(bool Valid, string? FailureReason, DateTimeOffset? SignedAt);

/// <summary>Kiểm chữ ký số cá nhân của cán bộ qua DocumentService.VerifySignature (docs/04 QT-SIG1–QT-SIG3).</summary>
public interface ISignatureVerifier
{
    /// <summary>
    /// Kiểm chữ ký trên đối tượng được ký. INVALID_ARGUMENT thành VALIDATION_FAILED; không gọi được thành
    /// INTEGRATION_UNAVAILABLE. Không có đường bỏ qua bước kiểm.
    /// </summary>
    Task<SignatureCheck> VerifyAsync(SignatureBlock signature, Guid officerId, SignedAction action, CancellationToken cancellationToken);
}

/// <summary>Phạm vi dữ liệu hiện hành của một cán bộ bất kỳ (AccessService.GetOfficerAccessContext, AC-005).</summary>
public interface IOfficerScopeDirectory
{
    /// <summary>
    /// Phạm vi hiện hành của <paramref name="officerId"/>; tài khoản không hoạt động hoặc không có thì
    /// <see cref="DataScopeContext.None"/> (không thấy dòng nào).
    /// </summary>
    Task<DataScopeContext> GetScopeAsync(Guid officerId, CancellationToken cancellationToken);
}
