using System.Text.Json.Nodes;
using Gddd.DataScope;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Time;

namespace Gddd.Reporting.Application.Queries;

/// <summary>Tham số chung của báo cáo quản trị.</summary>
/// <param name="From">period_from.</param>
/// <param name="To">period_to.</param>
/// <param name="CaseTypes">case_type.</param>
/// <param name="AdminUnitCode">admin_unit_code (chỉ processing-time).</param>
public sealed record ReportPeriodQuery(DateOnly From, DateOnly To, IReadOnlyList<string> CaseTypes, string? AdminUnitCode = null)
{
    /// <summary>Độ dài kỳ tối đa (chặn truy vấn quá rộng; đề xuất của service).</summary>
    public const int MaxDays = 3660;

    /// <summary>Kiểm khoảng ngày (docs/04 mục 1.3: to trước from thì 400).</summary>
    public static ReportPeriodQuery Create(DateOnly? from, DateOnly? to, IReadOnlyList<string>? caseTypes = null, string? adminUnitCode = null, string fromName = "period_from", string toName = "period_to")
    {
        var errors = new List<ErrorDetail>();

        // CẦN CHỐT kỳ mặc định khi không truyền (PeriodFrom ở contracts/openapi/reporting-service.openapi.yaml): client truyền
        // tường minh; thiếu thì 400, không tự chọn kỳ.
        if (from is null)
        {
            errors.Add(new ErrorDetail(fromName, "required"));
        }

        if (to is null)
        {
            errors.Add(new ErrorDetail(toName, "required"));
        }

        if (from is { } f && to is { } t && (t < f || t.DayNumber - f.DayNumber > MaxDays))
        {
            errors.Add(new ErrorDetail(toName, "invalid_range"));
        }

        foreach (var type in caseTypes ?? [])
        {
            if (!KnownCaseTypes.Contains(type))
            {
                errors.Add(new ErrorDetail("case_type", "invalid_value"));
                break;
            }
        }

        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        return new ReportPeriodQuery(from!.Value, to!.Value, caseTypes ?? [], adminUnitCode);
    }

    /// <summary>Enum case_type (db/common V001).</summary>
    public static IReadOnlySet<string> KnownCaseTypes { get; } = new HashSet<string>(StringComparer.Ordinal) { "transfer", "gift", "mortgage", "inheritance", "lease" };
}

