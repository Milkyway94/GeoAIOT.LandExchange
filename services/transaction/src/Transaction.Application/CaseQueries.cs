using System.Text.Json.Nodes;
using Gddd.Errors;
using Microsoft.EntityFrameworkCore;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Một trang kết quả.</summary>
public sealed record PageResult(IReadOnlyList<JsonNode> Items, int Total, bool ScopeFiltered = false, JsonObject? Facets = null);

/// <summary>Bộ lọc GET /admin/cases.</summary>
public sealed record OfficerCaseFilter
{
    /// <summary>Trạng thái.</summary>
    public IReadOnlyList<CaseState> States { get; init; } = [];

    /// <summary>Bước.</summary>
    public IReadOnlyList<int> Steps { get; init; } = [];

    /// <summary>Hình thức.</summary>
    public IReadOnlyList<CaseType> CaseTypes { get; init; } = [];

    /// <summary>Phường xã.</summary>
    public IReadOnlyList<string> AdminUnitCodes { get; init; } = [];

    /// <summary>Cán bộ được phân công.</summary>
    public Guid? OfficerId { get; init; }

    /// <summary>Quá hạn.</summary>
    public bool? SlaBreached { get; init; }

    /// <summary>Có cờ rủi ro.</summary>
    public IReadOnlyList<RiskFlagCode> RiskFlags { get; init; } = [];

    /// <summary>Gửi từ ngày.</summary>
    public DateTimeOffset? SubmittedFrom { get; init; }

    /// <summary>Gửi đến hết ngày.</summary>
    public DateTimeOffset? SubmittedTo { get; init; }

    /// <summary>Giá trị tối thiểu.</summary>
    public long? ValueMin { get; init; }

    /// <summary>Giá trị tối đa.</summary>
    public long? ValueMax { get; init; }

    /// <summary>Tìm theo mã hồ sơ.</summary>
    public string? Q { get; init; }
}

/// <summary>Truy vấn hồ sơ phía công dân và phía cán bộ. Lọc phạm vi ở tầng truy vấn (CaseStore, ScopedDbContext, RLS).</summary>
public sealed class CaseQueries(ITransactionDb db, ActorContext actor, CaseStore store, IParcelDirectory parcels, IDocumentDirectory documents, IAnchorStatusSource anchors, TimeProvider time)
{
    // ---------------- Công dân ----------------

