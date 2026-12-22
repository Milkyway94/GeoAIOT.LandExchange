using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Time;
using Microsoft.Extensions.Caching.Distributed;
using Transaction.Api.Auth;
using Transaction.Application;
using Transaction.Domain;

namespace Transaction.Api.Endpoints;

/// <summary>Đường của cán bộ (docs/04 mục 3.6, 3.7). Kiểm quyền chi tiết trong service, không trông vào gateway.</summary>
internal static class OfficerEndpoints
{
    public static void MapOfficerEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/admin").AsOfficer();
        g.MapWorkloadEndpoints();

        g.MapGet("/cases", async (HttpContext http, CaseQueries q) =>
        {
            var (page, size) = Http.Paging(http);
            var officerId = OfficerFilter(http, out var unassigned);
            var filter = new OfficerCaseFilter
            {
                States = Http.QueryEnums<CaseState>(http, "state"),
                Steps = [.. Http.QueryList(http, "step_no").Select(s => int.TryParse(s, out var v) && v is >= 1 and <= 8 ? v : throw Http.Invalid("step_no"))],
                CaseTypes = Http.QueryEnums<CaseType>(http, "case_type"),
                AdminUnitCodes = Http.QueryList(http, "admin_unit_code"),
                OfficerId = officerId,
                Unassigned = unassigned,
                SlaBreached = Http.QueryBool(http, "sla_breached"),
                RiskFlags = Http.QueryEnums<RiskFlagCode>(http, "has_risk_flag"),
                SubmittedFrom = Http.QueryDate(http, "submitted_from") is { } from ? StartOfDay(from) : null,
                SubmittedTo = Http.QueryDate(http, "submitted_to") is { } to ? StartOfDay(to.AddDays(1)) : null,
                ValueMin = Http.QueryLong(http, "value_min"),
                ValueMax = Http.QueryLong(http, "value_max"),
                Q = Http.QueryStr(http, "q"),
                CaseCode = Http.QueryStr(http, "case_code"),
                Sort = Sort(http),
            };
            var allowed = http.Items[ActorResolution.AllowedUnitsKey] as IReadOnlySet<string>;
            return Http.Page(await q.OfficerListAsync(filter, allowed, page, size, http.RequestAborted), page, size);
        });

        g.MapGet("/cases/{id:guid}", async (Guid id, HttpContext http, CaseQueries q) =>
        {
            // ETag là version của hồ sơ, giá trị If-Match của mọi thao tác trên hồ sơ (kể cả PATCH verification, QT-VD1).
            var detail = await q.OfficerDetailAsync(id, http.RequestAborted);
            return Http.Data(detail, etagVersion: Http.ETag(detail["version"]!.GetValue<int>()));
        });

        g.MapPost("/cases/{id:guid}/receive", async (Guid id, HttpContext http, OfficerCaseCommands commands, ActorContext actor, IDistributedCache cache) =>
        {
            // QT-RC1 (task T2.C13): If-Match bắt buộc, Idempotency-Key tuỳ chọn; có khoá thì phát lại phản hồi lần đầu.
            var version = Http.IfMatch(http);
            var key = IdempotencyGuard.OptionalKey(http);
            var body = await Http.BodyAsync(http, allowEmpty: true);
            var guard = new IdempotencyGuard(cache);
            var scope = actor.Label + ":receive:" + id.ToString("D");
            if (key is not null && await guard.ReplayAsync(http, scope, key, body) is { } replay)
            {
                return replay;
            }

            var (c, audit) = await commands.ReceiveAsync(id, version, Http.Str(body, "note"), http.RequestAborted);
            var data = Views.StateResult(c, audit);
            if (key is not null)
            {
                await guard.StoreAsync(http, scope, key, body, data);
            }

            return Http.Data(data);
        });

        g.MapPost("/cases/{id:guid}/assign", async (Guid id, HttpContext http, OfficerCaseCommands commands, CaseQueries q) =>
        {
            var body = await Http.BodyAsync(http);
            var officerId = Http.Uuid(body, "officer_id") ?? throw CitizenEndpoints.Required("officer_id");
            var reason = Http.Str(body, "assignment_reason") ?? "manual";
            if (reason is not ("auto_by_area" or "auto_rebalance" or "manual" or "reassign"))
            {
                throw Http.Invalid("assignment_reason");
            }

            var a = await commands.AssignManualAsync(id, officerId, Http.RequiredStr(body, "role_code"), reason, Http.Str(body, "note"), http.RequestAborted);
            return Http.Data(await q.AssignmentAsync(a, http.RequestAborted));
        });

