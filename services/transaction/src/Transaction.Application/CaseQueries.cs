using System.Text.Json.Nodes;
using Gddd.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Một trang kết quả.</summary>
public sealed record PageResult(IReadOnlyList<JsonNode> Items, int Total, bool ScopeFiltered = false, JsonObject? Facets = null)
{
    /// <summary>Trường meta thêm ngoài PageMeta (ví dụ state_counts của CitizenCaseListMeta).</summary>
    public JsonObject? ExtraMeta { get; init; }
}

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

    /// <summary>Mã hồ sơ, khớp chính xác (task T2.C3).</summary>
    public string? CaseCode { get; init; }

    /// <summary>Chỉ hồ sơ chưa có phân công đang hiệu lực (officer_id = "unassigned").</summary>
    public bool Unassigned { get; init; }

    /// <summary>Sắp xếp (sort của GET /admin/cases); null/rỗng là thứ tự mặc định.</summary>
    public string? Sort { get; init; }
}

/// <summary>Truy vấn hồ sơ phía công dân và phía cán bộ. Lọc phạm vi ở tầng truy vấn (CaseStore, ScopedDbContext, RLS).</summary>
public sealed class CaseQueries(
    ITransactionDb db,
    ActorContext actor,
    CaseStore store,
    IParcelDirectory parcels,
    IDocumentDirectory documents,
    IAnchorStatusSource anchors,
    IOfficerDirectory officers,
    ISystemScope system,
    FinanceQueries finance,
    TimeProvider time)
{
    /// <summary>Hai vai nhận phân công (AssignableOfficer, bulk-assign).</summary>
    public static readonly IReadOnlySet<string> AssignableRoles = new HashSet<string>(StringComparer.Ordinal) { "receiving_officer", "verification_officer" };

    // ---------------- Công dân ----------------

    /// <summary>
    /// GET /cases. case_code khớp chính xác, vẫn trong phạm vi của công dân (ngoài phạm vi là 0 phần tử). meta.state_counts
    /// đếm mọi hồ sơ công dân xem được theo case_state, không theo bộ lọc của yêu cầu (CitizenCaseListMeta, task T2.C3).
    /// </summary>
    public async Task<PageResult> CitizenListAsync(IReadOnlyList<CaseState> states, string? caseCode, int page, int pageSize, CancellationToken cancellationToken)
    {
        var citizenId = actor.RequireCitizenId();
        var visible = store.CitizenVisible(citizenId);
        var counts = await visible.GroupBy(c => c.State).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        var stateCounts = new JsonObject();
        foreach (var x in counts.OrderBy(x => x.Key))
        {
            stateCounts[EnumText.Of(x.Key)] = x.Count;
        }

        var query = visible;
        if (states.Count > 0)
        {
            query = query.Where(c => states.Contains(c.State));
        }

        if (caseCode is not null)
        {
            query = query.Where(c => c.CaseCode == caseCode);
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(c => c.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var parcelMap = await ParcelMapAsync(rows.Select(r => r.ParcelId), true, cancellationToken);
        var open = await OpenSupplementsAsync(rows.Select(r => r.Id), cancellationToken);
        return new PageResult([.. rows.Select(c => (JsonNode)CitizenSummary(c, parcelMap.GetValueOrDefault(c.ParcelId), open.GetValueOrDefault(c.Id)))], total)
        {
            ExtraMeta = new JsonObject { ["state_counts"] = stateCounts },
        };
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
        var me = actor.Kind == ActorKind.Citizen ? actor.Id : null;
        node["parties"] = new JsonArray([.. (await store.Children(db.Parties).Where(p => p.CaseId == c.Id).OrderBy(p => p.CreatedAt).ToListAsync(cancellationToken)).Select(p => Views.Party(p, me))]);
        node["documents"] = new JsonArray([.. (await SafeDocumentsAsync(c.Id, cancellationToken)).Select(Views.Document)]);
        await AddTypeDetailAsync(node, c, parcel, cancellationToken);
        var checks = await store.Children(db.Verifications).Where(v => v.CaseId == c.Id && v.SupersededAt == null).ToListAsync(cancellationToken);
        node["article55"] = new JsonArray([.. Article55Service.Effective(checks).Select(Views.VerificationCheck)]);
        if (open is not null)
        {
            node["open_supplement"] = Views.Supplement(open, c.State);
        }

        node["timeline"] = new JsonArray([.. (await TimelineRowsAsync(c.Id, true, 0, 50, cancellationToken)).Items]);
        node["notary_organization_name"] = c.NotaryOrganizationName;
        node["current_step_due_at"] = Json.Time(c.CurrentStepDueAt);
        node["decision_anchor"] = await DecisionAnchorAsync(c, cancellationToken);
        node["handling_agency"] = await HandlingAgencyAsync(c, cancellationToken);
        node["reject_reason"] = c.State == CaseState.Rejected ? await RejectReasonAsync(c, cancellationToken) : null;
        return node;
    }

    /// <summary>
    /// Khối điều khoản theo hình thức (task T3.4): mortgage_detail, lease_detail, inheritance_detail chỉ có với hình thức
    /// tương ứng; chưa khai thì null.
    /// </summary>
    private async Task AddTypeDetailAsync(JsonObject node, TransactionCase c, ParcelInfo? parcel, CancellationToken cancellationToken)
    {
        switch (c.CaseType)
        {
            case CaseType.Mortgage:
                var m = await store.Children(db.MortgageDetails).AsNoTracking().FirstOrDefaultAsync(d => d.CaseId == c.Id, cancellationToken);
                node["mortgage_detail"] = m is null ? null : CaseDetailCommands.MortgageView(m);
                break;
            case CaseType.Lease:
                var l = await store.Children(db.LeaseDetails).AsNoTracking().FirstOrDefaultAsync(d => d.CaseId == c.Id, cancellationToken);
                node["lease_detail"] = l is null ? null
                    : CaseDetailCommands.LeaseView(l, parcel?.TermType == LandUseTermType.FixedTerm ? parcel.TermEndDate : null);
                break;
            case CaseType.Inheritance:
                var h = await store.Children(db.InheritanceDetails).AsNoTracking().FirstOrDefaultAsync(d => d.CaseId == c.Id, cancellationToken);
                node["inheritance_detail"] = h is null ? null
                    : CaseDetailCommands.InheritanceView(h, await CaseDetailCommands.HeirTotalAsync(db, c, parcel?.AreaM2 ?? 0m, cancellationToken));
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// GET /cases/{id}/intake-receipt (task T2.C3, T2.C5): giấy tiếp nhận là PDF ký PAdES ở signed_document_key của dòng
    /// receive; khoá lưu đổi thành presigned URL qua DocumentService.GetDownloadUrl, khoá không rời service (QT-C11). Chưa
    /// tiếp nhận: NOT_FOUND (case, not_received). Đã tiếp nhận mà chưa có tệp, hoặc document-service không có tệp của khoá:
    /// NOT_FOUND (intake_receipt, not_generated), không trả đường tải giả. CẦN CHỐT: CC-170 — mẫu giấy tiếp nhận chưa chốt
    /// nên bước tiếp nhận chưa sinh tệp. document-service không phản hồi: INTEGRATION_UNAVAILABLE (502).
    /// </summary>
    public async Task<JsonObject> IntakeReceiptAsync(Guid id, CancellationToken cancellationToken)
    {
        var c = await store.ForCitizenReadAsync(id, cancellationToken);
        var receive = await store.Children(db.History).AsNoTracking()
            .Where(h => h.CaseId == c.Id && h.ActionCode == "receive")
            .OrderByDescending(h => h.Seq).FirstOrDefaultAsync(cancellationToken);
        if (receive is null)
        {
            throw new GdddException(ErrorCodes.NotFound, details: [Errors.Detail("case", "not_received")]);
        }

        if (string.IsNullOrEmpty(receive.SignedDocumentKey))
        {
            throw NotGenerated();
        }

        var download = await documents.GetDownloadUrlAsync(c.Id, receive.SignedDocumentKey, cancellationToken) ?? throw NotGenerated();
        return new JsonObject
        {
            ["download_url"] = download.DownloadUrl,
            ["expires_at"] = Json.Time(download.ExpiresAt),
            ["file_name"] = download.FileName,
            ["signed_at"] = Json.Time(download.SignedAt),
        };

        static GdddException NotGenerated() => new(ErrorCodes.NotFound, details: [Errors.Detail("intake_receipt", "not_generated")]);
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
        var query = OfficerQuery(filter, allowedUnits, out var scopeFiltered);
        var facets = await FacetsAsync(query, cancellationToken);
        var total = await query.CountAsync(cancellationToken);
        var rows = await OrderOfficerCases(query, filter.Sort).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var summaries = await OfficerSummariesAsync(rows, cancellationToken);
        return new PageResult(summaries, total, scopeFiltered, facets);
    }

    /// <summary>
    /// Dữ liệu kết xuất case_list (CaseExportService.ExportCaseList): cùng bộ lọc, phạm vi và quyền case.list với
    /// GET /admin/cases; tối đa 5000 bản ghi. countOnly chỉ đếm sau khi kiểm bộ lọc, không tải dữ liệu kết xuất.
    /// </summary>
    public async Task<(int Total, IReadOnlyList<CaseListExportRow> Rows)> OfficerExportAsync(
        OfficerCaseFilter filter, IReadOnlySet<string>? allowedUnits, bool countOnly, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        actor.Require(Permissions.CaseList);
        if (!IsAllowedSort(filter.Sort))
        {
            throw Errors.Validation("filters.sort", "invalid_value");
        }

        var query = OfficerQuery(filter, allowedUnits, out _);
        var total = await query.CountAsync(cancellationToken);
        if (total > CaseListExportRules.MaxRows)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("filters", "too_many_rows")]);
        }

        if (countOnly || total == 0)
        {
            return (total, []);
        }

        var rows = await OrderOfficerCases(query, filter.Sort).Take(CaseListExportRules.MaxRows).ToListAsync(cancellationToken);
        var ids = rows.Select(r => r.Id).ToList();
        var parcelMap = await ParcelMapAsync(rows.Select(r => r.ParcelId), false, cancellationToken);
        var flags = (await db.RiskFlags.AsNoTracking()
            .Where(f => ids.Contains(f.CaseId) && f.Status == RiskFlagStatus.Open).ToListAsync(cancellationToken)).ToLookup(f => f.CaseId);
        var assigned = (await db.Assignments.AsNoTracking()
            .Where(a => ids.Contains(a.CaseId) && a.ReleasedAt == null).ToListAsync(cancellationToken))
            .GroupBy(a => a.CaseId).ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.Seq).First().OfficerId);
        var officerIds = assigned.Values.Distinct().ToList();
        var names = officerIds.Count == 0 ? new Dictionary<Guid, string>() : await OfficerNamesAsync(officerIds, cancellationToken);
        var parties = (await db.Parties.AsNoTracking().Where(p => ids.Contains(p.CaseId))
            .OrderBy(p => p.CreatedAt).ToListAsync(cancellationToken)).ToLookup(p => p.CaseId);
        IReadOnlyList<CaseListExportRow> exportRows =
        [
            .. rows.Select(c =>
            {
                var parcel = parcelMap.GetValueOrDefault(c.ParcelId);
                return new CaseListExportRow(
                    c.CaseCode,
                    CaseListExportText.CaseTypeLabel(c.CaseType),
                    CaseListExportText.StateLabel(c.State, c.CaseType),
                    (int)c.StepNo,
                    parcel?.ParcelCode ?? string.Empty,
                    c.AdminUnitCode,
                    c.DeclaredPriceVnd is { } declared ? (long)declared : null,
                    c.PriceDeviationPct,
                    string.Join(", ", flags[c.Id].OrderBy(f => EnumText.Of(f.FlagCode), StringComparer.Ordinal).Select(f => EnumText.Of(f.FlagCode))),
                    assigned.TryGetValue(c.Id, out var officer) ? names.GetValueOrDefault(officer) ?? officer.ToString("D") : string.Empty,
                    CaseListExportText.Parties(parties[c.Id]),
                    c.SubmittedAt,
                    c.CurrentStepDueAt,
                    c.SlaBreached,
                    c.SlaBreachDays,
                    c.Version);
            }),
        ];
        return (total, exportRows);
    }

    /// <summary>GET /admin/cases/{id}.</summary>
    public async Task<JsonObject> OfficerDetailAsync(Guid id, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.CaseRead);
        var c = await store.ForOfficerAsync(id, cancellationToken);
        var node = (JsonObject)(await OfficerSummariesAsync([c], cancellationToken))[0];
        // QT-CD1: luôn có mặt, kể cả khi null (QT-F15a).
        node["current_certificate_id"] = Json.Id(c.CurrentCertificateId);
        // QT-CD5 (task T4.C3): cùng nguồn với CasePriceAssessment (PriceView): transaction_case.reference_price_vnd đã
        // ghi trên hồ sơ; chưa tính thì null, luôn có mặt. Không gọi lại pricing-service ở đây.
        node["reference_price_vnd"] = Json.Money(c.ReferencePriceVnd);
        // QT-CD2: không gọi được land-parcel-service (hoặc không có thửa) thì 502, không trả parcel_detail thiếu trường.
        var parcel = await parcels.GetParcelAsync(c.ParcelId, cancellationToken)
            ?? throw new GdddException(ErrorCodes.IntegrationUnavailable, details: [Errors.Detail("parcel_id", "not_found_in_land_parcel_service")]);
        node["parcel_detail"] = OfficerParcelDetail(parcel);
        node["parties"] = new JsonArray([.. (await db.Parties.Where(p => p.CaseId == c.Id).OrderBy(p => p.CreatedAt).ToListAsync(cancellationToken)).Select(Views.Party)]);
        node["documents"] = new JsonArray([.. (await SafeDocumentsAsync(c.Id, cancellationToken)).Select(Views.Document)]);
        var checks = await db.Verifications.Where(v => v.CaseId == c.Id && v.SupersededAt == null).ToListAsync(cancellationToken);
        node["article55"] = new JsonArray([.. Article55Service.Effective(checks).Select(Views.VerificationCheck)]);
        node["active_restrictions"] = new JsonArray([.. (await SafeRestrictionsAsync(c.ParcelId, cancellationToken)).Select(Views.Restriction)]);
        node["history"] = new JsonArray([.. (await TimelineRowsAsync(c.Id, false, 0, 100, cancellationToken)).Items]);
        var assignment = await db.Assignments.Where(a => a.CaseId == c.Id && a.ReleasedAt == null).OrderByDescending(a => a.Seq).FirstOrDefaultAsync(cancellationToken);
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
            node["blockchain_anchor"] = AnchorViews.AnchorRef(await anchors.GetAsync(decision.Type, decision.Id, cancellationToken));
        }

        // V3 L2 (task T3.14): fees và escrow của OfficerCaseDetail. Hồ sơ chưa có gì về tiền cọc thì bỏ trường escrow.
        node["fees"] = await finance.OfficerFeesAsync(c, cancellationToken);
        if (await finance.OfficerEscrowAsync(c, cancellationToken) is { } escrow)
        {
            node["escrow"] = escrow;
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var now = time.GetUtcNow();
        var sla = new JsonObject();
        // QT-CD3 (task T4.C0): bước hiện tại không có hạn (hồ sơ đã kết thúc, trạng thái không tính hạn) thì null.
        sla["step_limit_working_days"] = StepLimit(c.State, settings);

        sla["elapsed_working_days"] = await ElapsedWorkingDaysAsync(c, settings, now, cancellationToken);
        sla["paused_seconds"] = c.SlaPausedSeconds;
        sla["total_elapsed_days"] = c.TotalElapsedDays ?? (c.SubmittedAt is { } submitted ? (int)Math.Floor((now - submitted).TotalDays) : 0);
        node["sla"] = sla;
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
    /// <remarks>
    /// Trả kèm version của hồ sơ để đặt ETag: đó là giá trị If-Match của
    /// PATCH /admin/cases/{id}/verification/{condition_code} (docs/04 QT-VD1, task T2.C13).
    /// </remarks>
    public async Task<(JsonObject Detail, int CaseVersion)> VerificationDetailWithVersionAsync(Guid id, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.CaseRead);
        var c = await store.ForOfficerAsync(id, cancellationToken);
        var rows = await db.Verifications.Where(v => v.CaseId == c.Id && v.SupersededAt == null).ToListAsync(cancellationToken);
        var stored = await db.SupplementaryChecks.Where(v => v.CaseId == c.Id && v.SupersededAt == null).ToListAsync(cancellationToken);
        var restrictions = await SafeRestrictionsAsync(c.ParcelId, cancellationToken);
        var supplementary = Article55.Evaluate(
            new ParcelFacts(true, true, null, null, null, [.. restrictions.Select(r => r.ToFact())]),
            RiskFlagEvaluator.Today(time.GetUtcNow()), new HashSet<VerificationConditionCode>(), false).Supplementary;
        return (VerificationDetail(c, new CurrentChecks(rows, stored), supplementary, restrictions), c.Version);
    }

    /// <summary>Dựng VerificationDetail từ bản hiện hành (superseded_at IS NULL) của hai bảng kiểm.</summary>
    public static JsonObject VerificationDetail(TransactionCase c, CurrentChecks checks, IReadOnlyList<SupplementaryOutcome> computedSupplementary, IReadOnlyList<RestrictionInfo> restrictions)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(checks);
        ArgumentNullException.ThrowIfNull(restrictions);
        var rows = checks.Conditions;
        var effective = Article55Service.Effective(rows);
        var checkedAt = effective.Max(r => r.CheckedAt) ?? c.UpdatedAt;
        var node = Article55Service.Summary(effective, Article55Service.SupplementaryNodes(checks.Supplementary, computedSupplementary), checkedAt);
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
        var passed = await db.Verifications.Where(v => ids.Contains(v.CaseId) && v.SupersededAt == null && v.Result == VerificationResult.Pass)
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

    /// <summary>Giá trị sort được phép của GET /admin/cases và case_list (tên trường, tiền tố trừ là giảm dần).</summary>
    public static bool IsAllowedSort(string? sort) => sort is null or "" or "current_step_due_at" or "-current_step_due_at"
        or "submitted_at" or "-submitted_at" or "case_code" or "-case_code" or "declared_price_vnd" or "-declared_price_vnd"
        or "created_at" or "-created_at" or "updated_at" or "-updated_at";

    private IQueryable<TransactionCase> OfficerQuery(OfficerCaseFilter filter, IReadOnlySet<string>? allowedUnits, out bool scopeFiltered)
    {
        var query = db.Cases.AsNoTracking().Where(c => c.State != CaseState.Draft);
        scopeFiltered = false;
        if (filter.AdminUnitCodes.Count > 0)
        {
            var units = allowedUnits is null ? filter.AdminUnitCodes.ToList() : filter.AdminUnitCodes.Where(allowedUnits.Contains).ToList();
            scopeFiltered = units.Count != filter.AdminUnitCodes.Count;
            query = query.Where(c => units.Contains(c.AdminUnitCode));
        }

        query = Apply(query, filter);
        if (filter.Unassigned)
        {
            query = query.Where(c => !db.Assignments.Any(a => a.CaseId == c.Id && a.ReleasedAt == null));
        }
        else if (filter.OfficerId is { } officerId)
        {
            query = query.Where(c => db.Assignments.Any(a => a.CaseId == c.Id && a.OfficerId == officerId && a.ReleasedAt == null));
        }

        if (filter.RiskFlags.Count > 0)
        {
            var codes = filter.RiskFlags.ToList();
            query = query.Where(c => db.RiskFlags.Any(f => f.CaseId == c.Id && f.Status == RiskFlagStatus.Open && codes.Contains(f.FlagCode)));
        }

        return query;
    }

    private static IQueryable<TransactionCase> OrderOfficerCases(IQueryable<TransactionCase> query, string? sort) => sort switch
    {
        null or "" or "current_step_due_at" => query.OrderBy(c => c.CurrentStepDueAt == null).ThenBy(c => c.CurrentStepDueAt)
            .ThenByDescending(c => c.SubmittedAt).ThenBy(c => c.Id),
        "-current_step_due_at" => query.OrderBy(c => c.CurrentStepDueAt == null).ThenByDescending(c => c.CurrentStepDueAt)
            .ThenByDescending(c => c.SubmittedAt).ThenBy(c => c.Id),
        "submitted_at" => query.OrderBy(c => c.SubmittedAt).ThenBy(c => c.Id),
        "-submitted_at" => query.OrderByDescending(c => c.SubmittedAt).ThenBy(c => c.Id),
        "case_code" => query.OrderBy(c => c.CaseCode).ThenBy(c => c.Id),
        "-case_code" => query.OrderByDescending(c => c.CaseCode).ThenBy(c => c.Id),
        "declared_price_vnd" => query.OrderBy(c => c.DeclaredPriceVnd).ThenBy(c => c.Id),
        "-declared_price_vnd" => query.OrderByDescending(c => c.DeclaredPriceVnd).ThenBy(c => c.Id),
        "created_at" => query.OrderBy(c => c.CreatedAt).ThenBy(c => c.Id),
        "-created_at" => query.OrderByDescending(c => c.CreatedAt).ThenBy(c => c.Id),
        "updated_at" => query.OrderBy(c => c.UpdatedAt).ThenBy(c => c.Id),
        "-updated_at" => query.OrderByDescending(c => c.UpdatedAt).ThenBy(c => c.Id),
        _ => throw Errors.Validation("filters.sort", "invalid_value"),
    };

    private async Task<IReadOnlyDictionary<Guid, string>> OfficerNamesAsync(IReadOnlyCollection<Guid> officerIds, CancellationToken cancellationToken)
    {
        try
        {
            return await officers.GetOfficerNamesAsync(officerIds, cancellationToken);
        }
        catch (GdddException ex) when (ex.Definition.Code == ErrorCodes.IntegrationUnavailable)
        {
            // Họ tên cán bộ chỉ là cột hiển thị của tệp kết xuất; không tra được thì dùng mã cán bộ.
            return new Dictionary<Guid, string>();
        }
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

        if (f.CaseCode is { } caseCode)
        {
            query = query.Where(c => c.CaseCode == caseCode);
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
            .GroupBy(a => a.CaseId).ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.Seq).First().OfficerId);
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

    /// <summary>
    /// OfficerCaseParcelDetail (QT-CD2, task T4.C0): MyParcel cộng certificates (mọi giấy của thửa, gồm giấy đã thay thế
    /// hoặc thu hồi) và address_resolution_status bắt buộc, kèm địa chỉ cũ để đối chiếu.
    /// </summary>
    internal static JsonObject OfficerParcelDetail(ParcelInfo p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var node = MyParcel(p);
        node["trade_status_reason"] = p.TradeStatusReason;
        node["version"] = p.Version;
        node["certificates"] = new JsonArray([.. p.Certificates.Select(Certificate)]);
        node["address_resolution_status"] = p.AddressResolutionStatus;
        node["legacy_address_text"] = p.LegacyAddressText;
        if (p.LegacyAdminUnitCode is { } legacy)
        {
            node["legacy_admin_unit"] = Views.AdminUnitRef(legacy);
        }

        return node;
    }

    private static JsonObject Certificate(CertificateInfo c)
    {
        var node = new JsonObject
        {
            ["id"] = c.Id.ToString("D"),
            ["certificate_no"] = c.CertificateNo,
            ["issued_date"] = Json.Day(c.IssuedDate),
            ["issued_by"] = c.IssuedBy,
            ["status"] = c.Status,
            ["issued_address_text"] = c.IssuedAddressText,
            ["area_m2"] = Json.Number(c.AreaM2),
        };
        if (c.IssuedAdminUnitCode is { } unit)
        {
            node["issued_admin_unit"] = Views.AdminUnitRef(unit);
        }

        return node;
    }

    private async Task<PageResult> TimelineRowsAsync(Guid caseId, bool citizenView, int skip, int take, CancellationToken cancellationToken)
    {
        var query = store.Children(db.History).Where(h => h.CaseId == caseId);
        if (citizenView)
        {
            query = query.Where(h => h.VisibleToCitizen && !h.IsInternalNote);
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderBy(h => h.Seq).Skip(skip).Take(take).ToListAsync(cancellationToken);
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

    /// <summary>
    /// GET /admin/cases/{id}/assignable-officers (task T2.C3, thay CẦN CHỐT T2.9-OFFICER-LIST): cán bộ nhận được phân công
    /// theo AccessService.ListOfficersForAssignment (địa bàn, hình thức, vai trò; không trả quản trị hệ thống), kèm số hồ
    /// sơ đang phân công. Mã quyền case.reassign; hồ sơ ngoài phạm vi là NOT_FOUND.
    /// </summary>
    public async Task<JsonArray> AssignableOfficersAsync(Guid id, string roleCode, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.CaseReassign);
        if (!AssignableRoles.Contains(roleCode))
        {
            throw Errors.Validation("role_code", "invalid");
        }

        var c = await store.ForOfficerAsync(id, cancellationToken);
        var list = await officers.ListForAssignmentAsync(roleCode, c.AdminUnitCode, c.CaseType, cancellationToken);
        var ids = list.Select(o => o.Id).ToList();

        // Đếm tải trên mọi hồ sơ của cán bộ được chọn, không chỉ trong phạm vi người gọi: chạy dưới tài khoản dịch vụ, chỉ
        // trả con số, không trả nội dung hồ sơ.
        var counts = ids.Count == 0 ? [] : await system.RunAsync("transaction-assignable-officers", async sp =>
        {
            var sdb = sp.GetRequiredService<ITransactionDb>();
            var open = CaseStateMachine.OpenStates.Append(CaseState.Suspended).ToArray();
            return await sdb.Assignments.AsNoTracking()
                .Where(a => ids.Contains(a.OfficerId) && a.ReleasedAt == null)
                .Join(sdb.Cases.AsNoTracking().Where(x => open.Contains(x.State)), a => a.CaseId, x => x.Id, (a, x) => a.OfficerId)
                .GroupBy(o => o).Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count, CancellationToken.None);
        });
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        return new JsonArray([.. list.Select(o => (JsonNode)new JsonObject
        {
            ["id"] = o.Id.ToString("D"),
            ["full_name"] = o.FullName,
            ["unit_name"] = string.IsNullOrEmpty(o.UnitName) ? null : o.UnitName,
            ["open_case_count"] = counts.GetValueOrDefault(o.Id),
            ["case_load_limit"] = settings.OfficerCaseLoadLimit,
        })]);
    }

    // PublicAnchorRef của quyết định gần nhất (duyệt, từ chối, trả lại); null khi chưa có quyết định. Chưa xác nhận thì
    // verification_code và anchored_at null, không bao giờ mã giả (ràng buộc 6, QT-L5).
    private async Task<JsonObject?> DecisionAnchorAsync(TransactionCase c, CancellationToken cancellationToken)
    {
        var h = await store.Children(db.History).AsNoTracking()
            .Where(x => x.CaseId == c.Id && (x.ActionCode == "approve" || x.ActionCode == "reject" || x.ActionCode == "leader_approve" || x.ActionCode == "return"))
            .OrderByDescending(x => x.Seq).Select(x => new { x.Id, x.ActionCode }).FirstOrDefaultAsync(cancellationToken);
        if (h is null)
        {
            return null;
        }

        var type = h.ActionCode switch
        {
            "reject" => "case_rejection",
            "return" => "case_step_change",
            _ => "case_approval",
        };
        var anchor = await anchors.GetAsync(type, h.Id, cancellationToken);
        var confirmed = anchor is { Status: "confirmed" };
        return new JsonObject
        {
            ["status"] = anchor?.Status ?? "pending",
            ["verification_code"] = confirmed ? anchor!.VerificationCode : null,
            ["anchored_at"] = confirmed ? Json.Time(anchor!.AnchoredAt) : null,
        };
    }

    // Cơ quan đang xử lý: phường, xã của hồ sơ và chi nhánh phụ trách (ResolveRegistryBranch). Nháp: null.
    private async Task<JsonObject?> HandlingAgencyAsync(TransactionCase c, CancellationToken cancellationToken)
    {
        if (c.State == CaseState.Draft)
        {
            return null;
        }

        AdminUnitInfo? unit = null;
        RegistryBranchInfo? branch = null;
        try
        {
            unit = await parcels.GetAdminUnitAsync(c.AdminUnitCode, cancellationToken);
        }
        catch (GdddException ex) when (ex.Code is ErrorCodes.IntegrationUnavailable)
        {
            unit = null;
        }

        try
        {
            branch = await officers.ResolveRegistryBranchAsync(c.AdminUnitCode, cancellationToken);
        }
        catch (GdddException ex) when (ex.Code is ErrorCodes.IntegrationUnavailable)
        {
            // identity-service không phản hồi: trả null như phường, xã chưa gán chi nhánh, không chặn xem hồ sơ.
            branch = null;
        }

        return new JsonObject
        {
            ["admin_unit"] = Views.AdminUnitRef(c.AdminUnitCode, unit),
            ["registry_branch"] = branch is null ? null : new JsonObject
            {
                ["id"] = branch.Id.ToString("D"),
                ["branch_code"] = branch.BranchCode,
                ["name"] = branch.Name,
                // RegistryBranchContact (task T4.C2): địa chỉ, số điện thoại công khai; null khi chưa nạp, không hiển thị số giả.
                ["address"] = branch.Address,
                ["phone"] = branch.Phone,
            },
        };
    }

    // Lý do từ chối mẫu chốt lúc quyết định (legal_basis_snapshot), kèm hạn khiếu nại.
    private async Task<JsonObject?> RejectReasonAsync(TransactionCase c, CancellationToken cancellationToken)
    {
        var h = await store.Children(db.History).AsNoTracking()
            .Where(x => x.CaseId == c.Id && x.ActionCode == "reject" && x.RejectReasonCode != null)
            .OrderByDescending(x => x.Seq).FirstOrDefaultAsync(cancellationToken);
        if (h is null)
        {
            return null;
        }

        var reason = await db.RejectReasons.AsNoTracking().FirstOrDefaultAsync(r => r.Code == h.RejectReasonCode, cancellationToken);
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var appealDays = reason is { AppealDays: > 0 } ? reason.AppealDays : settings.AppealWindowDays;
        var appealable = reason?.IsAppealable ?? true;
        return new JsonObject
        {
            ["code"] = h.RejectReasonCode,
            ["name"] = reason?.Name ?? h.RejectReasonCode,
            ["legal_basis"] = h.LegalBasisSnapshot ?? reason?.LegalBasis ?? string.Empty,
            ["appeal_deadline_at"] = appealable ? Json.Time(OfficerCaseCommands.EndOfDayAfter(h.OccurredAt, appealDays)) : null,
        };
    }

    private async Task<(string Type, Guid Id)?> LatestDecisionAsync(Guid caseId, CancellationToken cancellationToken)
    {
        var h = await db.History.Where(x => x.CaseId == caseId && (x.ActionCode == "approve" || x.ActionCode == "reject" || x.ActionCode == "leader_approve"))
            .OrderByDescending(x => x.Seq).Select(x => new { x.Id, x.ActionCode }).FirstOrDefaultAsync(cancellationToken);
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

    /// <summary>
    /// Số ngày làm việc đã qua của bước hiện tại (OfficerCaseDetail.sla.elapsed_working_days, kiểu integer, không null — V3
    /// L2). Mốc vào bước: bước 2 là lúc gửi, bước 3 (tiếp nhận, thẩm định, chờ lãnh đạo) là lúc tiếp nhận, bước công khai là
    /// lúc công khai; bước khác là lần chuyển gần nhất vào trạng thái hiện tại trong case_state_history. Hồ sơ đã đóng không
    /// còn bước đang chạy nên là 0.
    /// </summary>
    private async Task<int> ElapsedWorkingDaysAsync(TransactionCase c, CaseSettings s, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (CaseStateMachine.IsTerminal(c.State))
        {
            return 0;
        }

        var start = c.State switch
        {
            CaseState.Submitted => c.SubmittedAt,
            CaseState.Received or CaseState.Verifying or CaseState.PendingLeaderApproval => c.ReceivedAt,
            CaseState.Published => c.PublishedAt,
            _ => null,
        };
        var state = c.State;
        start ??= await db.History.AsNoTracking()
            .Where(h => h.CaseId == c.Id && h.ToState == state && h.FromState != state)
            .OrderByDescending(h => h.Seq)
            .Select(h => (DateTimeOffset?)h.OccurredAt)
            .FirstOrDefaultAsync(cancellationToken);
        start ??= c.SubmittedAt ?? c.CreatedAt;
        return Math.Max(0, s.Calendar.WorkingDaysBetween(RiskFlagEvaluator.Today(start.Value), RiskFlagEvaluator.Today(now)));
    }
}