    /// <summary>GET /cases.</summary>
    public async Task<PageResult> CitizenListAsync(IReadOnlyList<CaseState> states, int page, int pageSize, CancellationToken cancellationToken)
    {
        var citizenId = actor.RequireCitizenId();
        var query = store.CitizenVisible(citizenId);
        if (states.Count > 0)
        {
            query = query.Where(c => states.Contains(c.State));
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(c => c.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var parcelMap = await ParcelMapAsync(rows.Select(r => r.ParcelId), true, cancellationToken);
        var open = await OpenSupplementsAsync(rows.Select(r => r.Id), cancellationToken);
        return new PageResult([.. rows.Select(c => (JsonNode)CitizenSummary(c, parcelMap.GetValueOrDefault(c.ParcelId), open.GetValueOrDefault(c.Id)))], total);
    }

    /// <summary>GET /cases/{id}.</summary>
    public async Task<JsonObject> CitizenDetailAsync(Guid id, CancellationToken cancellationToken)
    {
        var c = await store.ForCitizenReadAsync(id, cancellationToken);
        return await CitizenDetailAsync(c, cancellationToken);
    }

    /// <summary>Chi tiết của hồ sơ đã nạp (dùng sau khi tạo).</summary>
    public async Task<JsonObject> CitizenDetailAsync(TransactionCase c, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(c);
        var parcel = await parcels.GetParcelAsync(c.ParcelId, cancellationToken);
        var row = (await ParcelMapAsync([c.ParcelId], true, cancellationToken)).GetValueOrDefault(c.ParcelId);
        var open = (await OpenSupplementsAsync([c.Id], cancellationToken)).GetValueOrDefault(c.Id);
        var node = CitizenSummary(c, row, open);
        node["parcel"] = parcel is null ? null : MyParcel(parcel);
        node["parties"] = new JsonArray([.. (await store.Children(db.Parties).Where(p => p.CaseId == c.Id).OrderBy(p => p.CreatedAt).ToListAsync(cancellationToken)).Select(Views.Party)]);
        node["documents"] = new JsonArray([.. (await SafeDocumentsAsync(c.Id, cancellationToken)).Select(Views.Document)]);
        var checks = await store.Children(db.Verifications).Where(v => v.CaseId == c.Id).ToListAsync(cancellationToken);
        node["article55"] = new JsonArray([.. Article55Service.Effective(checks).Select(Views.VerificationCheck)]);
        if (open is not null)
        {
            node["open_supplement"] = Views.Supplement(open, c.State);
        }

        node["timeline"] = new JsonArray([.. (await TimelineRowsAsync(c.Id, true, 0, 50, cancellationToken)).Items]);
        node["notary_organization_name"] = c.NotaryOrganizationName;
        node["current_step_due_at"] = Json.Time(c.CurrentStepDueAt);
        return node;
    }

    /// <summary>GET /cases/{id}/timeline: chỉ mục hiển thị cho công dân.</summary>
    public async Task<PageResult> CitizenTimelineAsync(Guid id, int page, int pageSize, CancellationToken cancellationToken)
    {
        var c = await store.ForCitizenReadAsync(id, cancellationToken);
        return await TimelineRowsAsync(c.Id, true, (page - 1) * pageSize, pageSize, cancellationToken);
    }

    /// <summary>GET /cases/{id}/supplements.</summary>
    public async Task<PageResult> CitizenSupplementsAsync(Guid id, int page, int pageSize, CancellationToken cancellationToken)
    {
        var c = await store.ForCitizenReadAsync(id, cancellationToken);
        var query = store.Children(db.Supplements).Where(s => s.CaseId == c.Id);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(s => s.RequestedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new PageResult([.. rows.Select(s => (JsonNode)Views.Supplement(s, c.State))], total);
    }

    // ---------------- Cán bộ ----------------

    /// <summary>GET /admin/cases (QT-AC1: phường xã ngoài phạm vi bị bỏ khỏi bộ lọc, meta.scope_filtered = true).</summary>
    public async Task<PageResult> OfficerListAsync(OfficerCaseFilter filter, IReadOnlySet<string>? allowedUnits, int page, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        actor.Require(Permissions.CaseList);
        var query = db.Cases.AsNoTracking().Where(c => c.State != CaseState.Draft);
        var scopeFiltered = false;
        if (filter.AdminUnitCodes.Count > 0)
        {
            var units = allowedUnits is null ? filter.AdminUnitCodes.ToList() : filter.AdminUnitCodes.Where(allowedUnits.Contains).ToList();
            scopeFiltered = units.Count != filter.AdminUnitCodes.Count;
            query = query.Where(c => units.Contains(c.AdminUnitCode));
        }

        query = Apply(query, filter);
        if (filter.OfficerId is { } officerId)
        {
            query = query.Where(c => db.Assignments.Any(a => a.CaseId == c.Id && a.OfficerId == officerId && a.ReleasedAt == null));
        }

        if (filter.RiskFlags.Count > 0)
        {
            var codes = filter.RiskFlags.ToList();
            query = query.Where(c => db.RiskFlags.Any(f => f.CaseId == c.Id && f.Status == RiskFlagStatus.Open && codes.Contains(f.FlagCode)));
        }

        var facets = await FacetsAsync(query, cancellationToken);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderBy(c => c.CurrentStepDueAt == null).ThenBy(c => c.CurrentStepDueAt).ThenByDescending(c => c.SubmittedAt)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var summaries = await OfficerSummariesAsync(rows, cancellationToken);
        return new PageResult(summaries, total, scopeFiltered, facets);
    }

    /// <summary>GET /admin/cases/{id}.</summary>
    public async Task<JsonObject> OfficerDetailAsync(Guid id, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.CaseRead);
        var c = await store.ForOfficerAsync(id, cancellationToken);
        var node = (JsonObject)(await OfficerSummariesAsync([c], cancellationToken))[0];
        var parcel = await parcels.GetParcelAsync(c.ParcelId, cancellationToken);
        node["parcel_detail"] = parcel is null ? null : MyParcel(parcel);
        node["parties"] = new JsonArray([.. (await db.Parties.Where(p => p.CaseId == c.Id).OrderBy(p => p.CreatedAt).ToListAsync(cancellationToken)).Select(Views.Party)]);
        node["documents"] = new JsonArray([.. (await SafeDocumentsAsync(c.Id, cancellationToken)).Select(Views.Document)]);
        var checks = await db.Verifications.Where(v => v.CaseId == c.Id).ToListAsync(cancellationToken);
        node["article55"] = new JsonArray([.. Article55Service.Effective(checks).Select(Views.VerificationCheck)]);
        node["active_restrictions"] = new JsonArray([.. (await SafeRestrictionsAsync(c.ParcelId, cancellationToken)).Select(Views.Restriction)]);
        node["history"] = new JsonArray([.. (await TimelineRowsAsync(c.Id, false, 0, 100, cancellationToken)).Items]);
        var assignment = await db.Assignments.Where(a => a.CaseId == c.Id && a.ReleasedAt == null).OrderByDescending(a => a.AssignedAt).FirstOrDefaultAsync(cancellationToken);
        if (assignment is not null)
        {
            node["assignment"] = await AssignmentAsync(assignment, cancellationToken);
        }

        node["requires_two_level_approval"] = c.RequiresTwoLevelApproval;
        if (c.LeaderApprovedBy is { } leader)
        {
            node["leader_approved_by"] = Views.OfficerRef(leader);
        }

        if (await LatestDecisionAsync(c.Id, cancellationToken) is { } decision)
        {
            var anchor = await anchors.GetAsync(decision.Type, decision.Id, cancellationToken);
            node["blockchain_anchor"] = new JsonObject
            {
                ["status"] = anchor?.Status ?? "pending",
                ["anchor_mode"] = "immediate",
                ["confirmed_at"] = Json.Time(anchor?.AnchoredAt),
            };
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        node["sla"] = new JsonObject
        {
            ["step_limit_working_days"] = StepLimit(c.State, settings),
            ["elapsed_working_days"] = ElapsedWorkingDays(c, settings, time.GetUtcNow()),
            ["paused_seconds"] = c.SlaPausedSeconds,
            ["total_elapsed_days"] = c.TotalElapsedDays ?? (c.SubmittedAt is { } submitted ? (int)Math.Floor((time.GetUtcNow() - submitted).TotalDays) : 0),
        };
        return node;
    }

    /// <summary>GET /admin/cases/{id}/history: đủ mọi mục, kể cả ghi chú nội bộ.</summary>
    public async Task<PageResult> OfficerHistoryAsync(Guid id, int page, int pageSize, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.CaseRead);
        var c = await store.ForOfficerAsync(id, cancellationToken);
        return await TimelineRowsAsync(c.Id, false, (page - 1) * pageSize, pageSize, cancellationToken);
    }

    /// <summary>GET /admin/cases/{id}/risk-flags.</summary>
    public async Task<PageResult> RiskFlagsAsync(Guid id, int page, int pageSize, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.CaseRead);
        var c = await store.ForOfficerAsync(id, cancellationToken);
        var query = db.RiskFlags.Where(f => f.CaseId == c.Id);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(f => f.DetectedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new PageResult([.. rows.Select(Views.RiskFlag)], total);
    }

    /// <summary>GET /admin/cases/{id}/verification và phản hồi của refresh (VerificationDetail).</summary>
    public async Task<JsonObject> VerificationDetailAsync(Guid id, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.CaseRead);
        var c = await store.ForOfficerAsync(id, cancellationToken);
        var rows = await db.Verifications.Where(v => v.CaseId == c.Id).ToListAsync(cancellationToken);
        var restrictions = await SafeRestrictionsAsync(c.ParcelId, cancellationToken);
        var supplementary = Article55.Evaluate(
            new ParcelFacts(true, true, null, null, null, [.. restrictions.Select(r => r.ToFact())]),
            RiskFlagEvaluator.Today(time.GetUtcNow()), new HashSet<VerificationConditionCode>(), false).Supplementary;
        return VerificationDetail(c, rows, supplementary, restrictions);
    }

    /// <summary>Dựng VerificationDetail.</summary>
    public static JsonObject VerificationDetail(TransactionCase c, IReadOnlyList<VerificationCheck> rows, IReadOnlyList<SupplementaryOutcome> supplementary, IReadOnlyList<RestrictionInfo> restrictions)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(restrictions);
        var effective = Article55Service.Effective(rows);
        var checkedAt = effective.Max(r => r.CheckedAt) ?? c.UpdatedAt;
        var node = Article55Service.Summary(effective, supplementary, checkedAt);
        node["case_code"] = c.CaseCode;
        node["active_restrictions"] = new JsonArray([.. restrictions.Select(Views.Restriction)]);
        node["restrictions_last_checked_at"] = Json.Time(restrictions.Max(r => r.LastCheckedAt));
        node["ilis_read_at"] = Json.Time(rows.Where(r => r.IsPreliminary).Max(r => r.CheckedAt));
        return node;
    }