        g.MapPost("/cases/{id:guid}/approve", async (Guid id, HttpContext http, OfficerCaseCommands commands, ActorContext actor, IDistributedCache cache) =>
        {
            var key = IdempotencyGuard.RequireKey(http);
            var version = Http.IfMatch(http);
            var body = await Http.BodyAsync(http);
            var guard = new IdempotencyGuard(cache);
            var scope = actor.Label + ":approve:" + id.ToString("D");
            if (await guard.ReplayAsync(http, scope, key, body) is { } replay)
            {
                return replay;
            }

            var signature = CitizenEndpoints.Signature(body, CitizenEndpoints.RawIfMatch(http));
            var conditions = Conditions(body, "verification_results", "condition_code") ?? throw CitizenEndpoints.Required("verification_results");
            var supplementary = Conditions(body, "supplementary_check_results", "check_code") ?? [];
            if (supplementary.Any(s => s.Code != Article55.NoRightRestriction))
            {
                throw Http.Invalid("supplementary_check_results.check_code");
            }

            var (c, audit, listing, threshold, value) = await commands.ApproveAsync(id, version, new ApproveInput(conditions, supplementary, Http.Str(body, "note"), signature), http.RequestAborted);
            var data = new JsonObject
            {
                ["id"] = c.Id.ToString("D"),
                ["case_code"] = c.CaseCode,
                ["state"] = EnumText.Of(c.State),
                ["step_no"] = (int)c.StepNo,
                ["verified_at"] = Json.Time(c.VerifiedAt),
                ["published_at"] = Json.Time(c.PublishedAt),
                ["listing_id"] = Json.Id(listing?.Id),
                ["current_step_due_at"] = Json.Time(c.CurrentStepDueAt),
                ["requires_two_level_approval"] = c.RequiresTwoLevelApproval,
                ["threshold_vnd"] = threshold,
                ["transaction_value_vnd"] = value.AmountVnd,
                ["transaction_value_basis"] = EnumText.Of(value.Basis),
                ["message"] = threshold is { } t ? $"Giá trị giao dịch vượt ngưỡng {t / 1_000_000_000} tỷ đồng, cần lãnh đạo đơn vị duyệt thêm." : null,
                ["audit_log_id"] = audit.ToString("D"),
                ["version"] = c.Version,
            };
            await guard.StoreAsync(http, scope, key, body, data);
            return Http.Data(data);
        });