/// <summary>
/// Báo cáo tổng hợp cho cán bộ (docs/04 mục 3.12): đọc ClickHouse (QT-RP1), lọc phạm vi trong câu truy vấn (ràng buộc
/// 10), mọi phản hồi có meta.aggregated_at (QT-RP2), mỗi lần truy vấn ghi audit_log mã report.query (docs/03 mục 14.3)
/// trong một giao dịch qua outbox.
/// </summary>
public sealed class AdminReportQueries(
    IReportStore store,
    IReportingRepository repository,
    ISystemSettings settings,
    ReportDefinitionsOptions definitions,
    LegacyProvinceNameOptions legacyNames,
    TimeProvider time)
{
    /// <summary>Mã hành động nhật ký của truy vấn báo cáo.</summary>
    public const string QueryActionCode = "report.query";

    /// <summary>Tên service trong audit.entry_recorded.</summary>
    public const string SourceService = "reporting-service";

    /// <summary>Khoá system_setting của định mức từng bước (db/transaction V001).</summary>
    public static IReadOnlyDictionary<int, string> StepLimitKeys { get; } = new Dictionary<int, string>
    {
        [2] = "sla_step2_receive_days",
        [3] = "sla_step3_verify_days",
        [4] = "sla_step4_publish_days",
        [7] = "sla_step7_register_days",
    };

    private CaseDefinitions Definitions => definitions.ToDefinitions();

    /// <summary>GET /admin/dashboard (AdminDashboard).</summary>
    public async Task<JsonObject> DashboardAsync(DataScopeContext scope, OfficerActor actor, ReportPeriodQuery query, CancellationToken cancellationToken)
    {
        var defs = Definitions;
        var aggregatedAt = await RequireAggregatedAtAsync(cancellationToken);
        var zone = VietnamTime.Zone;
        var (prevFrom, prevTo) = TimeRange.Previous(query.From, query.To);
        var current = await store.CaseTotalsAsync(scope, new CaseFilter(TimeRange.FromDates(query.From, query.To, zone), query.CaseTypes), defs, cancellationToken);
        var previous = await store.CaseTotalsAsync(scope, new CaseFilter(TimeRange.FromDates(prevFrom, prevTo, zone), query.CaseTypes), defs, cancellationToken);
        var awaiting = await store.AwaitingVerificationAsync(scope, defs, cancellationToken);
        var overdue = await store.OverdueOpenCasesAsync(scope, defs, cancellationToken);
        var digitized = await store.DigitizedParcelsAsync(scope, cancellationToken);
        var data = new JsonObject
        {
            ["case_count"] = current.CaseCount,
            ["previous_case_count"] = previous.CaseCount,
            ["awaiting_verification_count"] = awaiting,
            // CẦN CHỐT: T4.1-AVG-PROCESSING (docs/04 mục 3.12: đo ở bước nào, ngày làm việc hay ngày lịch). Chưa chốt: null.
            ["avg_processing_days"] = null,
            // CẦN CHỐT: T4.1-USER-COUNT (docs/04 mục 3.12: có gồm cán bộ không). Kho báo cáo cũng chưa có nguồn tài khoản
            // (identity.citizen không theo dõi bằng CDC, quy tắc cdc_no_pii_topics): null.
            ["user_count"] = null,
            ["new_user_count"] = null,
            ["total_value_vnd"] = current.TotalValueVnd,
            ["previous_total_value_vnd"] = previous.TotalValueVnd,
            ["overdue_case_count"] = overdue,
            ["digitization"] = Digitization(digitized),
        };
        await RecordQueryAsync(actor, "dashboard", query, cancellationToken);
        return Json.Envelope(data, Json.ReportMeta(aggregatedAt, query.From, query.To, false));
    }

    /// <summary>
    /// DigitizationTotals: mẫu số CẦN CHỐT (D-07, CC-39), nên total_parcel_count và digitized_rate_pct luôn null.
    /// </summary>
    public static JsonObject Digitization(long digitized) => new()
    {
        ["digitized_parcel_count"] = digitized,
        ["total_parcel_count"] = null,
        ["digitized_rate_pct"] = null,
    };

    /// <summary>GET /admin/reports/by-admin-unit (AdminUnitReportRow, ReportPageMeta).</summary>
    public async Task<JsonObject> ByAreaAsync(
        DataScopeContext scope,
        OfficerActor actor,
        AreaGrouping grouping,
        ReportPeriodQuery query,
        string? legacyProvinceCode,
        Guid? registryBranchId,
        PageRequest page,
        string sort,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var descending = sort.StartsWith('-');
        var sortField = sort.TrimStart('-');
        if (sortField is not ("case_count" or "total_value_vnd"))
        {
            throw new GdddException(ErrorCodes.ValidationSortNotAllowed, details: [new ErrorDetail("sort", "not_allowed")]);
        }

        var aggregatedAt = await RequireAggregatedAtAsync(cancellationToken);
        var zone = VietnamTime.Zone;
        var (prevFrom, prevTo) = TimeRange.Previous(query.From, query.To);
        var filter = new CaseFilter(TimeRange.FromDates(query.From, query.To, zone), query.CaseTypes, legacyProvinceCode, registryBranchId);
        var rows = await store.CasesByAreaAsync(scope, grouping, filter, TimeRange.FromDates(prevFrom, prevTo, zone), Definitions, cancellationToken);
        IOrderedEnumerable<AreaRow> ordered = sortField == "case_count"
            ? (descending ? rows.OrderByDescending(r => r.Current.CaseCount) : rows.OrderBy(r => r.Current.CaseCount))
            : (descending ? rows.OrderByDescending(r => r.Current.TotalValueVnd ?? 0) : rows.OrderBy(r => r.Current.TotalValueVnd ?? 0));
        var pageRows = ordered.ThenBy(r => r.Key, StringComparer.Ordinal).Skip(page.Skip).Take(page.PageSize).ToList();

        var units = grouping == AreaGrouping.AdminUnit
            ? (await store.AdminUnitsAsync([.. pageRows.Select(r => r.Key)], cancellationToken)).ToDictionary(u => u.Code, StringComparer.Ordinal)
            : new Dictionary<string, DimensionRef>(StringComparer.Ordinal);
        var data = new JsonArray();
        foreach (var row in pageRows)
        {
            data.Add((JsonNode)AreaRowJson(grouping, row, units.GetValueOrDefault(row.Key)));
        }

        var meta = Json.PageMeta(page, rows.Count);
        meta["sort"] = sort;
        foreach (var (key, value) in Json.ReportMeta(aggregatedAt, query.From, query.To, false))
        {
            meta[key] = value?.DeepClone();
        }

        meta["group_by"] = grouping switch
        {
            AreaGrouping.RegistryBranch => "registry_branch",
            AreaGrouping.LegacyProvince => "legacy_province",
            _ => "admin_unit",
        };
        await RecordQueryAsync(actor, "by_admin_unit", query, cancellationToken);
        return Json.Envelope(data, meta);
    }

    private JsonObject AreaRowJson(AreaGrouping grouping, AreaRow row, DimensionRef? unit)
    {
        var legacy = grouping == AreaGrouping.LegacyProvince ? row.Key : row.LegacyProvinceCode;
        return new JsonObject
        {
            ["admin_unit"] = grouping == AreaGrouping.AdminUnit
                ? Json.AdminUnitRef(row.Key, unit ?? new DimensionRef(row.Key, row.AdminUnitName ?? row.Key, row.AdminUnitLevel, row.LegacyProvinceCode), legacyNames)
                : null,
            ["registry_branch"] = grouping == AreaGrouping.LegacyProvince ? null : Json.BranchRef(row.RegistryBranchId),
            ["legacy_province_code"] = legacy,
            ["legacy_province_name"] = legacyNames.Find(legacy),
            ["ward_count"] = grouping == AreaGrouping.AdminUnit ? null : row.WardCount,
            ["commune_count"] = grouping == AreaGrouping.AdminUnit ? null : row.CommuneCount,
            ["case_count"] = row.Current.CaseCount,
            ["total_value_vnd"] = row.Current.TotalValueVnd ?? 0,
            ["previous_case_count"] = row.Previous.CaseCount,
            ["previous_total_value_vnd"] = row.Previous.TotalValueVnd,
        };
    }

    /// <summary>GET /admin/reports/case-volume: tổng của kỳ và chuỗi theo tháng.</summary>
    public async Task<JsonObject> CaseVolumeAsync(DataScopeContext scope, OfficerActor actor, ReportPeriodQuery query, CancellationToken cancellationToken)
    {
        var aggregatedAt = await RequireAggregatedAtAsync(cancellationToken);
        var filter = new CaseFilter(TimeRange.FromDates(query.From, query.To, VietnamTime.Zone), query.CaseTypes);
        var totals = await store.CaseTotalsAsync(scope, filter, Definitions, cancellationToken);
        var months = await store.CasesByMonthAsync(scope, filter, Definitions, cancellationToken);
        var series = new JsonArray();
        foreach (var m in months)
        {
            series.Add((JsonNode)new JsonObject { ["month"] = m.Month, ["case_count"] = m.Totals.CaseCount, ["total_value_vnd"] = m.Totals.TotalValueVnd });
        }

        await RecordQueryAsync(actor, "case_volume", query, cancellationToken);
        return Json.Envelope(
            new JsonObject { ["case_count"] = totals.CaseCount, ["total_value_vnd"] = totals.TotalValueVnd, ["monthly"] = series },
            Json.ReportMeta(aggregatedAt, query.From, query.To, false));
    }

    /// <summary>GET /admin/reports/by-case-type.</summary>
    public async Task<JsonObject> ByCaseTypeAsync(DataScopeContext scope, OfficerActor actor, ReportPeriodQuery query, CancellationToken cancellationToken)
    {
        var aggregatedAt = await RequireAggregatedAtAsync(cancellationToken);
        var filter = new CaseFilter(TimeRange.FromDates(query.From, query.To, VietnamTime.Zone), query.CaseTypes);
        var rows = await store.CasesByTypeAsync(scope, filter, Definitions, cancellationToken);
        var items = new JsonArray();
        foreach (var r in rows)
        {
            items.Add((JsonNode)new JsonObject
            {
                ["case_type"] = r.CaseType,
                ["case_count"] = r.Totals.CaseCount,
                ["total_value_vnd"] = r.Totals.TotalValueVnd,
                ["completed_count"] = r.CompletedCount,
                // Từ chối (rejected) và trả lại (returned) là hai trạng thái khác nhau, đếm riêng.
                ["rejected_count"] = r.RejectedCount,
                ["returned_count"] = r.ReturnedCount,
            });
        }

        await RecordQueryAsync(actor, "case_by_type", query, cancellationToken);
        return Json.Envelope(new JsonObject { ["items"] = items }, Json.ReportMeta(aggregatedAt, query.From, query.To, false));
    }

    /// <summary>
    /// GET /admin/reports/article55-pass-rate: bốn điều kiện Điều 55, mỗi điều kiện một dòng, không gộp. Kiểm bổ sung thứ
    /// năm "không bị hạn chế quyền" không phải điều kiện Điều 55 và không nằm trong verification_check.
    /// </summary>
    public async Task<JsonObject> Article55Async(DataScopeContext scope, OfficerActor actor, ReportPeriodQuery query, CancellationToken cancellationToken)
    {
        var aggregatedAt = await RequireAggregatedAtAsync(cancellationToken);
        var filter = new CaseFilter(TimeRange.FromDates(query.From, query.To, VietnamTime.Zone), query.CaseTypes);
        var rows = await store.Article55Async(scope, filter, cancellationToken);
        var items = new JsonArray();
        foreach (var r in rows)
        {
            var decided = r.PassCount + r.FailCount;
            items.Add((JsonNode)new JsonObject
            {
                ["condition_code"] = r.ConditionCode,
                ["pass_count"] = r.PassCount,
                ["fail_count"] = r.FailCount,
                ["pending_count"] = r.PendingCount,
                ["manual_check_count"] = r.ManualCheckCount,
                ["pass_rate_pct"] = decided == 0 ? null : Math.Round(100m * r.PassCount / decided, 2, MidpointRounding.AwayFromZero),
                ["rejected_case_count"] = r.RejectedCaseCount,
            });
        }

        await RecordQueryAsync(actor, "article55_pass_rate", query, cancellationToken);
        return Json.Envelope(new JsonObject { ["conditions"] = items }, Json.ReportMeta(aggregatedAt, query.From, query.To, false));
    }

    /// <summary>
    /// GET /admin/reports/processing-time: theo bước. avg_days null: CẦN CHỐT T4.1-AVG-PROCESSING (ngày làm việc theo lịch
    /// làm việc nào, đo từ mốc nào). limit_days lấy từ system_setting sla_step*_days, null với bước không có khoá.
    /// </summary>
    public async Task<JsonObject> ProcessingTimeAsync(DataScopeContext scope, OfficerActor actor, ReportPeriodQuery query, CancellationToken cancellationToken)
    {
        var aggregatedAt = await RequireAggregatedAtAsync(cancellationToken);
        var filter = new CaseFilter(TimeRange.FromDates(query.From, query.To, VietnamTime.Zone), query.CaseTypes, AdminUnitCode: query.AdminUnitCode);
        var rows = (await store.StepsAsync(scope, filter, cancellationToken)).ToDictionary(r => r.StepNo);
        var limits = await settings.GetIntsAsync([.. StepLimitKeys.Values], cancellationToken);
        var steps = new JsonArray();
        for (var step = 1; step <= 8; step++)
        {
            var row = rows.GetValueOrDefault(step);
            int? limit = StepLimitKeys.TryGetValue(step, out var key) && limits.TryGetValue(key, out var days) ? days : null;
            steps.Add((JsonNode)new JsonObject
            {
                ["step_no"] = step,
                ["case_count"] = row?.CaseCount ?? 0,
                ["avg_days"] = null,
                ["limit_days"] = limit,
                ["breached_count"] = row?.BreachedCount ?? 0,
            });
        }

        await RecordQueryAsync(actor, "processing_time", query, cancellationToken);
        return Json.Envelope(new JsonObject { ["steps"] = steps }, new JsonObject { ["aggregated_at"] = Json.Time(aggregatedAt) });
    }

    /// <summary>GET /admin/reports/revenue: thu theo khoản và theo tháng (fee_item đã nộp, theo paid_at).</summary>
    public async Task<JsonObject> RevenueAsync(DataScopeContext scope, OfficerActor actor, ReportPeriodQuery query, CancellationToken cancellationToken)
    {
        var aggregatedAt = await RequireAggregatedAtAsync(cancellationToken);
        var rows = await store.RevenueAsync(scope, TimeRange.FromDates(query.From, query.To, VietnamTime.Zone), cancellationToken);
        var items = new JsonArray();
        foreach (var r in rows)
        {
            items.Add((JsonNode)new JsonObject { ["fee_type"] = r.FeeType, ["month"] = r.Month, ["amount_vnd"] = r.AmountVnd, ["item_count"] = r.ItemCount });
        }

        await RecordQueryAsync(actor, "revenue_by_fee_type", query, cancellationToken);
        return Json.Envelope(
            new JsonObject { ["total_amount_vnd"] = rows.Sum(r => r.AmountVnd), ["items"] = items },
            Json.ReportMeta(aggregatedAt, query.From, query.To, false));
    }

    /// <summary>Mốc tổng hợp; kho chưa có lần nạp nào thì 503 (không trả số 0 như thể đã tổng hợp).</summary>
    public async Task<DateTimeOffset> RequireAggregatedAtAsync(CancellationToken cancellationToken) =>
        await store.AggregatedAtAsync(cancellationToken)
        ?? throw new GdddException(ErrorCodes.IntegrationUnavailable, "Kho báo cáo chưa có lần tổng hợp nào.");

    private async Task RecordQueryAsync(OfficerActor actor, string report, ReportPeriodQuery query, CancellationToken cancellationToken)
    {
        var caseTypes = new JsonArray();
        foreach (var t in query.CaseTypes)
        {
            caseTypes.Add((JsonNode?)JsonValue.Create(t));
        }

        repository.RecordAudit(
            new AuditEntry
            {
                Category = AuditCategory.DataAccess,
                ActionCode = QueryActionCode,
                ActionLabel = "Truy vấn báo cáo thống kê",
                ActorRoleCode = actor.AuthorityRole,
                ClientIp = actor.ClientIp,
                UserAgent = actor.UserAgent,
                SessionId = actor.SessionId,
                SourceService = SourceService,
                Details = new JsonObject
                {
                    ["report"] = report,
                    ["period_from"] = Json.Date(query.From),
                    ["period_to"] = Json.Date(query.To),
                    ["case_type"] = caseTypes,
                    ["admin_unit_code"] = query.AdminUnitCode,
                },
            },
            actor.ToEventActor(),
            actor.RequestId,
            time.GetUtcNow());
        await repository.SaveAsync(cancellationToken);
    }
}
