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
/// Hợp đồng HTTP cho hai bước này chưa có (báo cáo T3.2, "Cần sửa hợp đồng"); lệnh gọi được từ đầu nối tích hợp và cán bộ
/// khi hợp đồng bổ sung. Mọi quyết định hành chính ghi kiểm toán kèm ghi mốc trong cùng giao dịch.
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
    /// <summary>
    /// CẦN CHỐT: T3.2-PERM-REGISTRATION — docs/06 chưa có mã quyền riêng cho bước đăng bộ; tạm dùng case.approve (cán bộ
    /// xác thực của chi nhánh, docs/01 bước 7 "Ai làm").
    /// </summary>
    public const string RegistrationPermission = Permissions.CaseApprove;

    /// <summary>
    /// Kết quả của tổ chức công chứng (docs/05 mục 5.7) do đầu nối báo về, chạy trong phạm vi tiến trình nền. Kiểm lại văn
    /// bản ngăn chặn tại thời điểm công chứng; có văn bản chặn thì tạm dừng hồ sơ (không đụng tiền cọc).
    /// </summary>
    public async Task<NotarizationOutcome> RecordNotarizationAsync(Guid caseId, NotarizationResult result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);
        var c = await store.ForOfficerAsync(caseId, cancellationToken);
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
        var history = await workflow.TransitionAsync(c, CaseState.ContractSigning, "notarize", settings,
            new TransitionInput { ReasonText = $"Hợp đồng công chứng số {c.NotarizedContractNo}, {c.NotaryOrganizationName}." }, cancellationToken);
        history.SignedDocumentKey = result.SignedDocumentKey;
        workflow.RecordDecision(c, history, "case.notarize", "Ghi nhận hợp đồng đã công chứng", LedgerRecordType.CaseStepChange, settings,
            new JsonObject
            {
                ["notarized_contract_no"] = c.NotarizedContractNo,
                ["notary_organization_name"] = c.NotaryOrganizationName,
                ["notarized_at"] = FinanceRecorder.Utc(c.NotarizedAt.Value),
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

        var parties = await db.Parties.AsNoTracking().Where(p => p.CaseId == c.Id).ToListAsync(cancellationToken);
        var existing = await db.FeeItems.Where(f => f.CaseId == c.Id).ToListAsync(cancellationToken);
        var now = workflow.Now();
        var changed = new List<FeeItem>();
        foreach (var line in notice.Lines)
        {
            if (line.AmountVnd < 0)
            {
                throw Errors.Validation("amount_vnd", "out_of_range");
            }

            var payer = parties.FirstOrDefault(p => p.Role == FinanceQueries.PartyRole(line.PayerRole))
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
            item.TaxNoticeNo = notice.TaxNoticeNo;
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
    public async Task<TransactionCase> StartRegistrationAsync(Guid caseId, int? expectedVersion, CancellationToken cancellationToken)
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
        var history = await workflow.TransitionAsync(c, CaseState.Registering, "register", settings, new TransitionInput(), cancellationToken);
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
        Guid caseId, Guid? newCertificateId, SignedRequest? signature, int? expectedVersion, CancellationToken cancellationToken)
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
            new TransitionInput { SignatureId = signatureId }, cancellationToken);
        var listing = await db.Listings.FirstOrDefaultAsync(l => l.CaseId == c.Id && l.DeletedAt == null, cancellationToken);
        if (listing is not null && listing.Status is ListingStatus.Published or ListingStatus.Deposited)
        {
            listing.Status = ListingStatus.Completed;
            listing.Version++;
        }

        if (newCertificateId is { } certificate)
        {
            // case.completed bắt buộc new_certificate_id: thế chấp, cho thuê không cấp giấy mới nên không phát (báo cáo T3.2).
            workflow.Enqueue("case.completed", c.Id, history.OccurredAt, new JsonObject
            {
                ["case_id"] = c.Id.ToString("D"),
                ["new_certificate_id"] = certificate.ToString("D"),
                ["completed_at"] = FinanceRecorder.Utc(history.OccurredAt),
            });
        }

        var audit = workflow.RecordDecision(c, history, "case.complete_registration", "Hoàn tất đăng ký biến động", LedgerRecordType.CaseApproval, settings,
            new JsonObject { ["new_certificate_id"] = Json.Id(newCertificateId), ["signature_id"] = signatureId });
        await db.SaveAsync(cancellationToken);
        await Tx.CommitAsync(tx, cancellationToken);
        return (c, audit);
    }

    /// <summary>Hình thức có nghĩa vụ thuế khi sang tên.</summary>
    public static bool HasTaxObligation(CaseType type) => type is CaseType.Transfer or CaseType.Gift or CaseType.Inheritance;
}
