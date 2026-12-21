using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Reporting.Api.Security;
using Gddd.Reporting.Application;
using Gddd.Reporting.Application.Commands;
using Gddd.Reporting.Application.Queries;
using Gddd.Reporting.Domain;
using static Gddd.Reporting.Api.Endpoints.RequestReader;

namespace Gddd.Reporting.Api.Endpoints;

/// <summary>Endpoint REST theo contracts/openapi/reporting-service.openapi.yaml, gốc /api/v1 (servers của hợp đồng).</summary>
public static class ReportingEndpoints
{
    /// <summary>Gốc đường dẫn.</summary>
    public const string Prefix = "/api/v1";

    /// <summary>Gắn mọi endpoint.</summary>
    public static void MapReportingEndpoints(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        var app = routes.MapGroup(Prefix);
        MapReports(app);
        MapExports(app);
        MapPeriodicReports(app);
        MapDataQuality(app);
        MapPublic(app);
    }

    private static IResult Ok(JsonObject body, int status = StatusCodes.Status200OK) =>
        Results.Json(body, ReportingJsonContext.Default.JsonObject, statusCode: status);

    // additionalProperties: false của lược đồ thân (task T4.C2 phần D).
    private static void RequireOnly(JsonObject body, params string[] allowed)
    {
        foreach (var (key, _) in body)
        {
            if (!allowed.Contains(key, StringComparer.Ordinal))
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(key, "unknown_field")]);
            }
        }
    }

    // Thao tác ký, tạo mới có Idempotency-Key bắt buộc (docs/04 mục 1.6).
    private static void RequireIdempotencyKey(HttpContext http)
    {
        if (Header(http, "Idempotency-Key") is null)
        {
            throw new GdddException(ErrorCodes.IdempotencyKeyRequired);
        }
    }

    private static void MapReports(IEndpointRouteBuilder app)
    {
        app.MapGet("/admin/dashboard", async (HttpContext http, AdminReportQueries q) =>
            Ok(await q.DashboardAsync(OfficerPermissionFilter.Scope(http), OfficerPermissionFilter.Actor(http), Period(http), http.RequestAborted)))
            .RequireOfficerPermission(ReportingPermissions.ReportRead);

        app.MapGet("/admin/reports/by-admin-unit", async (HttpContext http, AdminReportQueries q) =>
        {
            var grouping = Text(http, "group_by") switch
            {
                null or "admin_unit" => AreaGrouping.AdminUnit,
                "registry_branch" => AreaGrouping.RegistryBranch,
                "legacy_province" => AreaGrouping.LegacyProvince,
                _ => throw Invalid("group_by"),
            };
            return Ok(await q.ByAreaAsync(
                OfficerPermissionFilter.Scope(http), OfficerPermissionFilter.Actor(http), grouping, Period(http),
                Text(http, "legacy_province_code"), Uuid(http, "registry_branch_id"), Page(http), Text(http, "sort") ?? "-case_count", http.RequestAborted));
        }).RequireOfficerPermission(ReportingPermissions.ReportRead);

        app.MapGet("/admin/reports/case-volume", async (HttpContext http, AdminReportQueries q) =>
            Ok(await q.CaseVolumeAsync(OfficerPermissionFilter.Scope(http), OfficerPermissionFilter.Actor(http), Period(http), http.RequestAborted)))
            .RequireOfficerPermission(ReportingPermissions.ReportRead);

        app.MapGet("/admin/reports/by-case-type", async (HttpContext http, AdminReportQueries q) =>
            Ok(await q.ByCaseTypeAsync(OfficerPermissionFilter.Scope(http), OfficerPermissionFilter.Actor(http), Period(http), http.RequestAborted)))
            .RequireOfficerPermission(ReportingPermissions.ReportRead);

        app.MapGet("/admin/reports/article55-pass-rate", async (HttpContext http, AdminReportQueries q) =>
            Ok(await q.Article55Async(OfficerPermissionFilter.Scope(http), OfficerPermissionFilter.Actor(http), Period(http), http.RequestAborted)))
            .RequireOfficerPermission(ReportingPermissions.ReportRead);

        app.MapGet("/admin/reports/revenue", async (HttpContext http, AdminReportQueries q) =>
            Ok(await q.RevenueAsync(OfficerPermissionFilter.Scope(http), OfficerPermissionFilter.Actor(http), Period(http), http.RequestAborted)))
            .RequireOfficerPermission(ReportingPermissions.ReportRead);

        app.MapGet("/admin/reports/processing-time", async (HttpContext http, AdminReportQueries q) =>
        {
            var scope = OfficerPermissionFilter.Scope(http);
            var unit = Text(http, "admin_unit_code");

            // Phường xã ngoài phạm vi: từ chối, không trả số 0 như thể không có hồ sơ.
            if (unit is not null && !scope.Covers(unit))
            {
                throw new GdddException(ErrorCodes.DataScopeDenied);
            }

            var query = ReportPeriodQuery.Create(Date(http, "from"), Date(http, "to"), Many(http, "case_type"), unit, "from", "to");
            return Ok(await q.ProcessingTimeAsync(scope, OfficerPermissionFilter.Actor(http), query, http.RequestAborted));
        }).RequireOfficerPermission(ReportingPermissions.ReportRead);
    }

    private static ReportPeriodQuery Period(HttpContext http) =>
        ReportPeriodQuery.Create(Date(http, "period_from"), Date(http, "period_to"), Many(http, "case_type"));

    private static void MapExports(IEndpointRouteBuilder app)
    {
        app.MapPost("/admin/exports", async (HttpContext http, ExportCommands c) =>
        {
            var body = await BodyAsync(http);
            foreach (var (key, _) in body)
            {
                // additionalProperties: false.
                if (key is not ("report_code" or "filters" or "format" or "purpose"))
                {
                    throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(key, "unknown_field")]);
                }
            }

            var filters = body["filters"] switch
            {
                null => null,
                JsonObject o => o,
                _ => throw Invalid("filters"),
            };
            var result = await c.CreateAsync(
                OfficerPermissionFilter.Scope(http),
                OfficerPermissionFilter.Actor(http),
                new CreateExportCommand(String(body, "report_code", true)!, String(body, "format", true)!, filters, String(body, "purpose")),
                http.RequestAborted);
            return Ok(result.Body, StatusCodes.Status201Created);
        }).RequireOfficerPermission(ReportingPermissions.ExportSmall, ReportingPermissions.ExportLarge);

        app.MapGet("/admin/exports/{id:guid}", async (Guid id, HttpContext http, ExportCommands c) =>
            Ok(await c.GetAsync(OfficerPermissionFilter.Actor(http), id, http.RequestAborted)))
            .RequireOfficerPermission(ReportingPermissions.ExportSmall, ReportingPermissions.ExportLarge, ReportingPermissions.ExportApprove);

        app.MapPost("/admin/exports/{id:guid}/approve", async (Guid id, HttpContext http, ExportCommands c) =>
        {
            var body = await BodyAsync(http);
            RequireOnly(body, "decision", "note");
            return Ok(await c.DecideAsync(OfficerPermissionFilter.Actor(http), id, String(body, "decision", true)!, String(body, "note"), http.RequestAborted));
        }).RequireOfficerPermission(ReportingPermissions.ExportApprove);

        app.MapGet("/admin/exports/{id:guid}/download", async (Guid id, HttpContext http, ExportCommands c) =>
            Ok(await c.DownloadAsync(OfficerPermissionFilter.Actor(http), id, http.RequestAborted)))
            .RequireOfficerPermission(ReportingPermissions.ExportSmall, ReportingPermissions.ExportLarge);
    }

    private static void MapPeriodicReports(IEndpointRouteBuilder app)
    {
        app.MapGet("/admin/periodic-reports", async (HttpContext http, PeriodicReportCommands c) =>
            Ok(await c.ListAsync(Page(http), http.RequestAborted)))
            .RequireOfficerPermission(ReportingPermissions.PeriodicRead);

        app.MapGet("/admin/periodic-reports/{id:guid}", async (Guid id, HttpContext http, PeriodicReportCommands c) =>
            Ok(await c.GetAsync(id, http.RequestAborted)))
            .RequireOfficerPermission(ReportingPermissions.PeriodicRead);

        app.MapPost("/admin/periodic-reports/{id:guid}/prepare", async (Guid id, HttpContext http, PeriodicReportCommands c) =>
        {
            var body = await BodyAsync(http);
            RequireOnly(body, "notes");
            PeriodicReportCommands.RequireIfMatch(Header(http, "If-Match"));
            return Ok(await c.PrepareAsync(OfficerPermissionFilter.Actor(http), id, Header(http, "If-Match"), String(body, "notes"), http.RequestAborted));
        }).RequireOfficerPermission(ReportingPermissions.PeriodicPrepare);

        // QT-PP9: bản điều chỉnh của kỳ đã chốt.
        app.MapPost("/admin/periodic-reports/{id:guid}/adjustments", async (Guid id, HttpContext http, PeriodicReportCommands c) =>
        {
            RequireIdempotencyKey(http);
            var body = await BodyAsync(http);
            RequireOnly(body, "adjust_reason");
            return Ok(await c.AdjustAsync(OfficerPermissionFilter.Actor(http), id, String(body, "adjust_reason"), http.RequestAborted), StatusCodes.Status201Created);
        }).RequireOfficerPermission(ReportingPermissions.PeriodicPrepare);

        app.MapPost("/admin/periodic-reports/{id:guid}/finalize", async (Guid id, HttpContext http, PeriodicReportCommands c) =>
        {
            RequireIdempotencyKey(http);
            var body = await BodyAsync(http);
            RequireOnly(body, "signature");
            PeriodicReportCommands.RequireIfMatch(Header(http, "If-Match"));
            return Ok(await c.FinalizeAsync(OfficerPermissionFilter.Actor(http), id, Header(http, "If-Match"), body, http.RequestAborted));
        }).RequireOfficerPermission(ReportingPermissions.PeriodicFinalize);

        app.MapGet("/admin/periodic-report-schedules", async (HttpContext http, PeriodicReportCommands c) =>
            Ok(await c.ListSchedulesAsync(Page(http), http.RequestAborted)))
            .RequireOfficerPermission(ReportingPermissions.PeriodicRead);

        app.MapPut("/admin/periodic-report-schedules/{code}", async (string code, HttpContext http, PeriodicReportCommands c, IReportingRepository repository) =>
        {
            var body = await BodyAsync(http);
            var current = await repository.FindScheduleAsync(code, http.RequestAborted) ?? throw new GdddException(ErrorCodes.NotFound);

            // Trường vắng mặt giữ giá trị hiện hành; code trong thân (nếu có) phải trùng đường dẫn.
            if (String(body, "code") is { } bodyCode && !string.Equals(bodyCode, code, StringComparison.Ordinal))
            {
                throw Invalid("code");
            }

            var frequency = String(body, "frequency") is { } f
                ? EnumText.Parse<ReportFrequency>(f) ?? throw Invalid("frequency")
                : current.Frequency;
            var change = new ScheduleChange(
                String(body, "name") ?? current.Name,
                frequency,
                Integer(body, "due_offset_days") ?? current.DueOffsetDays,
                Integer(body, "reminder_before_days") ?? current.ReminderBeforeDays,
                String(body, "recipient_label") ?? current.RecipientLabel,
                body.ContainsKey("template_code") ? String(body, "template_code") : current.TemplateCode,
                String(body, "scope_kind") ?? current.ScopeKind,
                Bool(body, "requires_signature") ?? current.RequiresSignature,
                Bool(body, "is_active") ?? current.IsActive,
                body.ContainsKey("legal_basis") ? String(body, "legal_basis") : current.LegalBasis);
            return Ok(await c.UpdateScheduleAsync(OfficerPermissionFilter.Actor(http), code, Header(http, "If-Match"), change, http.RequestAborted));
        }).RequireOfficerPermission(ReportingPermissions.PeriodicScheduleUpdate);
    }

    private static void MapDataQuality(IEndpointRouteBuilder app)
    {
        // Ba đường đọc đọc fact_sync_error từ CDC/dbt (QT-DQ7), lọc phạm vi ở tầng truy vấn; role thống kê chỉ đọc
        // tổng hợp (QT-DQ3). Resolve vẫn 503 tới khi CC-234 chốt kênh chuyển tiếp.
        app.MapGet("/admin/data-quality/issues", async (HttpContext http, DataQualityCommands c) =>
        {
            var query = new DataQualityIssueQuery(
                Page(http), Text(http, "issue_code"), Text(http, "admin_unit_code"), Text(http, "severity"), Text(http, "status"));
            return Ok(await c.ListIssuesAsync(
                OfficerPermissionFilter.Scope(http), OfficerPermissionFilter.Actor(http), query, http.RequestAborted));
        }).RequireOfficerPermission(ReportingPermissions.DataQualityRead);

        app.MapGet("/admin/data-quality/issues/{id:guid}", async (Guid id, HttpContext http, DataQualityCommands c) =>
            Ok(await c.GetIssueAsync(
                OfficerPermissionFilter.Scope(http), OfficerPermissionFilter.Actor(http), id, http.RequestAborted)))
            .RequireOfficerPermission(ReportingPermissions.DataQualityRead);

        app.MapPost("/admin/data-quality/issues/{id:guid}/resolve", IResult (Guid id) => throw DataQualityCommands.IssuesNotConnected())
            .RequireOfficerPermission(ReportingPermissions.DataQualityResolve);

        app.MapGet("/admin/data-quality/summary", async (HttpContext http, DataQualityCommands c) =>
            Ok(await c.SummaryAsync(
                OfficerPermissionFilter.Scope(http), OfficerPermissionFilter.Actor(http), http.RequestAborted)))
            .RequireOfficerPermission(ReportingPermissions.DataQualityRead);

        app.MapGet("/admin/data-quality/thresholds", async (HttpContext http, DataQualityCommands c) =>
            Ok(await c.ListThresholdsAsync(Page(http), http.RequestAborted)))
            .RequireOfficerPermission(ReportingPermissions.DataQualityRead);

        app.MapPut("/admin/data-quality/thresholds/{code}", async (string code, HttpContext http, DataQualityCommands c) =>
        {
            var body = await BodyAsync(http);
            var value = Decimal(body, "value") ?? throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("value", "required")]);
            DataQualitySeverity? severity = String(body, "severity") is { } s ? EnumText.Parse<DataQualitySeverity>(s) ?? throw Invalid("severity") : null;
            var change = new ThresholdChange(value, severity, Bool(body, "blocks_transaction"), Bool(body, "is_active"), String(body, "basis_note"));
            return Ok(await c.UpdateThresholdAsync(OfficerPermissionFilter.Actor(http), code, Header(http, "If-Match"), change, http.RequestAborted));
        }).RequireOfficerPermission(ReportingPermissions.DataQualityThresholdUpdate);
    }

    private static void MapPublic(IEndpointRouteBuilder app)
    {
        app.MapGet("/market-prices", async (HttpContext http, PublicReportQueries q) =>
            Ok(await q.MarketPricesAsync(
                Text(http, "admin_unit_code"), Text(http, "land_type_code"), Date(http, "period_from"), Date(http, "period_to"),
                Int(http, "recent_limit", 0, 0, PublicReportQueries.MaxRecentLimit), http.RequestAborted)))
            .AllowAnonymous();

        app.MapGet("/market-prices/export", async (HttpContext http, PublicReportQueries q) =>
        {
            var csv = await q.MarketPricesCsvAsync(
                Text(http, "admin_unit_code"), Text(http, "land_type_code"), Date(http, "period_from"), Date(http, "period_to"), http.RequestAborted);
            return Results.File(csv, "text/csv; charset=utf-8", "gia-giao-dich-da-cong-bo.csv");
        }).AllowAnonymous();

        app.MapGet("/digitization-coverage", async (HttpContext http, PublicReportQueries q) =>
            Ok(await q.DigitizationCoverageAsync(http.RequestAborted)))
            .AllowAnonymous();
    }
}