        // Bước 7 (docs/04 QT-F14, QT-F15; task T3.C1): quyền case.register kiểm trong CaseStepCommands.
        g.MapPost("/cases/{id:guid}/start-registration", async (Guid id, HttpContext http, CaseStepCommands commands, ActorContext actor, IDistributedCache cache) =>
        {
            var key = IdempotencyGuard.RequireKey(http);
            var version = Http.IfMatch(http);
            var body = await Http.BodyAsync(http, allowEmpty: true);
            var guard = new IdempotencyGuard(cache);
            var scope = actor.Label + ":start-registration:" + id.ToString("D");
            if (await guard.ReplayAsync(http, scope, key, body) is { } replay)
            {
                return replay;
            }

            Http.RequireOnly(body, "note");
            var note = Http.Str(body, "note");
            if (note is { Length: > 2000 })
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("note", "max_length")]);
            }

            var c = await commands.StartRegistrationAsync(id, version, http.RequestAborted, note);
            var data = RegistrationResult(c);
            await guard.StoreAsync(http, scope, key, body, data);
            return Http.Data(data, StatusCodes.Status200OK, Http.ETag(c.Version));
        });

        g.MapPost("/cases/{id:guid}/complete-registration", async (Guid id, HttpContext http, CaseStepCommands commands, ActorContext actor, IDistributedCache cache) =>
        {
            var key = IdempotencyGuard.RequireKey(http);
            var version = Http.IfMatch(http);
            var body = await Http.BodyAsync(http);
            var guard = new IdempotencyGuard(cache);
            var scope = actor.Label + ":complete-registration:" + id.ToString("D");
            if (await guard.ReplayAsync(http, scope, key, body) is { } replay)
            {
                return replay;
            }

            Http.RequireOnly(body, "new_certificate_id", "registration_no", "note", "signature");
            var note = Http.Str(body, "note");
            if (note is { Length: > 2000 })
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("note", "max_length")]);
            }

            var signature = CitizenEndpoints.Signature(body, CitizenEndpoints.RawIfMatch(http));
            var (c, _) = await commands.CompleteRegistrationAsync(id, Http.Uuid(body, "new_certificate_id"), signature, version, http.RequestAborted, note,
                Http.Str(body, "registration_no"));
            var data = RegistrationResult(c);
            await guard.StoreAsync(http, scope, key, body, data);
            return Http.Data(data, StatusCodes.Status200OK, Http.ETag(c.Version));
        });

        g.MapPost("/cases/{id:guid}/reject", async (Guid id, HttpContext http, OfficerCaseCommands commands, ActorContext actor, IDistributedCache cache) =>
        {
            var key = IdempotencyGuard.RequireKey(http);
            var version = Http.IfMatch(http);
            var body = await Http.BodyAsync(http);
            var guard = new IdempotencyGuard(cache);
            var scope = actor.Label + ":reject:" + id.ToString("D");
            if (await guard.ReplayAsync(http, scope, key, body) is { } replay)
            {
                return replay;
            }

            // Không có đường từ chối bằng lý do tự do (ràng buộc 7, task T2.C3): thân đóng, reason_text hay trường lạ trả 400.
            Http.RequireOnly(body, "reject_reason_code", "signature");
            var reasonCode = Http.Str(body, "reject_reason_code");
            var signature = CitizenEndpoints.Signature(body, CitizenEndpoints.RawIfMatch(http));
            var (c, reason, deadline, _) = await commands.RejectAsync(id, version, reasonCode, signature, http.RequestAborted);
            var data = new JsonObject
            {
                ["id"] = c.Id.ToString("D"),
                ["case_code"] = c.CaseCode,
                ["state"] = EnumText.Of(c.State),
                ["rejected_at"] = Json.Time(c.RejectedAt),
                ["reject_reason"] = new JsonObject { ["code"] = reason.Code, ["name"] = reason.Name, ["legal_basis"] = reason.LegalBasis },
                ["appeal"] = new JsonObject
                {
                    ["is_appealable"] = reason.IsAppealable,
                    ["appeal_days"] = reason.AppealDays,
                    ["appeal_deadline_at"] = Json.Time(deadline),
                },
                ["version"] = c.Version,
            };
            await guard.StoreAsync(http, scope, key, body, data);
            return Http.Data(data);
        });

        g.MapPost("/cases/{id:guid}/request-supplement", async (Guid id, HttpContext http, OfficerCaseCommands commands) =>
        {
            var version = Http.IfMatch(http);
            var body = await Http.BodyAsync(http);
            var types = Http.Strings(body, "requested_document_types") is { Count: > 0 } t ? t : throw CitizenEndpoints.Required("requested_document_types");
            var reasonText = Http.Str(body, "reason_text") is { Length: >= 10 } r ? r : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("reason_text", "min_length")]);
            var request = await commands.RequestSupplementAsync(id, version, types, reasonText, http.RequestAborted);
            return Http.Data(Views.Supplement(request, CaseState.AwaitingSupplement), StatusCodes.Status201Created);
        });

        g.MapPost("/cases/{id:guid}/suspend", async (Guid id, HttpContext http, OfficerCaseCommands commands) =>
        {
            var version = Http.IfMatch(http);
            var body = await Http.BodyAsync(http);
            var reasonCode = Http.RequiredStr(body, "reason_code");
            if (reasonCode is not ("dispute" or "restriction" or "data_mismatch" or "court_order" or "other"))
            {
                throw Http.Invalid("reason_code");
            }

            var reasonText = Http.Str(body, "reason_text") is { Length: >= 10 } r ? r : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("reason_text", "min_length")]);
            var (c, audit) = await commands.SuspendAsync(id, version, reasonCode, reasonText, Http.Uuid(body, "related_restriction_id"), http.RequestAborted);
            return Http.Data(Views.StateResult(c, audit));
        });

        g.MapPost("/cases/{id:guid}/resume", async (Guid id, HttpContext http, OfficerCaseCommands commands) =>
        {
            var body = await Http.BodyAsync(http, allowEmpty: true);
            var (c, audit) = await commands.ResumeAsync(id, Http.IfMatchOptional(http), Http.Str(body, "note"), http.RequestAborted);
            return Http.Data(Views.StateResult(c, audit));
        });

        g.MapPost("/cases/{id:guid}/leader-approve", async (Guid id, HttpContext http, OfficerCaseCommands commands, ActorContext actor, IDistributedCache cache) =>
        {
            var key = IdempotencyGuard.RequireKey(http);
            var version = Http.IfMatch(http);
            var body = await Http.BodyAsync(http);
            var guard = new IdempotencyGuard(cache);
            var scope = actor.Label + ":leader:" + id.ToString("D");
            if (await guard.ReplayAsync(http, scope, key, body) is { } replay)
            {
                return replay;
            }

            Http.RequireOnly(body, "decision", "reject_reason_code", "note", "signature");
            var decision = Http.RequiredStr(body, "decision");
            if (decision is not ("approve" or "reject"))
            {
                throw Http.Invalid("decision");
            }

            // note chỉ nhận khi duyệt; từ chối chỉ theo reject_reason_code (ràng buộc 7, task T2.C3).
            if (decision == "reject" && body.ContainsKey("note"))
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("note", "not_allowed_when_reject")]);
            }

            var signature = CitizenEndpoints.Signature(body, CitizenEndpoints.RawIfMatch(http));
            var (c, audit) = await commands.LeaderDecideAsync(id, version, decision, Http.Str(body, "reject_reason_code"), Http.Str(body, "note"), signature, http.RequestAborted);
            var data = Views.StateResult(c, audit);
            await guard.StoreAsync(http, scope, key, body, data);
            return Http.Data(data);
        });

        g.MapGet("/verifications", async (HttpContext http, CaseQueries q) =>
        {
            var (page, size) = Http.Paging(http);
            var status = Http.QueryStr(http, "status") ?? "pending";
            if (status is not ("pending" or "done" or "all"))
            {
                throw Http.Invalid("status");
            }

            return Http.Page(await q.VerificationQueueAsync(status, page, size, http.RequestAborted), page, size);
        });

        g.MapGet("/cases/{id:guid}/verification", async (Guid id, HttpContext http, CaseQueries q) =>
        {
            var (detail, caseVersion) = await q.VerificationDetailWithVersionAsync(id, http.RequestAborted);
            return Http.Data(detail, etagVersion: Http.ETag(caseVersion));
        });

        g.MapPost("/cases/{id:guid}/verification/claim", async (Guid id, HttpContext http, OfficerCaseCommands commands) =>
        {
            var (c, run, checks) = await commands.ClaimAsync(id, Http.IfMatch(http), http.RequestAborted);
            return Http.Data(CaseQueries.VerificationDetail(c, checks, run.Outcome.Supplementary, run.Restrictions), etagVersion: Http.ETag(c.Version));
        });

        g.MapPost("/cases/{id:guid}/verification/refresh", async (Guid id, HttpContext http, OfficerCaseCommands commands) =>
        {
            var (c, run, checks) = await commands.RefreshAsync(id, http.RequestAborted);
            return Http.Data(CaseQueries.VerificationDetail(c, checks, run.Outcome.Supplementary, run.Restrictions), etagVersion: Http.ETag(c.Version));
        });

        g.MapGet("/cases/{id:guid}/assignable-officers", async (Guid id, HttpContext http, CaseQueries q) =>
        {
            var role = Http.QueryStr(http, "role_code") ?? throw CitizenEndpoints.Required("role_code");
            return Http.Data(await q.AssignableOfficersAsync(id, role, http.RequestAborted));
        });

        g.MapPatch("/cases/{id:guid}/verification/{conditionCode}", async (Guid id, string conditionCode, HttpContext http, OfficerCaseCommands commands) =>
        {
            // QT-VD1 (task T2.C13): If-Match bắt buộc, giá trị là version của hồ sơ (transaction_case.version).
            var version = Http.IfMatch(http);
            var code = Http.Enum<VerificationConditionCode>(conditionCode, "condition_code")!.Value;
            var body = await Http.BodyAsync(http);
            var input = new ConditionInput(
                conditionCode,
                Http.Enum<VerificationResult>(Http.Str(body, "result"), "result") ?? throw CitizenEndpoints.Required("result"),
                Http.Enum<VerificationDataSource>(Http.Str(body, "data_source"), "data_source") ?? throw CitizenEndpoints.Required("data_source"),
                Http.Str(body, "source_reference"),
                Http.Str(body, "evidence_note"),
                Http.Uuid(body, "related_restriction_id"));
            var (row, caseVersion) = await commands.DecideConditionAsync(id, version, code, input, http.RequestAborted);
            return Http.Data(Views.VerificationCheck(row), etagVersion: Http.ETag(caseVersion));
        });

        g.MapGet("/cases/{id:guid}/history", async (Guid id, HttpContext http, CaseQueries q) =>
        {
            var (page, size) = Http.Paging(http);
            return Http.Page(await q.OfficerHistoryAsync(id, page, size, http.RequestAborted), page, size);
        });

        g.MapPost("/cases/{id:guid}/notes", async (Guid id, HttpContext http, OfficerCaseCommands commands) =>
        {
            var body = await Http.BodyAsync(http);
            Http.RequireOnly(body, "text", "visibility");
            var text = Http.RequiredStr(body, "text");
            if (text.Length > 4000)
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("text", "max_length")]);
            }

            var visibility = Http.RequiredStr(body, "visibility");
            if (visibility is not ("internal" or "citizen"))
            {
                throw Http.Invalid("visibility");
            }

            var h = await commands.AddNoteAsync(id, text, visibility == "citizen", http.RequestAborted);
            return Http.Data(Views.Timeline(h, null), StatusCodes.Status201Created);
        });

        g.MapGet("/cases/{id:guid}/risk-flags", async (Guid id, HttpContext http, CaseQueries q) =>
        {
            var (page, size) = Http.Paging(http);
            return Http.Page(await q.RiskFlagsAsync(id, page, size, http.RequestAborted), page, size);
        });

        g.MapPost("/cases/{id:guid}/risk-flags/{flagId:guid}/review", async (Guid id, Guid flagId, HttpContext http, OfficerCaseCommands commands) =>
        {
            var body = await Http.BodyAsync(http);
            var status = Http.Enum<RiskFlagStatus>(Http.Str(body, "status"), "status") ?? throw CitizenEndpoints.Required("status");
            var flag = await commands.ReviewFlagAsync(id, flagId, status, Http.Str(body, "review_note"), http.RequestAborted);
            return Http.Data(Views.RiskFlag(flag), StatusCodes.Status201Created);
        });

        g.MapGet("/parcels/{id:guid}/allowed-case-types", async (Guid id, HttpContext http, CatalogQueries q, ActorContext actor) =>
        {
            actor.Require(Permissions.CaseRead);
            return Http.Data(await q.AllowedCaseTypesAsync(id, null, http.RequestAborted));
        });

        g.MapGet("/transaction-type-compatibility", async (HttpContext http, CatalogQueries q, ActorContext actor) =>
        {
            actor.Require(Permissions.CaseRead);
            var (data, meta) = await q.CompatibilityAsync(http.RequestAborted);
            return Http.Envelope(data, meta);
        });

        g.MapGet("/reject-reasons", async (HttpContext http, CatalogQueries q) =>
        {
            var (page, size) = Http.Paging(http);
            return Http.Page(await q.RejectReasonsAsync(page, size, http.RequestAborted), page, size);
        });
    }

    private static Guid? OfficerFilter(HttpContext http, out bool unassigned)
    {
        unassigned = false;
        var value = Http.QueryStr(http, "officer_id");
        if (value is null)
        {
            return null;
        }

        if (string.Equals(value, "unassigned", StringComparison.Ordinal))
        {
            unassigned = true;
            return null;
        }

        return Guid.TryParse(value, out var id) ? id : throw Http.Invalid("officer_id");
    }

    private static string? Sort(HttpContext http)
    {
        var sort = Http.QueryStr(http, "sort");
        return sort is null || CaseQueries.IsAllowedSort(sort) ? sort : throw Http.Invalid("sort");
    }

    private static DateTimeOffset StartOfDay(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, VietnamTime.Zone.GetUtcOffset(local));
    }

    private static List<ConditionInput>? Conditions(JsonObject body, string name, string codeField)
    {
        if (body[name] is null)
        {
            return null;
        }

        if (body[name] is not JsonArray array)
        {
            throw Http.Invalid(name);
        }

        var result = new List<ConditionInput>();
        foreach (var node in array)
        {
            if (node is not JsonObject o)
            {
                throw Http.Invalid(name);
            }

            result.Add(new ConditionInput(
                Http.Str(o, codeField) ?? throw CitizenEndpoints.Required(name + "." + codeField),
                Http.Enum<VerificationResult>(Http.Str(o, "result"), name + ".result") ?? throw CitizenEndpoints.Required(name + ".result"),
                Http.Enum<VerificationDataSource>(Http.Str(o, "data_source"), name + ".data_source") ?? throw CitizenEndpoints.Required(name + ".data_source"),
                Http.Str(o, "source_reference"),
                Http.Str(o, "evidence_note")));
        }

        return result;
    }

    /// <summary>CaseRegistrationResult (contracts/openapi, task T3.C1).</summary>
    private static JsonObject RegistrationResult(TransactionCase c) => new()
    {
        ["case_id"] = c.Id.ToString("D"),
        ["case_code"] = c.CaseCode,
        ["state"] = EnumText.Of(c.State),
        ["completed_at"] = Json.Time(c.CompletedAt),
        ["new_certificate_id"] = Json.Id(c.NewCertificateId),
        ["version"] = c.Version,
    };
}
