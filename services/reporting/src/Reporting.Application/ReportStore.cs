using Gddd.DataScope;

namespace Gddd.Reporting.Application;

/// <summary>Khoảng thời gian của báo cáo, đổi từ ngày theo giờ Việt Nam sang mốc UTC [From, ToExclusive).</summary>
/// <param name="From">Mốc đầu (00:00 giờ Việt Nam của ngày đầu kỳ).</param>
/// <param name="ToExclusive">Mốc cuối không tính (00:00 giờ Việt Nam của ngày sau ngày cuối kỳ).</param>
public sealed record TimeRange(DateTimeOffset From, DateTimeOffset ToExclusive)
{
    /// <summary>Dựng từ cặp ngày (tính cả hai đầu) theo múi giờ <paramref name="zone"/>.</summary>
    public static TimeRange FromDates(DateOnly from, DateOnly to, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return new TimeRange(StartOf(from, zone), StartOf(to.AddDays(1), zone));
    }

    /// <summary>Kỳ liền trước cùng số ngày (AdminDashboard.previous_*).</summary>
    public static (DateOnly From, DateOnly To) Previous(DateOnly from, DateOnly to)
    {
        var days = to.DayNumber - from.DayNumber + 1;
        return (from.AddDays(-days), from.AddDays(-1));
    }

    private static DateTimeOffset StartOf(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }
}

/// <summary>Cách nhóm của /admin/reports/by-admin-unit.</summary>
public enum AreaGrouping
{
    /// <summary>admin_unit — theo phường, xã.</summary>
    AdminUnit,

    /// <summary>registry_branch — theo chi nhánh Văn phòng Đăng ký đất đai.</summary>
    RegistryBranch,

    /// <summary>legacy_province — theo địa bàn trước sắp xếp.</summary>
    LegacyProvince,
}

/// <summary>Bộ lọc chung của báo cáo theo hồ sơ.</summary>
/// <param name="Range">Khoảng thời gian theo submitted_at.</param>
/// <param name="CaseTypes">Loại giao dịch; rỗng là mọi loại.</param>
/// <param name="LegacyProvinceCode">Địa bàn trước sắp xếp.</param>
/// <param name="RegistryBranchId">Chi nhánh.</param>
/// <param name="AdminUnitCode">Một phường, xã.</param>
public sealed record CaseFilter(
    TimeRange Range,
    IReadOnlyList<string> CaseTypes,
    string? LegacyProvinceCode = null,
    Guid? RegistryBranchId = null,
    string? AdminUnitCode = null);

/// <summary>Định nghĩa chỉ số còn chờ chốt, truyền xuống tầng truy vấn (xem <see cref="ReportDefinitionsOptions"/>).</summary>
/// <param name="CaseCountExcludedStates">case_state không tính vào số hồ sơ.</param>
/// <param name="AwaitingVerificationStates">case_state tính là "chờ xác thực".</param>
/// <param name="OpenStatesExcluded">case_state coi là đã kết thúc (không tính hồ sơ đang mở).</param>
/// <param name="CaseValueEnabled">Có tính tổng giá trị theo giá khai (declared_price_vnd).</param>
public sealed record CaseDefinitions(
    IReadOnlyList<string> CaseCountExcludedStates,
    IReadOnlyList<string> AwaitingVerificationStates,
    IReadOnlyList<string> OpenStatesExcluded,
    bool CaseValueEnabled);

/// <summary>Tổng số hồ sơ, giá trị của một kỳ.</summary>
/// <param name="CaseCount">Số hồ sơ.</param>
/// <param name="TotalValueVnd">Tổng giá trị (đồng); null khi chưa bật định nghĩa giá trị.</param>
public sealed record CaseTotals(long CaseCount, long? TotalValueVnd);

/// <summary>Một dòng theo địa bàn.</summary>
/// <param name="Key">Mã nhóm: mã phường xã, id chi nhánh hoặc mã địa bàn cũ.</param>
/// <param name="AdminUnitName">Tên phường, xã (nhóm admin_unit).</param>
/// <param name="AdminUnitLevel">Cấp (ward, commune).</param>
/// <param name="LegacyProvinceCode">Mã địa bàn cũ.</param>
/// <param name="RegistryBranchId">Chi nhánh phụ trách.</param>
/// <param name="WardCount">Số phường (nhóm chi nhánh, địa bàn cũ).</param>
/// <param name="CommuneCount">Số xã (nhóm chi nhánh, địa bàn cũ).</param>
/// <param name="Current">Kỳ này.</param>
/// <param name="Previous">Kỳ trước.</param>
public sealed record AreaRow(
    string Key,
    string? AdminUnitName,
    string? AdminUnitLevel,
    string? LegacyProvinceCode,
    Guid? RegistryBranchId,
    int? WardCount,
    int? CommuneCount,
    CaseTotals Current,
    CaseTotals Previous);

