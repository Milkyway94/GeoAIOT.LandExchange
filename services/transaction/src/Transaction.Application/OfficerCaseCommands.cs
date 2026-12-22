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
public sealed record ApproveInput(IReadOnlyList<ConditionInput> Conditions, IReadOnlyList<ConditionInput> Supplementary, string? Note, SignedRequest? Signature);

/// <summary>Một hồ sơ cần giao cho một cán bộ (bulk-assign, rebalance).</summary>
public sealed record AssignMove(Guid CaseId, Guid OfficerId);

/// <summary>Hồ sơ không giao được trong BulkAssignResult.skipped.</summary>
public sealed record BulkAssignSkip(Guid CaseId, string ErrorCode);

/// <summary>Kết quả phân công hàng loạt và cân đối tải (BulkAssignResult).</summary>
public sealed record BulkAssignOutcome(IReadOnlyList<CaseAssignment> Assigned, IReadOnlyList<BulkAssignSkip> Skipped);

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
    SignatureGate signatures,
    IOptions<CaseOptions> options,
    IReferencePriceSource prices)
{
    /// <summary>Vai của cán bộ xác thực trong case_assignment.</summary>
    public const string VerificationRole = "verification_officer";

    /// <summary>Vai trò lãnh đạo đơn vị (identity.role).</summary>
    public const string UnitLeaderRole = "unit_leader";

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
    /// POST /admin/cases/{id}/verification/claim (task T2.C3, thay CẦN CHỐT T2.6-VERIFY-CLAIM): cạnh received → verifying,
    /// quyền case.verify.claim, áp giới hạn hình thức được giao. Tự phân công người gọi làm cán bộ xác thực nếu hồ sơ chưa
    /// có; đã phân công cho người khác thì CASE_INVALID_TRANSITION. Chạy lại phép kiểm Điều 55 và kiểm bổ sung thứ năm từ
    /// nguồn, ghi bản ghi mới (BR-015). Kết quả máy kiểm ghi is_preliminary = true: kết luận chính thức (checked_by) chỉ do
    /// cán bộ ghi qua PATCH hoặc approve, máy không kết luận thay cán bộ.
    /// </summary>
    public async Task<(TransactionCase Case, Article55Run Run, CurrentChecks Checks)> ClaimAsync(Guid id, int? expectedVersion, CancellationToken cancellationToken)
    {
        var c = await LoadAsync(id, Permissions.CaseVerifyClaim, true, expectedVersion, cancellationToken);
        if (c.State != CaseState.Received)
        {
            throw Errors.InvalidTransition(c.State, CaseState.Verifying);
        }

        var officerId = actor.RequireOfficerId();
        var current = await db.Assignments.FirstOrDefaultAsync(a => a.CaseId == c.Id && a.RoleCode == VerificationRole && a.ReleasedAt == null, cancellationToken);
        if (current is not null && current.OfficerId != officerId)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, details:
            [
                Errors.Detail("state", "current", EnumText.Of(c.State)),
                Errors.Detail("assignment", "assigned_to_other_officer", current.OfficerId.ToString("D")),
            ]);
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var run = await article55.RunAsync(c, settings, cancellationToken);
        if (run.Parcel is null)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable);
        }

        await using var transaction = await Tx.BeginAsync(db, cancellationToken);
        var checks = await article55.AppendPreliminaryAsync(c, run, cancellationToken);
        var history = await workflow.TransitionAsync(c, CaseState.Verifying, "assign", settings, new TransitionInput(), cancellationToken);
        if (current is null)
        {
            await AssignAsync(c, officerId, VerificationRole, "manual", null, history.OccurredAt, cancellationToken);
        }

        workflow.RecordDecision(c, history, "case.verify_claim", "Nhận việc xác thực pháp lý", LedgerRecordType.CaseStepChange, settings);
        await db.SaveAsync(cancellationToken);
        await Tx.CommitAsync(transaction, cancellationToken);
        return (c, run, checks);
    }

    /// <summary>
    /// POST /admin/cases/{id}/verification/refresh: đọc lại nguồn, ghi kết quả tự kiểm mới (BR-015), is_preliminary = true
    /// như claim. Quyền case.verify.claim cộng điều kiện người gọi là cán bộ xác thực đang được phân công (task T2.C5).
    /// Chỉ khi verifying, không đổi trạng thái (task T2.C3); nhận việc từ received đi qua <see cref="ClaimAsync"/>.
    /// </summary>
    public async Task<(TransactionCase Case, Article55Run Run, CurrentChecks Checks)> RefreshAsync(Guid id, CancellationToken cancellationToken)
    {
        var c = await LoadAsync(id, Permissions.CaseVerifyClaim, true, null, cancellationToken);

        // Task T2.C5 (đề xuất): cộng điều kiện người gọi là cán bộ xác thực đang được phân công; không đạt PERMISSION_DENIED.
        var officerId = actor.RequireOfficerId();
        if (!await db.Assignments.AnyAsync(a => a.CaseId == c.Id && a.OfficerId == officerId && a.RoleCode == VerificationRole && a.ReleasedAt == null, cancellationToken))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }

        if (c.State != CaseState.Verifying)
        {
            throw Errors.InvalidTransition(c.State, CaseState.Verifying);
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var run = await article55.RunAsync(c, settings, cancellationToken);
        if (run.Parcel is null)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable);
        }

        await using var transaction = await Tx.BeginAsync(db, cancellationToken);
        var checks = await article55.AppendPreliminaryAsync(c, run, cancellationToken);
        await db.SaveAsync(cancellationToken);
        await Tx.CommitAsync(transaction, cancellationToken);
        return (c, run, checks);
    }

    /// <summary>
    /// PATCH /admin/cases/{id}/verification/{condition_code}: kết luận chính thức một điều kiện. QT-VD1 (task T2.C13):
    /// <paramref name="expectedVersion"/> là If-Match, so với version của hồ sơ (không phải VerificationCheck.version);
    /// lệch thì CONFLICT_STALE_VERSION, không ghi gì. Thành công thì tăng version hồ sơ trong cùng giao dịch với dòng kết
    /// luận mới; khoá lạc quan (version là concurrency token) chặn hai cán bộ kết luận cùng lúc ghi đè lặng lẽ.
    /// </summary>
    /// <returns>Dòng kết luận mới và version mới của hồ sơ (trả trong ETag).</returns>
    public async Task<(VerificationCheck Row, int CaseVersion)> DecideConditionAsync(Guid id, int expectedVersion, VerificationConditionCode code, ConditionInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var c = await LoadAsync(id, Permissions.CaseEligibilityDecide, true, expectedVersion, cancellationToken);
        if (c.State != CaseState.Verifying)
        {
            throw Errors.InvalidTransition(c.State, CaseState.Verifying);
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var now = workflow.Now();
        await using var transaction = await Tx.BeginAsync(db, cancellationToken);
        var row = OfficialRow(c, code, input, now);
        await article55.AppendAsync(c.Id, [row], [], now, cancellationToken);
        c.Version++;
        c.UpdatedAt = now;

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
        await Tx.CommitAsync(transaction, cancellationToken);
        return (row, c.Version);
    }

    /// <summary>POST /admin/cases/{id}/approve (QT-AC4..AC9).</summary>
    public async Task<(TransactionCase Case, Guid AuditId, Listing? Listing, long? Threshold, TransactionValue Value)> ApproveAsync(Guid id, int? expectedVersion, ApproveInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var c = await LoadAsync(id, Permissions.CaseApprove, true, expectedVersion, cancellationToken);
        if (input.Signature is null)
        {
            throw new GdddException(ErrorCodes.AuthSignatureRequired);
        }

        if (!CaseStateMachine.CanTransition(c.CaseType, c.State, CaseState.Published))
        {
            throw Errors.InvalidTransition(c.State, CaseState.Published);
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        // NB-04: ngưỡng duyệt hai cấp là cấu hình của bản triển khai; thiếu thì không duyệt được (không tự đặt ngưỡng).
        var twoLevelThreshold = settings.RequireTwoLevelApprovalVnd();
        var results = ParseConditions(input.Conditions, settings);
        var failing = results.Where(r => r.Value.Result != VerificationResult.Pass).Select(r => r.Key).ToList();
        if (failing.Count > 0)
        {
            throw new GdddException(ErrorCodes.CaseArticle55Failed, details: [.. failing.Select(f => Errors.Detail("condition_code", "not_pass", EnumText.Of(f)))]);
        }

        // BR-081: kiểm lại tính đủ theo hình thức ở bước 3 (tổng phần nhận thừa kế, bảng chi tiết bắt buộc).
        if (c.CaseType is CaseType.Inheritance or CaseType.Mortgage or CaseType.Lease)
        {
            var parcel = await parcels.GetParcelAsync(c.ParcelId, cancellationToken) ?? throw new GdddException(ErrorCodes.IntegrationUnavailable);
            await CaseDetailCommands.EnsureTypeRequirementsAsync(db, c, parcel.AreaM2, cancellationToken);
        }

        // QT-SIG1: kiểm chữ ký trước mọi lần ghi (kể cả tạm dừng do ngăn chặn phát sinh ngay dưới đây).
        var signatureId = await signatures.VerifyAsync(input.Signature, "case.approve", c.Id, cancellationToken);
        if (await BlockingRestrictionAsync(c, cancellationToken) is { } blocking)
        {
            await SuspendCoreAsync(c, "restriction", $"Phát sinh văn bản ngăn chặn {blocking.DocumentNo} khi duyệt hồ sơ.", blocking.Id, settings, cancellationToken);
            await db.SaveAsync(cancellationToken);
            throw new GdddException(ErrorCodes.RestrictionActive, details: [Errors.Detail("restriction_id", "active", blocking.Id.ToString("D"))]);
        }

        // CẦN CHỐT: CC-167 — kiểm bổ sung thứ năm không đạt thì chặn duyệt hay chỉ cảnh báo. Tham số hoá
        // (Transaction:BlockApproveWhenSupplementaryFailed); mặc định cảnh báo, ghi vào chi tiết nhật ký kiểm toán.
        var supplementaryNotPassed = input.Supplementary.Where(x => x.Result != VerificationResult.Pass).ToList();
        if (options.Value.BlockApproveWhenSupplementaryFailed && supplementaryNotPassed.Count > 0)
        {
            throw new GdddException(ErrorCodes.RestrictionActive, details: [.. supplementaryNotPassed.Select(x => Errors.Detail("check_code", "not_pass", x.Code))]);
        }

        var now = workflow.Now();
        await using var transaction = await Tx.BeginAsync(db, cancellationToken);
        await article55.AppendAsync(c.Id,
            [.. results.Select(r => OfficialRow(c, r.Key, r.Value, now))],
            [.. input.Supplementary.Select(x => OfficialSupplementaryRow(c, x, now))],
            now, cancellationToken);

        var details = new JsonObject
        {
            ["conditions"] = new JsonArray([.. results.Select(r => (JsonNode)new JsonObject { ["condition_code"] = EnumText.Of(r.Key), ["result"] = EnumText.Of(r.Value.Result) })]),
            ["supplementary_checks"] = new JsonArray([.. input.Supplementary.Select(s => (JsonNode)new JsonObject { ["check_code"] = s.Code, ["result"] = EnumText.Of(s.Result) })]),
            ["supplementary_warning"] = supplementaryNotPassed.Count > 0,
        };

        // QT-AC14, BR-060 (CẦN CHỐT: CC-208): giá trị so ngưỡng duyệt hai cấp theo hình thức.
        var value = await TransactionValueAsync(c, cancellationToken);
        details["transaction_value_vnd"] = value.AmountVnd;
        details["transaction_value_basis"] = EnumText.Of(value.Basis);
        if (value.Basis == TransactionValueBasis.None)
        {
            await workflow.AddHistoryAsync(c, "note", "Không xác định được giá trị giao dịch để so ngưỡng duyệt hai cấp; không coi là vượt ngưỡng.", true, false, cancellationToken);
        }

        if (value.Exceeds(twoLevelThreshold))
        {
            c.RequiresTwoLevelApproval = true;
            c.VerifiedAt = now;
            var pending = await workflow.TransitionAsync(c, CaseState.PendingLeaderApproval, "approve", settings,
                new TransitionInput { ReasonText = input.Note, SignatureId = signatureId }, cancellationToken);
            var pendingAudit = workflow.RecordDecision(c, pending, "case.approve", "Duyệt hồ sơ cấp cán bộ, chờ lãnh đạo duyệt thêm", LedgerRecordType.CaseApproval, settings, details);
            await db.SaveAsync(cancellationToken);
            await Tx.CommitAsync(transaction, cancellationToken);
            return (c, pendingAudit, null, twoLevelThreshold, value);
        }

        c.VerifiedAt = now;
        var history = await workflow.TransitionAsync(c, CaseState.Published, "approve", settings,
            new TransitionInput { ReasonText = input.Note, SignatureId = signatureId }, cancellationToken);
        var auditId = workflow.RecordDecision(c, history, "case.approve", "Duyệt hồ sơ", LedgerRecordType.CaseApproval, settings, details);
        var listing = await PublishListingAsync(c, results.Count(r => r.Value.Result == VerificationResult.Pass), now, cancellationToken);
        await db.SaveAsync(cancellationToken);
        await Tx.CommitAsync(transaction, cancellationToken);
        return (c, auditId, listing, null, value);
    }

    /// <summary>
    /// Giá trị giao dịch của hồ sơ theo hình thức (QT-AC14). Tặng cho, thừa kế không khai giá thì lấy giá tham chiếu (đọc
    /// pricing-service nếu hồ sơ chưa có); không có bảng giá thì không xác định được.
    /// </summary>
    public Task<TransactionValue> TransactionValueAsync(TransactionCase c, CancellationToken cancellationToken) =>
        TransactionValueAsync(db, prices, c, workflow.Now(), cancellationToken);

    /// <summary>
    /// Giá trị giao dịch theo hình thức (QT-AC14), dùng chung cho duyệt hai cấp và cờ rủi ro high_value (T3.C3): cùng giá trị,
    /// cùng căn cứ nên cờ và việc đòi duyệt hai cấp không lệch nhau.
    /// </summary>
    public static async Task<TransactionValue> TransactionValueAsync(ITransactionDb db, IReferencePriceSource prices, TransactionCase c, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(c);
        long? declared = c.DeclaredPriceVnd is { } d ? (long)d : null;
        long? reference = c.ReferencePriceVnd is { } r ? (long)r : null;
        long? secured = null;
        LeaseTerms? lease = null;
        switch (c.CaseType)
        {
            case CaseType.Gift or CaseType.Inheritance when declared is not > 0 && reference is null:
                reference = await ReferencePriceAsync(prices, c, now, cancellationToken);
                break;
            case CaseType.Mortgage:
                secured = await db.MortgageDetails.Where(m => m.CaseId == c.Id).Select(m => (long?)m.SecuredAmountVnd).FirstOrDefaultAsync(cancellationToken);
                break;
            case CaseType.Lease:
                lease = await db.LeaseDetails.Where(l => l.CaseId == c.Id)
                    .Select(l => new LeaseTerms(l.LeaseFrom, l.LeaseTo, (long)l.RentAmountVnd, l.RentCycle)).FirstOrDefaultAsync(cancellationToken);
                break;
        }

        return TransactionValues.Of(c.CaseType, declared, reference, secured, lease);
    }

    /// <summary>Giá tham chiếu của thửa tại ngày hiện tại (không khai giá); không có bảng giá thì null.</summary>
    public static async Task<long?> ReferencePriceAsync(IReferencePriceSource prices, TransactionCase c, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prices);
        ArgumentNullException.ThrowIfNull(c);
        try
        {
            var reference = await prices.GetAsync(c.ParcelId, RiskFlagEvaluator.Today(now), null, cancellationToken);
            return reference.ReferencePriceVnd > 0 ? reference.ReferencePriceVnd : null;
        }
        catch (GdddException ex) when (ex.Code == ErrorCodes.PriceReferenceUnavailable)
        {
            return null;
        }
    }

    /// <summary>POST /admin/cases/{id}/reject: chỉ lý do theo mẫu (ràng buộc 7).</summary>
    public async Task<(TransactionCase Case, RejectReason Reason, DateTimeOffset AppealDeadline, Guid AuditId)> RejectAsync(
        Guid id, int? expectedVersion, string? reasonCode, SignedRequest? signature, CancellationToken cancellationToken)
    {
        var c = await LoadAsync(id, Permissions.CaseReject, true, expectedVersion, cancellationToken);
        var reason = await RequireReasonAsync(reasonCode, cancellationToken);
        if (!CaseStateMachine.CanTransition(c.CaseType, c.State, CaseState.Rejected))
        {
            throw Errors.InvalidTransition(c.State, CaseState.Rejected);
        }

        var signatureId = await signatures.VerifyAsync(signature, "case.reject", c.Id, cancellationToken);
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var (deadline, audit) = await RejectCoreAsync(c, reason, signatureId, "case.reject", "Từ chối hồ sơ", settings, cancellationToken);
        await db.SaveAsync(cancellationToken);
        return (c, reason, deadline, audit);
    }

    /// <summary>POST /admin/cases/{id}/leader-approve.</summary>
    public async Task<(TransactionCase Case, Guid AuditId)> LeaderDecideAsync(
        Guid id, int? expectedVersion, string decision, string? reasonCode, string? note, SignedRequest? signature, CancellationToken cancellationToken)
    {
        var c = await LoadAsync(id, Permissions.CaseApproveDual, true, expectedVersion, cancellationToken);
        if (c.State != CaseState.PendingLeaderApproval)
        {
            throw Errors.InvalidTransition(c.State, decision == "approve" ? CaseState.Published : CaseState.Rejected);
        }

        if (signature is null)
        {
            throw new GdddException(ErrorCodes.AuthSignatureRequired);
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        if (decision == "reject")
        {
            var reason = await RequireReasonAsync(reasonCode, cancellationToken);
            // Ràng buộc 7: lãnh đạo từ chối cũng chỉ theo lý do mẫu; note không đi vào dòng reject (chk_csh_reject_no_free_text).
            if (note is not null)
            {
                throw Errors.Validation("note", "not_allowed_when_reject");
            }

            var rejectSignatureId = await signatures.VerifyAsync(signature, "case.leader_reject", c.Id, cancellationToken);
            var (_, rejectAudit) = await RejectCoreAsync(c, reason, rejectSignatureId, "case.leader_reject", "Lãnh đạo từ chối hồ sơ", settings, cancellationToken);
            await db.SaveAsync(cancellationToken);
            return (c, rejectAudit);
        }

        var signatureId = await signatures.VerifyAsync(signature, "case.leader_approve", c.Id, cancellationToken);
        var now = workflow.Now();
        c.LeaderApprovedBy = actor.RequireOfficerId();
        c.LeaderApprovedAt = now;
        var history = await workflow.TransitionAsync(c, CaseState.Published, "leader_approve", settings,
            new TransitionInput { ReasonText = note, SignatureId = signatureId }, cancellationToken);
        var auditId = workflow.RecordDecision(c, history, "case.leader_approve", "Lãnh đạo duyệt hồ sơ vượt ngưỡng", LedgerRecordType.CaseApproval, settings);
        var passed = await db.Verifications.CountAsync(v => v.CaseId == c.Id && v.SupersededAt == null && !v.IsPreliminary && v.Result == VerificationResult.Pass, cancellationToken);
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

        // Task T4.24, T4.31: assigned_at lấy từ dòng lịch sử phân công (chỉ để hiển thị); phân công mới nhất theo seq (V014).
        var history = await workflow.AddHistoryAsync(c, "assign", note, internalNote: true, visibleToCitizen: false, cancellationToken: cancellationToken);
        var assignment = await AssignAsync(c, officerId, roleCode, reason, note, history.OccurredAt, cancellationToken);
        workflow.RecordEdit(c, "case.assign", "Phân công cán bộ", new JsonObject { ["officer_id"] = officerId.ToString("D"), ["role_code"] = roleCode, ["assignment_reason"] = reason });
        await db.SaveAsync(cancellationToken);
        return assignment;
    }

    /// <summary>
    /// POST /admin/cases/bulk-assign và POST /admin/workload/rebalance (BulkAssignResult, task T2.C3). Mã quyền
    /// case.bulk_assign. Mỗi hồ sơ một giao dịch riêng: lỗi một hồ sơ (ngoài phạm vi là NOT_FOUND, hồ sơ đã đóng
    /// CASE_INVALID_TRANSITION, cán bộ nhận ngoài địa bàn DATA_SCOPE_DENIED, xung đột khi ghi) vào skipped, không làm hỏng
    /// hồ sơ khác. Hồ sơ đã giao đúng cán bộ đó thì giữ nguyên phân công hiện có. Mỗi lần giao ghi lịch sử, audit_log
    /// (data_edit) và sự kiện case.assigned qua outbox trong cùng giao dịch, như POST /admin/cases/{id}/assign.
    /// </summary>
    public async Task<BulkAssignOutcome> BulkAssignAsync(IReadOnlyList<AssignMove> moves, string roleCode, string reason, string? note, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(moves);
        actor.Require(Permissions.CaseBulkAssign);
        if (!CaseQueries.AssignableRoles.Contains(roleCode))
        {
            throw Errors.Validation("role_code", "invalid");
        }

        var assigned = new List<CaseAssignment>();
        var skipped = new List<BulkAssignSkip>();
        foreach (var move in moves)
        {
            try
            {
                assigned.Add(await AssignOneAsync(move, roleCode, reason, note, cancellationToken));
            }
            catch (GdddException ex)
            {
                // Bỏ mọi thay đổi chưa lưu của hồ sơ lỗi; hồ sơ trước đã lưu trong giao dịch riêng của nó.
                db.Context.ChangeTracker.Clear();
                skipped.Add(new BulkAssignSkip(move.CaseId, ex.Definition.Code));
            }
        }

        return new BulkAssignOutcome(assigned, skipped);
    }

    /// <summary>
    /// POST /admin/cases/{id}/notes: một dòng case_state_history action_code = note (V005, chk_csh_note), không đổi trạng
    /// thái. Ghi chú không thay được lý do từ chối (ràng buộc 7). Ghi chú gửi công dân (visibility = citizen): cũng mã
    /// case.internal_note, cộng điều kiện người gọi đang được phân công hồ sơ hoặc là unit_leader trong phạm vi (hồ sơ đã nạp
    /// trong phạm vi); không đạt PERMISSION_DENIED.
    /// CẦN CHỐT: CC-181 — ghi chú gửi công dân có cần mã quyền riêng không; đang theo đề xuất của task T2.C5.
    /// </summary>
    public async Task<CaseStateHistory> AddNoteAsync(Guid id, string text, bool visibleToCitizen, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw Errors.Validation("text", "required");
        }

        var c = await LoadAsync(id, Permissions.CaseInternalNote, false, null, cancellationToken);
        if (visibleToCitizen && !actor.HasRole(UnitLeaderRole))
        {
            var officerId = actor.RequireOfficerId();
            if (!await db.Assignments.AnyAsync(a => a.CaseId == c.Id && a.OfficerId == officerId && a.ReleasedAt == null, cancellationToken))
            {
                throw new GdddException(ErrorCodes.PermissionDenied);
            }
        }
        var history = await workflow.AddHistoryAsync(c, "note", text, internalNote: !visibleToCitizen, visibleToCitizen: visibleToCitizen, cancellationToken: cancellationToken);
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
        TransactionCase c, RejectReason reason, string signatureId, string actionCode, string label, CaseSettings settings, CancellationToken cancellationToken)
    {
        // Không có reason_text trên dòng reject (ràng buộc 7, chk_csh_reject_no_free_text); diễn giải cho công dân lấy ở
        // reject_reason.remediation_hint của mẫu.
        var history = await workflow.TransitionAsync(c, CaseState.Rejected, "reject", settings,
            new TransitionInput { RejectReason = reason, SignatureId = signatureId }, cancellationToken);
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

        // QT-AC10a (task T2.C12, V2 lần 3 L10): chỉ mẫu đang hiệu lực. Mẫu đã ngừng dùng, gồm supplement_expired (quá hạn bổ
        // sung là trả lại `returned`, không phải từ chối, transaction V007), trả issue=inactive. Gọi trước VerifySignature, trước
        // mọi ghi; CSDL chặn lần cuối bằng trg_csh_reject_reason_active (TransactionDbContext.SaveAsync ánh xạ).
        var reason = await db.RejectReasons.AsNoTracking().FirstOrDefaultAsync(r => r.Code == reasonCode, cancellationToken)
            ?? throw Errors.RejectReason(Errors.RejectReasonUnknown);
        return reason.IsActive ? reason : throw Errors.RejectReason(Errors.RejectReasonInactive);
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

    private VerificationCheck OfficialRow(TransactionCase c, VerificationConditionCode code, ConditionInput input, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        CaseId = c.Id,
        ConditionCode = code,
        IsPreliminary = false,
        LegalClause = Article55.LegalClause(code),
        Result = input.Result,
        DataSource = input.DataSource,
        SourceReference = input.SourceReference,
        EvidenceNote = input.EvidenceNote,
        RelatedRestrictionId = input.RelatedRestrictionId,
        CheckedBy = actor.RequireOfficerId(),
        CheckedAt = now,
    };

    private SupplementaryCheck OfficialSupplementaryRow(TransactionCase c, ConditionInput input, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        CaseId = c.Id,
        CheckCode = EnumText.TryParse<SupplementaryCheckCode>(input.Code, out var code) ? code : throw Errors.Validation("supplementary_check_results.check_code", "invalid"),
        IsPreliminary = false,
        LegalClause = Article55.SupplementaryLegalClause,
        Result = input.Result,
        DataSource = input.DataSource,
        SourceReference = input.SourceReference,
        EvidenceNote = input.EvidenceNote,
        RelatedRestrictionId = input.RelatedRestrictionId,
        CheckedBy = actor.RequireOfficerId(),
        CheckedAt = now,
    };

    private async Task<CaseAssignment> AssignOneAsync(AssignMove move, string roleCode, string reason, string? note, CancellationToken cancellationToken)
    {
        var c = await store.ForOfficerAsync(move.CaseId, cancellationToken);
        if (!CaseStateMachine.IsOpen(c.State))
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, details: [Errors.Detail("state", "not_open", EnumText.Of(c.State))]);
        }

        var current = await db.Assignments.AsNoTracking()
            .FirstOrDefaultAsync(a => a.CaseId == c.Id && a.RoleCode == roleCode && a.ReleasedAt == null, cancellationToken);
        if (current?.OfficerId == move.OfficerId)
        {
            return current;
        }

        if (!await scopeChecker.IsAllowedAsync(move.OfficerId, Permissions.CaseRead, c.AdminUnitCode, c.CaseType, cancellationToken))
        {
            throw new GdddException(ErrorCodes.DataScopeDenied, details: [Errors.Detail("officer_id", "out_of_scope", move.OfficerId.ToString("D"))]);
        }

        var history = await workflow.AddHistoryAsync(c, "assign", note, internalNote: true, visibleToCitizen: false, cancellationToken: cancellationToken);
        var assignment = await AssignAsync(c, move.OfficerId, roleCode, reason, note, history.OccurredAt, cancellationToken);
        workflow.RecordEdit(c, "case.assign", "Phân công cán bộ", new JsonObject
        {
            ["officer_id"] = move.OfficerId.ToString("D"),
            ["role_code"] = roleCode,
            ["assignment_reason"] = assignment.AssignmentReason,
            ["bulk"] = true,
        });
        await db.SaveAsync(cancellationToken);
        return assignment;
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