    /// <summary>GET /admin/verifications: hàng chờ xác thực của cán bộ đăng nhập.</summary>
    public async Task<PageResult> VerificationQueueAsync(string status, int page, int pageSize, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.CaseRead);
        var officerId = actor.RequireOfficerId();
        var mine = db.Assignments.Where(a => a.OfficerId == officerId && a.ReleasedAt == null).Select(a => a.CaseId);
        var query = db.Cases.AsNoTracking().Where(c => mine.Contains(c.Id) || (c.State == CaseState.Received && !db.Assignments.Any(a => a.CaseId == c.Id && a.ReleasedAt == null)));
        query = status switch
        {
            "pending" => query.Where(c => c.State == CaseState.Received || c.State == CaseState.Verifying),
            "done" => query.Where(c => c.State != CaseState.Received && c.State != CaseState.Verifying),
            _ => query,
        };
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderBy(c => c.CurrentStepDueAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var parcelMap = await ParcelMapAsync(rows.Select(r => r.ParcelId), false, cancellationToken);
        var ids = rows.Select(r => r.Id).ToList();
        var passed = await db.Verifications.Where(v => ids.Contains(v.CaseId) && v.Result == VerificationResult.Pass)
            .GroupBy(v => v.CaseId).Select(g => new { g.Key, Count = g.Select(v => v.ConditionCode).Distinct().Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);
        var submitters = await db.Parties.Where(p => ids.Contains(p.CaseId) && p.CitizenId != null)
            .Join(db.Cases, p => p.CaseId, c => c.Id, (p, c) => new { p.CaseId, p.CitizenId, c.CreatedByCitizenId, p.FullName })
            .Where(x => x.CitizenId == x.CreatedByCitizenId)
            .ToDictionaryAsync(x => x.CaseId, x => x.FullName, cancellationToken);
        return new PageResult([.. rows.Select(c =>
        {
            var p = parcelMap.GetValueOrDefault(c.ParcelId);
            return (JsonNode)new JsonObject
            {
                ["case_id"] = c.Id.ToString("D"),
                ["case_code"] = c.CaseCode,
                ["admin_unit"] = Views.AdminUnitRef(c.AdminUnitCode),
                ["area_m2"] = Json.Number(p?.AreaM2),
                ["land_type"] = p is null ? null : new JsonObject { ["code"] = p.LandTypeCode },
                ["submitted_at"] = Json.Time(c.SubmittedAt),
                ["current_step_due_at"] = Json.Time(c.CurrentStepDueAt),
                ["sla_breached"] = c.SlaBreached,
                ["article55_passed_count"] = passed.GetValueOrDefault(c.Id),
                ["submitter_name"] = submitters.GetValueOrDefault(c.Id) ?? string.Empty,
            };
        })], total);
    }

    // ---------------- Dựng phản hồi ----------------

    /// <summary>CaseAssignment.</summary>
    public async Task<JsonObject> AssignmentAsync(CaseAssignment a, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(a);
        var open = CaseStateMachine.OpenStates.ToArray();
        var caseIds = db.Assignments.Where(x => x.OfficerId == a.OfficerId && x.ReleasedAt == null).Select(x => x.CaseId);
        var openCount = await db.Cases.CountAsync(c => caseIds.Contains(c.Id) && open.Contains(c.State), cancellationToken);
        var breached = await db.Cases.CountAsync(c => caseIds.Contains(c.Id) && open.Contains(c.State) && c.SlaBreached, cancellationToken);
        return new JsonObject
        {
            ["id"] = a.Id.ToString("D"),
            ["officer"] = Views.OfficerRef(a.OfficerId),
            ["role_code"] = a.RoleCode,
            ["assignment_reason"] = a.AssignmentReason,
            ["assigned_by"] = Views.OfficerRef(a.AssignedBy),
            ["assigned_at"] = Json.Time(a.AssignedAt),
            ["officer_open_case_count"] = openCount,
            ["officer_breached_case_count"] = breached,
        };
    }

    /// <summary>CasePriceAssessment.</summary>
    public static JsonObject PriceView(TransactionCase c, PriceAssessment price, IReadOnlyList<CaseRiskFlag> flags)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(price);
        ArgumentNullException.ThrowIfNull(flags);
        var node = new JsonObject
        {
            ["id"] = c.Id.ToString("D"),
            ["state"] = EnumText.Of(c.State),
            ["declared_price_vnd"] = Json.Money(c.DeclaredPriceVnd),
            ["declared_price_per_m2"] = Json.Money(c.DeclaredPricePerM2),
            ["reference_price_vnd"] = Json.Money(c.ReferencePriceVnd),
            ["price_deviation_pct"] = Json.Number(c.PriceDeviationPct),
            ["risk_flags"] = new JsonArray([.. flags.Select(Views.RiskFlag)]),
            ["version"] = c.Version,
        };
        if (price.Assessment is not null)
        {
            node["price_assessment"] = price.Assessment;
            node["price_message"] = price.Message;
        }

        return node;
    }

