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
            await workflow.AddHistoryAsync(c, "note",
                string.IsNullOrWhiteSpace(result.RefusalReason) ? $"{result.OrganizationName} chưa công chứng hợp đồng." : result.RefusalReason, false, true, cancellationToken);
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

        // docs/05 5.7a (T3.C3): khoản vai heir gán cho dòng heir của người lập hồ sơ (mặc định BR-090 "Ai nộp"). CẦN CHỐT:
        // CC-210 — chia theo phần nhận khi nhiều người thừa kế (thông báo hiện chỉ ghi payer_role, không ghi người).
        var parties = await db.Parties.AsNoTracking().Where(p => p.CaseId == c.Id).OrderBy(p => p.CreatedAt).ToListAsync(cancellationToken);
        var existing = await db.FeeItems.Where(f => f.CaseId == c.Id).ToListAsync(cancellationToken);
        if (existing.Any(f => f.TaxNoticeNo == notice.TaxNoticeNo.Trim()))
        {
            // Cùng thông báo đến lần nữa (sự kiện lặp): đã ghi, không ghi thêm.
            return [];
        }

        var now = workflow.Now();
        var changed = new List<FeeItem>();
        var unmatched = new List<TaxNoticeLine>();
        foreach (var line in notice.Lines)
        {
            if (line.AmountVnd < 0)
            {
                throw Errors.Validation("amount_vnd", "out_of_range");
            }

            var payerRole = line.PayerRole;
            if (NoticePayer(c, parties, payerRole) is not { } payer)
            {
                // docs/05 5.7a: vai trên thông báo không có dòng bên tương ứng thì không ghi khoản, không đoán bên nộp.
                unmatched.Add(line);
                continue;
            }
            var item = existing.FirstOrDefault(f => f.FeeType == line.FeeType && f.PayerRole == payerRole);
            if (item is { Status: FeeStatus.Paid or FeeStatus.PendingSettlement })
            {
                continue;
            }

            if (item is null)
            {
                item = new FeeItem { Id = Guid.CreateVersion7(), CaseId = c.Id, FeeType = line.FeeType, PayerRole = payerRole, CreatedAt = now, UpdatedAt = now };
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
            (item.Status, item.WaiveReason) = NoticeLineStatus(line, notice.TaxNoticeNo.Trim());
            item.DeterminedBy = "tax_office";
            item.DeterminedAt = Gddd.Time.VietnamTime.TruncateToMicroseconds(notice.DeterminedAt);
            item.TaxNoticeNo = notice.TaxNoticeNo.Trim();
            item.DueAt = notice.DueAt;
            changed.Add(item);
        }

        await workflow.AddHistoryAsync(c, "data_edit", $"Nhận thông báo nghĩa vụ tài chính số {notice.TaxNoticeNo}.", false, true, cancellationToken);
        if (unmatched.Count > 0)
        {
            await workflow.AddHistoryAsync(c, "note",
                $"Thông báo nghĩa vụ tài chính số {notice.TaxNoticeNo} có khoản ghi bên nộp không có trong hồ sơ: "
                + string.Join(", ", unmatched.Select(l => $"{FeeEstimator.Name(l.FeeType)} ({EnumText.Of(l.PayerRole)})"))
                + ". Khoản này chưa được ghi, cán bộ xử lý.",
                true, false, cancellationToken);
        }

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
        var generated = await AddScheduleFeesAsync(c, settings, history.OccurredAt, cancellationToken);
        workflow.RecordDecision(c, history, "case.start_registration", "Bắt đầu đăng ký biến động", LedgerRecordType.CaseStepChange, settings,
            new JsonObject { ["schedule_fee_types"] = Json.Strings(generated.Select(f => EnumText.Of(f.FeeType))) });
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
        Guid caseId, Guid? newCertificateId, SignedRequest? signature, int? expectedVersion, CancellationToken cancellationToken, string? note = null,
        string? registrationNo = null)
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

        registrationNo = string.IsNullOrWhiteSpace(registrationNo) ? null : registrationNo.Trim();
        if (c.CaseType == CaseType.Mortgage && registrationNo is null)
        {
            // QT-F15: số đăng ký thế chấp bắt buộc với thế chấp (chk_mortgage_registration_no).
            throw Errors.Validation("registration_no", "required");
        }

        if (c.CaseType != CaseType.Mortgage && registrationNo is not null)
        {
            throw Errors.Validation("registration_no", "not_applicable");
        }

        if (registrationNo is { Length: > MaxRegistrationNoLength })
        {
            throw Errors.Validation("registration_no", "max_length");
        }

        if (newCertificateId is { } certificateId)
        {
            await CheckNewCertificateAsync(c, certificateId, cancellationToken);
        }

        // docs/04 QT-F15, QT-F27 (task T3.14 — V3 L3): chỉ khoản còn phải nộp, số tiền > 0, mới chặn hoàn tất. Khoản 0 đồng không nộp
        // được (PaymentCommands: not_payable) nên không được chặn hồ sơ.
        var outstanding = await db.FeeItems
            .Where(f => f.CaseId == c.Id && (f.Status == FeeStatus.Unpaid || f.Status == FeeStatus.PendingSettlement) && f.AmountVnd > 0)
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

        // QT-MD5, QT-F15: thế chấp đăng ký xong thì ghi số đăng ký thế chấp và thời điểm đăng ký (chk_mortgage_registration_no).
        if (c.CaseType == CaseType.Mortgage
            && await db.MortgageDetails.FirstOrDefaultAsync(d => d.CaseId == c.Id, cancellationToken) is { } mortgage)
        {
            mortgage.RegistrationNo = registrationNo;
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
            new JsonObject { ["new_certificate_id"] = Json.Id(newCertificateId), ["registration_no"] = registrationNo, ["signature_id"] = signatureId });
        await db.SaveAsync(cancellationToken);
        await Tx.CommitAsync(tx, cancellationToken);
        return (c, audit);
    }

    /// <summary>Độ dài tối đa của số đăng ký thế chấp (contracts/openapi CaseRegistrationCompleteRequest.registration_no).</summary>
    public const int MaxRegistrationNoLength = 100;

    /// <summary>
    /// QT-F15a: Giấy chứng nhận mới phải là certificate của chính thửa (GetParcel), status issued, khác Giấy chứng nhận đã có
    /// lúc lập hồ sơ. Không thoả thì 422 CASE_INVALID_TRANSITION, details trường new_certificate_id. Giấy lúc lập hồ sơ là
    /// transaction_case.current_certificate_id (shared V005, T3.C3); cột null thì bỏ kiểm same_as_current, các kiểm khác giữ.
    /// </summary>
    private async Task CheckNewCertificateAsync(TransactionCase c, Guid certificateId, CancellationToken cancellationToken)
    {
        var parcel = await parcels.GetParcelAsync(c.ParcelId, cancellationToken);
        var certificate = parcel?.Certificates.FirstOrDefault(x => x.Id == certificateId);
        string? issue = certificate switch
        {
            null => "not_found",
            { Status: not "issued" } => "not_issued",
            _ when c.CurrentCertificateId is { } current && current == certificateId => "same_as_current",
            _ => null,
        };
        if (issue is not null)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, details: [Errors.Detail("new_certificate_id", issue)]);
        }
    }

    /// <summary>
    /// BR-090, QT-F14: sinh khoản phí theo mức của Hội đồng nhân dân thành phố khi hồ sơ sang registering, trong cùng giao
    /// dịch. Khoản cùng fee_type đã có thì không sinh lại; mức null thì không sinh, ghi lịch sử nội bộ, không chặn (QT-F25).
    /// Bên nộp theo mặc định của docs/01 mục 10.4 (CẦN CHỐT: CC-210); thiếu dòng bên nộp thì không sinh và ghi lịch sử nội bộ.
    /// </summary>
    private async Task<IReadOnlyList<FeeItem>> AddScheduleFeesAsync(TransactionCase c, CaseSettings settings, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var schedule = settings.FeeSchedule;
        var rates = new FeeRates(0m, 0m, schedule.ChangeRegistrationFeeVnd, schedule.AppraisalFeeVnd, schedule.MortgageRegistrationFeeVnd);
        var lines = FeeEstimator.ScheduleLines(c.CaseType, rates);
        var existingTypes = await db.FeeItems.Where(f => f.CaseId == c.Id).Select(f => f.FeeType).ToListAsync(cancellationToken);
        var parties = await db.Parties.AsNoTracking().Where(p => p.CaseId == c.Id).ToListAsync(cancellationToken);
        var created = new List<FeeItem>();
        var missing = FeeEstimator.ScheduleFeeTypes(c.CaseType).Where(t => lines.All(l => l.FeeType != t) && !existingTypes.Contains(t)).ToList();
        foreach (var line in lines.Where(l => !existingTypes.Contains(l.FeeType)))
        {
            var payer = FinanceQueries.PayerParty(parties, line.PayerRole);
            if (payer is null)
            {
                missing.Add(line.FeeType);
                continue;
            }

            var item = new FeeItem
            {
                Id = Guid.CreateVersion7(),
                CaseId = c.Id,
                FeeType = line.FeeType,
                Name = line.Name,
                RateDesc = line.RateDesc,
                AmountVnd = line.AmountVnd,
                PayerRole = line.PayerRole,
                PayerPartyId = payer.Id,
                Status = FeeStatus.Unpaid,
                DeterminedBy = "platform_schedule",
                DeterminedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.FeeItems.Add(item);
            created.Add(item);
        }

        if (missing.Count > 0)
        {
            await workflow.AddHistoryAsync(c, "note",
                "Chưa có mức phí theo nghị quyết của Hội đồng nhân dân thành phố: " + string.Join(", ", missing.Select(FeeEstimator.Name)) + ". Khoản này chưa được sinh.",
                true, false, cancellationToken);
        }

        return created;
    }

    /// <summary>
    /// Dòng bên nộp của một khoản trên thông báo thuế (docs/05 5.7a, T3.C3): vai heir là dòng heir của người lập hồ sơ (cùng
    /// mặc định BR-090; chia theo phần nhận chờ CC-210); vai khác là dòng cùng vai khai trước nhất. Không có dòng tương ứng
    /// thì null. Vai phải trùng case_party.role (transaction V009, trg_fee_item_payer_role).
    /// </summary>
    public static CaseParty? NoticePayer(TransactionCase c, IReadOnlyList<CaseParty> parties, FeePayerRole role)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(parties);
        if (role == FeePayerRole.Heir)
        {
            return parties.FirstOrDefault(p => p.Role == CasePartyRole.Heir && p.CitizenLinkMethod == PartyLinker.CreatorMethod && p.CitizenId == c.CreatedByCitizenId);
        }

        return FinanceQueries.PayerParty(parties, role);
    }

    /// <summary>
    /// Lý do miễn mặc định khi thông báo thuế ghi khoản 0 đồng mà không kèm lý do (docs/04 QT-F27, BR-092; đề xuất của tài liệu,
    /// task T3.C4, chờ CC-219): "Số phải nộp 0 đồng theo thông báo của cơ quan thuế số &lt;tax_notice_no&gt;".
    /// </summary>
    public static string ZeroAmountWaiveReason(string taxNoticeNo) => "Số phải nộp 0 đồng theo thông báo của cơ quan thuế số " + taxNoticeNo;

    /// <summary>
    /// Trạng thái của một khoản trên thông báo thuế (docs/04 QT-F27, task T3.14 — V3 L3): có waive_reason thì waived với lý do
    /// nguyên văn; số tiền 0 đồng không kèm lý do thì waived với <see cref="ZeroAmountWaiveReason"/>; còn lại unpaid. Không sinh
    /// khoản unpaid 0 đồng.
    /// </summary>
    public static (FeeStatus Status, string? WaiveReason) NoticeLineStatus(TaxNoticeLine line, string taxNoticeNo)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (!string.IsNullOrWhiteSpace(line.WaiveReason))
        {
            return (FeeStatus.Waived, line.WaiveReason);
        }

        return line.AmountVnd == 0 ? (FeeStatus.Waived, ZeroAmountWaiveReason(taxNoticeNo)) : (FeeStatus.Unpaid, null);
    }

    /// <summary>Hình thức có nghĩa vụ thuế khi sang tên.</summary>
    public static bool HasTaxObligation(CaseType type) => type is CaseType.Transfer or CaseType.Gift or CaseType.Inheritance;
}
