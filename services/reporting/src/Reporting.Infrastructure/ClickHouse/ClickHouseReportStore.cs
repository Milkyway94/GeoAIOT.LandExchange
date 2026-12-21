using Gddd.DataScope;
using Gddd.Reporting.Application;

namespace Gddd.Reporting.Infrastructure.ClickHouse;

/// <summary>
/// Truy vấn kho báo cáo ClickHouse (bảng do infra/etl/dbt dựng, docs/03 mục 14.2). Phạm vi dữ liệu là một điều kiện
/// trong mệnh đề WHERE của chính câu truy vấn (ràng buộc 10): toàn thành phố thì không lọc; có danh sách phường, xã thì
/// <c>admin_unit_code IN</c> danh sách đó; mọi ngữ cảnh khác (không phải cán bộ hoặc tiến trình nền, quản trị hệ thống
/// không có địa bàn) thì điều kiện luôn sai, không trả dòng nào.
/// </summary>
public sealed partial class ClickHouseReportStore(ClickHouseClient client) : IReportStore
{
    /// <summary>Bốn điều kiện Điều 55 (enum verification_condition_code), luôn đủ bốn dòng.</summary>
    public static IReadOnlyList<string> Article55Conditions { get; } = ["has_certificate", "no_dispute", "no_seizure", "within_term"];

    private static string Month(string column) => "formatDateTime(toTimeZone(" + column + ", 'Asia/Ho_Chi_Minh'), '%Y-%m')";

    /// <inheritdoc />
    public async Task<DateTimeOffset?> AggregatedAtAsync(CancellationToken cancellationToken)
    {
        // dbt tạo etl_run ở lần chạy đầu: chưa có bảng nghĩa là chưa có lần tổng hợp nào, không phải kho lỗi.
        var exists = await client.QueryAsync(
            "SELECT count() AS n FROM system.tables WHERE database = currentDatabase() AND name = 'etl_run'", [], cancellationToken);
        if (exists.Count != 1 || exists[0].Long("n") == 0)
        {
            return null;
        }

        var rows = await client.QueryAsync("SELECT count() AS runs, max(aggregated_at) AS aggregated_at FROM etl_run", [], cancellationToken);
        return rows.Count == 1 && rows[0].Long("runs") > 0 ? rows[0].NTime("aggregated_at") : null;
    }

    /// <inheritdoc />
    public async Task<CaseTotals> CaseTotalsAsync(DataScopeContext scope, CaseFilter filter, CaseDefinitions definitions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var p = CaseParameters(scope, filter, definitions);
        var rows = await client.QueryAsync(
            "SELECT count() AS case_count, ifNull(sum(declared_price_vnd), 0) AS total FROM fact_transaction_case WHERE "
            + CaseWhere(scope) + " AND submitted_at >= {from:DateTime64(6, 'UTC')} AND submitted_at < {to:DateTime64(6, 'UTC')}",
            p, cancellationToken);
        var row = rows[0];
        return new CaseTotals(row.Long("case_count"), definitions.CaseValueEnabled ? row.Long("total") : null);
    }

    /// <inheritdoc />
    public async Task<long> AwaitingVerificationAsync(DataScopeContext scope, CaseDefinitions definitions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        List<ClickHouseParameter> p = [.. ScopeParameters(scope), ClickHouseParameter.Strings("states", definitions.AwaitingVerificationStates)];
        var rows = await client.QueryAsync(
            "SELECT count() AS c FROM fact_transaction_case WHERE " + Scope(scope) + " AND has({states:Array(String)}, state)", p, cancellationToken);
        return rows[0].Long("c");
    }

