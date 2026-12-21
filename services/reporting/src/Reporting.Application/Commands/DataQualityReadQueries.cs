using System.Text.Json.Nodes;
using Gddd.DataScope;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Reporting.Application.Queries;
using Gddd.Reporting.Domain;

namespace Gddd.Reporting.Application.Commands;

/// <summary>Tham số GET /admin/data-quality/issues (đã đọc thô từ query string; command kiểm giá trị).</summary>
/// <param name="Page">Phân trang.</param>
/// <param name="IssueCode">Mã lỗi đồng bộ; null là mọi mã.</param>
/// <param name="AdminUnitCode">Mã phường, xã; null là mọi địa bàn.</param>
/// <param name="Severity">Mức nghiêm trọng low/medium/high; null là mọi mức.</param>
/// <param name="Status">Trạng thái open/investigating/resolved/ignored; null là mọi trạng thái.</param>
public sealed record DataQualityIssueQuery(PageRequest Page, string? IssueCode, string? AdminUnitCode, string? Severity, string? Status);

/// <summary>Đọc chất lượng dữ liệu từ fact_sync_error (CDC/dbt) — phần đọc của DataQualityCommands.</summary>
public sealed partial class DataQualityCommands
{
    private static readonly string[] SyncErrorStatuses = ["open", "investigating", "resolved", "ignored"];

    /// <summary>GET /admin/data-quality/issues: danh sách bản ghi lệch trong phạm vi. Role thống kê bị từ chối (QT-DQ3).</summary>
    public async Task<JsonObject> ListIssuesAsync(DataScopeContext scope, OfficerActor actor, DataQualityIssueQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);
        RejectStatisticsOfficer(actor);
        var filter = await ParseFilterAsync(query.IssueCode, query.AdminUnitCode, query.Severity, query.Status, cancellationToken).ConfigureAwait(false);
        var aggregatedAt = await RequireAggregatedAtAsync(cancellationToken).ConfigureAwait(false);
        var page = await store.ListDataQualityIssuesAsync(scope, filter, query.Page, cancellationToken).ConfigureAwait(false);
        var severities = await SeverityByIssueCodeAsync(cancellationToken).ConfigureAwait(false);
        var units = await AdminUnitsAsync(page.Items, cancellationToken).ConfigureAwait(false);
        var data = new JsonArray();
        foreach (var row in page.Items)
        {
            data.Add((JsonNode)IssueJson(row, severities, units));
        }

