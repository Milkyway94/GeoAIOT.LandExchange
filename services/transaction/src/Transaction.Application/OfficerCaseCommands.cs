using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Kết quả cán bộ gửi cho một điều kiện hoặc phép kiểm bổ sung.</summary>
public sealed record ConditionInput(string Code, VerificationResult Result, VerificationDataSource DataSource, string? SourceReference, string? EvidenceNote, Guid? RelatedRestrictionId = null);

/// <summary>Thân POST /admin/cases/{id}/approve.</summary>
public sealed record ApproveInput(IReadOnlyList<ConditionInput> Conditions, IReadOnlyList<ConditionInput> Supplementary, string? Note, string? SignatureId);

/// <summary>
/// Lệnh của cán bộ trên hồ sơ (docs/04 mục 3.6, 3.7). Thứ tự kiểm theo docs/06 mục 1: mã quyền, nạp hồ sơ trong phạm
/// vi (ngoài phạm vi là NOT_FOUND, không lộ hồ sơ tồn tại), hình thức được giao (chỉ hành động quyết định), phiên bản.
/// </summary>
public sealed class OfficerCaseCommands(
    ITransactionDb db,
    ActorContext actor,
    CaseStore store,
    CaseWorkflow workflow,
    Article55Service article55,
    IParcelDirectory parcels,
    IOfficerScopeChecker scopeChecker,
    IOptions<CaseOptions> options)
{
    /// <summary>Vai của cán bộ xác thực trong case_assignment.</summary>
    public const string VerificationRole = "verification_officer";

    /// <summary>POST /admin/cases/{id}/receive.</summary>
    public async Task<(TransactionCase Case, Guid AuditId)> ReceiveAsync(Guid id, int? expectedVersion, string? note, CancellationToken cancellationToken)
    {
        var c = await LoadAsync(id, Permissions.CaseIntake, true, expectedVersion, cancellationToken);
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var history = await workflow.TransitionAsync(c, CaseState.Received, "receive", settings, new TransitionInput { ReasonText = note }, cancellationToken);
        var auditId = workflow.RecordDecision(c, history, "case.receive", "Tiếp nhận hồ sơ", LedgerRecordType.CaseStepChange, settings);
        await db.SaveAsync(cancellationToken);
        return (c, auditId);
    }

    /// <summary>
    /// POST /admin/cases/{id}/verification/refresh: đọc lại nguồn, cập nhật tự kiểm. Hồ sơ đang received thì cán bộ
    /// gọi nhận việc xác thực: chuyển verifying và tự phân công. CẦN CHỐT: T2.6-VERIFY-CLAIM — chương 01 không nêu
    /// endpoint chuyển received sang verifying; đề xuất dùng bước nhận việc này với quyền case.verify.claim.
    /// </summary>
    public async Task<(TransactionCase Case, Article55Run Run, IReadOnlyList<VerificationCheck> Rows)> RefreshAsync(Guid id, CancellationToken cancellationToken)
    {
        var c = await LoadAsync(id, Permissions.CaseVerifyClaim, true, null, cancellationToken);
        if (c.State is not (CaseState.Received or CaseState.Verifying))
        {
            throw Errors.InvalidTransition(c.State, CaseState.Verifying);
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var run = await article55.RunAsync(c, settings, cancellationToken);
        if (run.Parcel is null)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable);
        }

        await article55.SavePreliminaryAsync(c, run, cancellationToken);
        if (c.State == CaseState.Received)
        {
            var history = await workflow.TransitionAsync(c, CaseState.Verifying, "assign", settings, new TransitionInput(), cancellationToken);
            await AssignAsync(c, actor.RequireOfficerId(), VerificationRole, "manual", null, history.OccurredAt, cancellationToken);
            workflow.RecordDecision(c, history, "case.verify_claim", "Nhận việc xác thực pháp lý", LedgerRecordType.CaseStepChange, settings);
        }

        await db.SaveAsync(cancellationToken);
        var rows = await db.Verifications.Where(v => v.CaseId == c.Id).ToListAsync(cancellationToken);
        return (c, run, rows);
    }

    /// <summary>PATCH /admin/cases/{id}/verification/{condition_code}: kết luận chính thức một điều kiện.</summary>
    public async Task<VerificationCheck> DecideConditionAsync(Guid id, VerificationConditionCode code, ConditionInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var c = await LoadAsync(id, Permissions.CaseEligibilityDecide, true, null, cancellationToken);
        if (c.State != CaseState.Verifying)
        {
            throw Errors.InvalidTransition(c.State, CaseState.Verifying);
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var now = workflow.Now();
        var row = await UpsertOfficialAsync(c, code, input, now, cancellationToken);

        // CẦN CHỐT: T2.6-LEDGER-VERIFICATION — kết luận từng điều kiện ghi mốc theo lô (case_step_change); quyết định duyệt
        // cuối cùng mới ghi mốc tức thời (case_approval).
        var canonical = new JsonObject
        {
            ["id"] = row.Id.ToString("D"),
            ["case_id"] = c.Id.ToString("D"),
            ["condition_code"] = EnumText.Of(code),
            ["result"] = EnumText.Of(row.Result),
            ["data_source"] = EnumText.Of(row.DataSource),
            ["checked_by"] = actor.RequireOfficerId().ToString("D"),
            ["checked_at"] = VietnamTime.ToUtcRfc3339(now),
            ["canonicalization_version"] = RecordHash.CanonicalizationVersion,
        };
        workflow.RecordLedger(c, "case.verification_decide", "Kết luận điều kiện Điều 55",
            new LedgerRecord(LedgerRecordType.CaseStepChange, row.Id, "verification_check", RecordHash.Of(canonical)),
            settings, new JsonObject { ["condition_code"] = EnumText.Of(code), ["result"] = EnumText.Of(row.Result) }, AuditCategory.CaseDecision, now);
        await db.SaveAsync(cancellationToken);
        return row;
    }

    /// <summary>POST /admin/cases/{id}/approve (QT-AC4..AC9).</summary>
    public async Task<(TransactionCase Case, Guid AuditId, Listing? Listing, long? Threshold)> ApproveAsync(Guid id, int? expectedVersion, ApproveInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var c = await LoadAsync(id, Permissions.CaseApprove, true, expectedVersion, cancellationToken);
        if (string.IsNullOrWhiteSpace(input.SignatureId))
        {
            throw new GdddException(ErrorCodes.AuthSignatureRequired);
        }

        if (!CaseStateMachine.CanTransition(c.CaseType, c.State, CaseState.Published))
        {
            throw Errors.InvalidTransition(c.State, CaseState.Published);
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var results = ParseConditions(input.Conditions, settings);
        var failing = results.Where(r => r.Value.Result != VerificationResult.Pass).Select(r => r.Key).ToList();
        if (failing.Count > 0)
        {
            throw new GdddException(ErrorCodes.CaseArticle55Failed, details: [.. failing.Select(f => Errors.Detail("condition_code", "not_pass", EnumText.Of(f)))]);
        }

        if (await BlockingRestrictionAsync(c, cancellationToken) is { } blocking)
        {
            await SuspendCoreAsync(c, "restriction", $"Phát sinh văn bản ngăn chặn {blocking.DocumentNo} khi duyệt hồ sơ.", blocking.Id, settings, cancellationToken);
            await db.SaveAsync(cancellationToken);
            throw new GdddException(ErrorCodes.RestrictionActive, details: [Errors.Detail("restriction_id", "active", blocking.Id.ToString("D"))]);
        }

        var now = workflow.Now();
        foreach (var (code, r) in results)
        {
            await UpsertOfficialAsync(c, code, r, now, cancellationToken);
        }

        var details = new JsonObject
        {
            ["conditions"] = new JsonArray([.. results.Select(r => (JsonNode)new JsonObject { ["condition_code"] = EnumText.Of(r.Key), ["result"] = EnumText.Of(r.Value.Result) })]),
            ["supplementary_checks"] = new JsonArray([.. input.Supplementary.Select(s => (JsonNode)new JsonObject { ["check_code"] = s.Code, ["result"] = EnumText.Of(s.Result) })]),
        };

        if (c.DeclaredPriceVnd is { } price && price > settings.TwoLevelApprovalVnd)
        {
            c.RequiresTwoLevelApproval = true;
            c.VerifiedAt = now;
            var pending = await workflow.TransitionAsync(c, CaseState.PendingLeaderApproval, "approve", settings,
                new TransitionInput { ReasonText = input.Note, SignatureId = input.SignatureId }, cancellationToken);
            var pendingAudit = workflow.RecordDecision(c, pending, "case.approve", "Duyệt hồ sơ cấp cán bộ, chờ lãnh đạo duyệt thêm", LedgerRecordType.CaseApproval, settings, details);
            await db.SaveAsync(cancellationToken);
            return (c, pendingAudit, null, settings.TwoLevelApprovalVnd);
        }

        c.VerifiedAt = now;
        var history = await workflow.TransitionAsync(c, CaseState.Published, "approve", settings,
            new TransitionInput { ReasonText = input.Note, SignatureId = input.SignatureId }, cancellationToken);
        var auditId = workflow.RecordDecision(c, history, "case.approve", "Duyệt hồ sơ", LedgerRecordType.CaseApproval, settings, details);
        var listing = await PublishListingAsync(c, results.Count(r => r.Value.Result == VerificationResult.Pass), now, cancellationToken);
        await db.SaveAsync(cancellationToken);
        return (c, auditId, listing, null);
    }

    /// <summary>POST /admin/cases/{id}/reject: chỉ lý do theo mẫu (ràng buộc 7).</summary>
    public async Task<(TransactionCase Case, RejectReason Reason, DateTimeOffset AppealDeadline, Guid AuditId)> RejectAsync(
        Guid id, int? expectedVersion, string? reasonCode, string? reasonText, string? signatureId, CancellationToken cancellationToken)
    {
        var c = await LoadAsync(id, Permissions.CaseReject, true, expectedVersion, cancellationToken);
        var reason = await RequireReasonAsync(reasonCode, cancellationToken);
        if (string.IsNullOrWhiteSpace(signatureId))
        {
            throw new GdddException(ErrorCodes.AuthSignatureRequired);
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var (deadline, audit) = await RejectCoreAsync(c, reason, reasonText, signatureId, "case.reject", "Từ chối hồ sơ", settings, cancellationToken);
        await db.SaveAsync(cancellationToken);
        return (c, reason, deadline, audit);
    }

    /// <summary>POST /admin/cases/{id}/leader-approve.</summary>
    public async Task<(TransactionCase Case, Guid AuditId)> LeaderDecideAsync(
        Guid id, int? expectedVersion, string decision, string? reasonCode, string? note, string? signatureId, CancellationToken cancellationToken)
    {
        var c = await LoadAsync(id, Permissions.CaseApproveDual, true, expectedVersion, cancellationToken);
        if (c.State != CaseState.PendingLeaderApproval)
        {
            throw Errors.InvalidTransition(c.State, decision == "approve" ? CaseState.Published : CaseState.Rejected);
        }

        if (string.IsNullOrWhiteSpace(signatureId))
        {
            throw new GdddException(ErrorCodes.AuthSignatureRequired);
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        if (decision == "reject")
        {
            var reason = await RequireReasonAsync(reasonCode, cancellationToken);
            var (_, rejectAudit) = await RejectCoreAsync(c, reason, note, signatureId, "case.leader_reject", "Lãnh đạo từ chối hồ sơ", settings, cancellationToken);
            await db.SaveAsync(cancellationToken);
            return (c, rejectAudit);
        }

        var now = workflow.Now();
        c.LeaderApprovedBy = actor.RequireOfficerId();
        c.LeaderApprovedAt = now;
        var history = await workflow.TransitionAsync(c, CaseState.Published, "leader_approve", settings,
            new TransitionInput { ReasonText = note, SignatureId = signatureId }, cancellationToken);
        var auditId = workflow.RecordDecision(c, history, "case.leader_approve", "Lãnh đạo duyệt hồ sơ vượt ngưỡng", LedgerRecordType.CaseApproval, settings);
        var passed = await db.Verifications.CountAsync(v => v.CaseId == c.Id && !v.IsPreliminary && v.Result == VerificationResult.Pass, cancellationToken);
        await PublishListingAsync(c, passed, now, cancellationToken);
        await db.SaveAsync(cancellationToken);
        return (c, auditId);
    }

    /// <summary>POST /admin/cases/{id}/request-supplement.</summary>
    public async Task<SupplementRequest> RequestSupplementAsync(Guid id, int? expectedVersion, IReadOnlyList<string> documentTypes, string reasonText, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(documentTypes);
        var c = await LoadAsync(id, Permissions.CaseRequestSupplement, false, expectedVersion, cancellationToken);
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var history = await workflow.TransitionAsync(c, CaseState.AwaitingSupplement, "request_supplement", settings,
            new TransitionInput { ReasonText = reasonText }, cancellationToken);
        var request = new SupplementRequest
        {
            Id = Guid.CreateVersion7(),
            CaseId = c.Id,
            RequestedBy = actor.RequireOfficerId(),
            RequestedDocumentTypes = [.. documentTypes],
            ReasonText = reasonText,
            RequestedAt = history.OccurredAt,
            DueAt = EndOfDayAfter(history.OccurredAt, settings.SupplementResponseDays),
            Status = SupplementStatus.Open,
            SlaPauseStartedAt = history.OccurredAt,
        };
        db.Supplements.Add(request);
        workflow.Enqueue("case.supplement_requested", c.Id, history.OccurredAt, new JsonObject
        {
            ["case_id"] = c.Id.ToString("D"),
            ["supplement_request_id"] = request.Id.ToString("D"),
            ["requested_document_types"] = Json.Strings(documentTypes),
            ["due_at"] = VietnamTime.ToUtcRfc3339(request.DueAt),
        });
        workflow.RecordDecision(c, history, "case.request_supplement", "Yêu cầu bổ sung hồ sơ", LedgerRecordType.CaseStepChange, settings);
        await db.SaveAsync(cancellationToken);
        return request;
    }

    /// <summary>POST /admin/cases/{id}/suspend. Không đụng tới tiền cọc (QD-COC-01).</summary>
    public async Task<(TransactionCase Case, Guid AuditId)> SuspendAsync(Guid id, int? expectedVersion, string reasonCode, string reasonText, Guid? restrictionId, CancellationToken cancellationToken)
    {
        var c = await LoadAsync(id, Permissions.CaseSuspend, false, expectedVersion, cancellationToken);
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var audit = await SuspendCoreAsync(c, reasonCode, reasonText, restrictionId, settings, cancellationToken);
        await db.SaveAsync(cancellationToken);
        return (c, audit);
    }

    /// <summary>POST /admin/cases/{id}/resume: về trạng thái trước khi tạm dừng (CC-121).</summary>
    public async Task<(TransactionCase Case, Guid AuditId)> ResumeAsync(Guid id, int? expectedVersion, string? note, CancellationToken cancellationToken)
    {
        var c = await LoadAsync(id, Permissions.CaseSuspend, false, expectedVersion, cancellationToken);
        if (c.State != CaseState.Suspended)
        {
            throw Errors.InvalidTransition(c.State, CaseState.Verifying);
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var target = await CitizenCaseCommands.PreviousStateAsync(db, c.Id, CaseState.Suspended, CaseState.Verifying, cancellationToken);
        var history = await workflow.TransitionAsync(c, target, "resume", settings, new TransitionInput { ReasonText = note }, cancellationToken);
        var listing = await db.Listings.FirstOrDefaultAsync(l => l.CaseId == c.Id && l.DeletedAt == null, cancellationToken);
        if (listing is { Status: ListingStatus.Restricted } && target == CaseState.Published)
        {
            listing.Status = ListingStatus.Published;
            listing.Version++;
        }

        var audit = workflow.RecordDecision(c, history, "case.resume", "Tiếp tục xử lý hồ sơ", LedgerRecordType.CaseStepChange, settings);
        await db.SaveAsync(cancellationToken);
        return (c, audit);
    }

    /// <summary>POST /admin/cases/{id}/assign.</summary>
    public async Task<CaseAssignment> AssignManualAsync(Guid id, Guid officerId, string roleCode, string reason, string? note, CancellationToken cancellationToken)
    {
        var c = await LoadAsync(id, Permissions.CaseReassign, false, null, cancellationToken);
        if (!await scopeChecker.IsAllowedAsync(officerId, Permissions.CaseRead, c.AdminUnitCode, c.CaseType, cancellationToken))
        {
            throw new GdddException(ErrorCodes.DataScopeDenied, details: [Errors.Detail("officer_id", "out_of_scope", officerId.ToString("D"))]);
        }

        var assignment = await AssignAsync(c, officerId, roleCode, reason, note, workflow.Now(), cancellationToken);
        workflow.AddHistory(c, "assign", note, internalNote: true, visibleToCitizen: false);
        workflow.RecordEdit(c, "case.assign", "Phân công cán bộ", new JsonObject { ["officer_id"] = officerId.ToString("D"), ["role_code"] = roleCode, ["assignment_reason"] = reason });
        await db.SaveAsync(cancellationToken);
        return assignment;
    }

    /// <summary>POST /admin/cases/{id}/notes.</summary>
    public async Task<CaseStateHistory> AddNoteAsync(Guid id, string text, bool visibleToCitizen, CancellationToken cancellationToken)
    {
        var c = await LoadAsync(id, Permissions.CaseInternalNote, false, null, cancellationToken);
        var history = workflow.AddHistory(c, "data_edit", text, internalNote: !visibleToCitizen, visibleToCitizen: visibleToCitizen);
        await db.SaveAsync(cancellationToken);
        return history;
    }

    /// <summary>POST /admin/cases/{id}/risk-flags/{flag_id}/review.</summary>
    public async Task<CaseRiskFlag> ReviewFlagAsync(Guid id, Guid flagId, RiskFlagStatus status, string? note, CancellationToken cancellationToken)
    {
        var c = await LoadAsync(id, Permissions.CaseEligibilityDecide, false, null, cancellationToken);
        if (status == RiskFlagStatus.Open)
        {
            throw Errors.Validation("status", "must_be_reviewed_or_dismissed");
        }

        if (status == RiskFlagStatus.Dismissed && string.IsNullOrWhiteSpace(note))
        {
            throw Errors.Validation("review_note", "required_when_dismissed");
        }

        var flag = await db.RiskFlags.FirstOrDefaultAsync(f => f.Id == flagId && f.CaseId == c.Id, cancellationToken) ?? throw Errors.NotFound();
        flag.Status = status;
        flag.ReviewNote = note;
        flag.ReviewedBy = actor.RequireOfficerId();
        flag.ReviewedAt = workflow.Now();
        flag.Version++;
        workflow.RecordEdit(c, "case.risk_flag_review", "Rà soát cờ rủi ro", new JsonObject { ["flag_code"] = EnumText.Of(flag.FlagCode), ["status"] = EnumText.Of(status) });
        await db.SaveAsync(cancellationToken);
        return flag;
    }

    /// <summary>Tạm dừng dùng chung cho lệnh cán bộ và tiến trình nền.</summary>
    public async Task<Guid> SuspendCoreAsync(TransactionCase c, string reasonCode, string reasonText, Guid? restrictionId, CaseSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(c);
        var history = await workflow.TransitionAsync(c, CaseState.Suspended, "suspend", settings, new TransitionInput { ReasonText = reasonText }, cancellationToken);
        workflow.Enqueue("case.suspended", c.Id, history.OccurredAt, new JsonObject
        {
            ["case_id"] = c.Id.ToString("D"),
            ["reason_code"] = reasonCode,
            ["related_restriction_id"] = Json.Id(restrictionId),
        });
        var listing = await db.Listings.FirstOrDefaultAsync(l => l.CaseId == c.Id && l.DeletedAt == null, cancellationToken);
        if (listing is { Status: ListingStatus.Published })
        {
            listing.Status = ListingStatus.Restricted;
            listing.Version++;
        }

        return workflow.RecordDecision(c, history, "case.suspend", "Tạm dừng hồ sơ", LedgerRecordType.CaseStepChange, settings,
            new JsonObject { ["reason_code"] = reasonCode, ["related_restriction_id"] = Json.Id(restrictionId) });
    }

    private async Task<(DateTimeOffset Deadline, Guid AuditId)> RejectCoreAsync(
        TransactionCase c, RejectReason reason, string? reasonText, string signatureId, string actionCode, string label, CaseSettings settings, CancellationToken cancellationToken)
    {
        var history = await workflow.TransitionAsync(c, CaseState.Rejected, "reject", settings,
            new TransitionInput { RejectReason = reason, ReasonText = reasonText, SignatureId = signatureId }, cancellationToken);
        var appealDays = reason.AppealDays > 0 ? reason.AppealDays : settings.AppealWindowDays;
        var deadline = EndOfDayAfter(history.OccurredAt, appealDays);
        workflow.Enqueue("case.rejected", c.Id, history.OccurredAt, new JsonObject
        {
            ["case_id"] = c.Id.ToString("D"),
            ["reject_reason_code"] = reason.Code,
            ["legal_basis"] = reason.LegalBasis,
            ["appeal_deadline_at"] = VietnamTime.ToUtcRfc3339(deadline),
        });
        var listing = await db.Listings.FirstOrDefaultAsync(l => l.CaseId == c.Id && l.DeletedAt == null, cancellationToken);
        if (listing is not null && listing.Status != ListingStatus.Delisted)
        {
            listing.Status = ListingStatus.Delisted;
            listing.DelistedAt = history.OccurredAt;
            listing.DelistReason = "case_rejected";
            listing.Version++;
            workflow.Enqueue("listing.delisted", listing.Id, history.OccurredAt, new JsonObject { ["listing_id"] = listing.Id.ToString("D"), ["delist_reason"] = "case_rejected" });
        }

        var audit = workflow.RecordDecision(c, history, actionCode, label, LedgerRecordType.CaseRejection, settings,
            new JsonObject { ["reject_reason_code"] = reason.Code, ["legal_basis"] = reason.LegalBasis });
        return (deadline, audit);
    }

    private async Task<RejectReason> RequireReasonAsync(string? reasonCode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reasonCode))
        {
            throw new GdddException(ErrorCodes.CaseRejectReasonRequired);
        }

        return await db.RejectReasons.AsNoTracking().FirstOrDefaultAsync(r => r.Code == reasonCode && r.IsActive, cancellationToken)
            ?? throw new GdddException(ErrorCodes.CaseRejectReasonRequired, details: [Errors.Detail("reject_reason_code", "unknown")]);
    }

    private async Task<TransactionCase> LoadAsync(Guid id, string permission, bool decision, int? expectedVersion, CancellationToken cancellationToken)
    {
        actor.Require(permission);
        var c = await store.ForOfficerAsync(id, cancellationToken);
        if (decision)
        {
            actor.RequireCaseType(c.CaseType);
        }

        CaseWorkflow.CheckVersion(c, expectedVersion);
        return c;
    }

    private static Dictionary<VerificationConditionCode, ConditionInput> ParseConditions(IReadOnlyList<ConditionInput> inputs, CaseSettings settings)
    {
        var map = new Dictionary<VerificationConditionCode, ConditionInput>();
        foreach (var i in inputs)
        {
            if (!EnumText.TryParse<VerificationConditionCode>(i.Code, out var code) || !map.TryAdd(code, i))
            {
                throw Errors.Validation("verification_results", "invalid_or_duplicate_condition");
            }
        }

        var missing = settings.EnabledConditions.Where(e => !map.ContainsKey(e)).ToList();
        if (missing.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [.. missing.Select(m => Errors.Detail("verification_results", "missing", EnumText.Of(m)))]);
        }

        return map;
    }

    private async Task<RestrictionInfo?> BlockingRestrictionAsync(TransactionCase c, CancellationToken cancellationToken)
    {
        var active = await parcels.ListActiveRestrictionsAsync(c.ParcelId, cancellationToken);
        return active.FirstOrDefault(r => r.Impact != "informational"
            || (r.RestrictionType == "mortgage" && c.CaseType is CaseType.Transfer or CaseType.Gift));
    }

    private async Task<VerificationCheck> UpsertOfficialAsync(TransactionCase c, VerificationConditionCode code, ConditionInput input, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var row = await db.Verifications.FirstOrDefaultAsync(v => v.CaseId == c.Id && v.ConditionCode == code && !v.IsPreliminary, cancellationToken);
        if (row is null)
        {
            row = new VerificationCheck { Id = Guid.CreateVersion7(), CaseId = c.Id, ConditionCode = code, IsPreliminary = false, LegalClause = Article55.LegalClause(code) };
            db.Verifications.Add(row);
        }
        else
        {
            row.Version++;
        }

        row.Result = input.Result;
        row.DataSource = input.DataSource;
        row.SourceReference = input.SourceReference;
        row.EvidenceNote = input.EvidenceNote;
        row.RelatedRestrictionId = input.RelatedRestrictionId;
        row.CheckedBy = actor.RequireOfficerId();
        row.CheckedAt = now;
        return row;
    }

    private async Task<CaseAssignment> AssignAsync(TransactionCase c, Guid officerId, string roleCode, string reason, string? note, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var current = await db.Assignments.FirstOrDefaultAsync(a => a.CaseId == c.Id && a.RoleCode == roleCode && a.ReleasedAt == null, cancellationToken);
        if (current is not null)
        {
            current.ReleasedAt = now;
            current.Version++;
        }

        var assignment = new CaseAssignment
        {
            Id = Guid.CreateVersion7(),
            CaseId = c.Id,
            OfficerId = officerId,
            RoleCode = roleCode,
            AssignmentReason = current is not null && reason == "manual" ? "reassign" : reason,
            AssignedBy = actor.Kind == ActorKind.Officer ? actor.Id : null,
            AssignedAt = now,
            Note = note,
        };
        db.Assignments.Add(assignment);
        workflow.Enqueue("case.assigned", c.Id, now, new JsonObject
        {
            ["case_id"] = c.Id.ToString("D"),
            ["officer_id"] = officerId.ToString("D"),
            ["assignment_reason"] = assignment.AssignmentReason,
            ["previous_officer_id"] = Json.Id(current?.OfficerId),
        });
        return assignment;
    }

    private async Task<Listing?> PublishListingAsync(TransactionCase c, int passedCount, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!c.PublishListing || c.DeclaredPriceVnd is not { } price)
        {
            return null;
        }

        var parcel = await db.Parcels.AsNoTracking().FirstOrDefaultAsync(p => p.Id == c.ParcelId, cancellationToken) ?? throw Errors.NotFound();
        var listing = new Listing
        {
            Id = Guid.CreateVersion7(),
            CaseId = c.Id,
            ParcelId = c.ParcelId,
            AdminUnitCode = c.AdminUnitCode,
            LandTypeCode = parcel.LandTypeCode,
            Title = $"Thửa đất số {parcel.ParcelNo}, tờ bản đồ số {parcel.MapSheetNo}",
            AddressDisplay = parcel.AddressText ?? parcel.ParcelCode,
            AreaM2 = parcel.AreaM2,
            PriceVnd = price,
            PricePerM2 = c.DeclaredPricePerM2 ?? Math.Max(1m, Math.Round(price / parcel.AreaM2, 0, MidpointRounding.AwayFromZero)),
            Status = ListingStatus.Published,
            Article55PassedCount = (short)passedCount,
            VerifiedByAgency = options.Value.VerifiedByAgency,
            VerifiedAt = c.VerifiedAt ?? now,
            ShowContactPhone = c.ShowPhoneOnListing,
            PublishedAt = now,
            // CẦN CHỐT: T2.6-LISTING-EXPIRY — thời hạn đăng tin chưa có trong system_setting; để null.
            ExpiresAt = null,
        };
        db.Listings.Add(listing);
        workflow.Enqueue("listing.published", listing.Id, now, new JsonObject
        {
            ["listing_id"] = listing.Id.ToString("D"),
            ["case_id"] = c.Id.ToString("D"),
            ["price_vnd"] = (long)price,
            ["admin_unit_code"] = c.AdminUnitCode,
        });
        return listing;
    }

    /// <summary>23:59:59 giờ Việt Nam của ngày thứ <paramref name="days"/> (ngày lịch) sau <paramref name="from"/>.</summary>
    public static DateTimeOffset EndOfDayAfter(DateTimeOffset from, int days)
    {
        var local = VietnamTime.ToDisplay(from);
        var day = DateOnly.FromDateTime(local.DateTime).AddDays(days).ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Unspecified);
        return new DateTimeOffset(day, VietnamTime.Zone.GetUtcOffset(day));
    }
}