    /// <inheritdoc />
    public async Task<long> OverdueOpenCasesAsync(DataScopeContext scope, CaseDefinitions definitions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        List<ClickHouseParameter> p = [.. ScopeParameters(scope), ClickHouseParameter.Strings("closed", definitions.OpenStatesExcluded)];
        var rows = await client.QueryAsync(
            "SELECT count() AS c FROM fact_transaction_case WHERE " + Scope(scope) + " AND sla_breached = 1 AND NOT has({closed:Array(String)}, state)",
            p, cancellationToken);
        return rows[0].Long("c");
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AreaRow>> CasesByAreaAsync(
        DataScopeContext scope, AreaGrouping grouping, CaseFilter current, TimeRange previous, CaseDefinitions definitions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(definitions);

        // Danh mục phường, xã đang hiệu lực trong phạm vi: phường xã không có hồ sơ vẫn có dòng (số 0).
        List<ClickHouseParameter> dimParameters =
        [
            .. ScopeParameters(scope),
            ClickHouseParameter.Text("legacy", current.LegacyProvinceCode),
            ClickHouseParameter.Uuid("branch", current.RegistryBranchId),
        ];
        var units = (await client.QueryAsync(
            "SELECT code, name, level, legacy_province_code, registry_branch_id FROM dim_admin_unit WHERE is_current = 1 AND level IN ('ward', 'commune') AND "
            + Scope(scope, "code")
            + " AND ({legacy:Nullable(String)} IS NULL OR legacy_province_code = {legacy:Nullable(String)})"
            + " AND ({branch:Nullable(UUID)} IS NULL OR registry_branch_id = {branch:Nullable(UUID)})",
            dimParameters, cancellationToken)).ToDictionary(r => r.Str("code"), StringComparer.Ordinal);

        var p = CaseParameters(scope, current with { Range = new TimeRange(previous.From, current.Range.ToExclusive) }, definitions);
        p.Add(ClickHouseParameter.Time("current_from", current.Range.From));
        var facts = await client.QueryAsync(
            "SELECT admin_unit_code, any(legacy_province_code) AS any_legacy, any(registry_branch_id) AS any_branch,"
            + " countIf(submitted_at >= {current_from:DateTime64(6, 'UTC')}) AS cur_count,"
            + " ifNull(sumIf(declared_price_vnd, submitted_at >= {current_from:DateTime64(6, 'UTC')}), 0) AS cur_total,"
            + " countIf(submitted_at < {current_from:DateTime64(6, 'UTC')}) AS prev_count,"
            + " ifNull(sumIf(declared_price_vnd, submitted_at < {current_from:DateTime64(6, 'UTC')}), 0) AS prev_total"
            + " FROM fact_transaction_case WHERE " + CaseWhere(scope)
            + " AND submitted_at >= {from:DateTime64(6, 'UTC')} AND submitted_at < {to:DateTime64(6, 'UTC')} GROUP BY admin_unit_code",
            p, cancellationToken);

        var perUnit = new Dictionary<string, (string? Name, string? Level, string? Legacy, Guid? Branch, long CurCount, long CurTotal, long PrevCount, long PrevTotal)>(StringComparer.Ordinal);
        foreach (var (code, unit) in units)
        {
            perUnit[code] = (unit.Str("name"), unit.Str("level"), unit.NStr("legacy_province_code"), unit.NGuid("registry_branch_id"), 0, 0, 0, 0);
        }

        foreach (var f in facts)
        {
            var code = f.Str("admin_unit_code");
            var known = perUnit.TryGetValue(code, out var existing);

            // Có lọc chi nhánh, địa bàn cũ: chỉ giữ phường xã khớp danh mục (hồ sơ của phường xã đã giải thể vẫn tính
            // vào dòng của chính mã đó khi không lọc).
            if (!known && (current.LegacyProvinceCode is not null || current.RegistryBranchId is not null))
            {
                continue;
            }

            perUnit[code] = (
                known ? existing.Name : null,
                known ? existing.Level : null,
                known ? existing.Legacy : f.NStr("any_legacy"),
                known ? existing.Branch : f.NGuid("any_branch"),
                f.Long("cur_count"),
                f.Long("cur_total"),
                f.Long("prev_count"),
                f.Long("prev_total"));
        }

        var withValue = definitions.CaseValueEnabled;
        return grouping switch
        {
            AreaGrouping.AdminUnit =>
            [
                .. perUnit.Select(kv => new AreaRow(
                    kv.Key, kv.Value.Name, kv.Value.Level, kv.Value.Legacy, kv.Value.Branch, null, null,
                    new CaseTotals(kv.Value.CurCount, withValue ? kv.Value.CurTotal : null),
                    new CaseTotals(kv.Value.PrevCount, withValue ? kv.Value.PrevTotal : null))),
            ],
            _ =>
            [
                .. perUnit
                    .Where(kv => grouping == AreaGrouping.RegistryBranch ? kv.Value.Branch is not null : kv.Value.Legacy is not null)
                    .GroupBy(kv => grouping == AreaGrouping.RegistryBranch ? kv.Value.Branch!.Value.ToString("D") : kv.Value.Legacy!, StringComparer.Ordinal)
                    .Select(g => new AreaRow(
                        g.Key,
                        null,
                        null,
                        grouping == AreaGrouping.LegacyProvince ? g.Key : SingleOrNull(g.Select(x => x.Value.Legacy)),
                        grouping == AreaGrouping.RegistryBranch ? Guid.Parse(g.Key) : null,
                        g.Count(x => x.Value.Level == "ward"),
                        g.Count(x => x.Value.Level == "commune"),
                        new CaseTotals(g.Sum(x => x.Value.CurCount), withValue ? g.Sum(x => x.Value.CurTotal) : null),
                        new CaseTotals(g.Sum(x => x.Value.PrevCount), withValue ? g.Sum(x => x.Value.PrevTotal) : null))),
            ],
        };
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MonthTotals>> CasesByMonthAsync(DataScopeContext scope, CaseFilter filter, CaseDefinitions definitions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var rows = await client.QueryAsync(
            "SELECT " + Month("submitted_at") + " AS month, count() AS case_count,"
            + " ifNull(sum(declared_price_vnd), 0) AS total FROM fact_transaction_case WHERE " + CaseWhere(scope)
            + " AND submitted_at >= {from:DateTime64(6, 'UTC')} AND submitted_at < {to:DateTime64(6, 'UTC')} GROUP BY month ORDER BY month",
            CaseParameters(scope, filter, definitions), cancellationToken);
        return [.. rows.Select(r => new MonthTotals(r.Str("month"), new CaseTotals(r.Long("case_count"), definitions.CaseValueEnabled ? r.Long("total") : null)))];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CaseTypeTotals>> CasesByTypeAsync(DataScopeContext scope, CaseFilter filter, CaseDefinitions definitions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var rows = await client.QueryAsync(
            "SELECT case_type, count() AS case_count, ifNull(sum(declared_price_vnd), 0) AS total,"
            + " countIf(state = 'completed') AS completed, countIf(state = 'rejected') AS rejected, countIf(state = 'returned') AS returned"
            + " FROM fact_transaction_case WHERE " + CaseWhere(scope)
            + " AND submitted_at >= {from:DateTime64(6, 'UTC')} AND submitted_at < {to:DateTime64(6, 'UTC')} GROUP BY case_type ORDER BY case_type",
            CaseParameters(scope, filter, definitions), cancellationToken);
        return
        [
            .. rows.Select(r => new CaseTypeTotals(
                r.Str("case_type"),
                new CaseTotals(r.Long("case_count"), definitions.CaseValueEnabled ? r.Long("total") : null),
                r.Long("completed"),
                r.Long("rejected"),
                r.Long("returned"))),
        ];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConditionTotals>> Article55Async(DataScopeContext scope, CaseFilter filter, CancellationToken cancellationToken)
    {
        var p = CaseParameters(scope, filter, null);
        var rows = (await client.QueryAsync(
            "SELECT condition_code, countIf(result = 'pass') AS pass, countIf(result = 'fail') AS fail, countIf(result = 'pending') AS pending,"
            + " countIf(result = 'manual_check') AS manual, uniqExactIf(case_id, result = 'fail' AND case_state = 'rejected') AS rejected_cases"
            + " FROM fact_verification_result WHERE " + CaseWhere(scope, stateColumn: "case_state", excludeStates: false)
            + " AND submitted_at >= {from:DateTime64(6, 'UTC')} AND submitted_at < {to:DateTime64(6, 'UTC')} GROUP BY condition_code",
            p, cancellationToken)).ToDictionary(r => r.Str("condition_code"), StringComparer.Ordinal);
        return
        [
            .. Article55Conditions.Select(code => rows.TryGetValue(code, out var r)
                ? new ConditionTotals(code, r.Long("pass"), r.Long("fail"), r.Long("pending"), r.Long("manual"), r.Long("rejected_cases"))
                : new ConditionTotals(code, 0, 0, 0, 0, 0)),
        ];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<StepTotals>> StepsAsync(DataScopeContext scope, CaseFilter filter, CancellationToken cancellationToken)
    {
        var rows = await client.QueryAsync(
            "SELECT step_no, count() AS case_count, countIf(sla_breached = 1) AS breached FROM fact_transaction_case WHERE "
            + CaseWhere(scope, excludeStates: false)
            + " AND submitted_at >= {from:DateTime64(6, 'UTC')} AND submitted_at < {to:DateTime64(6, 'UTC')} GROUP BY step_no ORDER BY step_no",
            CaseParameters(scope, filter, null), cancellationToken);
        return [.. rows.Select(r => new StepTotals((int)r.Long("step_no"), r.Long("case_count"), r.Long("breached")))];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RevenueRow>> RevenueAsync(DataScopeContext scope, TimeRange range, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(range);
        List<ClickHouseParameter> p = [.. ScopeParameters(scope), ClickHouseParameter.Time("from", range.From), ClickHouseParameter.Time("to", range.ToExclusive)];
        var rows = await client.QueryAsync(
            "SELECT fee_type, " + Month("settled_at") + " AS month,"
            + " sum(amount_vnd) AS amount, count() AS items FROM fact_revenue WHERE " + Scope(scope)
            + " AND settled_at >= {from:DateTime64(6, 'UTC')} AND settled_at < {to:DateTime64(6, 'UTC')} GROUP BY fee_type, month ORDER BY month, fee_type",
            p, cancellationToken);
        return [.. rows.Select(r => new RevenueRow(r.Str("fee_type"), r.Str("month"), r.Long("amount"), r.Long("items")))];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EscrowRow>> EscrowAsync(DataScopeContext scope, TimeRange range, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(range);
        List<ClickHouseParameter> p = [.. ScopeParameters(scope), ClickHouseParameter.Time("from", range.From), ClickHouseParameter.Time("to", range.ToExclusive)];
        var rows = await client.QueryAsync(
            "SELECT status, count() AS deposits, sum(amount_vnd) AS amount FROM fact_escrow WHERE " + Scope(scope)
            + " AND deposited_at >= {from:DateTime64(6, 'UTC')} AND deposited_at < {to:DateTime64(6, 'UTC')} GROUP BY status ORDER BY status",
            p, cancellationToken);
        return [.. rows.Select(r => new EscrowRow(r.Str("status"), r.Long("deposits"), r.Long("amount")))];
    }

    /// <inheritdoc />
    public async Task<long> DigitizedParcelsAsync(DataScopeContext scope, CancellationToken cancellationToken)
    {
        var rows = await client.QueryAsync(
            "SELECT ifNull(sum(digitized_parcel_count), 0) AS c FROM agg_digitization_by_unit WHERE " + Scope(scope), ScopeParameters(scope), cancellationToken);
        return rows[0].Long("c");
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DigitizationUnit>> DigitizationByUnitAsync(CancellationToken cancellationToken)
    {
        var rows = await client.QueryAsync(
            "SELECT d.code AS code, d.name AS name, d.level AS level, d.legacy_province_code AS legacy_province_code,"
            + " d.registry_branch_id AS registry_branch_id, ifNull(a.digitized_parcel_count, 0) AS digitized"
            + " FROM dim_admin_unit AS d LEFT JOIN agg_digitization_by_unit AS a ON a.admin_unit_code = d.code"
            + " WHERE d.is_current = 1 AND d.level IN ('ward', 'commune') ORDER BY d.code SETTINGS join_use_nulls = 1",
            [], cancellationToken);
        return
        [
            .. rows.Select(r => new DigitizationUnit(
                r.Str("code"), r.Str("name"), r.Str("level"), r.NStr("legacy_province_code"), r.NGuid("registry_branch_id"), r.Long("digitized"))),
        ];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DimensionRef>> AdminUnitsAsync(IReadOnlyCollection<string> codes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(codes);
        if (codes.Count == 0)
        {
            return [];
        }

        var rows = await client.QueryAsync(
            // Bí danh khác tên cột: ClickHouse thay bí danh vào chỗ dùng tên cột (lỗi ILLEGAL_AGGREGATION).
            "SELECT code, argMax(name, is_current) AS unit_name, argMax(level, is_current) AS unit_level,"
            + " argMax(legacy_province_code, is_current) AS unit_legacy FROM dim_admin_unit WHERE has({codes:Array(String)}, code) GROUP BY code",
            [ClickHouseParameter.Strings("codes", codes)], cancellationToken);
        return [.. rows.Select(r => new DimensionRef(r.Str("code"), r.Str("unit_name"), r.NStr("unit_level"), r.NStr("unit_legacy")))];
    }

    /// <inheritdoc />
    public async Task<DimensionRef?> LandTypeAsync(string code, CancellationToken cancellationToken)
    {
        var rows = await client.QueryAsync(
            "SELECT code, name FROM dim_land_type WHERE code = {code:String} LIMIT 1", [ClickHouseParameter.Text("code", code)], cancellationToken);
        return rows.Count == 0 ? null : new DimensionRef(rows[0].Str("code"), rows[0].Str("name"), null, null);
    }

    /// <inheritdoc />
    public async Task<PriceStats> PublishedPriceStatsAsync(string? adminUnitCode, string? landTypeCode, TimeRange range, CancellationToken cancellationToken)
    {
        var rows = await client.QueryAsync(
            "SELECT count() AS n, min(price_per_m2_vnd) AS lo, toInt64(quantileExactLow(0.5)(price_per_m2_vnd)) AS mid, max(price_per_m2_vnd) AS hi"
            + " FROM fact_published_price WHERE " + PriceWhere,
            PriceParameters(adminUnitCode, landTypeCode, range), cancellationToken);
        var r = rows[0];
        var n = r.Long("n");
        return n == 0 ? new PriceStats(0, null, null, null) : new PriceStats(n, r.NLong("lo"), r.NLong("mid"), r.NLong("hi"));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<(string Month, long? Median)>> PublishedPriceMonthlyAsync(string? adminUnitCode, string? landTypeCode, TimeRange range, CancellationToken cancellationToken)
    {
        var rows = await client.QueryAsync(
            "SELECT " + Month("completed_at") + " AS month,"
            + " toInt64(quantileExactLow(0.5)(price_per_m2_vnd)) AS mid FROM fact_published_price WHERE " + PriceWhere + " GROUP BY month ORDER BY month",
            PriceParameters(adminUnitCode, landTypeCode, range), cancellationToken);
        return [.. rows.Select(r => (r.Str("month"), r.NLong("mid")))];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PublishedPrice>> PublishedPricesAsync(string? adminUnitCode, string? landTypeCode, TimeRange range, int limit, CancellationToken cancellationToken)
    {
        var p = PriceParameters(adminUnitCode, landTypeCode, range);
        p.Add(ClickHouseParameter.Int("limit", limit));
        var rows = await client.QueryAsync(
            "SELECT " + Month("p.completed_at") + " AS month, p.admin_unit_code AS admin_unit_code,"
            + " p.land_type_code AS land_type_code, t.name AS land_type_name, toString(p.area_m2) AS area_m2, p.price_per_m2_vnd AS price"
            + " FROM fact_published_price AS p LEFT JOIN dim_land_type AS t ON t.code = p.land_type_code WHERE " + PriceWhere.Replace("admin_unit_code", "p.admin_unit_code", StringComparison.Ordinal).Replace("land_type_code", "p.land_type_code", StringComparison.Ordinal).Replace("completed_at", "p.completed_at", StringComparison.Ordinal)
            + " ORDER BY p.completed_at DESC LIMIT {limit:UInt32} SETTINGS join_use_nulls = 1",
            p, cancellationToken);
        return
        [
            .. rows.Select(r => new PublishedPrice(
                r.Str("month"), r.Str("admin_unit_code"), r.Str("land_type_code"), r.NStr("land_type_name"), r.Dec("area_m2"), r.Long("price"))),
        ];
    }

    private const string PriceWhere =
        "({unit:Nullable(String)} IS NULL OR admin_unit_code = {unit:Nullable(String)})"
        + " AND ({land_type:Nullable(String)} IS NULL OR land_type_code = {land_type:Nullable(String)})"
        + " AND completed_at >= {from:DateTime64(6, 'UTC')} AND completed_at < {to:DateTime64(6, 'UTC')}";

    private static List<ClickHouseParameter> PriceParameters(string? adminUnitCode, string? landTypeCode, TimeRange range)
    {
        ArgumentNullException.ThrowIfNull(range);
        return
        [
            ClickHouseParameter.Text("unit", adminUnitCode),
            ClickHouseParameter.Text("land_type", landTypeCode),
            ClickHouseParameter.Time("from", range.From),
            ClickHouseParameter.Time("to", range.ToExclusive),
        ];
    }

    /// <summary>
    /// Điều kiện phạm vi trên cột <paramref name="column"/>. Chỉ ba dạng, không chèn giá trị nào vào câu: luôn đúng (toàn
    /// thành phố), <c>IN</c> tham số mảng, hoặc luôn sai.
    /// </summary>
    internal static string Scope(DataScopeContext scope, string column = "admin_unit_code")
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (scope.Kind is not (DataScopeKind.Officer or DataScopeKind.ServiceAccount))
        {
            return "0";
        }

        if (scope.IsCityWide)
        {
            return "1";
        }

        return scope.AdminUnitCodes.Count == 0 ? "0" : column + " IN {scope_units:Array(String)}";
    }

    internal static List<ClickHouseParameter> ScopeParameters(DataScopeContext scope) =>
        (scope.Kind is DataScopeKind.Officer or DataScopeKind.ServiceAccount) && !scope.IsCityWide && scope.AdminUnitCodes.Count > 0
            ? [ClickHouseParameter.Strings("scope_units", scope.AdminUnitCodes)]
            : [];

    private static string CaseWhere(DataScopeContext scope, string stateColumn = "state", bool excludeStates = true) =>
        Scope(scope)
        + " AND (empty({case_types:Array(String)}) OR has({case_types:Array(String)}, case_type))"
        + (excludeStates ? " AND NOT has({excluded:Array(String)}, " + stateColumn + ")" : string.Empty)
        + " AND ({legacy:Nullable(String)} IS NULL OR legacy_province_code = {legacy:Nullable(String)})"
        + " AND ({branch:Nullable(UUID)} IS NULL OR registry_branch_id = {branch:Nullable(UUID)})"
        + " AND ({unit:Nullable(String)} IS NULL OR admin_unit_code = {unit:Nullable(String)})";

    private static List<ClickHouseParameter> CaseParameters(DataScopeContext scope, CaseFilter filter, CaseDefinitions? definitions)
    {
        ArgumentNullException.ThrowIfNull(filter);
        List<ClickHouseParameter> p =
        [
            .. ScopeParameters(scope),
            ClickHouseParameter.Strings("case_types", filter.CaseTypes),
            ClickHouseParameter.Text("legacy", filter.LegacyProvinceCode),
            ClickHouseParameter.Uuid("branch", filter.RegistryBranchId),
            ClickHouseParameter.Text("unit", filter.AdminUnitCode),
            ClickHouseParameter.Time("from", filter.Range.From),
            ClickHouseParameter.Time("to", filter.Range.ToExclusive),
        ];
        if (definitions is not null)
        {
            p.Add(ClickHouseParameter.Strings("excluded", definitions.CaseCountExcludedStates));
        }

        return p;
    }

    private static string? SingleOrNull(IEnumerable<string?> values)
    {
        var distinct = values.Distinct(StringComparer.Ordinal).Take(2).ToList();
        return distinct.Count == 1 ? distinct[0] : null;
    }
}