        var meta = Json.PageMeta(query.Page, page.TotalItems);
        meta["aggregated_at"] = Json.Time(aggregatedAt);
        await RecordQueryAsync(actor, "data_quality_issues", new JsonObject
        {
            ["issue_code"] = query.IssueCode,
            ["admin_unit_code"] = query.AdminUnitCode,
            ["severity"] = query.Severity,
            ["status"] = query.Status,
        }, cancellationToken).ConfigureAwait(false);
        return Json.Envelope(data, meta);
    }

    /// <summary>GET /admin/data-quality/issues/{id}: chi tiết một bản ghi lệch trong phạm vi. Role thống kê bị từ chối.</summary>
    public async Task<JsonObject> GetIssueAsync(DataScopeContext scope, OfficerActor actor, Guid id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(actor);
        RejectStatisticsOfficer(actor);
        var aggregatedAt = await RequireAggregatedAtAsync(cancellationToken).ConfigureAwait(false);
        var row = await store.FindDataQualityIssueAsync(scope, id, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var severities = await SeverityByIssueCodeAsync(cancellationToken).ConfigureAwait(false);
        var units = await AdminUnitsAsync([row], cancellationToken).ConfigureAwait(false);
        await RecordQueryAsync(actor, "data_quality_issue_detail", new JsonObject { ["id"] = id.ToString("D") }, cancellationToken).ConfigureAwait(false);
        return Json.Envelope(IssueJson(row, severities, units), new JsonObject { ["aggregated_at"] = Json.Time(aggregatedAt) });
    }

    /// <summary>GET /admin/data-quality/summary: số liệu tổng hợp không có định danh; role thống kê được phép.</summary>
    public async Task<JsonObject> SummaryAsync(DataScopeContext scope, OfficerActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(actor);
        var aggregatedAt = await RequireAggregatedAtAsync(cancellationToken).ConfigureAwait(false);
        var summary = await store.DataQualitySummaryAsync(scope, cancellationToken).ConfigureAwait(false);
        var severities = await SeverityByIssueCodeAsync(cancellationToken).ConfigureAwait(false);
        var counts = summary.ByIssueCode.ToDictionary(c => c.IssueCode, StringComparer.Ordinal);
        var byCode = new JsonArray();
        foreach (var code in Enum.GetValues<SyncErrorCode>())
        {
            var text = EnumText.Of(code);
            var count = counts.GetValueOrDefault(text);
            byCode.Add((JsonNode)new JsonObject
            {
                ["issue_code"] = text,
                ["severity"] = EnumText.Of(severities.GetValueOrDefault(text, DataQualitySeverity.Medium)),
                ["open_count"] = count?.OpenCount ?? 0,
                ["blocks_transaction"] = (count?.BlockingCount ?? 0) > 0,
            });
        }

        var trend = new JsonArray();
        foreach (var (month, detectedCount) in summary.Trend)
        {
            trend.Add((JsonNode)new JsonObject { ["month"] = month, ["detected_count"] = detectedCount });
        }

        var data = new JsonObject
        {
            ["open_issue_count"] = summary.OpenIssueCount,
            ["blocking_issue_count"] = summary.BlockingIssueCount,
            ["by_issue_code"] = byCode,
            ["trend"] = trend,
        };
        await RecordQueryAsync(actor, "data_quality_summary", new JsonObject(), cancellationToken).ConfigureAwait(false);
        return Json.Envelope(data, new JsonObject { ["aggregated_at"] = Json.Time(aggregatedAt) });
    }

    private static void RejectStatisticsOfficer(OfficerActor actor)
    {
        if (actor.HasRole(OfficerActor.StatisticsOfficerRole))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }
    }

    private async Task<DataQualityIssueFilter> ParseFilterAsync(
        string? issueCode, string? adminUnitCode, string? severity, string? status, CancellationToken cancellationToken)
    {
        string? code = null;
        if (issueCode is not null)
        {
            code = EnumText.Parse<SyncErrorCode>(issueCode) is { } parsed
                ? EnumText.Of(parsed)
                : throw Invalid("issue_code");
        }

        string? statusText = null;
        if (status is not null)
        {
            statusText = SyncErrorStatuses.Contains(status, StringComparer.Ordinal) ? status : throw Invalid("status");
        }

        DataQualitySeverity? severityFilter = null;
        if (severity is not null)
        {
            severityFilter = EnumText.Parse<DataQualitySeverity>(severity) ?? throw Invalid("severity");
        }

        List<string> codes = code is null ? [] : [code];
        if (severityFilter is { } wanted)
        {
            var severities = await SeverityByIssueCodeAsync(cancellationToken).ConfigureAwait(false);
            var matching = Enum.GetValues<SyncErrorCode>()
                .Select(EnumText.Of)
                .Where(c => severities.GetValueOrDefault(c, DataQualitySeverity.Medium) == wanted && (code is null || c == code))
                .ToList();
            codes = matching;
            if (codes.Count == 0)
            {
                codes = ["__none__"];
            }
        }

        return new DataQualityIssueFilter(codes, adminUnitCode, statusText);
    }

    private async Task<Dictionary<string, DataQualitySeverity>> SeverityByIssueCodeAsync(CancellationToken cancellationToken)
    {
        var thresholds = await repository.ListAllThresholdsAsync(cancellationToken).ConfigureAwait(false);
        var map = new Dictionary<string, DataQualitySeverity>(StringComparer.Ordinal);
        foreach (var threshold in thresholds.Where(t => t.IsActive))
        {
            var code = EnumText.Of(threshold.FlagErrorCode);
            if (!map.TryGetValue(code, out var current) || threshold.Severity > current)
            {
                map[code] = threshold.Severity;
            }
        }

        foreach (var code in Enum.GetValues<SyncErrorCode>().Select(EnumText.Of))
        {
            map.TryAdd(code, DataQualitySeverity.Medium);
        }

        return map;
    }

    private async Task<Dictionary<string, DimensionRef>> AdminUnitsAsync(IReadOnlyList<DataQualityIssueRow> rows, CancellationToken cancellationToken)
    {
        var codes = rows.Where(r => r.AdminUnitCode is not null).Select(r => r.AdminUnitCode!).Distinct(StringComparer.Ordinal).ToList();
        if (codes.Count == 0)
        {
            return new Dictionary<string, DimensionRef>(StringComparer.Ordinal);
        }

        return (await store.AdminUnitsAsync(codes, cancellationToken).ConfigureAwait(false)).ToDictionary(u => u.Code, StringComparer.Ordinal);
    }

    private JsonObject IssueJson(DataQualityIssueRow row, IReadOnlyDictionary<string, DataQualitySeverity> severities, IReadOnlyDictionary<string, DimensionRef> units)
    {
        var id = row.Id.ToString("D");
        return new JsonObject
        {
            ["id"] = id,
            ["sync_error_id"] = id,
            ["issue_code"] = row.IssueCode,
            ["severity"] = EnumText.Of(severities.GetValueOrDefault(row.IssueCode, DataQualitySeverity.Medium)),
            ["parcel_code"] = row.ParcelCode,
            ["admin_unit"] = row.AdminUnitCode is { } unitCode ? Json.AdminUnitRef(unitCode, units.GetValueOrDefault(unitCode), legacyNames) : null,
            ["platform_value"] = null,
            ["external_value"] = null,
            ["detected_at"] = Json.Time(row.DetectedAt),
            ["occurrence_count"] = row.OccurrenceCount,
            ["status"] = row.Status,
            ["blocks_transaction"] = row.LockedParcel,
        };
    }

    private async Task<DateTimeOffset> RequireAggregatedAtAsync(CancellationToken cancellationToken) =>
        await store.AggregatedAtAsync(cancellationToken).ConfigureAwait(false)
        ?? throw new GdddException(ErrorCodes.IntegrationUnavailable, "Kho báo cáo chưa có lần tổng hợp nào.");

    private async Task RecordQueryAsync(OfficerActor actor, string report, JsonObject filters, CancellationToken cancellationToken)
    {
        repository.RecordAudit(
            new AuditEntry
            {
                Category = AuditCategory.DataAccess,
                ActionCode = AdminReportQueries.QueryActionCode,
                ActionLabel = "Truy vấn báo cáo thống kê",
                ActorRoleCode = actor.AuthorityRole,
                TargetType = "data_quality_query",
                TargetLabel = report,
                ClientIp = actor.ClientIp,
                UserAgent = actor.UserAgent,
                SessionId = actor.SessionId,
                SourceService = AdminReportQueries.SourceService,
                Details = new JsonObject { ["report"] = report, ["filters"] = filters },
            },
            actor.ToEventActor(),
            actor.RequestId,
            time.GetUtcNow());
        await repository.SaveAsync(cancellationToken).ConfigureAwait(false);
    }

    private static GdddException Invalid(string field) =>
        new(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, "invalid_value")]);
}
