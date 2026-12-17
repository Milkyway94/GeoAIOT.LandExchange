using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Gddd.DataScope;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Reporting.Application.Queries;
using Gddd.Reporting.Domain;
using Gddd.Signing;
using Gddd.Time;

namespace Gddd.Reporting.Application.Commands;

/// <summary>
/// Báo cáo định kỳ (docs/04 mục 3.25): danh sách, chi tiết, lập số liệu, chốt và ký. Đọc theo phạm vi dữ liệu ở tầng truy
/// vấn (QT-PP5). Chốt ghi audit_log kèm người lập, người chốt và bản ghi ghi mốc <c>periodic_report_finalize</c> trong cùng
/// giao dịch (QT-PP6, ràng buộc 6).
/// </summary>
public sealed class PeriodicReportCommands(
    IReportingRepository repository,
    IReportStore store,
    ISignatureVerifier signatures,
    ReportDefinitionsOptions definitions,
    LegacyProvinceNameOptions legacyNames,
    TimeProvider time)
{
    /// <summary>Mã thao tác ghi nhật ký và ký của bước chốt.</summary>
    public const string FinalizeAction = "periodic_report.finalize";

    /// <summary>Mã thao tác lập số liệu.</summary>
    public const string PrepareAction = "periodic_report.prepare";

    /// <summary>Mã thao tác lập bản điều chỉnh (QT-PP9).</summary>
    public const string AdjustAction = "periodic_report.adjust";

    /// <summary>Sự kiện kỳ quá hạn nộp (QT-PP7, contracts/events periodic_report.overdue, topic gddd.domain.periodic_report).</summary>
    public const string OverdueEvent = "periodic_report.overdue";

    /// <summary>Độ dài tối thiểu của adjust_reason (OpenAPI minLength 10).</summary>
    public const int AdjustReasonMinLength = 10;

    private const string TargetType = "periodic_report";

    /// <summary>GET /admin/periodic-reports.</summary>
    public async Task<JsonObject> ListAsync(PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var result = await repository.ListPeriodicReportsAsync(page, cancellationToken);
        var units = await UnitsAsync(result.Items, cancellationToken);
        var items = new JsonArray();
        foreach (var report in result.Items)
        {
            items.Add((JsonNode)View(report, units));
        }

        return Json.Envelope(items, Json.PageMeta(page, result.TotalItems));
    }

    /// <summary>GET /admin/periodic-reports/{id}; ngoài phạm vi như không tồn tại (404).</summary>
    public async Task<JsonObject> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var report = await repository.FindPeriodicReportAsync(id, cancellationToken) ?? throw new GdddException(ErrorCodes.NotFound);
        return Json.Envelope(View(report, await UnitsAsync([report], cancellationToken)));
    }

    /// <summary>
    /// POST /admin/periodic-reports/{id}/prepare: tính số liệu tổng hợp của kỳ từ kho báo cáo trong phạm vi của kỳ, kèm
    /// ghi chú của người lập (thân <c>{"notes": ...}</c>, đề xuất của service). Kỳ đã chốt: 422 CASE_INVALID_TRANSITION.
    /// </summary>
    public async Task<JsonObject> PrepareAsync(OfficerActor actor, Guid id, string? ifMatch, string? notes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var report = await repository.FindPeriodicReportAsync(id, cancellationToken) ?? throw new GdddException(ErrorCodes.NotFound);
        ExpectVersion(report, ifMatch);
        if (report.IsClosed)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, "Kỳ báo cáo đã chốt, không sửa được; lập bản điều chỉnh kỳ đó.");
        }

        var figures = await ComputeFiguresAsync(report, actor, notes, cancellationToken);
        var now = time.GetUtcNow();
        report.Prepare(actor.OfficerId, figures.ToJsonString(), now);
        repository.RecordAudit(new AuditEntry
        {
            Category = AuditCategory.DataEdit,
            ActionCode = PrepareAction,
            ActionLabel = "Lập số liệu kỳ báo cáo định kỳ",
            ActorRoleCode = actor.AuthorityRole,
            TargetType = TargetType,
            TargetId = report.Id,
            TargetLabel = report.ScheduleCode + " " + report.PeriodLabel,
            AdminUnitCode = report.ScopeAdminUnitCode,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = AdminReportQueries.SourceService,
            Details = new JsonObject { ["figures_sha256"] = Sha256(figures), ["status"] = EnumText.Of(report.Status) },
        }, actor.ToEventActor(), actor.RequestId, now);
        await repository.SaveAsync(cancellationToken);
        return Json.Envelope(View(report, await UnitsAsync([report], cancellationToken)));
    }

    /// <summary>
    /// POST /admin/periodic-reports/{id}/finalize. Thứ tự (QT-SIG4): phạm vi và quyền (đã kiểm), điều kiện chốt (người chốt
    /// khác người lập, QT-PP1), chữ ký (QT-PP2, QT-SIG1), rồi mới ghi. Gọi lại bởi chính người đã chốt (cùng Idempotency-Key)
    /// trả lại kết quả, không kiểm chữ ký lần nữa.
    /// </summary>
    public async Task<JsonObject> FinalizeAsync(OfficerActor actor, Guid id, string? ifMatch, JsonObject body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(body);
        var report = await repository.FindPeriodicReportAsync(id, cancellationToken) ?? throw new GdddException(ErrorCodes.NotFound);
        if (report.Status == PeriodicReportStatus.Finalized && report.FinalizedByOfficerId == actor.OfficerId)
        {
            return Json.Envelope(View(report, await UnitsAsync([report], cancellationToken)));
        }

        ExpectVersion(report, ifMatch);
        report.EnsureCanFinalize(actor.OfficerId);
        var signature = ReadSignature(body) ?? throw new GdddException(ErrorCodes.AuthSignatureRequired);
        SignedAction action;
        try
        {
            action = SignedAction.FromIfMatch(FinalizeAction, TargetType, report.Id.ToString("D"), ifMatch, body);
        }
        catch (ArgumentException ex)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("If-Match", "invalid_value")], innerException: ex);
        }

        var check = await signatures.VerifyAsync(signature, actor.OfficerId, action, cancellationToken);
        if (!check.Valid)
        {
            throw new GdddException(ErrorCodes.AuthSignatureInvalid, details: [new ErrorDetail("signature", check.FailureReason ?? "invalid")]);
        }

        var now = time.GetUtcNow();
        var signatureInfo = new JsonObject
        {
            ["signature_id"] = signature.SignatureId,
            ["certificate_serial"] = signature.CertificateSerial,
            ["signed_at"] = check.SignedAt is { } s ? VietnamTime.ToUtcRfc3339(s) : null,
            ["verified_at"] = VietnamTime.ToUtcRfc3339(now),
            ["signed_digest_sha256"] = Convert.ToHexStringLower(action.Digest()),
        };
        report.Finalize(actor.OfficerId, signatureInfo.ToJsonString(), now);

        // QT-PP9: bản điều chỉnh được chốt thì kỳ gốc chuyển adjusted; số liệu và chữ ký của kỳ gốc giữ nguyên.
        if (report.AdjustsReportId is { } originalId)
        {
            var original = await repository.FindPeriodicReportAsync(originalId, cancellationToken)
                ?? throw new GdddException(ErrorCodes.CaseInvalidTransition, "Không tìm thấy kỳ gốc của bản điều chỉnh.");
            original.MarkAdjusted(now);
        }
        var record = new JsonObject
        {
            ["id"] = report.Id.ToString("D"),
            ["schedule_code"] = report.ScheduleCode,
            ["period_label"] = report.PeriodLabel,
            ["period_from"] = Json.Date(report.PeriodFrom),
            ["period_to"] = Json.Date(report.PeriodTo),
            ["admin_unit_code"] = report.ScopeAdminUnitCode,
            ["registry_branch_id"] = report.RegistryBranchId?.ToString("D"),
            ["figures"] = JsonNode.Parse(report.Figures),
            ["prepared_by_officer_id"] = report.PreparedByOfficerId?.ToString("D"),
            ["finalized_by_officer_id"] = actor.OfficerId.ToString("D"),
            ["finalized_at"] = VietnamTime.ToUtcRfc3339(now),
            ["signature_id"] = signature.SignatureId,
        };
        repository.RecordAudit(new AuditEntry
        {
            Category = AuditCategory.DataEdit,
            ActionCode = FinalizeAction,
            ActionLabel = "Chốt và ký phát hành kỳ báo cáo định kỳ",
            ActorRoleCode = actor.AuthorityRole,
            TargetType = TargetType,
            TargetId = report.Id,
            TargetLabel = report.ScheduleCode + " " + report.PeriodLabel,
            AdminUnitCode = report.ScopeAdminUnitCode,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = AdminReportQueries.SourceService,
            Details = new JsonObject
            {
                // QT-PP6: ghi cả người lập và người chốt.
                ["prepared_by_officer_id"] = report.PreparedByOfficerId?.ToString("D"),
                ["finalized_by_officer_id"] = actor.OfficerId.ToString("D"),
                ["signature_id"] = signature.SignatureId,
                ["figures_sha256"] = Sha256(JsonNode.Parse(report.Figures)!),
                ["adjusts_report_id"] = report.AdjustsReportId?.ToString("D"),
            },
            // Ghi mốc bắt buộc (ràng buộc 6): không có nhánh nào bỏ bản ghi này.
            LedgerRecord = new LedgerRecord(LedgerRecordType.PeriodicReportFinalize, report.Id, TargetType, Sha256(record)),
        }, actor.ToEventActor(), actor.RequestId, now);
        await repository.SaveAsync(cancellationToken);
        return Json.Envelope(View(report, await UnitsAsync([report], cancellationToken)));
    }

    /// <summary>
    /// POST /admin/periodic-reports/{id}/adjustments (QT-PP3, QT-PP9): lập bản điều chỉnh của kỳ đã chốt. Kỳ gốc chưa chốt
    /// hoặc đã có bản điều chỉnh đang lập: 422 CASE_INVALID_TRANSITION; gọi lại với cùng lý do khi bản đang lập là của lần
    /// gọi trước thì trả lại bản đó (Idempotency-Key). Ghi kiểm toán data_edit.
    /// </summary>
    public async Task<JsonObject> AdjustAsync(OfficerActor actor, Guid id, string? adjustReason, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var reason = adjustReason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length < AdjustReasonMinLength)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("adjust_reason", string.IsNullOrEmpty(reason) ? "required" : "min_length")]);
        }

        var original = await repository.FindPeriodicReportAsync(id, cancellationToken) ?? throw new GdddException(ErrorCodes.NotFound);
        if (await repository.FindOpenAdjustmentAsync(original.Id, cancellationToken) is { } open)
        {
            return string.Equals(open.AdjustReason, reason, StringComparison.Ordinal)
                ? Json.Envelope(View(open, await UnitsAsync([open], cancellationToken)))
                : throw new GdddException(ErrorCodes.CaseInvalidTransition, "Kỳ này đã có bản điều chỉnh đang lập.");
        }

        var now = time.GetUtcNow();
        var adjustment = PeriodicReport.CreateAdjustment(original, reason, now);
        repository.AddPeriodicReport(adjustment);
        repository.RecordAudit(new AuditEntry
        {
            Category = AuditCategory.DataEdit,
            ActionCode = AdjustAction,
            ActionLabel = "Lập bản điều chỉnh kỳ báo cáo định kỳ đã chốt",
            ActorRoleCode = actor.AuthorityRole,
            TargetType = TargetType,
            TargetId = adjustment.Id,
            TargetLabel = adjustment.ScheduleCode + " " + adjustment.PeriodLabel,
            AdminUnitCode = adjustment.ScopeAdminUnitCode,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = AdminReportQueries.SourceService,
            Details = new JsonObject { ["adjusts_report_id"] = original.Id.ToString("D"), ["adjust_reason"] = reason },
        }, actor.ToEventActor(), actor.RequestId, now);
        await repository.SaveAsync(cancellationToken);
        return Json.Envelope(View(adjustment, await UnitsAsync([adjustment], cancellationToken)));
    }

    /// <summary>GET /admin/periodic-report-schedules.</summary>
    public async Task<JsonObject> ListSchedulesAsync(PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var result = await repository.ListSchedulesAsync(page, cancellationToken);
        var items = new JsonArray();
        foreach (var s in result.Items)
        {
            items.Add((JsonNode)ScheduleView(s));
        }

        return Json.Envelope(items, Json.PageMeta(page, result.TotalItems));
    }

    /// <summary>PUT /admin/periodic-report-schedules/{code}: If-Match bắt buộc; ghi audit config_change.</summary>
    public async Task<JsonObject> UpdateScheduleAsync(OfficerActor actor, string code, string? ifMatch, ScheduleChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var schedule = await repository.FindScheduleAsync(code, cancellationToken) ?? throw new GdddException(ErrorCodes.NotFound);
        RequireIfMatch(ifMatch);
        ExpectVersion(schedule, ifMatch);
        var before = ScheduleView(schedule);
        schedule.Apply(change);
        var now = time.GetUtcNow();
        repository.RecordAudit(new AuditEntry
        {
            Category = AuditCategory.ConfigChange,
            ActionCode = "periodic_report.schedule_update",
            ActionLabel = "Sửa cấu hình kỳ báo cáo định kỳ",
            ActorRoleCode = actor.AuthorityRole,
            TargetType = "periodic_report_schedule",
            TargetLabel = schedule.Code,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = AdminReportQueries.SourceService,
            Details = new JsonObject { ["old_value"] = before, ["new_value"] = ScheduleView(schedule) },
        }, actor.ToEventActor(), actor.RequestId, now);
        await repository.SaveAsync(cancellationToken);
        return Json.Envelope(ScheduleView(schedule));
    }

    /// <summary>
    /// Tác vụ nền: mở kỳ gốc cho kỳ đã kết thúc gần nhất của mỗi lịch đang hiệu lực, rồi đánh dấu quá hạn (QT-PP7; không tự
    /// chốt). Chỉ mở kỳ cấp thành phố: CẦN CHỐT: T4.1-PERIODIC-SCOPE — danh sách chi nhánh, phường xã phải lập kỳ riêng
    /// (lịch scope_kind branch, admin_unit) chưa có nguồn. Trả (số kỳ mở mới, số kỳ chuyển quá hạn).
    /// </summary>
    public async Task<(int Opened, int MarkedOverdue)> RunScheduleAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var today = DateOnly.FromDateTime(VietnamTime.ToDisplay(now).DateTime);
        var opened = 0;
        foreach (var schedule in await repository.ListActiveSchedulesAsync(cancellationToken))
        {
            if (schedule.ScopeKind != "city")
            {
                continue;
            }

            var period = ReportPeriod.LastCompleted(schedule.Frequency, today);
            if (await repository.PeriodExistsAsync(schedule.Code, period.Label, null, null, cancellationToken))
            {
                continue;
            }

            var report = PeriodicReport.Open(schedule, period, null, null, VietnamTime.Zone, now);
            repository.AddPeriodicReport(report);
            opened++;
            if (report.Status == PeriodicReportStatus.Overdue)
            {
                // Kỳ mở khi đã quá hạn: cũng là một lần chuyển overdue (QT-PP7).
                EmitOverdue(report, now);
            }
        }

        var overdue = 0;
        foreach (var report in await repository.ListPastDueOpenReportsAsync(now, cancellationToken))
        {
            if (report.MarkOverdueIfPastDue(now))
            {
                EmitOverdue(report, now);
                overdue++;
            }
        }

        if (opened + overdue > 0)
        {
            await repository.SaveAsync(cancellationToken);
        }

        return (opened, overdue);
    }

    /// <summary>
    /// periodic_report.overdue (QT-PP7): phát một lần, cùng giao dịch với lần chuyển overdue (ghi trong outbox của service),
    /// không có số liệu của kỳ. notification-service gửi lãnh đạo đơn vị theo admin_unit_code; vắng là kỳ cấp thành phố.
    /// </summary>
    private void EmitOverdue(PeriodicReport report, DateTimeOffset now)
    {
        var payload = new JsonObject
        {
            ["periodic_report_id"] = report.Id.ToString("D"),
            ["schedule_code"] = report.ScheduleCode,
            ["period_label"] = report.PeriodLabel,
            ["due_at"] = VietnamTime.ToUtcRfc3339(report.DueAt),
        };
        if (report.ScopeAdminUnitCode is { } unit)
        {
            payload["admin_unit_code"] = unit;
        }

        repository.Enqueue(OverdueEvent, report.Id.ToString("D"), EventActor.System("reporting-periodic-schedule"), null, now, payload);
    }

    private async Task<JsonObject> ComputeFiguresAsync(PeriodicReport report, OfficerActor actor, string? notes, CancellationToken cancellationToken)
    {
        // Phạm vi của kỳ (không phải của người lập): kỳ cấp thành phố tính toàn thành phố, kỳ cấp phường xã tính đúng phường xã.
        var scope = report.ScopeAdminUnitCode is { } unit
            ? DataScopeContext.ForOfficer(actor.OfficerId, [], false, [unit], false)
            : DataScopeContext.ForServiceAccount("periodic-report-figures");
        var defs = definitions.ToDefinitions();
        var aggregatedAt = await store.AggregatedAtAsync(cancellationToken)
            ?? throw new GdddException(ErrorCodes.IntegrationUnavailable, "Kho báo cáo chưa có lần tổng hợp nào.");
        var range = TimeRange.FromDates(report.PeriodFrom, report.PeriodTo, VietnamTime.Zone);
        var filter = new CaseFilter(range, []);
        var totals = await store.CaseTotalsAsync(scope, filter, defs, cancellationToken);
        var byType = new JsonArray();
        foreach (var r in await store.CasesByTypeAsync(scope, filter, defs, cancellationToken))
        {
            byType.Add((JsonNode)new JsonObject
            {
                ["case_type"] = r.CaseType,
                ["case_count"] = r.Totals.CaseCount,
                ["total_value_vnd"] = r.Totals.TotalValueVnd,
                ["completed_count"] = r.CompletedCount,
                ["rejected_count"] = r.RejectedCount,
                ["returned_count"] = r.ReturnedCount,
            });
        }

        var article55 = new JsonArray();
        foreach (var r in await store.Article55Async(scope, filter, cancellationToken))
        {
            article55.Add((JsonNode)new JsonObject { ["condition_code"] = r.ConditionCode, ["pass_count"] = r.PassCount, ["fail_count"] = r.FailCount });
        }

        var revenue = await store.RevenueAsync(scope, range, cancellationToken);
        return new JsonObject
        {
            ["aggregated_at"] = VietnamTime.ToUtcRfc3339(aggregatedAt),
            ["period_from"] = Json.Date(report.PeriodFrom),
            ["period_to"] = Json.Date(report.PeriodTo),
            ["case_count"] = totals.CaseCount,
            ["total_value_vnd"] = totals.TotalValueVnd,
            ["by_case_type"] = byType,
            ["article55"] = article55,
            ["revenue_total_vnd"] = revenue.Sum(r => r.AmountVnd),
            ["notes"] = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
        };
    }

    private async Task<Dictionary<string, DimensionRef>> UnitsAsync(IEnumerable<PeriodicReport> reports, CancellationToken cancellationToken)
    {
        var codes = reports.Select(r => r.ScopeAdminUnitCode).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        if (codes.Count == 0)
        {
            return new Dictionary<string, DimensionRef>(StringComparer.Ordinal);
        }

        try
        {
            return (await store.AdminUnitsAsync(codes, cancellationToken)).ToDictionary(u => u.Code, StringComparer.Ordinal);
        }
        catch (GdddException)
        {
            // Tên đơn vị chỉ để hiển thị: kho báo cáo tạm lỗi thì trả mã, name null (AdminUnitRef cho phép).
            return new Dictionary<string, DimensionRef>(StringComparer.Ordinal);
        }
    }

    private JsonObject View(PeriodicReport r, Dictionary<string, DimensionRef> units)
    {
        var view = new JsonObject
        {
            ["id"] = r.Id.ToString("D"),
            ["schedule_code"] = r.ScheduleCode,
            ["period_label"] = r.PeriodLabel,
            ["period_from"] = Json.Date(r.PeriodFrom),
            ["period_to"] = Json.Date(r.PeriodTo),
            ["due_at"] = Json.Time(r.DueAt),
            ["status"] = EnumText.Of(r.Status),
            ["prepared_at"] = Json.Time(r.PreparedAt),
            ["finalized_at"] = Json.Time(r.FinalizedAt),
            ["figures"] = JsonNode.Parse(r.Figures),
            ["adjusts_report_id"] = r.AdjustsReportId?.ToString("D"),
            ["version"] = r.Version,
        };
        if (r.ScopeAdminUnitCode is { } unit)
        {
            view["admin_unit"] = Json.AdminUnitRef(unit, units.GetValueOrDefault(unit), legacyNames);
        }

        if (r.RegistryBranchId is { } branch)
        {
            view["registry_branch"] = Json.BranchRef(branch);
        }

        if (r.PreparedByOfficerId is { } prepared)
        {
            view["prepared_by"] = new JsonObject { ["id"] = prepared.ToString("D") };
        }

        if (r.FinalizedByOfficerId is { } finalized)
        {
            view["finalized_by"] = new JsonObject { ["id"] = finalized.ToString("D") };
        }

        if (r.Status is PeriodicReportStatus.Finalized or PeriodicReportStatus.Adjusted)
        {
            // Dạng chờ của AnchorRef (QT-AP7): service không giữ lô ghi mốc; không bao giờ trả mã giả (ràng buộc 6).
            view["anchor"] = new JsonObject { ["status"] = "pending" };
        }

        return view;
    }

    private static JsonObject ScheduleView(PeriodicReportSchedule s) => new()
    {
        ["code"] = s.Code,
        ["name"] = s.Name,
        ["frequency"] = EnumText.Of(s.Frequency),
        ["due_offset_days"] = s.DueOffsetDays,
        ["reminder_before_days"] = s.ReminderBeforeDays,
        ["recipient_label"] = s.RecipientLabel,
        ["template_code"] = s.TemplateCode,
        ["scope_kind"] = s.ScopeKind,
        ["requires_signature"] = s.RequiresSignature,
        ["is_active"] = s.IsActive,
        ["legal_basis"] = s.LegalBasis,
        ["version"] = s.Version,
    };

    private static SignatureBlock? ReadSignature(JsonObject body)
    {
        if (body[SignedAction.SignatureProperty] is not JsonObject signature)
        {
            return null;
        }

        var id = signature["signature_id"] is JsonValue a && a.TryGetValue<string>(out var x) ? x : null;
        var serial = signature["certificate_serial"] is JsonValue b && b.TryGetValue<string>(out var y) ? y : null;
        return string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(serial)
            ? throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("signature", "invalid_value")])
            : new SignatureBlock(id, serial);
    }

    /// <summary>If-Match bắt buộc với PUT (docs/04 mục 1.6).</summary>
    public static void RequireIfMatch(string? ifMatch)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("If-Match", "required")]);
        }
    }

    private void ExpectVersion(object entity, string? ifMatch)
    {
        string? normalized;
        try
        {
            normalized = SignedAction.NormalizeTargetVersion(ifMatch);
        }
        catch (ArgumentException ex)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("If-Match", "invalid_value")], innerException: ex);
        }

        if (normalized is not null)
        {
            if (!int.TryParse(normalized, System.Globalization.CultureInfo.InvariantCulture, out var version))
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("If-Match", "invalid_value")]);
            }

            repository.ExpectVersion(entity, version);
        }
    }

    private static string Sha256(JsonNode node) => Convert.ToHexStringLower(SHA256.HashData(JsonCanonicalizer.Canonicalize(node)));
}
