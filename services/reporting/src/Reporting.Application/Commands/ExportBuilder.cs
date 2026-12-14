using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.DataScope;
using Gddd.Errors;
using Gddd.Reporting.Application.Files;
using Gddd.Reporting.Application.Queries;
using Gddd.Reporting.Domain;
using Gddd.Time;

namespace Gddd.Reporting.Application.Commands;

/// <summary>Bộ lọc đã kiểm của một yêu cầu kết xuất tổng hợp (khoá của filters).</summary>
/// <param name="Period">period_from, period_to, case_type.</param>
/// <param name="Grouping">group_by (case_by_admin_unit).</param>
/// <param name="LegacyProvinceCode">legacy_province_code.</param>
/// <param name="RegistryBranchId">registry_branch_id.</param>
public sealed record ExportFilters(ReportPeriodQuery Period, AreaGrouping Grouping, string? LegacyProvinceCode, Guid? RegistryBranchId)
{
    /// <summary>Khoá filters nhận được: tham số truy vấn của báo cáo nguồn (docs/04 mục 3.12).</summary>
    public static IReadOnlySet<string> AllowedKeys { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "period_from", "period_to", "case_type", "group_by", "legacy_province_code", "registry_branch_id",
    };

    /// <summary>Đọc và kiểm filters. Khoá lạ: 400 VALIDATION_UNKNOWN_FILTER.</summary>
    public static ExportFilters Parse(JsonObject? filters)
    {
        filters ??= [];
        foreach (var (key, _) in filters)
        {
            if (!AllowedKeys.Contains(key))
            {
                throw new GdddException(ErrorCodes.ValidationUnknownFilter, details: [new ErrorDetail("filters." + key, "unknown_filter")]);
            }
        }

        var period = ReportPeriodQuery.Create(
            DateValue(filters, "period_from"),
            DateValue(filters, "period_to"),
            CaseTypes(filters),
            fromName: "filters.period_from",
            toName: "filters.period_to");
        var grouping = String(filters, "group_by") switch
        {
            null or "admin_unit" => AreaGrouping.AdminUnit,
            "registry_branch" => AreaGrouping.RegistryBranch,
            "legacy_province" => AreaGrouping.LegacyProvince,
            _ => throw Invalid("filters.group_by"),
        };
        Guid? branch = String(filters, "registry_branch_id") is { } b
            ? (Guid.TryParse(b, out var id) ? id : throw Invalid("filters.registry_branch_id"))
            : null;
        return new ExportFilters(period, grouping, String(filters, "legacy_province_code"), branch);
    }

    private static DateOnly? DateValue(JsonObject filters, string key) =>
        String(filters, key) is { } text
            ? (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : throw Invalid("filters." + key))
            : null;

    private static List<string> CaseTypes(JsonObject filters)
    {
        if (filters["case_type"] is null)
        {
            return [];
        }

        if (filters["case_type"] is not JsonArray array)
        {
            throw Invalid("filters.case_type");
        }

        return [.. array.Select(n => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : throw Invalid("filters.case_type"))];
    }

    private static string? String(JsonObject filters, string key) => filters[key] switch
    {
        null => null,
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        _ => throw Invalid("filters." + key),
    };

    private static GdddException Invalid(string field) => new(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, "invalid_value")]);
}

