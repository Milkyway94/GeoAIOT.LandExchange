using System.Text.Json.Nodes;
using Gddd.DataScope;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Reporting.Application.Files;
using Gddd.Reporting.Domain;
using Gddd.Time;
using Microsoft.Extensions.Logging;

namespace Gddd.Reporting.Application.Commands;

/// <summary>Thân POST /admin/exports đã đọc.</summary>
/// <param name="ReportCode">report_code.</param>
/// <param name="Format">format.</param>
/// <param name="Filters">filters.</param>
/// <param name="Purpose">purpose.</param>
public sealed record CreateExportCommand(string ReportCode, string Format, JsonObject? Filters, string? Purpose);

/// <summary>Kết quả tạo yêu cầu kết xuất.</summary>
/// <param name="Body">Thân phản hồi.</param>
/// <param name="ApprovalRequired">Vượt ngưỡng, chờ phê duyệt (QT-RP3).</param>
public sealed record CreateExportResult(JsonObject Body, bool ApprovalRequired);

/// <summary>
/// Luồng kết xuất có phê duyệt (docs/04 mục 3.12, QT-RP3, QT-RP4). Quyền kiểm trong service ở mỗi bước (không trông vào
/// gateway); dữ liệu lấy trong phạm vi của người yêu cầu ở tầng truy vấn. Mọi bước ghi audit_log trong cùng giao dịch.
/// </summary>
public sealed partial class ExportCommands(
    IReportingRepository repository,
    ExportBuilder builder,
    IExportFileStorage storage,
    ICaseListExportSource caseListExports,
    ISystemSettings settings,
    IOfficerScopeDirectory scopes,
    ExportOptions options,
    TimeProvider time,
    ILogger<ExportCommands> logger)
{
    private const string TargetType = "report_export_request";

    /// <summary>Số bản ghi tối đa của một tệp case_list (docs/04 QT-RP9, proto CaseExportService).</summary>
    private const int MaxCaseListRows = 5000;

    /// <summary>POST /admin/exports.</summary>
    public async Task<CreateExportResult> CreateAsync(DataScopeContext scope, OfficerActor actor, CreateExportCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        if (!ReportCodes.All.Contains(command.ReportCode))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("report_code", "invalid_value")]);
        }

        if (!ExportFormats.All.Contains(command.Format))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("format", "invalid_value")]);
        }

        EnsureSourcePermission(actor, command.ReportCode);
        if (ReportCodes.RequiresSourceService.Contains(command.ReportCode) && command.ReportCode != ReportCodes.CaseList)
        {
            // Còn CC-180: chưa có kênh lấy dữ liệu chi tiết của service nguồn cho audit_trail, integration_call_log,
            // treasury_reconciliation. case_list đã có kênh qua CaseExportService.ExportCaseList.
            throw new GdddException(ErrorCodes.IntegrationNotConnected, "Kết xuất này cần dữ liệu chi tiết của service khác; kênh lấy dữ liệu chưa có.");
        }

        if (!ExportFormats.Supported.Contains(command.Format))
        {
            // CẦN CHỐT: T4.1-PDF-LIB.
            throw new GdddException(ErrorCodes.ValidationFailed, "Định dạng PDF chưa hỗ trợ.", [new ErrorDetail("format", "not_supported")]);
        }

        var now = time.GetUtcNow();
        var id = Guid.CreateVersion7();
        var filtersJson = (command.Filters ?? []).ToJsonString();
        var isCaseList = command.ReportCode == ReportCodes.CaseList;
        TabularData? table = null;
        int recordCount;
        if (isCaseList)
        {
            // QT-RP3, QT-RP7: chỉ kiểm quyền, bộ lọc, phạm vi và đếm trước khi quyết định phê duyệt; chưa sinh tệp.
            recordCount = await caseListExports.CountAsync(actor.OfficerId, id, command.Format, filtersJson, cancellationToken);
        }
        else
        {
            var filters = ExportFilters.Parse(command.Filters);
            table = await builder.BuildAsync(scope, command.ReportCode, filters, cancellationToken);
            recordCount = table.Rows.Count;
        }

        if (recordCount > options.MaxRows || (isCaseList && recordCount > MaxCaseListRows))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, "Kết xuất quá số dòng tối đa của một tệp; thu hẹp bộ lọc.", [new ErrorDetail("filters", "too_many_rows")]);
        }

        var threshold = await ApprovalThresholdAsync(cancellationToken);
        var needsApproval = ExportRequest.NeedsApproval(recordCount, threshold);
        if (!actor.Has(needsApproval ? ReportingPermissions.ExportLarge : ReportingPermissions.ExportSmall))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }

        var request = ExportRequest.Create(
            id, ExportRequest.NewExportCode(id, VietnamTime.ToDisplay(now)), actor.OfficerId, command.ReportCode,
            filtersJson, command.Format, recordCount, threshold, now);
        repository.AddExport(request);
        if (!needsApproval)
        {
            if (isCaseList)
            {
                await StoreCaseListFileAsync(request, cancellationToken);
            }
            else
            {
                await StoreFileAsync(request, table ?? throw new InvalidOperationException("Thiếu bảng dữ liệu kết xuất."), cancellationToken);
            }
        }

        repository.RecordAudit(Audit(actor, request, "export.request", "Tạo yêu cầu kết xuất dữ liệu", new JsonObject
        {
            ["report_code"] = request.ReportCode,
            ["format"] = request.Format,
            ["filters"] = command.Filters?.DeepClone(),
            ["purpose"] = command.Purpose,
            ["estimated_record_count"] = request.EstimatedRecordCount,
            ["approval_threshold"] = threshold,
            ["status"] = EnumText.Of(request.Status),
        }), actor.ToEventActor(), actor.RequestId, now);
        await repository.SaveAsync(cancellationToken);

        var body = Json.Envelope(new JsonObject
        {
            ["id"] = request.Id.ToString("D"),
            ["export_code"] = request.ExportCode,
            ["status"] = EnumText.Of(request.Status),
            ["estimated_record_count"] = request.EstimatedRecordCount,
            ["includes_personal_data"] = request.IncludesPersonalData,
        });
        if (needsApproval)
        {
            // QT-RP3: không trả tệp, báo cần phê duyệt trong meta.
            body["meta"] = new JsonObject { ["code"] = ErrorCodes.ExportApprovalRequired, ["approval_threshold"] = threshold };
        }

        return new CreateExportResult(body, needsApproval);
    }

    /// <summary>GET /admin/exports/{id}: người yêu cầu, hoặc người có export.approve.</summary>
    public async Task<JsonObject> GetAsync(OfficerActor actor, Guid id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var request = await FindVisibleAsync(actor, id, allowApprover: true, cancellationToken);
        return Json.Envelope(View(request));
    }

    /// <summary>
    /// POST /admin/exports/{id}/approve: thân <c>{"decision": "approve" | "reject", "note": ...}</c> (đề xuất của service;
    /// hợp đồng chưa có lược đồ thân). Người duyệt khác người yêu cầu. Duyệt xong sinh tệp ngay trong phạm vi hiện hành của
    /// người yêu cầu; lỗi sinh tệp thì tác vụ nền thử lại.
    /// </summary>
    public async Task<JsonObject> DecideAsync(OfficerActor actor, Guid id, string decision, string? note, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var request = await repository.FindExportAsync(id, cancellationToken) ?? throw new GdddException(ErrorCodes.NotFound);
        var now = time.GetUtcNow();
        switch (decision)
        {
            case "approve":
                request.Approve(actor.OfficerId, now);
                break;
            case "reject":
                request.Reject(actor.OfficerId, note ?? string.Empty, now);
                break;
            default:
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("decision", "invalid_value")]);
        }

        repository.RecordAudit(Audit(actor, request, decision == "approve" ? "export.approve" : "export.reject",
            decision == "approve" ? "Phê duyệt yêu cầu kết xuất" : "Từ chối yêu cầu kết xuất",
            new JsonObject { ["requested_by"] = request.RequestedBy.ToString("D"), ["note"] = note, ["estimated_record_count"] = request.EstimatedRecordCount }),
            actor.ToEventActor(), actor.RequestId, now);
        await repository.SaveAsync(cancellationToken);

        if (request.Status == ExportRequestStatus.Approved)
        {
            await GenerateAsync(request, threshold: null, cancellationToken);
        }

        return Json.Envelope(View(request));
    }

    /// <summary>
    /// GET /admin/exports/{id}/download: chỉ người yêu cầu (tệp dựng trong phạm vi của người đó). Mỗi lần tải ghi audit_log
    /// mã report.download, is_sensitive theo includes_personal_data (QT-RP4), cùng giao dịch với download_count.
    /// </summary>
    public async Task<JsonObject> DownloadAsync(OfficerActor actor, Guid id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var request = await FindVisibleAsync(actor, id, allowApprover: false, cancellationToken);
        var now = time.GetUtcNow();
        request.RegisterDownload(now);
        var audit = Audit(actor, request, "report.download", "Tải tệp kết xuất", new JsonObject
        {
            ["download_count"] = request.DownloadCount,
            ["actual_record_count"] = request.ActualRecordCount,
        }) with
        { IsSensitive = request.IncludesPersonalData };
        repository.RecordAudit(audit, actor.ToEventActor(), actor.RequestId, now);
        await repository.SaveAsync(cancellationToken);
        var url = storage.PresignGet(request.FileKey!, options.DownloadUrlLifetime, now, request.ExportCode + "." + request.Format);
        return Json.Envelope(new JsonObject
        {
            ["url"] = url.ToString(),
            ["expires_at"] = Json.Time(now + options.DownloadUrlLifetime),
            ["file_name"] = request.ExportCode + "." + request.Format,
        });
    }

    /// <summary>Tác vụ nền: sinh tệp cho yêu cầu đã duyệt (hoặc yêu cầu nhỏ còn dở). Trả số yêu cầu đã xử lý.</summary>
    public async Task<int> GeneratePendingAsync(int limit, CancellationToken cancellationToken)
    {
        var threshold = await ApprovalThresholdAsync(cancellationToken);
        var processed = 0;
        foreach (var request in await repository.ListGeneratableExportsAsync(limit, cancellationToken))
        {
            if (request.CanGenerate(threshold))
            {
                await GenerateAsync(request, threshold, cancellationToken);
                processed++;
            }
        }

        return processed;
    }

    private async Task GenerateAsync(ExportRequest request, int? threshold, CancellationToken cancellationToken)
    {
        if (threshold is { } t && !request.CanGenerate(t))
        {
            return;
        }

        var now = time.GetUtcNow();
        try
        {
            if (request.ReportCode == ReportCodes.CaseList)
            {
                await StoreCaseListFileAsync(request, cancellationToken);
            }
            else
            {
                var scope = await scopes.GetScopeAsync(request.RequestedBy, cancellationToken);
                var filters = ExportFilters.Parse(JsonNode.Parse(request.Filters) as JsonObject);
                var table = await builder.BuildAsync(scope, request.ReportCode, filters, cancellationToken);
                await StoreFileAsync(request, table, cancellationToken);
            }
        }
        catch (GdddException ex) when (ex.Definition.Code is not ErrorCodes.IntegrationUnavailable)
        {
            LogGenerationFailed(logger, request.Id, ex.Definition.Code);
            request.Fail();
        }

        repository.RecordAudit(new AuditEntry
        {
            Category = AuditCategory.Export,
            ActionCode = "export.generate",
            ActionLabel = "Sinh tệp kết xuất",
            TargetType = TargetType,
            TargetId = request.Id,
            TargetLabel = request.ExportCode,
            SourceService = Queries.AdminReportQueries.SourceService,
            IsSensitive = request.IncludesPersonalData,
            Details = new JsonObject { ["status"] = EnumText.Of(request.Status), ["actual_record_count"] = request.ActualRecordCount },
        }, EventActor.System("reporting-service:export-generator"), null, now);
        await repository.SaveAsync(cancellationToken);
    }

    private async Task StoreCaseListFileAsync(ExportRequest request, CancellationToken cancellationToken)
    {
        var file = await caseListExports.ExportAsync(request.RequestedBy, request.Id, request.Format, request.Filters, cancellationToken);
        var key = "exports/" + request.Id.ToString("D") + "." + request.Format;
        await storage.PutAsync(key, file.Content, file.ContentType, cancellationToken);
        request.Complete(key, file.RowCount, time.GetUtcNow(), options.FileLifetime);
    }

    private async Task StoreFileAsync(ExportRequest request, TabularData table, CancellationToken cancellationToken)
    {
        var (content, contentType) = request.Format == ExportFormats.Xlsx
            ? (XlsxWriter.Write(table), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")
            : (CsvWriter.Write(table), "text/csv; charset=utf-8");
        var key = "exports/" + request.Id.ToString("D") + "." + request.Format;
        await storage.PutAsync(key, content, contentType, cancellationToken);
        request.Complete(key, table.Rows.Count, time.GetUtcNow(), options.FileLifetime);
    }

    private async Task<int> ApprovalThresholdAsync(CancellationToken cancellationToken)
    {
        var values = await settings.GetIntsAsync([ExportOptions.ApprovalSettingKey], cancellationToken);
        return values.TryGetValue(ExportOptions.ApprovalSettingKey, out var v) && v >= 0 ? v : ExportOptions.DefaultApprovalThreshold;
    }

    private async Task<ExportRequest> FindVisibleAsync(OfficerActor actor, Guid id, bool allowApprover, CancellationToken cancellationToken)
    {
        var request = await repository.FindExportAsync(id, cancellationToken);

        // Không lộ yêu cầu của người khác có tồn tại hay không.
        if (request is null || (request.RequestedBy != actor.OfficerId && !(allowApprover && actor.Has(ReportingPermissions.ExportApprove))))
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        return request;
    }

    /// <summary>
    /// Điều kiện quyền theo nguồn dữ liệu (docs/04 mục 3.12, reporting V003, V004): mã tổng hợp cần report.read; case_list
    /// cần case.list; treasury_reconciliation cần treasury.reconcile.read; integration_call_log cần integration.log.export;
    /// audit_trail chỉ tạo qua POST /admin/audit-logs/export. Kết xuất có dữ liệu cá nhân thì quản trị hệ thống không tạo
    /// được (ràng buộc 9).
    /// </summary>
    private static void EnsureSourcePermission(OfficerActor actor, string reportCode)
    {
        var required = reportCode switch
        {
            ReportCodes.CaseList => ReportingPermissions.CaseList,
            ReportCodes.TreasuryReconciliation => ReportingPermissions.TreasuryReconcileRead,
            ReportCodes.IntegrationCallLog => ReportingPermissions.IntegrationLogExport,
            ReportCodes.AuditTrail => null,
            _ => ReportingPermissions.ReportRead,
        };
        if (required is null || !actor.Has(required)
            || (ReportCodes.IncludesPersonalData(reportCode) && actor.HasRole(DataScopeContext.SystemAdminRole)))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }
    }

    private static AuditEntry Audit(OfficerActor actor, ExportRequest request, string actionCode, string label, JsonObject details) => new()
    {
        Category = AuditCategory.Export,
        ActionCode = actionCode,
        ActionLabel = label,
        ActorRoleCode = actor.AuthorityRole,
        TargetType = TargetType,
        TargetId = request.Id,
        TargetLabel = request.ExportCode,
        ClientIp = actor.ClientIp,
        UserAgent = actor.UserAgent,
        SessionId = actor.SessionId,
        SourceService = Queries.AdminReportQueries.SourceService,
        Details = details,
    };

    private static JsonObject View(ExportRequest r) => new()
    {
        ["id"] = r.Id.ToString("D"),
        ["export_code"] = r.ExportCode,
        ["report_code"] = r.ReportCode,
        ["format"] = r.Format,
        ["status"] = EnumText.Of(r.Status),
        ["estimated_record_count"] = r.EstimatedRecordCount,
        ["actual_record_count"] = r.ActualRecordCount,
        ["includes_personal_data"] = r.IncludesPersonalData,
        ["requested_by"] = new JsonObject { ["id"] = r.RequestedBy.ToString("D") },
        ["approved_by"] = r.ApprovedBy is { } a ? new JsonObject { ["id"] = a.ToString("D") } : null,
        ["approved_at"] = Json.Time(r.ApprovedAt),
        ["reject_note"] = r.RejectNote,
        ["download_count"] = r.DownloadCount,
        ["completed_at"] = Json.Time(r.CompletedAt),
        ["expires_at"] = Json.Time(r.ExpiresAt),
        ["created_at"] = Json.Time(r.CreatedAt),
        ["version"] = r.Version,
    };

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sinh tệp kết xuất {ExportId} lỗi: {Code}")]
    private static partial void LogGenerationFailed(ILogger logger, Guid exportId, string code);
}