/// <summary>Một tháng của chuỗi xu hướng.</summary>
/// <param name="Month">yyyy-MM.</param>
/// <param name="Totals">Số hồ sơ, giá trị.</param>
public sealed record MonthTotals(string Month, CaseTotals Totals);

/// <summary>Theo loại giao dịch.</summary>
/// <param name="CaseType">case_type.</param>
/// <param name="Totals">Số hồ sơ, giá trị.</param>
/// <param name="CompletedCount">Số hồ sơ đã hoàn tất.</param>
/// <param name="RejectedCount">Số hồ sơ bị từ chối.</param>
/// <param name="ReturnedCount">Số hồ sơ bị trả lại (khác từ chối).</param>
public sealed record CaseTypeTotals(string CaseType, CaseTotals Totals, long CompletedCount, long RejectedCount, long ReturnedCount);

/// <summary>Kết quả kiểm một điều kiện Điều 55 (kết quả chính thức cuối cùng của mỗi hồ sơ).</summary>
/// <param name="ConditionCode">verification_condition_code.</param>
/// <param name="PassCount">pass.</param>
/// <param name="FailCount">fail.</param>
/// <param name="PendingCount">pending.</param>
/// <param name="ManualCheckCount">manual_check.</param>
/// <param name="RejectedCaseCount">Số hồ sơ bị từ chối có điều kiện này không đạt.</param>
public sealed record ConditionTotals(string ConditionCode, long PassCount, long FailCount, long PendingCount, long ManualCheckCount, long RejectedCaseCount);

/// <summary>Theo bước của hồ sơ.</summary>
/// <param name="StepNo">step_no 1–8.</param>
/// <param name="CaseCount">Số hồ sơ đang ở bước.</param>
/// <param name="BreachedCount">Số hồ sơ quá hạn bước.</param>
public sealed record StepTotals(int StepNo, long CaseCount, long BreachedCount);

/// <summary>Thu theo khoản, theo tháng.</summary>
/// <param name="FeeType">fee_type.</param>
/// <param name="Month">yyyy-MM.</param>
/// <param name="AmountVnd">Số tiền (đồng).</param>
/// <param name="ItemCount">Số khoản.</param>
public sealed record RevenueRow(string FeeType, string Month, long AmountVnd, long ItemCount);

/// <summary>Tiền đặt cọc theo trạng thái.</summary>
/// <param name="Status">escrow_status.</param>
/// <param name="DepositCount">Số khoản cọc.</param>
/// <param name="AmountVnd">Số tiền (đồng).</param>
public sealed record EscrowRow(string Status, long DepositCount, long AmountVnd);

/// <summary>Số thửa số hoá theo một phường, xã.</summary>
/// <param name="AdminUnitCode">Mã phường, xã.</param>
/// <param name="Name">Tên.</param>
/// <param name="Level">ward, commune.</param>
/// <param name="LegacyProvinceCode">Địa bàn cũ.</param>
/// <param name="RegistryBranchId">Chi nhánh phụ trách.</param>
/// <param name="DigitizedParcelCount">Số thửa is_digitized = true.</param>
public sealed record DigitizationUnit(string AdminUnitCode, string Name, string Level, string? LegacyProvinceCode, Guid? RegistryBranchId, long DigitizedParcelCount);

/// <summary>Thống kê giá giao dịch đã công bố.</summary>
/// <param name="TransactionCount">Số giao dịch.</param>
/// <param name="Min">Đơn giá thấp nhất (đồng/m²).</param>
/// <param name="Median">Trung vị.</param>
/// <param name="Max">Cao nhất.</param>
public sealed record PriceStats(long TransactionCount, long? Min, long? Median, long? Max);

/// <summary>Một giao dịch đã công bố giá: chỉ địa bàn, loại đất, diện tích, đơn giá, tháng (docs/03 mục 14.3).</summary>
/// <param name="CompletedMonth">yyyy-MM.</param>
/// <param name="AdminUnitCode">Phường, xã.</param>
/// <param name="LandTypeCode">Loại đất.</param>
/// <param name="LandTypeName">Tên loại đất.</param>
/// <param name="AreaM2">Diện tích hai chữ số thập phân.</param>
/// <param name="PricePerM2Vnd">Đơn giá.</param>
public sealed record PublishedPrice(string CompletedMonth, string AdminUnitCode, string LandTypeCode, string? LandTypeName, decimal AreaM2, long PricePerM2Vnd);

