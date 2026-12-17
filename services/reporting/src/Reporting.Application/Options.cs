namespace Gddd.Reporting.Application;

/// <summary>
/// Định nghĩa chỉ số của màn tổng quan và báo cáo còn <c>[CẦN CHỐT]</c> ở docs/04 mục 3.12 (mục <c>Reporting:Definitions</c>).
/// Giá trị mặc định là phương án tài liệu nêu, tham số hoá để đổi khi chốt mà không sửa mã.
/// </summary>
public sealed class ReportDefinitionsOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Reporting:Definitions";

    /// <summary>
    /// case_state không tính vào case_count. CẦN CHỐT: T4.1-CASE-COUNT-STATES (docs/04 mục 3.12: có tính hồ sơ đã thu hồi,
    /// bị từ chối, bị trả lại hay không — Văn phòng Đăng ký đất đai thành phố). Mặc định rỗng: đếm mọi hồ sơ đã gửi
    /// (submitted_at có giá trị, nên không gồm bản nháp).
    /// </summary>
    public List<string> CaseCountExcludedStates { get; } = [];

    /// <summary>
    /// case_state tính là "Chờ xác thực". CẦN CHỐT: T4.1-AWAITING-STATES (docs/04 mục 3.12). Mặc định là tập tài liệu
    /// nêu trong câu hỏi: received, verifying, pending_leader_approval (không gồm awaiting_supplement).
    /// </summary>
    public List<string> AwaitingVerificationStates { get; } = [];

    /// <summary>case_state đã kết thúc, không tính là hồ sơ đang mở (overdue_case_count).</summary>
    public List<string> ClosedStates { get; } = [];

    /// <summary>
    /// Nguồn tổng giá trị: "declared_price" (transaction_case.declared_price_vnd) hoặc "none" (trả null ở chỗ được null).
    /// CẦN CHỐT: T4.1-CASE-VALUE (docs/04 mục 3.12: giá khai hay giá trên hợp đồng đã công chứng — Văn phòng Đăng ký đất
    /// đai). Lược đồ chưa có cột giá trên hợp đồng công chứng, nên chỉ có giá khai.
    /// </summary>
    public string CaseValueSource { get; set; } = "declared_price";

    /// <summary>Mặc định khi danh sách cấu hình rỗng.</summary>
    public static IReadOnlyList<string> DefaultAwaitingStates { get; } = ["received", "verifying", "pending_leader_approval"];

    /// <summary>Trạng thái kết thúc mặc định theo máy trạng thái chương 01 mục 3.2.</summary>
    public static IReadOnlyList<string> DefaultClosedStates { get; } = ["draft", "completed", "rejected", "returned", "cancelled"];

    /// <summary>Dựng định nghĩa cho tầng truy vấn.</summary>
    public CaseDefinitions ToDefinitions() => new(
        [.. CaseCountExcludedStates],
        AwaitingVerificationStates.Count == 0 ? DefaultAwaitingStates : [.. AwaitingVerificationStates],
        ClosedStates.Count == 0 ? DefaultClosedStates : [.. ClosedStates],
        !string.Equals(CaseValueSource, "none", StringComparison.Ordinal));
}

/// <summary>Cấu hình kết xuất (mục <c>Reporting:Exports</c>).</summary>
public sealed class ExportOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Reporting:Exports";

    /// <summary>Khoá system_setting của ngưỡng phê duyệt (QT-RP3).</summary>
    public const string ApprovalSettingKey = "export_approval_records";

    /// <summary>Mặc định của export_approval_records khi transaction-service không trả khoá (docs/04 QT-RP3: 500).</summary>
    public const int DefaultApprovalThreshold = 500;

    /// <summary>
    /// Thời gian sống của tệp kết xuất (docs/03 mục 10.10: "tự hết hiệu lực"). CẦN CHỐT: T4.1-EXPORT-TTL — tài liệu không
    /// nêu thời hạn; giá trị đặt ở appsettings.json của bản triển khai.
    /// </summary>
    public TimeSpan FileLifetime { get; set; } = TimeSpan.FromDays(1);

    /// <summary>Thời gian sống của presigned URL (như QT-C11 của giấy tờ: 5 phút).</summary>
    public TimeSpan DownloadUrlLifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Số dòng tối đa một tệp (chặn truy vấn không giới hạn).</summary>
    public int MaxRows { get; set; } = 100_000;
}

/// <summary>Cấu hình giá đã công bố (mục <c>Reporting:MarketPrices</c>).</summary>
public sealed class MarketPriceOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Reporting:MarketPrices";

    /// <summary>
    /// Số giao dịch tối thiểu trong phạm vi lọc để công bố mức giá. CẦN CHỐT: T4.1-PRICE-MIN-COUNT (MarketPriceSummary ở
    /// contracts/openapi/reporting-service.openapi.yaml — bộ phận an toàn thông tin cùng phòng giá đất). Mặc định 1 là
    /// không ẩn thêm; dưới ngưỡng thì ba mức giá và trung vị tháng trả null, danh sách giao dịch rỗng.
    /// </summary>
    public int MinTransactionCount { get; set; } = 1;
}

/// <summary>
/// Tên hiển thị địa bàn trước sắp xếp theo legacy_province_code (mục <c>Gddd:LegacyProvinceNames</c>), như pricing-service.
/// Lược đồ chưa có cột tên. CẦN CHỐT: CC-99.
/// </summary>
public sealed class LegacyProvinceNameOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Gddd:LegacyProvinceNames";

    /// <summary>Ánh xạ mã sang tên.</summary>
    public Dictionary<string, string> Names { get; } = new(StringComparer.Ordinal);

    /// <summary>Tên ứng với mã; null khi không có cấu hình.</summary>
    public string? Find(string? code) =>
        code is not null && Names.TryGetValue(code, out var name) && !string.IsNullOrWhiteSpace(name) ? name : null;
}
