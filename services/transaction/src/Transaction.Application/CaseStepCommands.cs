using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Microsoft.EntityFrameworkCore;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Kết quả ghi nhận công chứng.</summary>
public enum NotarizationOutcome
{
    /// <summary>Đã công chứng, hồ sơ sang contract_signing.</summary>
    Notarized,

    /// <summary>Tổ chức công chứng từ chối: chỉ ghi nhật ký, hồ sơ giữ trạng thái.</summary>
    Refused,

    /// <summary>Phát sinh văn bản ngăn chặn khi công chứng: hồ sơ tạm dừng, tiền cọc giữ nguyên (QD-COC-01).</summary>
    Suspended,
}

/// <summary>
/// Bước 6 (công chứng) và bước 7 (đăng bộ, sang tên) theo docs/01 mục 2 và máy trạng thái mục 3.3:
/// published hoặc deposit_held → contract_signing → registering → completed (registering → rejected đi qua lệnh từ chối).
/// Kết quả công chứng và thông báo thuế vào từ sự kiện của integration-gateway (<see cref="IntegrationResultCommands"/>);
/// bước 7 qua /admin/cases/{id}/start-registration, complete-registration. Mọi quyết định hành chính ghi kiểm toán kèm ghi
/// mốc trong cùng giao dịch.
/// </summary>
public sealed class CaseStepCommands(
    ITransactionDb db,
    ActorContext actor,
    CaseStore store,
    CaseWorkflow workflow,
    OfficerCaseCommands officerCommands,
    IParcelDirectory parcels,
    SignatureGate signatures,
    FinanceRecorder recorder)
{
    /// <summary>Mã quyền bước 7 (identity V005, docs/04 QT-F14, QT-F15). CẦN CHỐT: CC-198.</summary>
    public const string RegistrationPermission = Permissions.CaseRegister;

    /// <summary>
    /// Kết quả của tổ chức công chứng (docs/05 mục 5.7) do đầu nối báo về, chạy trong phạm vi tiến trình nền. Kiểm lại văn
    /// bản ngăn chặn tại thời điểm công chứng; có văn bản chặn thì tạm dừng hồ sơ (không đụng tiền cọc).
    /// </summary>
    public async Task<NotarizationOutcome> RecordNotarizationAsync(Guid caseId, NotarizationResult result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);
        var c = await store.ForOfficerAsync(caseId, cancellationToken);
        if (result.Notarized && c.NotarizedAt is not null && string.Equals(c.NotarizedContractNo, result.ContractNo?.Trim(), StringComparison.Ordinal))
        {
            // Cùng kết quả đến lần nữa (sự kiện lặp): đã ghi, không ghi thêm.
            return NotarizationOutcome.Notarized;
        }

        if (c.State is not (CaseState.Published or CaseState.DepositHeld) || !CaseStateMachine.CanTransition(c.CaseType, c.State, CaseState.ContractSigning))
        {
            throw Errors.InvalidTransition(c.State, CaseState.ContractSigning);
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        if (!result.Notarized)
        {
            workflow.AddHistory(c, "note",
                string.IsNullOrWhiteSpace(result.RefusalReason) ? $"{result.OrganizationName} chưa công chứng hợp đồng." : result.RefusalReason, false, true);
            c.Version++;
            await db.SaveAsync(cancellationToken);
            return NotarizationOutcome.Refused;
        }

        if (string.IsNullOrWhiteSpace(result.ContractNo) || result.NotarizedAt is null || string.IsNullOrWhiteSpace(result.OrganizationName))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [Errors.Detail("notarization", "incomplete")]);
        }

        await using var tx = await Tx.BeginAsync(db, cancellationToken);
        var restrictions = await parcels.ListActiveRestrictionsAsync(c.ParcelId, cancellationToken);
        var blocking = restrictions.FirstOrDefault(r => r.Impact != "informational"
            || (r.RestrictionType == "mortgage" && c.CaseType is CaseType.Transfer or CaseType.Gift));
        if (blocking is not null)
        {
            await officerCommands.SuspendCoreAsync(c, "restriction", $"Phát sinh văn bản ngăn chặn {blocking.DocumentNo} khi công chứng hợp đồng.", blocking.Id, settings, cancellationToken);
            await db.SaveAsync(cancellationToken);
            await Tx.CommitAsync(tx, cancellationToken);
            return NotarizationOutcome.Suspended;
        }

        c.NotaryOrganizationName = result.OrganizationName.Trim();
        c.NotarizedContractNo = result.ContractNo.Trim();
        c.NotarizedAt = Gddd.Time.VietnamTime.TruncateToMicroseconds(result.NotarizedAt.Value);
        var hadDeposit = c.State == CaseState.DepositHeld;
        var reason = $"Hợp đồng công chứng số {c.NotarizedContractNo}, {c.NotaryOrganizationName}.";
        DateTimeOffset? releaseDue = null;
        if (hadDeposit)
        {
            // BR-041, QT-F25: hạn đề nghị Kho bạc giải ngân tính theo lịch ngày làm việc (escrow_release_due_working_days).
            releaseDue = workflow.DueAt(workflow.Now(), settings.EscrowReleaseDueWorkingDays, settings);
            reason += $" Hạn đề nghị Kho bạc giải ngân tiền cọc: {Gddd.Time.VietnamTime.ToDisplay(releaseDue.Value):dd/MM/yyyy HH:mm}.";
        }

        var history = await workflow.TransitionAsync(c, CaseState.ContractSigning, "notarize", settings,
            new TransitionInput { ReasonText = reason }, cancellationToken);
        history.SignedDocumentKey = result.SignedDocumentKey;
        workflow.RecordDecision(c, history, "case.notarize", "Ghi nhận hợp đồng đã công chứng", LedgerRecordType.CaseStepChange, settings,
            new JsonObject
            {
                ["notarized_contract_no"] = c.NotarizedContractNo,
                ["notary_organization_name"] = c.NotaryOrganizationName,
                ["notarized_at"] = FinanceRecorder.Utc(c.NotarizedAt.Value),
                ["escrow_release_due_at"] = releaseDue is { } due ? FinanceRecorder.Utc(due) : null,
                ["escrow_release_due_working_days"] = hadDeposit ? settings.EscrowReleaseDueWorkingDays : null,
            });
        await db.SaveAsync(cancellationToken);
        await Tx.CommitAsync(tx, cancellationToken);
        return NotarizationOutcome.Notarized;
    }

    /// <summary>
    /// Thông báo nghĩa vụ tài chính của cơ quan thuế (docs/05 mục 5.6), chạy trong phạm vi tiến trình nền. Số tiền do cơ quan
    /// thuế xác định, sàn không tính lại; khoản đã nộp hoặc đang chờ đối soát không bị ghi đè.
    /// </summary>
    public async Task<IReadOnlyList<FeeItem>> RecordTaxNoticeAsync(Guid caseId, TaxNotice notice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notice);
        if (string.IsNullOrWhiteSpace(notice.TaxNoticeNo) || notice.Lines.Count == 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [Errors.Detail("tax_notice", "incomplete")]);
        }

        var c = await store.ForOfficerAsync(caseId, cancellationToken);
        if (c.State is not (CaseState.ContractSigning or CaseState.Registering))
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, details: [Errors.Detail("state", "tax_notice_not_expected", EnumText.Of(c.State))]);
        }

        // CẦN CHỐT: T3.4-HEIR-PAYER — thừa kế nhiều người nhận: khoản của bên nhận gắn người nhận khai trước nhất; chia theo
        // phần nhận hay mỗi người một thông báo do cơ quan thuế quyết (thông báo hiện chỉ ghi payer_role, không ghi người).
        var parties = await db.Parties.AsNoTracking().Where(p => p.CaseId == c.Id).OrderBy(p => p.CreatedAt).ToListAsync(cancellationToken);
        var existing = await db.FeeItems.Where(f => f.CaseId == c.Id).ToListAsync(cancellationToken);
        if (existing.Any(f => f.TaxNoticeNo == notice.TaxNoticeNo.Trim()))
        {
            // Cùng thông báo đến lần nữa (sự kiện lặp): đã ghi, không ghi thêm.
            return [];
        }

        var now = workflow.Now();
        var changed = new List<FeeItem>();
        foreach (var line in notice.Lines)
        {
            if (line.AmountVnd < 0)
            {
                throw Errors.Validation("amount_vnd", "out_of_range");
            }

            var payer = parties.FirstOrDefault(p => FinanceQueries.PayerRoleOf(p.Role) == line.PayerRole)
                ?? throw new GdddException(ErrorCodes.ValidationFailed, details: [Errors.Detail("payer_role", "party_missing", EnumText.Of(line.PayerRole))]);
            var item = existing.FirstOrDefault(f => f.FeeType == line.FeeType && f.PayerRole == line.PayerRole);
            if (item is { Status: FeeStatus.Paid or FeeStatus.PendingSettlement })
            {
                continue;
            }

            if (item is null)
            {
                item = new FeeItem { Id = Guid.CreateVersion7(), CaseId = c.Id, FeeType = line.FeeType, PayerRole = line.PayerRole, CreatedAt = now, UpdatedAt = now };
                db.FeeItems.Add(item);
            }
            else
            {
                item.Version++;
                item.PaymentOrderId = null;
            }

            item.Name = FeeEstimator.Name(line.FeeType);
            item.RateDesc = line.RateDesc;
            item.BudgetSubItem = line.BudgetSubItem;
            item.AmountVnd = line.AmountVnd;
            item.PayerPartyId = payer.Id;
            item.Status = line.WaiveReason is { Length: > 0 } ? FeeStatus.Waived : FeeStatus.Unpaid;
            item.WaiveReason = line.WaiveReason;
            item.DeterminedBy = "tax_office";
            item.DeterminedAt = Gddd.Time.VietnamTime.TruncateToMicroseconds(notice.DeterminedAt);
            item.TaxNoticeNo = notice.TaxNoticeNo.Trim();
            item.DueAt = notice.DueAt;
            changed.Add(item);
        }

        workflow.AddHistory(c, "data_edit", $"Nhận thông báo nghĩa vụ tài chính số {notice.TaxNoticeNo}.", false, true);
        recorder.Record(AuditCategory.DataEdit, "fee.tax_notice_record", "Ghi nhận thông báo nghĩa vụ tài chính", "transaction_case", c.Id, c.CaseCode, c.AdminUnitCode,
            new JsonObject { ["tax_notice_no"] = notice.TaxNoticeNo, ["fee_item_count"] = changed.Count }, null, await CaseSettings.LoadAsync(db, cancellationToken), now);
        await db.SaveAsync(cancellationToken);
        return changed;
    }

    /// <summary>
    /// Cán bộ bắt đầu đăng bộ (contract_signing → registering). Cần hợp đồng đã công chứng; hình thức có nghĩa vụ thuế
    /// (chuyển nhượng, tặng cho, thừa kế) cần đã có thông báo nghĩa vụ tài chính (docs/01 bước 7 "Đầu vào").
    /// </summary>
    public async Task<TransactionCase> StartRegistrationAsync(Guid caseId, int? expectedVersion, CancellationToken cancellationToken, string? note = null)
    {
        actor.Require(RegistrationPermission);
        var c = await store.ForOfficerAsync(caseId, cancellationToken);
        actor.RequireCaseType(c.CaseType);
        CaseWorkflow.CheckVersion(c, expectedVersion);
        if (c.State != CaseState.ContractSigning)
        {
            throw Errors.InvalidTransition(c.State, CaseState.Registering);
        }

        if (c.NotarizedAt is null)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, details: [Errors.Detail("notarized_at", "required")]);
        }

        if (HasTaxObligation(c.CaseType) && !await db.FeeItems.AnyAsync(f => f.CaseId == c.Id && f.DeterminedBy == "tax_office", cancellationToken))
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, details: [Errors.Detail("tax_notice", "missing")]);
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        await using var tx = await Tx.BeginAsync(db, cancellationToken);
        var history = await workflow.TransitionAsync(c, CaseState.Registering, "register", settings,
            new TransitionInput { ReasonText = string.IsNullOrWhiteSpace(note) ? null : note.Trim() }, cancellationToken);
        workflow.RecordDecision(c, history, "case.start_registration", "Bắt đầu đăng ký biến động", LedgerRecordType.CaseStepChange, settings);
        await db.SaveAsync(cancellationToken);
        await Tx.CommitAsync(tx, cancellationToken);
        return c;
    }

    /// <summary>
    /// Hoàn tất đăng bộ (registering → completed), ký số. Điều kiện: hai bên hoàn thành nghĩa vụ tài chính (mọi khoản paid,
    /// waived hoặc cancelled; pending_settlement chưa đủ vì chưa đối soát Kho bạc) và iLIS đã xác nhận biến động (giấy chứng
    /// nhận mới với hình thức sang tên). Quyết định ghi mốc tức thời (case_approval).
    /// </summary>
    public async Task<(TransactionCase Case, Guid AuditId)> CompleteRegistrationAsync(
        Guid caseId, Guid? newCertificateId, SignedRequest? signature, int? expectedVersion, CancellationToken cancellationToken, string? note = null)
    {
        actor.Require(RegistrationPermission);
        var c = await store.ForOfficerAsync(caseId, cancellationToken);
        actor.RequireCaseType(c.CaseType);
        CaseWorkflow.CheckVersion(c, expectedVersion);
        if (c.State != CaseState.Registering)
        {
            throw Errors.InvalidTransition(c.State, CaseState.Completed);
        }

        var transfersTitle = c.CaseType is CaseType.Transfer or CaseType.Gift or CaseType.Inheritance;
        if (transfersTitle && newCertificateId is null)
        {
            throw Errors.Validation("new_certificate_id", "required");
        }

        if (!transfersTitle && newCertificateId is not null)
        {
            // Thế chấp, cho thuê không cấp Giấy chứng nhận mới (QT-F15).
            throw Errors.Validation("new_certificate_id", "not_applicable");
        }

        var outstanding = await db.FeeItems.Where(f => f.CaseId == c.Id && (f.Status == FeeStatus.Unpaid || f.Status == FeeStatus.PendingSettlement))
            .Select(f => f.Id).ToListAsync(cancellationToken);
        if (outstanding.Count > 0)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, details: [.. outstanding.Select(id => Errors.Detail("fee_items", "unpaid", id.ToString("D")))]);
        }

        var signatureId = await signatures.VerifyAsync(signature, "case.complete_registration", c.Id, cancellationToken);
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        await using var tx = await Tx.BeginAsync(db, cancellationToken);
        c.NewCertificateId = newCertificateId;
        var history = await workflow.TransitionAsync(c, CaseState.Completed, "complete", settings,
            new TransitionInput { SignatureId = signatureId, ReasonText = string.IsNullOrWhiteSpace(note) ? null : note.Trim() }, cancellationToken);
        var listing = await db.Listings.FirstOrDefaultAsync(l => l.CaseId == c.Id && l.DeletedAt == null, cancellationToken);
        if (listing is not null && listing.Status is ListingStatus.Published or ListingStatus.Deposited)
        {
            listing.Status = ListingStatus.Completed;
            listing.Version++;
        }

        // QT-MD5: thế chấp đăng ký xong thì ghi thời điểm đăng ký. Số đăng ký thế chấp chưa có trường trong thân
        // complete-registration nên để trống (báo cáo T3.4, "Cần sửa hợp đồng").
        if (c.CaseType == CaseType.Mortgage
            && await db.MortgageDetails.FirstOrDefaultAsync(d => d.CaseId == c.Id, cancellationToken) is { } mortgage)
        {
            mortgage.RegisteredAt = history.OccurredAt;
            mortgage.UpdatedAt = history.OccurredAt;
            mortgage.Version++;
        }

        // case.completed cho cả năm hình thức; new_certificate_id null với thế chấp, cho thuê (docs/04 mục 4.2, task T3.C1).
        workflow.Enqueue("case.completed", c.Id, history.OccurredAt, new JsonObject
        {
            ["case_id"] = c.Id.ToString("D"),
            ["case_type"] = EnumText.Of(c.CaseType),
            ["new_certificate_id"] = Json.Id(newCertificateId),
            ["completed_at"] = FinanceRecorder.Utc(history.OccurredAt),
        });

        var audit = workflow.RecordDecision(c, history, "case.complete_registration", "Hoàn tất đăng ký biến động", LedgerRecordType.CaseApproval, settings,
            new JsonObject { ["new_certificate_id"] = Json.Id(newCertificateId), ["signature_id"] = signatureId });
        await db.SaveAsync(cancellationToken);
        await Tx.CommitAsync(tx, cancellationToken);
        return (c, audit);
    }

    /// <summary>Hình thức có nghĩa vụ thuế khi sang tên.</summary>
    public static bool HasTaxObligation(CaseType type) => type is CaseType.Transfer or CaseType.Gift or CaseType.Inheritance;
}
