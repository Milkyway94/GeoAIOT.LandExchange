using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Đầu vào ghi nhận biến động tiền cọc.</summary>
public sealed record MovementInput(EscrowMovementType Type, long AmountVnd, string TreasuryRef, DateTimeOffset OccurredAt, string? LegalBasis, string? Note);

/// <summary>Đầu vào ghi nhận căn cứ đóng tranh chấp tiền cọc (QT-F17).</summary>
/// <param name="ResolutionKind">parties_agreement_notarized hoặc court_judgment.</param>
/// <param name="ResolutionBasis">Tóm tắt nội dung văn bản.</param>
/// <param name="DocumentNo">Số văn bản.</param>
/// <param name="DocumentDate">Ngày văn bản.</param>
/// <param name="DocumentSha256">SHA-256 tệp văn bản, 64 ký tự hex chữ thường.</param>
public sealed record DisputeCloseInput(string ResolutionKind, string ResolutionBasis, string DocumentNo, DateOnly DocumentDate, string DocumentSha256);

/// <summary>
/// Tiền đặt cọc (docs/01 mục 10, docs/04 QT-F9..F12). Sàn không giữ tiền, không ra lệnh chuyển tiền: tiền nằm ở tài khoản
/// tạm giữ của Kho bạc Nhà nước; mọi biến động là việc Kho bạc đã làm, cán bộ có thẩm quyền ghi nhận kèm mã giao dịch Kho
/// bạc. Không có đường nào tự hoàn cọc khi hồ sơ tạm dừng (QD-COC-01) và không có chức năng nào để sàn phán quyết tranh
/// chấp (CLAUDE.md ràng buộc 5).
/// </summary>
public sealed class EscrowCommands(
    ITransactionDb db,
    ActorContext actor,
    CaseStore store,
    CaseWorkflow workflow,
    PaymentCommands payments,
    FinanceRecorder recorder,
    SignatureGate signatures,
    IOptions<FinanceOptions> finance)
{
    /// <summary>
    /// POST /cases/{id}/escrow (bước 5): bên nhận chuyển nhượng tạo đơn nộp tiền cọc vào tài khoản tạm giữ của Kho bạc.
    /// Chưa tạo escrow_deposit: bản ghi chỉ sinh khi đối soát Kho bạc khớp (docs/01 mục 10.2).
    /// </summary>
    public async Task<(TransactionCase Case, PaymentOrder Order, CaseParty Depositor)> CreateDepositOrderAsync(
        Guid caseId, long amountVnd, PaymentMethod method, string idempotencyKey, CancellationToken cancellationToken)
    {
        var me = actor.RequireCitizenId();
        var c = await store.ForCitizenReadAsync(caseId, cancellationToken);
        if (c.CaseType != CaseType.Transfer)
        {
            // BR-089: chỉ chuyển nhượng có đặt cọc.
            throw new GdddException(ErrorCodes.CaseInvalidTransition, details: [Errors.Detail("case_type", "escrow_not_applicable", EnumText.Of(c.CaseType))]);
        }

        if (c.State != CaseState.Published)
        {
            throw Errors.InvalidTransition(c.State, CaseState.DepositHeld);
        }

        if (c.PaymentMode != "through_platform")
        {
            // Thanh toán ngoài sàn: không có escrow_deposit, sàn không giữ tiền và không bảo vệ cọc (docs/01 bước 5).
            throw new GdddException(ErrorCodes.CaseInvalidTransition, details: [Errors.Detail("payment_mode", "not_through_platform", c.PaymentMode)]);
        }

        if (amountVnd <= 0)
        {
            throw Errors.Validation("amount_vnd", "out_of_range");
        }

        var depositor = await store.Children(db.Parties).AsNoTracking()
            .FirstOrDefaultAsync(p => p.CaseId == c.Id && p.Role == CasePartyRole.Transferee && p.CitizenId == me, cancellationToken)
            ?? throw new GdddException(ErrorCodes.PermissionDenied);

        var account = PaymentCommands.RequireAccount(finance.Value.HoldingAccount, "holding_account");
        PaymentCommands.RequireSetting(finance.Value.TreasuryName, "treasury_name");
        payments.RequireOnlineLifetime(method);
        var hasDeposit = await store.Children(db.EscrowDeposits).AnyAsync(d => d.CaseId == c.Id, cancellationToken);
        var hasOpenOrder = await store.Children(db.PaymentOrders).AnyAsync(
            o => o.CaseId == c.Id && o.OrderKind == PaymentOrderKinds.EscrowDeposit
                && (o.Status == PaymentOrderStatus.Created || o.Status == PaymentOrderStatus.Pending || o.Status == PaymentOrderStatus.PartiallyPaid),
            cancellationToken);
        if (hasDeposit || hasOpenOrder)
        {
            throw new GdddException(ErrorCodes.ConflictDuplicate, details: [Errors.Detail("escrow", "already_exists")]);
        }

        await using var tx = await Tx.BeginAsync(db, cancellationToken);
        var order = await payments.NewOrderAsync(c, depositor, amountVnd, method, account, idempotencyKey, cancellationToken, PaymentOrderKinds.EscrowDeposit);
        await db.SaveAsync(cancellationToken);
        await Tx.CommitAsync(tx, cancellationToken);
        return (c, order, depositor);
    }

    /// <summary>
    /// POST /admin/escrow/{id}/movements: ghi nhận biến động đã xảy ra ở Kho bạc (QT-F9, QT-F10). release_out cần
    /// escrow.release_order, refund_out cần escrow.refund_order, adjustment cần escrow.manual_match. Bắt buộc ký số
    /// (QT-F18, action_code escrow.movement_record). Ghi kiểm toán kèm ghi mốc trong cùng giao dịch.
    /// </summary>
    public async Task<EscrowMovement> RecordMovementAsync(Guid depositId, MovementInput input, SignedRequest? signature, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        actor.Require(input.Type switch
        {
            EscrowMovementType.ReleaseOut => FinancePermissions.EscrowReleaseOrder,
            EscrowMovementType.RefundOut => FinancePermissions.EscrowRefundOrder,
            _ => FinancePermissions.EscrowManualMatch,
        });
        var officerId = actor.RequireOfficerId();
        if (string.IsNullOrWhiteSpace(input.TreasuryRef))
        {
            throw Errors.Validation("treasury_ref", "required");
        }

        if (input.AmountVnd <= 0)
        {
            throw Errors.Validation("amount_vnd", "out_of_range");
        }

        var deposit = await db.EscrowDeposits.FirstOrDefaultAsync(d => d.Id == depositId && db.Cases.Any(c => c.Id == d.CaseId), cancellationToken)
            ?? throw Errors.NotFound();
        var c = await store.ForOfficerAsync(deposit.CaseId, cancellationToken);
        var denial = EscrowRules.Check(deposit.Status, c.State, c.NotarizedAt is not null, input.Type, deposit.AmountVnd, input.AmountVnd);
        ThrowIfDenied(denial);
        var now = workflow.Now();
        if (input.OccurredAt > now)
        {
            throw Errors.Validation("occurred_at", "in_future");
        }

        var signatureId = await signatures.VerifyAsync(signature, MovementActionCode, SignatureGate.EscrowTargetType, deposit.Id, cancellationToken);
        var movement = new EscrowMovement
        {
            Id = Guid.CreateVersion7(),
            EscrowDepositId = deposit.Id,
            MovementType = input.Type,
            AmountVnd = input.AmountVnd,
            TreasuryRef = input.TreasuryRef.Trim(),
            OccurredAt = Gddd.Time.VietnamTime.TruncateToMicroseconds(input.OccurredAt),
            OrderedByOfficerId = officerId,
            LegalBasis = input.LegalBasis,
            Note = input.Note,
            CreatedAt = now,
        };
        db.EscrowMovements.Add(movement);

        var previous = deposit.Status;
        deposit.Status = EscrowRules.After(deposit.Status, input.Type);
        deposit.Version++;
        if (input.Type == EscrowMovementType.ReleaseOut)
        {
            deposit.ReleasedAt = movement.OccurredAt;
            deposit.ResolutionBasis ??= input.LegalBasis;
        }
        else if (input.Type == EscrowMovementType.RefundOut)
        {
            deposit.RefundedAt = movement.OccurredAt;
            deposit.ResolutionBasis ??= input.LegalBasis;
        }

        var eventName = input.Type switch
        {
            EscrowMovementType.ReleaseOut => "escrow.released",
            EscrowMovementType.RefundOut => "escrow.refunded",
            _ => null,
        };
        if (eventName is not null)
        {
            workflow.Enqueue(eventName, deposit.Id, now, new JsonObject
            {
                ["escrow_deposit_id"] = deposit.Id.ToString("D"),
                ["treasury_ref"] = movement.TreasuryRef,
                ["amount_vnd"] = (long)movement.AmountVnd,
            });
        }

        // CẦN CHỐT: CC-201 — loại bản ghi ghi mốc cho biến động tiền cọc; đề xuất giữ case_step_change theo lô (thêm được
        // loại tức thời qua system_setting anchor_immediate).
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        recorder.Record(AuditCategory.CaseDecision, MovementActionCode, MovementLabel(input.Type), "transaction_case", c.Id, c.CaseCode, c.AdminUnitCode,
            new JsonObject
            {
                ["escrow_deposit_id"] = deposit.Id.ToString("D"),
                ["movement_type"] = EnumText.Of(input.Type),
                ["amount_vnd"] = (long)movement.AmountVnd,
                ["treasury_ref"] = movement.TreasuryRef,
                ["from_status"] = EnumText.Of(previous),
                ["to_status"] = EnumText.Of(deposit.Status),
                ["signature_id"] = signatureId,
            },
            FinanceRecorder.Ledger(LedgerRecordType.CaseStepChange, movement.Id, "escrow_movement", FinanceViews.MovementRecord(movement, deposit, c)),
            settings, now);
        await db.SaveAsync(cancellationToken);
        return movement;
    }

    /// <summary>
    /// POST /admin/escrow/{id}/dispute (QT-F16, BR-044): ghi nhận hai bên không thống nhất về tiền cọc; holding hoặc overdue
    /// sang disputed. Tiền giữ nguyên tại Kho bạc, sàn không phán quyết (CLAUDE.md ràng buộc 5). Quyền escrow.dispute.record
    /// (CẦN CHỐT: CC-198). Ghi kiểm toán, ghi mốc legal_data_change tức thời (đề xuất CC-201).
    /// </summary>
    public async Task<(EscrowDeposit Deposit, TransactionCase Case)> OpenDisputeAsync(Guid depositId, string disputeNote, int? expectedVersion, CancellationToken cancellationToken)
    {
        actor.Require(FinancePermissions.EscrowDisputeRecord);
        if (string.IsNullOrWhiteSpace(disputeNote))
        {
            throw Errors.Validation("dispute_note", "required");
        }

        if (disputeNote.Trim().Length > 2000)
        {
            throw Errors.Validation("dispute_note", "max_length");
        }

        var deposit = await FindDepositAsync(depositId, cancellationToken);
        CheckVersion(deposit, expectedVersion);
        if (deposit.Status is not (EscrowStatus.Holding or EscrowStatus.Overdue))
        {
            throw deposit.Status == EscrowStatus.Disputed ? new GdddException(ErrorCodes.EscrowDisputed) : Errors.Validation("escrow", "closed");
        }

        var c = await store.ForOfficerAsync(deposit.CaseId, cancellationToken);
        var now = workflow.Now();
        var previous = deposit.Status;
        deposit.Status = EscrowStatus.Disputed;
        deposit.DisputeOpenedAt = now;
        deposit.DisputeNote = disputeNote.Trim();
        deposit.Version++;
        workflow.Enqueue("escrow.disputed", deposit.Id, now, new JsonObject
        {
            ["escrow_deposit_id"] = deposit.Id.ToString("D"),
            ["dispute_note"] = deposit.DisputeNote,
        });
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        recorder.Record(AuditCategory.CaseDecision, "escrow.dispute_open", "Ghi nhận tranh chấp tiền cọc", "transaction_case", c.Id, c.CaseCode, c.AdminUnitCode,
            new JsonObject { ["escrow_deposit_id"] = deposit.Id.ToString("D"), ["from_status"] = EnumText.Of(previous), ["to_status"] = "disputed" },
            // record_id là id của bản ghi quyết định, không phải id khoản cọc: mở rồi đóng tranh chấp là hai quyết định (docs/09 mục 9.6).
            FinanceRecorder.Ledger(LedgerRecordType.LegalDataChange, Guid.CreateVersion7(), "escrow_deposit", DepositRecord(deposit, c, "dispute_open")),
            settings, now);
        await db.SaveAsync(cancellationToken);
        return (deposit, c);
    }

    /// <summary>
    /// POST /admin/escrow/{id}/dispute/close (QT-F17, BR-045): ra khỏi disputed chỉ bằng văn bản thoả thuận có công chứng của
    /// hai bên hoặc bản án, quyết định của toà án; cán bộ ghi nhận loại căn cứ, số, ngày, SHA-256 tệp văn bản và ký số.
    /// Khoản cọc về holding; giải ngân hoặc hoàn trả ghi sau bằng biến động riêng. Sàn không phán quyết. Cách đưa tệp văn bản
    /// lên: CẦN CHỐT: CC-202.
    /// </summary>
    public async Task<(EscrowDeposit Deposit, TransactionCase Case)> CloseDisputeAsync(Guid depositId, DisputeCloseInput input, SignedRequest? signature, int? expectedVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        actor.Require(FinancePermissions.EscrowDisputeRecord);
        ValidateClose(input);
        var deposit = await FindDepositAsync(depositId, cancellationToken);
        CheckVersion(deposit, expectedVersion);
        if (deposit.Status != EscrowStatus.Disputed)
        {
            throw Errors.Validation("escrow", "not_disputed");
        }

        var c = await store.ForOfficerAsync(deposit.CaseId, cancellationToken);
        var now = workflow.Now();
        if (input.DocumentDate > DateOnly.FromDateTime(Gddd.Time.VietnamTime.ToDisplay(now).DateTime))
        {
            throw Errors.Validation("document_date", "in_future");
        }

        var signatureId = await signatures.VerifyAsync(signature, "escrow.dispute_close", SignatureGate.EscrowTargetType, deposit.Id, cancellationToken);
        deposit.Status = EscrowStatus.Holding;
        deposit.ResolutionBasis = input.ResolutionBasis.Trim();
        deposit.DisputeClosedAt = now;
        deposit.DisputeResolutionKind = input.ResolutionKind;
        deposit.DisputeResolutionDocumentNo = input.DocumentNo.Trim();
        deposit.DisputeResolutionDocumentDate = input.DocumentDate;
        deposit.DisputeResolutionDocumentSha256 = Convert.FromHexString(input.DocumentSha256);
        deposit.Version++;
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        recorder.Record(AuditCategory.CaseDecision, "escrow.dispute_close", "Ghi nhận văn bản giải quyết tranh chấp tiền cọc", "transaction_case", c.Id, c.CaseCode, c.AdminUnitCode,
            new JsonObject
            {
                ["escrow_deposit_id"] = deposit.Id.ToString("D"),
                ["resolution_kind"] = input.ResolutionKind,
                ["document_no"] = deposit.DisputeResolutionDocumentNo,
                ["document_date"] = Json.Day(input.DocumentDate),
                ["document_sha256"] = input.DocumentSha256,
                ["signature_id"] = signatureId,
            },
            // record_id là id của bản ghi quyết định, khác quyết định mở tranh chấp trên cùng khoản cọc (docs/09 mục 9.6).
            FinanceRecorder.Ledger(LedgerRecordType.LegalDataChange, Guid.CreateVersion7(), "escrow_deposit", DepositRecord(deposit, c, "dispute_close")),
            settings, now);
        await db.SaveAsync(cancellationToken);
        return (deposit, c);
    }

    /// <summary>Hai loại căn cứ đóng tranh chấp (chk_escrow_dispute_kind).</summary>
    public static readonly string[] ResolutionKinds = ["parties_agreement_notarized", "court_judgment"];

    /// <summary>action_code ký số của biến động tiền cọc (QT-F18).</summary>
    public const string MovementActionCode = "escrow.movement_record";

    private static void ValidateClose(DisputeCloseInput input)
    {
        if (!ResolutionKinds.Contains(input.ResolutionKind, StringComparer.Ordinal))
        {
            throw Errors.Validation("resolution_kind", "invalid");
        }

        if (string.IsNullOrWhiteSpace(input.ResolutionBasis) || input.ResolutionBasis.Trim().Length > 2000)
        {
            throw Errors.Validation("resolution_basis", string.IsNullOrWhiteSpace(input.ResolutionBasis) ? "required" : "max_length");
        }

        if (string.IsNullOrWhiteSpace(input.DocumentNo) || input.DocumentNo.Trim().Length > 100)
        {
            throw Errors.Validation("document_no", string.IsNullOrWhiteSpace(input.DocumentNo) ? "required" : "max_length");
        }

        if (input.DocumentSha256.Length != 64 || !input.DocumentSha256.All(ch => ch is (>= '0' and <= '9') or (>= 'a' and <= 'f')))
        {
            throw Errors.Validation("document_sha256", "invalid_format");
        }
    }

    private async Task<EscrowDeposit> FindDepositAsync(Guid depositId, CancellationToken cancellationToken) =>
        await db.EscrowDeposits.FirstOrDefaultAsync(d => d.Id == depositId && db.Cases.Any(c => c.Id == d.CaseId), cancellationToken)
        ?? throw Errors.NotFound();

    /// <summary>
    /// Quá hạn giữ (BR-042): holding quá hold_until chuyển overdue và phát escrow.overdue để cán bộ liên hệ hai bên. Không tự
    /// giải ngân, không tự hoàn trả. Chạy trong phạm vi tiến trình nền.
    /// </summary>
    public async Task<int> MarkOverdueAsync(CancellationToken cancellationToken)
    {
        var now = workflow.Now();
        var due = await db.EscrowDeposits.Where(d => d.Status == EscrowStatus.Holding && d.HoldUntil != null && d.HoldUntil < now).ToListAsync(cancellationToken);
        foreach (var d in due)
        {
            d.Status = EscrowStatus.Overdue;
            d.Version++;
            workflow.Enqueue("escrow.overdue", d.Id, now, new JsonObject
            {
                ["escrow_deposit_id"] = d.Id.ToString("D"),
                ["case_id"] = d.CaseId.ToString("D"),
                ["hold_until"] = FinanceRecorder.Utc(d.HoldUntil!.Value),
            });
        }

        await db.SaveAsync(cancellationToken);
        return due.Count;
    }

    /// <summary>Đổi lý do từ chối biến động sang mã lỗi.</summary>
    public static void ThrowIfDenied(EscrowMovementDenial denial)
    {
        switch (denial)
        {
            case EscrowMovementDenial.None:
                return;
            case EscrowMovementDenial.Disputed:
                throw new GdddException(ErrorCodes.EscrowDisputed);
            case EscrowMovementDenial.NotNotarized:
                throw new GdddException(ErrorCodes.CaseInvalidTransition, details: [Errors.Detail("notarized_at", "required")]);
            case EscrowMovementDenial.CaseStateNotRefundable:
                throw new GdddException(ErrorCodes.CaseInvalidTransition, details: [Errors.Detail("case_state", "not_refundable")]);
            case EscrowMovementDenial.AmountNotFull:
                throw new GdddException(ErrorCodes.PaymentAmountMismatch, details: [Errors.Detail("amount_vnd", "must_equal_deposit")]);
            case EscrowMovementDenial.DepositInByReconciliationOnly:
                throw new GdddException(ErrorCodes.CaseInvalidTransition, details: [Errors.Detail("movement_type", "deposit_in_by_reconciliation_only")]);
            default:
                throw new GdddException(ErrorCodes.CaseInvalidTransition, details: [Errors.Detail("escrow", "closed")]);
        }
    }

    private static void CheckVersion(EscrowDeposit d, int? expectedVersion)
    {
        if (expectedVersion is { } v && v != d.Version)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion);
        }
    }

    private static string MovementLabel(EscrowMovementType type) => type switch
    {
        EscrowMovementType.ReleaseOut => "Ghi nhận giải ngân tiền cọc",
        EscrowMovementType.RefundOut => "Ghi nhận hoàn trả tiền cọc",
        _ => "Ghi nhận điều chỉnh tiền cọc",
    };

    private static JsonObject DepositRecord(EscrowDeposit d, TransactionCase c, string action) => new()
    {
        ["id"] = d.Id.ToString("D"),
        ["case_id"] = c.Id.ToString("D"),
        ["case_code"] = c.CaseCode,
        ["action"] = action,
        ["status"] = EnumText.Of(d.Status),
        ["amount_vnd"] = (long)d.AmountVnd,
        ["dispute_opened_at"] = d.DisputeOpenedAt is { } at ? FinanceRecorder.Utc(at) : null,
        ["dispute_note"] = d.DisputeNote,
        ["resolution_basis"] = d.ResolutionBasis,
        ["dispute_closed_at"] = d.DisputeClosedAt is { } closed ? FinanceRecorder.Utc(closed) : null,
        ["dispute_resolution_kind"] = d.DisputeResolutionKind,
        ["dispute_resolution_document_no"] = d.DisputeResolutionDocumentNo,
        ["dispute_resolution_document_date"] = Json.Day(d.DisputeResolutionDocumentDate),
        ["dispute_resolution_document_sha256"] = d.DisputeResolutionDocumentSha256 is { } sha ? Convert.ToHexStringLower(sha) : null,
        ["version"] = d.Version,
        ["canonicalization_version"] = RecordHash.CanonicalizationVersion,
    };
}