/// <summary>
/// Dựng bảng dữ liệu của kết xuất tổng hợp từ kho báo cáo, trong phạm vi dữ liệu của người yêu cầu (ràng buộc 10).
/// Tiêu đề cột là chuỗi hiển thị tiếng Việt.
/// </summary>
public sealed class ExportBuilder(IReportStore store, ReportDefinitionsOptions definitions)
{
    /// <summary>Bảng dữ liệu của <paramref name="reportCode"/>.</summary>
    public async Task<TabularData> BuildAsync(DataScopeContext scope, string reportCode, ExportFilters filters, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filters);
        var defs = definitions.ToDefinitions();
        var range = TimeRange.FromDates(filters.Period.From, filters.Period.To, VietnamTime.Zone);
        var caseFilter = new CaseFilter(range, filters.Period.CaseTypes, filters.LegacyProvinceCode, filters.RegistryBranchId);
        switch (reportCode)
        {
            case ReportCodes.CaseVolume:
                {
                    var table = new TabularData(["Tháng", "Số hồ sơ", "Tổng giá trị (đồng)"]);
                    foreach (var m in await store.CasesByMonthAsync(scope, caseFilter, defs, cancellationToken))
                    {
                        table.Add([m.Month, N(m.Totals.CaseCount), N(m.Totals.TotalValueVnd)]);
                    }

                    return table;
                }

            case ReportCodes.CaseByAdminUnit:
                {
                    var (prevFrom, prevTo) = TimeRange.Previous(filters.Period.From, filters.Period.To);
                    var rows = await store.CasesByAreaAsync(scope, filters.Grouping, caseFilter, TimeRange.FromDates(prevFrom, prevTo, VietnamTime.Zone), defs, cancellationToken);
                    var table = new TabularData(["Mã địa bàn", "Tên địa bàn", "Số hồ sơ", "Tổng giá trị (đồng)", "Số hồ sơ kỳ trước", "Tổng giá trị kỳ trước (đồng)"]);
                    foreach (var r in rows.OrderByDescending(r => r.Current.CaseCount).ThenBy(r => r.Key, StringComparer.Ordinal))
                    {
                        table.Add([r.Key, r.AdminUnitName, N(r.Current.CaseCount), N(r.Current.TotalValueVnd), N(r.Previous.CaseCount), N(r.Previous.TotalValueVnd)]);
                    }

                    return table;
                }

            case ReportCodes.CaseByType:
                {
                    var table = new TabularData(["Loại giao dịch", "Số hồ sơ", "Tổng giá trị (đồng)", "Đã hoàn tất", "Bị từ chối", "Bị trả lại"]);
                    foreach (var r in await store.CasesByTypeAsync(scope, caseFilter, defs, cancellationToken))
                    {
                        table.Add([r.CaseType, N(r.Totals.CaseCount), N(r.Totals.TotalValueVnd), N(r.CompletedCount), N(r.RejectedCount), N(r.ReturnedCount)]);
                    }

                    return table;
                }

            case ReportCodes.Article55PassRate:
                {
                    var table = new TabularData(["Điều kiện", "Đạt", "Không đạt", "Chưa kiểm", "Kiểm thủ công", "Hồ sơ bị từ chối"]);
                    foreach (var r in await store.Article55Async(scope, caseFilter, cancellationToken))
                    {
                        table.Add([r.ConditionCode, N(r.PassCount), N(r.FailCount), N(r.PendingCount), N(r.ManualCheckCount), N(r.RejectedCaseCount)]);
                    }

                    return table;
                }

            case ReportCodes.RevenueByFeeType:
                {
                    var table = new TabularData(["Khoản thu", "Tháng", "Số tiền (đồng)", "Số khoản"]);
                    foreach (var r in await store.RevenueAsync(scope, range, cancellationToken))
                    {
                        table.Add([r.FeeType, r.Month, N(r.AmountVnd), N(r.ItemCount)]);
                    }

                    return table;
                }

            case ReportCodes.EscrowBalance:
                {
                    var table = new TabularData(["Trạng thái", "Số khoản cọc", "Số tiền (đồng)"]);
                    foreach (var r in await store.EscrowAsync(scope, range, cancellationToken))
                    {
                        table.Add([r.Status, N(r.DepositCount), N(r.AmountVnd)]);
                    }

                    return table;
                }

            default:
                throw new GdddException(ErrorCodes.IntegrationNotConnected, "Báo cáo này cần dữ liệu chi tiết của service khác; kênh lấy dữ liệu chưa có.");
        }
    }

    private static string? N(long? value) => value?.ToString(CultureInfo.InvariantCulture);
}
