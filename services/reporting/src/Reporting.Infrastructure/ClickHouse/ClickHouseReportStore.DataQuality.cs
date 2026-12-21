using Gddd.DataScope;
using Gddd.Reporting.Application;

namespace Gddd.Reporting.Infrastructure.ClickHouse;

/// <summary>
/// Đọc bảng fact_sync_error do dbt dựng (docs/03 mục 14.2; QT-DQ7): lọc phạm vi trong câu truy vấn, không
/// trả cột giá trị theo sàn/hệ thống ngoài (các cột đó không qua CDC).
/// </summary>
public sealed partial class ClickHouseReportStore
{
    private const string DataQualityColumns =
        "sync_error_id, issue_code, admin_unit_code, parcel_code, status, occurrence_count, detected_at, last_seen_at, locked_parcel";

    /// <inheritdoc />
    public async Task<PageResult<DataQualityIssueRow>> ListDataQualityIssuesAsync(
        DataScopeContext scope, DataQualityIssueFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(page);
        var where = " WHERE " + Scope(scope)
            + " AND (empty({codes:Array(String)}) OR has({codes:Array(String)}, issue_code))"
            + " AND ({admin_unit:Nullable(String)} IS NULL OR admin_unit_code = {admin_unit:Nullable(String)})"
            + " AND ({status:Nullable(String)} IS NULL OR status = {status:Nullable(String)})";
        List<ClickHouseParameter> parameters =
        [
            .. ScopeParameters(scope),
            ClickHouseParameter.Strings("codes", filter.IssueCodes),
            ClickHouseParameter.Text("admin_unit", filter.AdminUnitCode),
            ClickHouseParameter.Text("status", filter.Status),
        ];
        var countRows = await client.QueryAsync("SELECT count() AS n FROM fact_sync_error" + where, parameters, cancellationToken).ConfigureAwait(false);
        var total = (int)countRows[0].Long("n");
        parameters.Add(ClickHouseParameter.Int("limit", page.PageSize));
        parameters.Add(ClickHouseParameter.Int("offset", page.Skip));
        var rows = await client.QueryAsync(
            "SELECT " + DataQualityColumns + " FROM fact_sync_error" + where
            + " ORDER BY detected_at DESC, sync_error_id DESC LIMIT {limit:UInt32} OFFSET {offset:UInt64}",
            parameters, cancellationToken).ConfigureAwait(false);
        return new PageResult<DataQualityIssueRow>([.. rows.Select(ToDataQualityRow)], total);
    }

    /// <inheritdoc />
    public async Task<DataQualityIssueRow?> FindDataQualityIssueAsync(DataScopeContext scope, Guid id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        List<ClickHouseParameter> parameters =
        [
            .. ScopeParameters(scope),
            ClickHouseParameter.Uuid("id", id),
        ];
        var rows = await client.QueryAsync(
            "SELECT " + DataQualityColumns + " FROM fact_sync_error WHERE " + Scope(scope) + " AND sync_error_id = {id:UUID} LIMIT 1",
            parameters, cancellationToken).ConfigureAwait(false);
        return rows.Count == 0 ? null : ToDataQualityRow(rows[0]);
    }

    /// <inheritdoc />
    public async Task<DataQualitySummaryTotals> DataQualitySummaryAsync(DataScopeContext scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        List<ClickHouseParameter> parameters = [.. ScopeParameters(scope)];
        var counts = await client.QueryAsync(
            "SELECT issue_code, countIf(status IN ('open', 'investigating')) AS open_count,"
            + " countIf(status IN ('open', 'investigating') AND locked_parcel = 1) AS blocking_count"
            + " FROM fact_sync_error WHERE " + Scope(scope) + " GROUP BY issue_code ORDER BY issue_code",
            parameters, cancellationToken).ConfigureAwait(false);
        var trend = await client.QueryAsync(
            "SELECT formatDateTime(toTimeZone(detected_at, 'Asia/Ho_Chi_Minh'), '%Y-%m') AS month, count() AS detected_count"
            + " FROM fact_sync_error WHERE " + Scope(scope) + " GROUP BY month ORDER BY month",
            parameters, cancellationToken).ConfigureAwait(false);
        var byCode = counts.Select(r => new DataQualityCodeCount(r.Str("issue_code"), r.Long("open_count"), r.Long("blocking_count"))).ToList();
        return new DataQualitySummaryTotals(
            byCode.Sum(c => c.OpenCount),
            byCode.Sum(c => c.BlockingCount),
            byCode,
            [.. trend.Select(r => (r.Str("month"), r.Long("detected_count")))]);
    }

    private static DataQualityIssueRow ToDataQualityRow(System.Text.Json.JsonElement r) => new(
        Guid.Parse(r.Str("sync_error_id")),
        r.Str("issue_code"),
        r.NStr("admin_unit_code"),
        r.NStr("parcel_code"),
        r.Str("status"),
        checked((int)r.Long("occurrence_count")),
        r.NTime("detected_at") ?? throw new InvalidOperationException("Thiếu detected_at trong fact_sync_error."),
        r.NTime("last_seen_at") ?? throw new InvalidOperationException("Thiếu last_seen_at trong fact_sync_error."),
        r.Long("locked_parcel") != 0);
}