    private static IQueryable<TransactionCase> Apply(IQueryable<TransactionCase> query, OfficerCaseFilter f)
    {
        if (f.States.Count > 0)
        {
            query = query.Where(c => f.States.Contains(c.State));
        }

        if (f.Steps.Count > 0)
        {
            var steps = f.Steps.Select(s => (short)s).ToList();
            query = query.Where(c => steps.Contains(c.StepNo));
        }

        if (f.CaseTypes.Count > 0)
        {
            query = query.Where(c => f.CaseTypes.Contains(c.CaseType));
        }

        if (f.SlaBreached is { } breached)
        {
            query = query.Where(c => c.SlaBreached == breached);
        }

        if (f.SubmittedFrom is { } from)
        {
            query = query.Where(c => c.SubmittedAt >= from);
        }

        if (f.SubmittedTo is { } to)
        {
            query = query.Where(c => c.SubmittedAt < to);
        }

        if (f.ValueMin is { } min)
        {
            query = query.Where(c => c.DeclaredPriceVnd >= min);
        }

        if (f.ValueMax is { } max)
        {
            query = query.Where(c => c.DeclaredPriceVnd <= max);
        }

        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var q = f.Q.Trim().ToUpperInvariant();
            query = query.Where(c => c.CaseCode.Contains(q));
        }