/// <summary>Tên phường, xã và loại đất trong kho báo cáo.</summary>
/// <param name="Code">Mã.</param>
/// <param name="Name">Tên.</param>
/// <param name="Level">Cấp (với phường, xã).</param>
/// <param name="LegacyProvinceCode">Địa bàn cũ (với phường, xã).</param>
public sealed record DimensionRef(string Code, string Name, string? Level, string? LegacyProvinceCode);

/// <summary>Bộ lọc danh sách bản ghi lệch (docs/04 mục 3.23; rỗng là mọi giá trị).</summary>
/// <param name="IssueCodes">Mã lỗi đồng bộ cần lấy (đã gồm lọc severity nếu có); rỗng là mọi mã.</param>
/// <param name="AdminUnitCode">Mã phường, xã; null là mọi địa bàn trong phạm vi.</param>
/// <param name="Status">Trạng thái sync_error_status; null là mọi trạng thái.</param>
public sealed record DataQualityIssueFilter(IReadOnlyList<string> IssueCodes, string? AdminUnitCode, string? Status);

/// <summary>Một dòng fact_sync_error đã đọc từ kho báo cáo.</summary>
/// <param name="Id">sync_error_queue.id.</param>
/// <param name="IssueCode">error_code.</param>
/// <param name="AdminUnitCode">admin_unit_code; null khi chưa gắn địa bàn.</param>
/// <param name="ParcelCode">Mã thửa lấy từ shared.land_parcel; null khi không tra được.</param>
/// <param name="Status">sync_error_status.</param>
/// <param name="OccurrenceCount">Số lần gặp.</param>
/// <param name="DetectedAt">first_seen_at.</param>
/// <param name="LastSeenAt">last_seen_at.</param>
/// <param name="LockedParcel">locked_parcel (đang khoá giao dịch thửa).</param>
public sealed record DataQualityIssueRow(
    Guid Id, string IssueCode, string? AdminUnitCode, string? ParcelCode, string Status, int OccurrenceCount,
    DateTimeOffset DetectedAt, DateTimeOffset LastSeenAt, bool LockedParcel);

/// <summary>Đếm bản ghi lệch còn mở theo mã lỗi.</summary>
/// <param name="IssueCode">error_code.</param>
/// <param name="OpenCount">Số bản ghi status open/investigating.</param>
/// <param name="BlockingCount">Số bản ghi còn mở đang khoá giao dịch thửa.</param>
public sealed record DataQualityCodeCount(string IssueCode, long OpenCount, long BlockingCount);

/// <summary>Tổng hợp chất lượng dữ liệu trong phạm vi.</summary>
/// <param name="OpenIssueCount">Tổng bản ghi lệch còn mở.</param>
/// <param name="BlockingIssueCount">Tổng bản ghi còn mở đang khoá giao dịch thửa.</param>
/// <param name="ByIssueCode">Đếm theo mã lỗi (chỉ mã có dòng).</param>
/// <param name="Trend">Số bản ghi phát hiện theo tháng yyyy-MM (giờ Việt Nam).</param>
public sealed record DataQualitySummaryTotals(
    long OpenIssueCount, long BlockingIssueCount, IReadOnlyList<DataQualityCodeCount> ByIssueCode, IReadOnlyList<(string Month, long DetectedCount)> Trend);

/// <summary>
/// Truy vấn kho báo cáo ClickHouse (QT-RP1). Mọi phương thức nhận <see cref="DataScopeContext"/> và lọc phạm vi dữ liệu
/// ngay trong câu truy vấn (ràng buộc 10): ngữ cảnh không phải cán bộ, tiến trình nền thì không trả dòng nào; cán bộ
/// không toàn thành phố chỉ thấy phường, xã trong <see cref="DataScopeContext.AdminUnitCodes"/>. Phương thức công khai
/// (giá đã công bố, số hoá) không nhận phạm vi vì chỉ trả số tổng hợp không có trường nhận dạng.
/// </summary>
public interface IReportStore
{
    /// <summary>Mốc tổng hợp của lần ETL gần nhất (QT-RP2); null khi kho chưa có lần nạp nào.</summary>
    Task<DateTimeOffset?> AggregatedAtAsync(CancellationToken cancellationToken);

    /// <summary>Số hồ sơ và tổng giá trị theo submitted_at.</summary>
    Task<CaseTotals> CaseTotalsAsync(DataScopeContext scope, CaseFilter filter, CaseDefinitions definitions, CancellationToken cancellationToken);

    /// <summary>Số hồ sơ đang mở ở các trạng thái chờ xác thực.</summary>
    Task<long> AwaitingVerificationAsync(DataScopeContext scope, CaseDefinitions definitions, CancellationToken cancellationToken);

