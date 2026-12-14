using System.Globalization;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Reporting.Application.Files;
using Gddd.Time;

namespace Gddd.Reporting.Application.Queries;

/// <summary>
/// Báo cáo vùng công khai (không đăng nhập): giá giao dịch đã công bố (fact_published_price) và phạm vi số hoá. Chỉ số
/// liệu tổng hợp theo địa bàn; không có mã hồ sơ, mã thửa, địa chỉ hay khoá người (docs/03 mục 14.3). Không ghi nhật ký
/// kiểm toán và không chạm PostgreSQL.
/// </summary>
public sealed class PublicReportQueries(IReportStore store, MarketPriceOptions priceOptions, LegacyProvinceNameOptions legacyNames)
{
    /// <summary>Số giao dịch gần nhất tối đa (recent_limit).</summary>
    public const int MaxRecentLimit = 50;

    /// <summary>Số dòng tối đa của tệp dữ liệu mở.</summary>
    public const int MaxExportRows = 100_000;

    /// <summary>GET /market-prices (MarketPriceSummary).</summary>
    public async Task<JsonObject> MarketPricesAsync(string? adminUnitCode, string? landTypeCode, DateOnly? from, DateOnly? to, int recentLimit, CancellationToken cancellationToken)
    {
        if (recentLimit is < 0 or > MaxRecentLimit)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("recent_limit", "out_of_range")]);
        }

        var query = AdminReportPeriod(from, to);
        var aggregatedAt = await store.AggregatedAtAsync(cancellationToken)
            ?? throw new GdddException(ErrorCodes.IntegrationUnavailable, "Kho báo cáo chưa có lần tổng hợp nào.");
        var range = TimeRange.FromDates(query.From, query.To, VietnamTime.Zone);
        var stats = await store.PublishedPriceStatsAsync(adminUnitCode, landTypeCode, range, cancellationToken);
        var enough = stats.TransactionCount > 0 && stats.TransactionCount >= priceOptions.MinTransactionCount;

        var monthly = new JsonArray();
        var recent = new JsonArray();
        if (enough)
        {
            foreach (var (month, median) in await store.PublishedPriceMonthlyAsync(adminUnitCode, landTypeCode, range, cancellationToken))
            {
                monthly.Add((JsonNode)new JsonObject { ["month"] = month, ["median_price_per_m2_vnd"] = median });
            }

            if (recentLimit > 0)
            {
                foreach (var p in await store.PublishedPricesAsync(adminUnitCode, landTypeCode, range, recentLimit, cancellationToken))
                {
                    recent.Add((JsonNode)new JsonObject
                    {
                        ["completed_month"] = p.CompletedMonth,
                        ["land_type"] = LandTypeRef(p.LandTypeCode, p.LandTypeName),
                        ["area_m2"] = decimal.Round(p.AreaM2, 2),
                        ["price_per_m2_vnd"] = p.PricePerM2Vnd,
                    });
                }
            }
        }

        var data = new JsonObject
        {
            ["admin_unit"] = adminUnitCode is null ? null : Json.AdminUnitRef(adminUnitCode, First(await store.AdminUnitsAsync([adminUnitCode], cancellationToken)), legacyNames),
            ["land_type"] = landTypeCode is null ? null : LandTypeRef(landTypeCode, (await store.LandTypeAsync(landTypeCode, cancellationToken))?.Name),
            ["transaction_count"] = stats.TransactionCount,
            ["min_price_per_m2_vnd"] = enough ? stats.Min : null,
            ["median_price_per_m2_vnd"] = enough ? stats.Median : null,
            ["max_price_per_m2_vnd"] = enough ? stats.Max : null,
            ["monthly_medians"] = monthly,
            ["recent_transactions"] = recent,
        };
        return Json.Envelope(data, Json.ReportMeta(aggregatedAt, query.From, query.To, false));
    }

    /// <summary>
    /// GET /market-prices/export: tệp CSV dữ liệu mở (UTF-8 có BOM). Cùng cột với recent_transactions cộng mã phường xã;
    /// không có cột nhận dạng nào. Dưới ngưỡng số giao dịch tối thiểu thì tệp chỉ có dòng tiêu đề.
    /// </summary>
    public async Task<byte[]> MarketPricesCsvAsync(string? adminUnitCode, string? landTypeCode, DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        var query = AdminReportPeriod(from, to);
        var range = TimeRange.FromDates(query.From, query.To, VietnamTime.Zone);
        var stats = await store.PublishedPriceStatsAsync(adminUnitCode, landTypeCode, range, cancellationToken);
        var table = new TabularData(["completed_month", "admin_unit_code", "land_type_code", "land_type_name", "area_m2", "price_per_m2_vnd"]);
        if (stats.TransactionCount > 0 && stats.TransactionCount >= priceOptions.MinTransactionCount)
        {
            foreach (var p in await store.PublishedPricesAsync(adminUnitCode, landTypeCode, range, MaxExportRows, cancellationToken))
            {
                table.Add([p.CompletedMonth, p.AdminUnitCode, p.LandTypeCode, p.LandTypeName, p.AreaM2.ToString("0.00", CultureInfo.InvariantCulture), p.PricePerM2Vnd.ToString(CultureInfo.InvariantCulture)]);
            }
        }

        return CsvWriter.Write(table);
    }

    /// <summary>GET /digitization-coverage (DigitizationCoverage). Mẫu số CẦN CHỐT (D-07, CC-39): tổng số thửa và tỷ lệ null.</summary>
    public async Task<JsonObject> DigitizationCoverageAsync(CancellationToken cancellationToken)
    {
        var aggregatedAt = await store.AggregatedAtAsync(cancellationToken)
            ?? throw new GdddException(ErrorCodes.IntegrationUnavailable, "Kho báo cáo chưa có lần tổng hợp nào.");
        var units = await store.DigitizationByUnitAsync(cancellationToken);

        var totals = AdminReportQueries.Digitization(units.Sum(u => u.DigitizedParcelCount));
        totals["admin_unit_count"] = units.Count;
        totals["ward_count"] = units.Count(u => u.Level == "ward");
        totals["commune_count"] = units.Count(u => u.Level == "commune");

        var byLegacy = new JsonArray();
        foreach (var group in units.Where(u => u.LegacyProvinceCode is not null).GroupBy(u => u.LegacyProvinceCode!, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var row = AdminReportQueries.Digitization(group.Sum(u => u.DigitizedParcelCount));
            row["legacy_province_code"] = group.Key;
            // legacy_province_name bắt buộc trong lược đồ; không có cấu hình tên (CC-99) thì trả mã, không tự đặt tên.
            row["legacy_province_name"] = legacyNames.Find(group.Key) ?? group.Key;
            row["ward_count"] = group.Count(u => u.Level == "ward");
            row["commune_count"] = group.Count(u => u.Level == "commune");
            byLegacy.Add((JsonNode)row);
        }

        var byUnit = new JsonArray();

        // Tỷ lệ luôn null tới khi chốt mẫu số: thứ tự giảm dần theo tỷ lệ suy biến thành theo mã đơn vị.
        foreach (var u in units.OrderBy(u => u.AdminUnitCode, StringComparer.Ordinal))
        {
            var row = AdminReportQueries.Digitization(u.DigitizedParcelCount);
            row["admin_unit"] = Json.AdminUnitRef(u.AdminUnitCode, new DimensionRef(u.AdminUnitCode, u.Name, u.Level, u.LegacyProvinceCode), legacyNames);
            row["registry_branch"] = Json.BranchRef(u.RegistryBranchId);
            byUnit.Add((JsonNode)row);
        }

        var data = new JsonObject { ["totals"] = totals, ["by_legacy_province"] = byLegacy, ["by_admin_unit"] = byUnit };
        return Json.Envelope(data, Json.ReportMeta(aggregatedAt, null, null, false));
    }

    private static JsonObject LandTypeRef(string code, string? name)
    {
        var result = new JsonObject { ["code"] = code };
        if (name is not null)
        {
            result["name"] = name;
        }

        return result;
    }

    private static DimensionRef? First(IReadOnlyList<DimensionRef> units) => units.Count > 0 ? units[0] : null;

    private static ReportPeriodQuery AdminReportPeriod(DateOnly? from, DateOnly? to) => ReportPeriodQuery.Create(from, to);
}
