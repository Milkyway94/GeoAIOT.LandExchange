using System.Security.Cryptography;
using System.Text;
using Gddd.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Kết quả xử lý một việc liên thông do sự kiện kéo theo.</summary>
public enum IntegrationOutcome
{
    /// <summary>Đã gửi hoặc đã ghi.</summary>
    Done,

    /// <summary>Không áp dụng cho hồ sơ này (hình thức, trạng thái, cách thanh toán).</summary>
    NotApplicable,

    /// <summary>Chưa gửi vì điều kiện không đủ (thiếu dữ liệu, có văn bản ngăn chặn); đã ghi lịch sử.</summary>
    Blocked,
}

/// <summary>
/// Gửi hồ sơ sang tổ chức công chứng, cơ quan thuế qua integration-gateway và nhận kết quả về theo sự kiện (task T3.C1).
/// Chạy trong phạm vi tiến trình nền. Không có đường nhập tay kết quả công chứng hay thông báo thuế (CC-199): mọi kết quả
/// vào từ sự kiện notary.result_received, tax.notice_received do integration-gateway phát sau khi kiểm chữ ký webhook.
/// </summary>
public sealed partial class IntegrationResultCommands(
    ITransactionDb db,
    CaseStore store,
    CaseWorkflow workflow,
    CaseStepCommands steps,
    IParcelDirectory parcels,
    INotaryGateway notary,
    ITaxGateway tax,
    IReferencePriceSource prices,
    ILogger<IntegrationResultCommands> logger)
{
    /// <summary>Hình thức có nghĩa vụ thuế, gửi tờ khai khi hồ sơ sang contract_signing (CẦN CHỐT: CC-17).</summary>
    public static readonly CaseType[] TaxableTypes = [CaseType.Transfer, CaseType.Gift, CaseType.Inheritance];

    /// <summary>
    /// Thời điểm gửi hồ sơ công chứng (CẦN CHỐT: CC-203, mặc định theo docs/04 QT-F12): khi hồ sơ vào deposit_held; hoặc khi
    /// hồ sơ vào published mà hai bên không thanh toán qua sàn (không có bước đặt cọc).
    /// </summary>
    public static bool NotaryTriggers(CaseState to, string? paymentMode) =>
        to == CaseState.DepositHeld || (to == CaseState.Published && paymentMode != "through_platform");

    /// <summary>
    /// Gửi hồ sơ công chứng (NotaryService.SubmitNotaryDossier). dossier_ref cố định theo hồ sơ nên gửi lại là idempotent ở
    /// integration-gateway. Kiểm lại văn bản ngăn chặn ngay trước khi gửi; còn văn bản chặn thì không gửi.
    /// </summary>
    public async Task<IntegrationOutcome> SubmitNotaryDossierAsync(Guid caseId, CaseState triggeredBy, CancellationToken cancellationToken)
    {
        var c = await store.ForOfficerAsync(caseId, cancellationToken);
        if (c.State != triggeredBy || !NotaryTriggers(c.State, c.PaymentMode) || c.NotarizedAt is not null)
        {
            return IntegrationOutcome.NotApplicable;
        }

        var parties = await db.Parties.AsNoTracking().Where(p => p.CaseId == c.Id).OrderBy(p => p.CreatedAt).Select(p => p.Id).ToListAsync(cancellationToken);
        var restrictions = await parcels.ListActiveRestrictionsAsync(c.ParcelId, cancellationToken);
        var checkedAt = workflow.Now();
        var blocking = restrictions.FirstOrDefault(r => r.Impact != "informational");
        if (blocking is not null || parties.Count < 2)
        {
            var reason = blocking is not null
                ? $"Chưa gửi hồ sơ sang tổ chức công chứng: thửa đất có văn bản ngăn chặn {blocking.DocumentNo}."
                : "Chưa gửi hồ sơ sang tổ chức công chứng: hồ sơ chưa đủ hai bên.";
            await workflow.AddHistoryAsync(c, "note", reason, true, false, cancellationToken);
            c.Version++;
            await db.SaveAsync(cancellationToken);
            return IntegrationOutcome.Blocked;
        }

        var article55 = await Article55Async(c.Id, cancellationToken);
        var request = new NotaryDossierRequest(
            DeterministicRef(c.Id, "notary").ToString("D"), c.CaseCode, c.CaseType, c.ParcelId.ToString("D"),
            (long)(c.DeclaredPriceVnd ?? 0m), article55, checkedAt, parties);
        string text;
        IntegrationOutcome outcome;
        try
        {
            var (dossierId, status) = await notary.SubmitAsync(request, cancellationToken);
            (text, outcome) = ($"Đã gửi hồ sơ sang tổ chức công chứng (mã tiếp nhận {dossierId}, trạng thái {status}).", IntegrationOutcome.Done);
        }
        catch (GdddException ex) when (ex.Code == ErrorCodes.IdempotencyKeyReused || IntegrationErrors.IsFinal(ex))
        {
            (text, outcome) = FailureNote("hồ sơ sang tổ chức công chứng", ex);
        }

        await workflow.AddHistoryAsync(c, "note", text, outcome != IntegrationOutcome.Done, outcome == IntegrationOutcome.Done, cancellationToken);
        c.Version++;
        await db.SaveAsync(cancellationToken);
        return outcome;
    }

    /// <summary>
    /// Nộp tờ khai thuế (TaxService.SubmitTaxDeclaration) khi hồ sơ sang contract_signing với hình thức có nghĩa vụ thuế.
    /// Chuyển nhượng thiếu giá khai thì không gửi và ghi lịch sử nội bộ; tặng cho, thừa kế không khai giá gửi giá 0.
    /// </summary>
    public async Task<IntegrationOutcome> SubmitTaxDeclarationAsync(Guid caseId, CancellationToken cancellationToken)
    {
        var c = await store.ForOfficerAsync(caseId, cancellationToken);
        if (c.State != CaseState.ContractSigning || !TaxableTypes.Contains(c.CaseType))
        {
            return IntegrationOutcome.NotApplicable;
        }

        var parties = await db.Parties.AsNoTracking().Where(p => p.CaseId == c.Id).ToListAsync(cancellationToken);
        var refs = parties
            .Select(p => (Role: FinanceQueries.PayerRoleOf(p.Role), p.Id))
            .Where(x => x.Role is not null)
            .Select(x => (x.Role!.Value, x.Id))
            .ToList();
        var declared = (long)(c.DeclaredPriceVnd ?? 0m);
        // T3.C2 (tax_service.proto, CC-211): tặng cho, thừa kế không khai giá gửi declared_price_vnd = 0, cơ quan thuế xác định
        // căn cứ từ reference_price_vnd; chuyển nhượng vẫn phải có giá khai dương.
        var zeroPriceAllowed = c.CaseType is CaseType.Gift or CaseType.Inheritance;
        if ((declared <= 0 && !zeroPriceAllowed) || refs.Count == 0)
        {
            await workflow.AddHistoryAsync(c, "note", "Chưa nộp tờ khai thuế: hồ sơ thiếu giá khai hoặc bên có nghĩa vụ nộp.", true, false, cancellationToken);
            c.Version++;
            await db.SaveAsync(cancellationToken);
            return IntegrationOutcome.Blocked;
        }

        var reference = c.ReferencePriceVnd is { } r ? (long)r : await OfficerCaseCommands.ReferencePriceAsync(prices, c, workflow.Now(), cancellationToken) ?? 0L;
        var request = new TaxDeclarationRequest(c.Id, DeterministicRef(c.Id, "tax"), c.CaseCode, c.CaseType, c.ParcelId.ToString("D"),
            Math.Max(declared, 0L), reference, refs);
        string text;
        IntegrationOutcome outcome;
        try
        {
            var (declarationId, status) = await tax.SubmitAsync(request, cancellationToken);
            (text, outcome) = ($"Đã nộp tờ khai thuế (mã tờ khai {declarationId}, trạng thái {status}).", IntegrationOutcome.Done);
        }
        catch (GdddException ex) when (ex.Code == ErrorCodes.IdempotencyKeyReused || IntegrationErrors.IsFinal(ex))
        {
            (text, outcome) = FailureNote("tờ khai thuế", ex);
        }

        await workflow.AddHistoryAsync(c, "note", text, outcome != IntegrationOutcome.Done, outcome == IntegrationOutcome.Done, cancellationToken);
        c.Version++;
        await db.SaveAsync(cancellationToken);
        return outcome;
    }

    /// <summary>notary.result_received: tìm hồ sơ theo case_code rồi ghi kết quả bước 6.</summary>
    public async Task<NotarizationOutcome> RecordNotaryResultAsync(string caseCode, NotarizationResult result, CancellationToken cancellationToken)
    {
        var caseId = await db.Cases.AsNoTracking().Where(c => c.CaseCode == caseCode).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(cancellationToken)
            ?? throw Errors.NotFound();
        return await steps.RecordNotarizationAsync(caseId, result, cancellationToken);
    }

    /// <summary>tax.notice_received với outcome rejected: chỉ ghi lịch sử hồ sơ, không sinh khoản thu.</summary>
    public async Task RecordTaxRejectionAsync(Guid caseId, string? reason, CancellationToken cancellationToken)
    {
        var c = await store.ForOfficerAsync(caseId, cancellationToken);
        var text = "Cơ quan thuế trả lại tờ khai" + (string.IsNullOrWhiteSpace(reason) ? "." : ": " + reason.Trim());
        await workflow.AddHistoryAsync(c, "note", text, false, true, cancellationToken);
        c.Version++;
        await db.SaveAsync(cancellationToken);
        LogTaxRejected(logger, c.Id);
    }

    /// <summary>
    /// Lỗi không thử lại của integration-gateway (LOI.md mục 7): khoá idempotent đã dùng (đã gửi trước đó), đầu nối chưa
    /// kết nối, đối tác từ chối có chủ đích. Ghi lịch sử nội bộ để cán bộ xử lý; lỗi kết nối tạm thời thì ném ra để thử lại.
    /// </summary>
    private static (string Text, IntegrationOutcome Outcome) FailureNote(string what, GdddException ex)
    {
        if (ex.Code == ErrorCodes.IdempotencyKeyReused)
        {
            return ($"Đã gửi {what} trước đó (khoá gửi đã dùng); không gửi lại.", IntegrationOutcome.Done);
        }

        return ex.Code == ErrorCodes.IntegrationNotConnected
            ? ($"Chưa gửi {what}: đầu nối liên thông chưa kết nối.", IntegrationOutcome.Blocked)
            : ($"Đối tác không tiếp nhận {what} (mã lý do {IntegrationErrors.PartnerReason(ex) ?? "không rõ"}).", IntegrationOutcome.Blocked);
    }

    /// <summary>Khoá idempotent cố định theo hồ sơ và loại gửi (UUID dạng 8 từ SHA-256).</summary>
    public static Guid DeterministicRef(Guid caseId, string kind)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(caseId.ToString("D") + ":" + kind));
        var bytes = hash.AsSpan(0, 16).ToArray();
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }

    /// <summary>
    /// Kết quả Điều 55 gửi tổ chức công chứng: cùng một nguồn với chi tiết hồ sơ, tóm tắt và trang công khai
    /// (<see cref="Article55Service.Effective"/>, <see cref="Article55Service.EffectiveSupplementary"/>): mỗi điều kiện
    /// ưu tiên kết luận chính thức của cán bộ ở bước 3 (docs/01), không chọn theo checked_at mới nhất (V4 L5).
    /// </summary>
    private async Task<NotaryArticle55> Article55Async(Guid caseId, CancellationToken cancellationToken)
    {
        var checks = await db.Verifications.AsNoTracking()
            .Where(v => v.CaseId == caseId && v.SupersededAt == null)
            .ToListAsync(cancellationToken);
        var supplementaryRows = await db.SupplementaryChecks.AsNoTracking()
            .Where(s => s.CaseId == caseId && s.SupersededAt == null)
            .ToListAsync(cancellationToken);
        var effective = Article55Service.Effective(checks);
        var supplementary = Article55Service.EffectiveSupplementary(supplementaryRows)
            .Where(s => s.CheckCode == SupplementaryCheckCode.NoRightRestriction)
            .Select(s => (VerificationResult?)s.Result)
            .FirstOrDefault();
        string Of(VerificationConditionCode code) => Text(effective.Single(v => v.ConditionCode == code).Result);
        return new NotaryArticle55(
            Of(VerificationConditionCode.HasCertificate), Of(VerificationConditionCode.NoDispute),
            Of(VerificationConditionCode.NoSeizure), Of(VerificationConditionCode.WithinTerm), Text(supplementary));
    }

    // RPC chỉ nhận pass, fail, manual_check; chưa kiểm (pending) gửi là manual_check để tổ chức công chứng tra lại.
    private static string Text(VerificationResult? result) => result switch
    {
        VerificationResult.Pass => EnumText.Of(VerificationResult.Pass),
        VerificationResult.Fail => EnumText.Of(VerificationResult.Fail),
        _ => EnumText.Of(VerificationResult.ManualCheck),
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Cơ quan thuế trả lại tờ khai của hồ sơ {CaseId}")]
    private static partial void LogTaxRejected(ILogger logger, Guid caseId);
}