    /// <summary>Số hồ sơ đang mở đã vượt thời hạn bước hiện tại (sla_breached).</summary>
    Task<long> OverdueOpenCasesAsync(DataScopeContext scope, CaseDefinitions definitions, CancellationToken cancellationToken);

    /// <summary>Theo địa bàn, kỳ này và kỳ trước.</summary>
    Task<IReadOnlyList<AreaRow>> CasesByAreaAsync(DataScopeContext scope, AreaGrouping grouping, CaseFilter current, TimeRange previous, CaseDefinitions definitions, CancellationToken cancellationToken);

    /// <summary>Theo tháng trong khoảng.</summary>
    Task<IReadOnlyList<MonthTotals>> CasesByMonthAsync(DataScopeContext scope, CaseFilter filter, CaseDefinitions definitions, CancellationToken cancellationToken);

    /// <summary>Theo loại giao dịch.</summary>
    Task<IReadOnlyList<CaseTypeTotals>> CasesByTypeAsync(DataScopeContext scope, CaseFilter filter, CaseDefinitions definitions, CancellationToken cancellationToken);

    /// <summary>Kết quả bốn điều kiện Điều 55 (kết quả chính thức, không sơ bộ).</summary>
    Task<IReadOnlyList<ConditionTotals>> Article55Async(DataScopeContext scope, CaseFilter filter, CancellationToken cancellationToken);

    /// <summary>Theo bước hiện tại của hồ sơ.</summary>
    Task<IReadOnlyList<StepTotals>> StepsAsync(DataScopeContext scope, CaseFilter filter, CancellationToken cancellationToken);

    /// <summary>Thu ngân sách đã nộp theo khoản và tháng (paid_at trong khoảng).</summary>
    Task<IReadOnlyList<RevenueRow>> RevenueAsync(DataScopeContext scope, TimeRange range, CancellationToken cancellationToken);

    /// <summary>Tiền đặt cọc theo trạng thái (deposited_at trong khoảng).</summary>
    Task<IReadOnlyList<EscrowRow>> EscrowAsync(DataScopeContext scope, TimeRange range, CancellationToken cancellationToken);

    /// <summary>Số thửa đã số hoá trong phạm vi.</summary>
    Task<long> DigitizedParcelsAsync(DataScopeContext scope, CancellationToken cancellationToken);

    /// <summary>Số thửa đã số hoá theo mọi phường, xã đang hiệu lực (vùng công khai).</summary>
    Task<IReadOnlyList<DigitizationUnit>> DigitizationByUnitAsync(CancellationToken cancellationToken);

    /// <summary>Phường, xã và loại đất theo mã (để dựng AdminUnitRef, LandTypeRef).</summary>
    Task<IReadOnlyList<DimensionRef>> AdminUnitsAsync(IReadOnlyCollection<string> codes, CancellationToken cancellationToken);

    /// <summary>Loại đất theo mã.</summary>
    Task<DimensionRef?> LandTypeAsync(string code, CancellationToken cancellationToken);

    /// <summary>Thống kê giá đã công bố (vùng công khai).</summary>
    Task<PriceStats> PublishedPriceStatsAsync(string? adminUnitCode, string? landTypeCode, TimeRange range, CancellationToken cancellationToken);

    /// <summary>Trung vị theo tháng.</summary>
    Task<IReadOnlyList<(string Month, long? Median)>> PublishedPriceMonthlyAsync(string? adminUnitCode, string? landTypeCode, TimeRange range, CancellationToken cancellationToken);

    /// <summary>Giao dịch đã công bố, mới nhất trước.</summary>
    Task<IReadOnlyList<PublishedPrice>> PublishedPricesAsync(string? adminUnitCode, string? landTypeCode, TimeRange range, int limit, CancellationToken cancellationToken);

    /// <summary>Danh sách bản ghi lệch trong phạm vi, mới phát hiện trước.</summary>
    Task<PageResult<DataQualityIssueRow>> ListDataQualityIssuesAsync(
        DataScopeContext scope, DataQualityIssueFilter filter, PageRequest page, CancellationToken cancellationToken);

    /// <summary>Một bản ghi lệch trong phạm vi; null khi không có hoặc ngoài phạm vi.</summary>
    Task<DataQualityIssueRow?> FindDataQualityIssueAsync(DataScopeContext scope, Guid id, CancellationToken cancellationToken);

    /// <summary>Tổng hợp bản ghi lệch còn mở và xu hướng theo tháng trong phạm vi.</summary>
    Task<DataQualitySummaryTotals> DataQualitySummaryAsync(DataScopeContext scope, CancellationToken cancellationToken);
}