        return query;
    }

    private async Task<JsonObject> FacetsAsync(IQueryable<TransactionCase> query, CancellationToken cancellationToken)
    {
        var byState = await query.GroupBy(c => c.State).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        var stateNode = new JsonObject();
        foreach (var s in byState)
        {
            stateNode[EnumText.Of(s.Key)] = s.Count;
        }

        var flagged = db.RiskFlags.Where(f => f.Status == RiskFlagStatus.Open).Select(f => f.CaseId);
        var assigned = db.Assignments.Where(a => a.ReleasedAt == null).Select(a => a.CaseId);
        return new JsonObject
        {
            ["by_state"] = stateNode,
            ["sla_breached"] = await query.CountAsync(c => c.SlaBreached, cancellationToken),
            ["awaiting_supplement"] = byState.Where(s => s.Key == CaseState.AwaitingSupplement).Sum(s => s.Count),
            ["suspended"] = byState.Where(s => s.Key == CaseState.Suspended).Sum(s => s.Count),
            ["has_risk_flag"] = await query.CountAsync(c => flagged.Contains(c.Id), cancellationToken),
            ["unassigned"] = await query.CountAsync(c => !assigned.Contains(c.Id), cancellationToken),
        };
    }

    private async Task<List<JsonNode>> OfficerSummariesAsync(IReadOnlyList<TransactionCase> rows, CancellationToken cancellationToken)
    {
        var ids = rows.Select(r => r.Id).ToList();
        var parcelMap = await ParcelMapAsync(rows.Select(r => r.ParcelId), false, cancellationToken);
        var flags = (await db.RiskFlags.Where(f => ids.Contains(f.CaseId) && f.Status == RiskFlagStatus.Open).ToListAsync(cancellationToken))
            .ToLookup(f => f.CaseId);
        var assigned = (await db.Assignments.Where(a => ids.Contains(a.CaseId) && a.ReleasedAt == null).ToListAsync(cancellationToken))
            .GroupBy(a => a.CaseId).ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.AssignedAt).First().OfficerId);
        return [.. rows.Select(c =>
        {
            var p = parcelMap.GetValueOrDefault(c.ParcelId);
            var node = new JsonObject
            {
                ["id"] = c.Id.ToString("D"),
                ["case_code"] = c.CaseCode,
                ["case_type"] = EnumText.Of(c.CaseType),
                ["state"] = EnumText.Of(c.State),
                ["step_no"] = (int)c.StepNo,
                ["parcel"] = new JsonObject
                {
                    ["parcel_code"] = p?.ParcelCode,
                    ["area_m2"] = Json.Number(p?.AreaM2),
                    ["admin_unit"] = Views.AdminUnitRef(c.AdminUnitCode),
                },
                ["declared_price_vnd"] = Json.Money(c.DeclaredPriceVnd),
                ["price_deviation_pct"] = Json.Number(c.PriceDeviationPct),
                ["risk_flags"] = new JsonArray([.. flags[c.Id].Select(Views.RiskFlag)]),
                ["submitted_at"] = Json.Time(c.SubmittedAt),
                ["current_step_due_at"] = Json.Time(c.CurrentStepDueAt),
                ["sla_breached"] = c.SlaBreached,
                ["sla_breach_days"] = c.SlaBreachDays,
                ["version"] = c.Version,
            };
            if (assigned.TryGetValue(c.Id, out var officer))
            {
                node["assigned_officer"] = Views.OfficerRef(officer);
            }

            return (JsonNode)node;
        })];
    }

    private JsonObject CitizenSummary(TransactionCase c, LandParcelRow? parcel, SupplementRequest? open)
    {
        var (required, label, due) = CitizenAction(c, open);
        return new JsonObject
        {
            ["id"] = c.Id.ToString("D"),
            ["case_code"] = c.CaseCode,
            ["case_type"] = EnumText.Of(c.CaseType),
            ["state"] = EnumText.Of(c.State),
            ["step_no"] = (int)c.StepNo,
            ["step_label"] = CaseStateMachine.StepLabel(c.StepNo),
            ["parcel_code"] = parcel?.ParcelCode ?? string.Empty,
            ["address_display"] = parcel?.AddressText ?? parcel?.ParcelCode ?? string.Empty,
            ["declared_price_vnd"] = Json.Money(c.DeclaredPriceVnd),
            ["is_partial"] = c.IsPartial,
            ["partial_area_m2"] = Json.Number(c.PartialAreaM2),
            ["partial_description"] = c.PartialDescription,
            ["citizen_action_required"] = required && c.CreatedByCitizenId == actor.Id,
            ["citizen_action_label"] = required && c.CreatedByCitizenId == actor.Id ? label : null,
            ["action_due_at"] = Json.Time(due),
            ["submitted_at"] = Json.Time(c.SubmittedAt),
            ["version"] = c.Version,
        };
    }

    private static (bool Required, string? Label, DateTimeOffset? Due) CitizenAction(TransactionCase c, SupplementRequest? open) => c.State switch
    {
        CaseState.Draft => (true, "Hoàn thiện và gửi hồ sơ", null),
        CaseState.AwaitingSupplement when open is not null => (true, "Nộp bổ sung hồ sơ", open.DueAt),
        _ => (false, null, null),
    };

    private static JsonObject MyParcel(ParcelInfo p)
    {
        var cert = p.Certificates.FirstOrDefault(x => x.Status == "issued");
        return new JsonObject
        {
            ["id"] = p.Id.ToString("D"),
            ["parcel_code"] = p.ParcelCode,
            ["map_sheet_no"] = p.MapSheetNo,
            ["parcel_no"] = p.ParcelNo,
            ["address_text"] = p.AddressText,
            ["admin_unit"] = Views.AdminUnitRef(p.AdminUnitCode),
            ["land_type"] = new JsonObject { ["code"] = p.LandTypeCode },
            ["area_m2"] = p.AreaM2,
            ["term_type"] = EnumText.Of(p.TermType),
            ["term_end_date"] = Json.Day(p.TermEndDate),
            ["certificate"] = cert is null ? null : new JsonObject { ["id"] = cert.Id.ToString("D"), ["certificate_no"] = cert.CertificateNo, ["status"] = cert.Status, ["issued_date"] = Json.Day(cert.IssuedDate) },
            ["trade_status"] = EnumText.Of(p.TradeStatus),
            ["sync_status"] = EnumText.Of(p.SyncStatus),
        };
    }

    private async Task<PageResult> TimelineRowsAsync(Guid caseId, bool citizenView, int skip, int take, CancellationToken cancellationToken)
    {
        var query = store.Children(db.History).Where(h => h.CaseId == caseId);
        if (citizenView)
        {
            query = query.Where(h => h.VisibleToCitizen && !h.IsInternalNote);
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderBy(h => h.OccurredAt).Skip(skip).Take(take).ToListAsync(cancellationToken);
        var codes = rows.Where(r => r.RejectReasonCode != null).Select(r => r.RejectReasonCode!).Distinct().ToList();
        var reasons = codes.Count == 0 ? [] : await db.RejectReasons.AsNoTracking().Where(r => codes.Contains(r.Code)).ToDictionaryAsync(r => r.Code, cancellationToken);
        return new PageResult([.. rows.Select(h => Views.Timeline(h, h.RejectReasonCode is { } c ? reasons.GetValueOrDefault(c) : null))], total);
    }

    private async Task<Dictionary<Guid, SupplementRequest>> OpenSupplementsAsync(IEnumerable<Guid> caseIds, CancellationToken cancellationToken)
    {
        var ids = caseIds.ToList();
        var rows = await store.Children(db.Supplements).Where(s => ids.Contains(s.CaseId) && s.Status == SupplementStatus.Open).ToListAsync(cancellationToken);
        return rows.GroupBy(s => s.CaseId).ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.RequestedAt).First());
    }

    private async Task<Dictionary<Guid, LandParcelRow>> ParcelMapAsync(IEnumerable<Guid> parcelIds, bool citizen, CancellationToken cancellationToken)
    {
        var ids = parcelIds.Distinct().ToList();
        var query = citizen ? db.Parcels.IgnoreQueryFilters() : db.Parcels;
        return await query.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, cancellationToken);
    }

    private async Task<IReadOnlyList<CaseDocumentInfo>> SafeDocumentsAsync(Guid caseId, CancellationToken cancellationToken)
    {
        try
        {
            return await documents.ListCaseDocumentsAsync(caseId, cancellationToken);
        }
        catch (GdddException ex) when (ex.Code is ErrorCodes.IntegrationUnavailable)
        {
            return [];
        }
    }

    private async Task<IReadOnlyList<RestrictionInfo>> SafeRestrictionsAsync(Guid parcelId, CancellationToken cancellationToken)
    {
        try
        {
            return await parcels.ListActiveRestrictionsAsync(parcelId, cancellationToken);
        }
        catch (GdddException ex) when (ex.Code is ErrorCodes.IntegrationUnavailable)
        {
            return [];
        }
    }

    private async Task<(string Type, Guid Id)?> LatestDecisionAsync(Guid caseId, CancellationToken cancellationToken)
    {
        var h = await db.History.Where(x => x.CaseId == caseId && (x.ActionCode == "approve" || x.ActionCode == "reject" || x.ActionCode == "leader_approve"))
            .OrderByDescending(x => x.OccurredAt).Select(x => new { x.Id, x.ActionCode }).FirstOrDefaultAsync(cancellationToken);
        return h is null ? null : (h.ActionCode == "reject" ? "case_rejection" : "case_approval", h.Id);
    }

    private static int? StepLimit(CaseState state, CaseSettings s) => state switch
    {
        CaseState.Submitted => s.ReceiveDays,
        CaseState.Received or CaseState.Verifying or CaseState.PendingLeaderApproval => s.VerifyDays,
        CaseState.Published => s.PublishDays,
        CaseState.Registering => s.RegisterDays,
        _ => null,
    };

    private static int? ElapsedWorkingDays(TransactionCase c, CaseSettings s, DateTimeOffset now)
    {
        var start = c.State switch
        {
            CaseState.Submitted => c.SubmittedAt,
            CaseState.Received or CaseState.Verifying or CaseState.PendingLeaderApproval => c.ReceivedAt,
            CaseState.Published => c.PublishedAt,
            _ => null,
        };
        return start is { } st
            ? s.Calendar.WorkingDaysBetween(RiskFlagEvaluator.Today(st), RiskFlagEvaluator.Today(now))
            : null;
    }
}
