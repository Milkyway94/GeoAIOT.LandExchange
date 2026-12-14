namespace Gddd.Reporting.Domain;

/// <summary>
/// Mã báo cáo của kết xuất: đúng tập giá trị của <c>chk_export_report_code</c> (reporting V001, V003, V004).
/// Không thêm mã mới ở đây; mã mới phải vào migration của <c>db/reporting</c> trước.
/// </summary>
public static class ReportCodes
{
    /// <summary>case_volume — /admin/reports/case-volume.</summary>
    public const string CaseVolume = "case_volume";

    /// <summary>case_by_admin_unit — /admin/reports/by-admin-unit.</summary>
    public const string CaseByAdminUnit = "case_by_admin_unit";

    /// <summary>case_by_type — /admin/reports/by-case-type.</summary>
    public const string CaseByType = "case_by_type";

    /// <summary>article55_pass_rate — /admin/reports/article55-pass-rate.</summary>
    public const string Article55PassRate = "article55_pass_rate";

    /// <summary>revenue_by_fee_type — /admin/reports/revenue.</summary>
    public const string RevenueByFeeType = "revenue_by_fee_type";

    /// <summary>escrow_balance — số dư đặt cọc (fact_escrow).</summary>
    public const string EscrowBalance = "escrow_balance";

    /// <summary>audit_trail — nhật ký kiểm toán (POST /admin/audit-logs/export, CC-180).</summary>
    public const string AuditTrail = "audit_trail";

    /// <summary>case_list — danh sách hồ sơ của A-02, có dữ liệu cá nhân.</summary>
    public const string CaseList = "case_list";

    /// <summary>integration_call_log — nhật ký gọi kết nối (QT-IL7), không có dữ liệu cá nhân.</summary>
    public const string IntegrationCallLog = "integration_call_log";

    /// <summary>treasury_reconciliation — bảng đối soát Kho bạc (A-07), có dữ liệu cá nhân đã che.</summary>
    public const string TreasuryReconciliation = "treasury_reconciliation";

    /// <summary>Mọi mã hợp lệ theo CSDL.</summary>
    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        CaseVolume, CaseByAdminUnit, CaseByType, Article55PassRate, RevenueByFeeType, EscrowBalance,
        AuditTrail, CaseList, IntegrationCallLog, TreasuryReconciliation,
    };

    /// <summary>
    /// Mã tổng hợp, sinh được từ kho báo cáo ClickHouse (QT-RP1). Không có trường nhận dạng hồ sơ hay chủ sử dụng.
    /// </summary>
    public static IReadOnlySet<string> Aggregated { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        CaseVolume, CaseByAdminUnit, CaseByType, Article55PassRate, RevenueByFeeType, EscrowBalance,
    };

    /// <summary>
    /// Mã cần dữ liệu chi tiết của service khác (nhật ký kiểm toán của blockchain-service, danh sách hồ sơ và đối soát
    /// của transaction-service, nhật ký gọi kết nối của integration-gateway). reporting-service không đọc schema của
    /// service khác (ADR-001 hệ quả 1) và hợp đồng chưa có kênh lấy các dữ liệu này (CC-180 với audit_trail): yêu cầu
    /// với mã này trả INTEGRATION_NOT_CONNECTED, không sinh tệp rỗng.
    /// </summary>
    public static IReadOnlySet<string> RequiresSourceService { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        AuditTrail, CaseList, IntegrationCallLog, TreasuryReconciliation,
    };

    /// <summary>Kết xuất có dữ liệu cá nhân (docs/04 mục 3.12, reporting V003, V004).</summary>
    public static bool IncludesPersonalData(string reportCode) =>
        reportCode is CaseList or TreasuryReconciliation or AuditTrail;
}

/// <summary>Định dạng tệp kết xuất: đúng tập của <c>chk_export_format</c>.</summary>
public static class ExportFormats
{
    /// <summary>xlsx</summary>
    public const string Xlsx = "xlsx";

    /// <summary>pdf</summary>
    public const string Pdf = "pdf";

    /// <summary>csv</summary>
    public const string Csv = "csv";

    /// <summary>Mọi định dạng hợp lệ theo CSDL.</summary>
    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal) { Xlsx, Pdf, Csv };

    /// <summary>
    /// Định dạng service sinh được. CẦN CHỐT: T4.1-PDF-LIB — thư viện dựng PDF có tiếng Việt (giấy phép, phông chữ
    /// nhúng) chưa chọn; tới khi chốt, yêu cầu pdf trả VALIDATION_FAILED, không sinh tệp giả.
    /// </summary>
    public static IReadOnlySet<string> Supported { get; } = new HashSet<string>(StringComparer.Ordinal) { Xlsx, Csv };
}
