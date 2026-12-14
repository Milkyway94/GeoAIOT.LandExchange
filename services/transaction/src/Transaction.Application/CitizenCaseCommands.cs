using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Thân POST /cases.</summary>
public sealed record CreateCaseInput(string ParcelCode, CaseType CaseType, bool IsPartial, decimal? PartialAreaM2, string? PartialDescription, Guid? ActingViaDelegationId);

/// <summary>Một bên tham gia trong PATCH /cases/{id}.</summary>
public sealed record PartyInput(CasePartyRole Role, PartyKind PartyKind, string? NationalId, string? TaxCode, decimal? SharePct, decimal? ShareAreaM2, string? RelationToSubject);

/// <summary>Thân PATCH /cases/{id}; trường null là không đổi.</summary>
public sealed record PatchCaseInput
{
    /// <summary>Hình thức.</summary>
    public CaseType? CaseType { get; init; }

    /// <summary>Hồ sơ một phần.</summary>
    public bool? IsPartial { get; init; }

    /// <summary>Có gửi partial_area_m2 (kể cả null).</summary>
    public bool HasPartialArea { get; init; }

    /// <summary>Diện tích phần.</summary>
    public decimal? PartialAreaM2 { get; init; }

    /// <summary>Có gửi partial_description (kể cả null).</summary>
    public bool HasPartialDescription { get; init; }

    /// <summary>Mô tả phần.</summary>
    public string? PartialDescription { get; init; }

    /// <summary>Giá khai.</summary>
    public long? DeclaredPriceVnd { get; init; }

    /// <summary>Cách thanh toán.</summary>
    public string? PaymentMode { get; init; }

    /// <summary>Công bố tin.</summary>
    public bool? PublishListing { get; init; }

    /// <summary>Cho công bố giá.</summary>
    public bool? AllowPricePublication { get; init; }

    /// <summary>Hiện số điện thoại.</summary>
    public bool? ShowPhoneOnListing { get; init; }

    /// <summary>Danh sách bên (thay toàn bộ các bên do công dân khai).</summary>
    public IReadOnlyList<PartyInput>? Parties { get; init; }
}

/// <summary>Lệnh của công dân trên hồ sơ (docs/04 mục 3.4). Mọi lệnh chạy dưới DataScopeContext.ForCitizen.</summary>
public sealed partial class CitizenCaseCommands(
    ITransactionDb db,
    ActorContext actor,
    CaseStore store,
    CaseWorkflow workflow,
    Article55Service article55,
    IParcelDirectory parcels,
    IReferencePriceSource prices,
    IDocumentDirectory documents,
    INationalIdHasher hasher,
    ISystemScope system,
    SignatureGate signatures,
    ILogger<CitizenCaseCommands> logger,
    IOptions<CaseOptions> options)
{
    /// <summary>Họ tên tạm của bên khai bằng số định danh, chờ đối chiếu VNeID.</summary>
    public const string PendingName = "Chờ xác minh VNeID";

    /// <summary>POST /cases.</summary>
    public async Task<TransactionCase> CreateAsync(CreateCaseInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var citizenId = actor.RequireCitizenId();
        if (input.ActingViaDelegationId is not null)
        {
            // identity-service chưa có RPC kiểm uỷ quyền (ghi ở "Cần sửa hợp đồng" của báo cáo T2.6).
            throw new GdddException(ErrorCodes.PermissionDenied);
        }

        if (input.IsPartial && !CompatibilityMatrix.PartialAllowed(input.CaseType))
        {
            throw Errors.Validation("is_partial", "only_mortgage_or_lease");
        }

        var parcel = await parcels.GetParcelByCodeAsync(input.ParcelCode, cancellationToken) ?? throw Errors.NotFound();
        EnsureTradable(parcel);
        var owners = await parcels.ListOwnersAsync(parcel.Id, cancellationToken);
        var owner = owners.FirstOrDefault(o => o.IsCurrent && o.CitizenId == citizenId)
            ?? throw new GdddException(ErrorCodes.PermissionDenied);
        var (shortCode, sheetGroup) = await CaseCodePartsAsync(parcel, cancellationToken);

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var now = workflow.Now();
        var c = new TransactionCase
        {
            Id = Guid.CreateVersion7(),
            CaseType = input.CaseType,
            State = CaseState.Draft,
            StepNo = 1,
            ParcelId = parcel.Id,
            AdminUnitCode = parcel.AdminUnitCode,
            IsPartial = input.IsPartial,
            PublishListing = input.CaseType == CaseType.Transfer,
            PartialAreaM2 = input.PartialAreaM2,
            PartialDescription = input.PartialDescription,
            CreatedByCitizenId = citizenId,
            CreatedAt = now,
            UpdatedAt = now,
        };

        await using var transaction = await db.Context.Database.BeginTransactionAsync(cancellationToken);
        var sequence = await db.NextCaseSequenceAsync(parcel.AdminUnitCode, sheetGroup, cancellationToken);
        c.CaseCode = CaseCode.Format(settings.CaseCodePrefix, shortCode, sheetGroup, sequence);
        db.Cases.Add(c);
        db.Parties.Add(new CaseParty
        {
            Id = Guid.CreateVersion7(),
            CaseId = c.Id,
            Role = SubjectRole(input.CaseType),
            PartyKind = PartyKind.Citizen,
            CitizenId = citizenId,
            // docs/04 QT-C19: người lập hồ sơ tự là một bên (CẦN CHỐT: CC-204).
            CitizenLinkedAt = now,
            CitizenLinkMethod = PartyLinker.CreatorMethod,
            FullName = owner.FullName,
            NationalIdHash = owner.NationalIdHash,
            NationalIdMasked = owner.NationalIdMasked,
            VneidVerified = true,
            VneidVerifiedAt = now,
            OwnerMatchStatus = "matched",
            CreatedAt = now,
        });
        workflow.Enqueue("case.created", c.Id, now, new JsonObject
        {
            ["case_id"] = c.Id.ToString("D"),
            ["case_code"] = c.CaseCode,
            ["case_type"] = EnumText.Of(c.CaseType),
            ["parcel_code"] = parcel.ParcelCode,
            ["admin_unit_code"] = c.AdminUnitCode,
        });
        await db.SaveAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return c;
    }

    /// <summary>PATCH /cases/{id}: chỉ khi draft.</summary>
    public async Task<(TransactionCase Case, PriceAssessment Price, IReadOnlyList<CaseRiskFlag> Flags)> PatchAsync(Guid id, int? expectedVersion, PatchCaseInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var c = await store.ForCitizenWriteAsync(id, cancellationToken);
        CaseWorkflow.CheckVersion(c, expectedVersion);
        if (c.State != CaseState.Draft)
        {
            throw Errors.InvalidTransition(c.State, CaseState.Draft);
        }

        if (input.CaseType is { } newType && newType != c.CaseType)
        {
            await ChangeCaseTypeAsync(c, newType, cancellationToken);
        }

        ApplyScalars(c, input);
        var parcel = await parcels.GetParcelAsync(c.ParcelId, cancellationToken) ?? throw Errors.NotFound();
        var price = PriceAssessment.None;
        if (input.DeclaredPriceVnd is { } declared)
        {
            c.DeclaredPriceVnd = declared;
            c.DeclaredPricePerM2 = parcel.AreaM2 > 0 ? Math.Round(declared / parcel.AreaM2, 0, MidpointRounding.AwayFromZero) : null;
            price = await AssessPriceAsync(c, declared, cancellationToken);
        }
        else if (c.DeclaredPriceVnd is { } current && c.ReferencePriceVnd is { } reference)
        {
            price = PriceAssessment.From(current, reference, c.PriceDeviationPct, (await CaseSettings.LoadAsync(db, cancellationToken)).PriceUnderreportPct);
        }

        if (input.Parties is { } parties)
        {
            await ReplacePartiesAsync(c, parties, cancellationToken);
        }

        c.Version++;
        c.UpdatedAt = workflow.Now();
        await db.SaveAsync(cancellationToken);
        var flags = await system.RunAsync("transaction-risk-flags", sp => sp.GetRequiredService<RiskFlagEvaluator>().EvaluateAsync(c.Id, CancellationToken.None));
        return (c, price, flags);
    }

    /// <summary>POST /cases/{id}/precheck: tiền kiểm sơ bộ (is_preliminary = true).</summary>
    public async Task<JsonObject> PrecheckAsync(Guid id, CancellationToken cancellationToken)
    {
        var c = await store.ForCitizenWriteAsync(id, cancellationToken);
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var run = await article55.RunAsync(c, settings, cancellationToken);
        if (run.Parcel is null)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable);
        }

        await using var transaction = await Tx.BeginAsync(db, cancellationToken);
        var current = await article55.AppendPreliminaryAsync(c, run, cancellationToken);
        await db.SaveAsync(cancellationToken);
        await Tx.CommitAsync(transaction, cancellationToken);
        return Article55Service.Summary(current.Conditions, Article55Service.SupplementaryNodes(current.Supplementary, run.Outcome.Supplementary), run.CheckedAt);
    }

    /// <summary>
    /// POST /cases/{id}/submit. Chữ ký của công dân kiểm theo QT-C18a, QT-SIG1–QT-SIG5 (action_code case.submit,
    /// target_version null) sau mọi bước kiểm điều kiện và trước khi ghi; không hợp lệ 403, không kiểm được 502, hồ sơ
    /// giữ draft.
    /// </summary>
    public async Task<JsonObject> SubmitAsync(Guid id, SignedRequest? signature, CancellationToken cancellationToken)
    {
        var c = await store.ForCitizenWriteAsync(id, cancellationToken);
        if (!CaseStateMachine.CanTransition(c.CaseType, c.State, CaseState.Submitted))
        {
            throw Errors.InvalidTransition(c.State, CaseState.Submitted);
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var run = await article55.RunAsync(c, settings, cancellationToken);
        var parcel = run.Parcel ?? throw new GdddException(ErrorCodes.IntegrationUnavailable);
        EnsureTradable(parcel);
        var facts = run.Restrictions.Select(r => r.ToFact()).ToList();
        if (Article55.BlockedByMortgage(c.CaseType, facts))
        {
            throw new GdddException(ErrorCodes.RestrictionActive, "Thửa đất đang thế chấp, chưa chuyển nhượng hoặc tặng cho được.");
        }

        if (settings.BlockSubmitWhenArticle55Failed && run.Outcome.AnyFailed)
        {
            throw new GdddException(ErrorCodes.CaseArticle55Failed, details:
                [.. run.Outcome.Conditions.Where(x => x.Result == VerificationResult.Fail).Select(x => Errors.Detail("condition_code", "fail", EnumText.Of(x.Code)))]);
        }

        if (options.Value.BlockSubmitWhenSupplementaryFailed && run.Outcome.Supplementary.Any(s => s.Result == VerificationResult.Fail))
        {
            throw new GdddException(ErrorCodes.RestrictionActive);
        }

        await EnsureRequiredDocumentsAsync(c, cancellationToken);
        await CaseDetailCommands.EnsureTypeRequirementsAsync(db, c, parcel.AreaM2, cancellationToken);
        if (c.DeclaredPriceVnd is { } declared)
        {
            await AssessPriceAsync(c, (long)declared, cancellationToken);
        }

        // CẦN CHỐT: CC-189 — nộp hồ sơ có bắt buộc ký số không, gắn chứng thư với công dân thế nào. Theo đề xuất đang áp
        // của tài liệu: khối signature bắt buộc như đặc tả (thiếu thì AUTH_SIGNATURE_REQUIRED), kiểm qua VerifySignature với
        // citizen_id; document-service chưa kiểm chứng thư thuộc đúng công dân (evidence.signer_binding = not_checked_cc189).
        var signatureId = await signatures.VerifyAsync(signature, "case.submit", c.Id, cancellationToken);

        await using var transaction = await Tx.BeginAsync(db, cancellationToken);
        await article55.AppendPreliminaryAsync(c, run, cancellationToken);
        var history = await workflow.TransitionAsync(c, CaseState.Submitted, "submit", settings, new TransitionInput { SignatureId = signatureId }, cancellationToken);
        workflow.Enqueue("case.submitted", c.Id, history.OccurredAt, new JsonObject
        {
            ["case_id"] = c.Id.ToString("D"),
            ["case_code"] = c.CaseCode,
            ["submitted_at"] = VietnamTime.ToUtcRfc3339(c.SubmittedAt!.Value),
            ["current_step_due_at"] = c.CurrentStepDueAt is { } due ? VietnamTime.ToUtcRfc3339(due) : null,
            ["registry_branch_id"] = Json.Id(c.RegistryBranchId),
        });
        workflow.RecordDecision(c, history, "case.submit", "Công dân gửi hồ sơ", LedgerRecordType.CaseStepChange, settings, category: AuditCategory.DataEdit);
        await db.SaveAsync(cancellationToken);
        await Tx.CommitAsync(transaction, cancellationToken);
        await system.RunAsync("transaction-risk-flags", sp => sp.GetRequiredService<RiskFlagEvaluator>().EvaluateAsync(c.Id, CancellationToken.None));
        return SubmitResult(c, settings);
    }

    /// <summary>POST /cases/{id}/cancel: rút hồ sơ. CẦN CHỐT: CC-119 — trạng thái được rút lấy từ cấu hình.</summary>
    public async Task<TransactionCase> CancelAsync(Guid id, string? reasonText, CancellationToken cancellationToken)
    {
        var c = await store.ForCitizenWriteAsync(id, cancellationToken);
        var allowed = options.Value.WithdrawableStates.Contains(EnumText.Of(c.State), StringComparer.Ordinal);
        if (!allowed || !CaseStateMachine.CanTransition(c.CaseType, c.State, CaseState.Cancelled))
        {
            throw Errors.InvalidTransition(c.State, CaseState.Cancelled);
        }

        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var wasPublished = c.State == CaseState.Published;
        var history = await workflow.TransitionAsync(c, CaseState.Cancelled, "cancel", settings, new TransitionInput { ReasonText = reasonText }, cancellationToken);
        if (wasPublished)
        {
            await DelistAsync(c.Id, "withdrawn", history.OccurredAt, cancellationToken);
        }

        await db.SaveAsync(cancellationToken);
        return c;
    }

    /// <summary>POST /cases/{id}/supplements/{sup_id}/fulfil.</summary>
    public async Task<(SupplementRequest Request, TransactionCase Case)> FulfilAsync(Guid id, Guid supplementId, CancellationToken cancellationToken)
    {
        var c = await store.ForCitizenWriteAsync(id, cancellationToken);
        var request = await db.Supplements.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.Id == supplementId && s.CaseId == c.Id, cancellationToken)
            ?? throw Errors.NotFound();
        var now = workflow.Now();
        if (request.Status == SupplementStatus.Expired || (request.Status == SupplementStatus.Open && request.DueAt < now))
        {
            throw new GdddException(ErrorCodes.CaseSupplementExpired);
        }

        if (request.Status != SupplementStatus.Open || c.State != CaseState.AwaitingSupplement)
        {
            throw Errors.InvalidTransition(c.State, CaseState.Verifying);
        }

        var target = await PreviousStateAsync(c.Id, CaseState.AwaitingSupplement, CaseState.Verifying, cancellationToken);
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        await workflow.TransitionAsync(c, target, "fulfil_supplement", settings, new TransitionInput(), cancellationToken);
        request.Status = SupplementStatus.Fulfilled;
        request.FulfilledAt = now;
        request.SlaPauseSeconds = (long)(now - (request.SlaPauseStartedAt ?? request.RequestedAt)).TotalSeconds;
        request.Version++;
        await db.SaveAsync(cancellationToken);
        return (request, c);
    }

    /// <summary>Trạng thái trước khi vào <paramref name="state"/> lần gần nhất (CC-121, CC-122).</summary>
    public static async Task<CaseState> PreviousStateAsync(ITransactionDb db, Guid caseId, CaseState state, CaseState fallback, CancellationToken cancellationToken) =>
        await db.History.IgnoreQueryFilters().AsNoTracking()
            .Where(h => h.CaseId == caseId && h.ToState == state && h.FromState != state && h.FromState != null)
            .OrderByDescending(h => h.OccurredAt)
            .Select(h => h.FromState)
            .FirstOrDefaultAsync(cancellationToken) ?? fallback;

    private Task<CaseState> PreviousStateAsync(Guid caseId, CaseState state, CaseState fallback, CancellationToken cancellationToken) =>
        PreviousStateAsync(db, caseId, state, fallback, cancellationToken);

    private async Task DelistAsync(Guid caseId, string reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var listing = await db.Listings.IgnoreQueryFilters().FirstOrDefaultAsync(l => l.CaseId == caseId && l.DeletedAt == null, cancellationToken);
        if (listing is null || listing.Status == ListingStatus.Delisted)
        {
            return;
        }

        listing.Status = ListingStatus.Delisted;
        listing.DelistedAt = now;
        listing.DelistReason = reason;
        listing.Version++;
        workflow.Enqueue("listing.delisted", listing.Id, now, new JsonObject { ["listing_id"] = listing.Id.ToString("D"), ["delist_reason"] = reason });
    }

    /// <summary>
    /// QT-C4a (task T2.C10): thành phần mã hồ sơ lấy từ dữ liệu của thửa, kiểm trước khi mở giao dịch nên không tạo nháp, không
    /// cấp số thứ tự khi lỗi. Không sinh được mã thì 422 PARCEL_NOT_TRADABLE (không 500), ghi nhật ký kỹ thuật kèm
    /// admin_unit_code và map_sheet_no, không ghi audit_log.
    /// </summary>
    private async Task<(string ShortCode, string SheetGroup)> CaseCodePartsAsync(ParcelInfo parcel, CancellationToken cancellationToken)
    {
        var unit = await parcels.GetAdminUnitAsync(parcel.AdminUnitCode, cancellationToken);
        if (unit?.ShortCode is not { } shortCode || !CaseCode.IsUnitShortCode(shortCode))
        {
            LogCaseCodeUnavailable(logger, "case_code_unit_short_code_missing", parcel.AdminUnitCode, parcel.MapSheetNo);
            throw CaseCodeUnavailable("case_code_unit_short_code_missing");
        }

        // CẦN CHỐT: CC-190 — đánh mã cho số tờ có chữ, hậu tố hoặc lớn hơn 999; tới khi chốt thửa đó không mở được hồ sơ.
        if (!CaseCode.TryNormalizeSheetGroup(parcel.MapSheetNo, out var sheetGroup))
        {
            LogCaseCodeUnavailable(logger, "case_code_map_sheet_unsupported", parcel.AdminUnitCode, parcel.MapSheetNo);
            throw CaseCodeUnavailable("case_code_map_sheet_unsupported");
        }

        return (shortCode, sheetGroup);
    }

    private static GdddException CaseCodeUnavailable(string issue) =>
        new(ErrorCodes.ParcelNotTradable, details: [new ErrorDetail("parcel_code", issue)]);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Không sinh được mã hồ sơ ({Issue}): admin_unit_code {AdminUnitCode}, map_sheet_no {MapSheetNo} (QT-C4a)")]
    private static partial void LogCaseCodeUnavailable(ILogger logger, string issue, string adminUnitCode, string mapSheetNo);

    private static void EnsureTradable(ParcelInfo parcel)
    {
        if (parcel.TradeStatus is ParcelTradeStatus.Locked or ParcelTradeStatus.Restricted or ParcelTradeStatus.NotDigitized)
        {
            throw new GdddException(ErrorCodes.ParcelNotTradable, details: [Errors.Detail("trade_status", "not_tradable", EnumText.Of(parcel.TradeStatus))]);
        }
    }

    /// <summary>
    /// Đổi hình thức trên hồ sơ nháp: vai của người lập hồ sơ đổi theo (bên chuyển nhượng, bên tặng cho, bên thế chấp...).
    /// Đã khai bảng chi tiết của hình thức cũ thì từ chối: svc_transaction không xoá được bảng chi tiết, để lại dòng mồ côi
    /// sẽ sai lệch dữ liệu hồ sơ.
    /// </summary>
    private async Task ChangeCaseTypeAsync(TransactionCase c, CaseType newType, CancellationToken cancellationToken)
    {
        var hasDetail = c.CaseType switch
        {
            CaseType.Mortgage => await db.MortgageDetails.IgnoreQueryFilters().AnyAsync(d => d.CaseId == c.Id, cancellationToken),
            CaseType.Lease => await db.LeaseDetails.IgnoreQueryFilters().AnyAsync(d => d.CaseId == c.Id, cancellationToken),
            CaseType.Inheritance => await db.InheritanceDetails.IgnoreQueryFilters().AnyAsync(d => d.CaseId == c.Id, cancellationToken),
            _ => false,
        };
        if (hasDetail)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [Errors.Detail("case_type", "detail_declared_for_current_type", EnumText.Of(c.CaseType))]);
        }

        var creator = c.CreatedByCitizenId;
        var own = await db.Parties.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.CaseId == c.Id && p.CitizenId == creator, cancellationToken);
        if (own is not null && own.Role == SubjectRole(c.CaseType))
        {
            own.Role = SubjectRole(newType);
            own.SharePct = null;
            own.ShareAreaM2 = null;
            own.Version++;
        }
    }

    private static void ApplyScalars(TransactionCase c, PatchCaseInput input)
    {
        if (input.CaseType is { } type)
        {
            c.CaseType = type;
            if (type != CaseType.Transfer && input.PublishListing is null)
            {
                c.PublishListing = false;
            }
        }

        if (input.IsPartial is { } partial)
        {
            c.IsPartial = partial;
        }

        if (input.HasPartialArea)
        {
            c.PartialAreaM2 = input.PartialAreaM2;
        }

        if (input.HasPartialDescription)
        {
            c.PartialDescription = input.PartialDescription;
        }

        if (c.IsPartial && !CompatibilityMatrix.PartialAllowed(c.CaseType))
        {
            throw Errors.Validation("is_partial", "only_mortgage_or_lease");
        }

        if (input.PaymentMode is { } mode)
        {
            c.PaymentMode = mode;
        }

        if (input.PublishListing is { } publish)
        {
            c.PublishListing = publish;
        }

        if (c.PublishListing && c.CaseType != CaseType.Transfer)
        {
            throw Errors.Validation("publish_listing", "only_transfer");
        }

        c.AllowPricePublication = input.AllowPricePublication ?? c.AllowPricePublication;
        c.ShowPhoneOnListing = input.ShowPhoneOnListing ?? c.ShowPhoneOnListing;
    }

    private async Task<PriceAssessment> AssessPriceAsync(TransactionCase c, long declared, CancellationToken cancellationToken)
    {
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        try
        {
            var today = RiskFlagEvaluator.Today(workflow.Now());
            var reference = await prices.GetAsync(c.ParcelId, today, declared, cancellationToken);
            c.ReferencePriceVnd = reference.ReferencePriceVnd;
            c.ReferencePricePeriodId = reference.PeriodId;
            c.PriceDeviationPct = reference.PriceDeviationPct ?? PriceAssessment.Deviation(declared, reference.ReferencePriceVnd);
            return PriceAssessment.From(declared, reference.ReferencePriceVnd, c.PriceDeviationPct, settings.PriceUnderreportPct);
        }
        catch (GdddException ex) when (ex.Code == ErrorCodes.PriceReferenceUnavailable)
        {
            // QT-C7: không xác định được giá tham chiếu thì không đối chiếu, không gắn cờ.
            c.ReferencePriceVnd = null;
            c.ReferencePricePeriodId = null;
            c.PriceDeviationPct = null;
            return PriceAssessment.None;
        }
    }

    private async Task ReplacePartiesAsync(TransactionCase c, IReadOnlyList<PartyInput> parties, CancellationToken cancellationToken)
    {
        ValidateParties(c.CaseType, parties);
        var creator = c.CreatedByCitizenId;
        var creatorRow = await db.Parties.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.CaseId == c.Id && p.CitizenId == creator, cancellationToken);
        var old = await db.Parties.IgnoreQueryFilters().Where(p => p.CaseId == c.Id && p.CitizenId != creator).ToListAsync(cancellationToken);
        var now = workflow.Now();
        var added = new List<(int Index, CaseParty Row)>();
        for (var i = 0; i < parties.Count; i++)
        {
            var p = parties[i];
            var hash = p.PartyKind == PartyKind.Citizen ? hasher.Hash(p.NationalId!) : null;
            if (creatorRow is not null && hash is not null && p.Role == creatorRow.Role
                && creatorRow.NationalIdHash is { } own && own.AsSpan().SequenceEqual(hash))
            {
                // Người lập hồ sơ tự khai lại chính mình (ví dụ người thừa kế khai phần nhận của mình): cập nhật dòng của
                // mình thay vì thêm dòng trùng (QT-C9a giữ dòng người lập hồ sơ).
                creatorRow.SharePct = p.SharePct;
                creatorRow.ShareAreaM2 = p.ShareAreaM2;
                creatorRow.RelationToSubject = p.RelationToSubject;
                creatorRow.Version++;
                continue;
            }

            // Dòng đã gắn công dân (QT-C19) mà vẫn được khai lại cùng vai, cùng số định danh: giữ phần gắn, không bắt
            // công dân đó đăng nhập lại.
            var prior = hash is null ? null : old.FirstOrDefault(o => o.Role == p.Role && o.CitizenId is not null
                && o.NationalIdHash is { } h && h.AsSpan().SequenceEqual(hash) && added.TrueForAll(a => a.Row.CitizenId != o.CitizenId));
            added.Add((i, new CaseParty
            {
                Id = Guid.CreateVersion7(),
                CaseId = c.Id,
                Role = p.Role,
                PartyKind = p.PartyKind,
                // CẦN CHỐT: T2.6-PARTY-NAME — họ tên tra từ Cơ sở dữ liệu quốc gia về dân cư qua vneid-connector; chưa có
                // RPC nên ghi nhãn chờ xác minh, không lưu số định danh rõ (national_id_enc chờ khoá KMS, CC-123).
                FullName = prior?.FullName ?? (p.PartyKind == PartyKind.Citizen ? PendingName : "Chờ xác minh tổ chức"),
                NationalIdHash = hash,
                NationalIdMasked = p.PartyKind == PartyKind.Citizen ? MaskNationalId(p.NationalId!) : null,
                CitizenId = prior?.CitizenId,
                CitizenLinkedAt = prior?.CitizenLinkedAt,
                CitizenLinkMethod = prior?.CitizenLinkMethod,
                SharePct = p.SharePct,
                ShareAreaM2 = p.ShareAreaM2,
                RelationToSubject = p.RelationToSubject,
                OwnerMatchStatus = "pending",
                CreatedAt = now,
            }));
        }

        EnsureNoUnlinkedDuplicates(added);
        await RepointDetailsAsync(c, [.. added.Select(a => a.Row)], cancellationToken);
        db.Parties.RemoveRange(old);
        db.Parties.AddRange(added.Select(a => a.Row));
    }

    private static void ValidateParties(CaseType caseType, IReadOnlyList<PartyInput> parties)
    {
        var allowedRoles = AllowedRoles(caseType);
        var issues = new List<ErrorDetail>();
        for (var i = 0; i < parties.Count; i++)
        {
            var p = parties[i];
            if (!allowedRoles.Contains(p.Role))
            {
                issues.Add(Errors.Detail($"parties[{i}].role", "not_allowed_for_case_type", EnumText.Of(p.Role)));
            }

            if (p.SharePct is not null && p.ShareAreaM2 is not null)
            {
                issues.Add(Errors.Detail($"parties[{i}].share_pct", "exclusive_with_share_area_m2"));
            }

            if (p.SharePct is { } pct && (pct <= 0 || pct > HeirShares.FullPercentage))
            {
                issues.Add(Errors.Detail($"parties[{i}].share_pct", "out_of_range"));
            }

            if (p.ShareAreaM2 is { } area && area <= 0)
            {
                issues.Add(Errors.Detail($"parties[{i}].share_area_m2", "out_of_range"));
            }

            if (p.PartyKind == PartyKind.Citizen && string.IsNullOrWhiteSpace(p.NationalId))
            {
                issues.Add(Errors.Detail($"parties[{i}].national_id", "required"));
            }

            if (p.PartyKind == PartyKind.Organization && string.IsNullOrWhiteSpace(p.TaxCode))
            {
                issues.Add(Errors.Detail($"parties[{i}].tax_code", "required"));
            }
        }

        // QT-C9c: share_pct và share_area_m2 loại trừ nhau trên cùng một hồ sơ, không chỉ trên một dòng.
        if (parties.Any(p => p.SharePct is not null) && parties.Any(p => p.ShareAreaM2 is not null))
        {
            issues.Add(Errors.Detail("parties", "share_pct_and_share_area_m2_mixed"));
        }

        if (issues.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: issues);
        }
    }

    /// <summary>
    /// uq_case_party (db/transaction V001) coi mọi dòng chưa gắn công dân cùng vai trong một hồ sơ là trùng (citizen_id rỗng
    /// gộp về một giá trị), nên hai người nhận thừa kế (hoặc hai bên cùng vai) chưa đăng nhập sàn không ghi được cùng lúc.
    /// Báo VALIDATION_FAILED rõ ràng thay vì để CSDL trả 409. CẦN CHỐT: T3.4-PARTY-UNIQUE — chỉ mục duy nhất phải xét
    /// national_id_hash khi citizen_id rỗng (ghi ở "Cần sửa hợp đồng" của báo cáo T3.4).
    /// </summary>
    private static void EnsureNoUnlinkedDuplicates(List<(int Index, CaseParty Row)> added)
    {
        var issues = added.Where(a => a.Row.CitizenId is null)
            .GroupBy(a => a.Row.Role)
            .Where(g => g.Count() > 1)
            .SelectMany(g => g.Skip(1))
            .Select(a => Errors.Detail($"parties[{a.Index}].role", "unlinked_party_role_duplicate", EnumText.Of(a.Row.Role)))
            .ToList();
        if (issues.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: issues);
        }
    }

    /// <summary>
    /// Bảng chi tiết trỏ tới dòng bên tham gia (bên nhận thế chấp, bên thuê, người để lại di sản). Thay danh sách bên thì trỏ
    /// sang dòng mới cùng vai; không còn dòng nào cùng vai thì từ chối (bảng chi tiết không xoá được, svc_transaction không có
    /// quyền DELETE).
    /// </summary>
    private async Task RepointDetailsAsync(TransactionCase c, List<CaseParty> added, CancellationToken cancellationToken)
    {
        Guid Target(CasePartyRole role) => added.FirstOrDefault(a => a.Role == role)?.Id
            ?? throw new GdddException(ErrorCodes.ValidationFailed, details: [Errors.Detail("parties", "role_required_by_detail", EnumText.Of(role))]);

        switch (c.CaseType)
        {
            case CaseType.Mortgage when await db.MortgageDetails.IgnoreQueryFilters().FirstOrDefaultAsync(d => d.CaseId == c.Id, cancellationToken) is { } m:
                m.MortgageePartyId = Target(CasePartyRole.Mortgagee);
                m.Version++;
                break;
            case CaseType.Lease when await db.LeaseDetails.IgnoreQueryFilters().FirstOrDefaultAsync(d => d.CaseId == c.Id, cancellationToken) is { } l:
                l.LesseePartyId = Target(CasePartyRole.Lessee);
                l.Version++;
                break;
            case CaseType.Inheritance when await db.InheritanceDetails.IgnoreQueryFilters().FirstOrDefaultAsync(d => d.CaseId == c.Id, cancellationToken) is { } h:
                h.DecedentPartyId = Target(CasePartyRole.Decedent);
                h.Version++;
                break;
            default:
                break;
        }
    }

    private async Task EnsureRequiredDocumentsAsync(TransactionCase c, CancellationToken cancellationToken)
    {
        var types = await documents.ListDocumentTypesAsync(c.CaseType, cancellationToken);
        var present = (await documents.ListCaseDocumentsAsync(c.Id, cancellationToken)).Select(d => d.DocumentTypeCode).ToHashSet(StringComparer.Ordinal);
        var missing = types.Where(t => t.IsRequired && !present.Contains(t.Code)).Select(t => t.Code).ToList();
        if (missing.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [.. missing.Select(m => Errors.Detail("documents", "missing", m))]);
        }
    }

    private static JsonObject SubmitResult(TransactionCase c, CaseSettings settings)
    {
        var steps = new List<JsonNode> { Step(2, settings.ReceiveDays), Step(3, settings.VerifyDays) };
        if (c.PublishListing)
        {
            steps.Add(Step(4, settings.PublishDays));
        }

        steps.Add(Step(7, settings.RegisterDays));
        var timeline = new JsonArray([.. steps]);
        return new JsonObject
        {
            ["id"] = c.Id.ToString("D"),
            ["case_code"] = c.CaseCode,
            ["state"] = EnumText.Of(c.State),
            ["step_no"] = (int)c.StepNo,
            ["submitted_at"] = Json.Time(c.SubmittedAt),
            ["current_step_due_at"] = Json.Time(c.CurrentStepDueAt),
            ["expected_timeline"] = timeline,
            ["version"] = c.Version,
        };

        static JsonObject Step(int no, int days) => new() { ["step_no"] = no, ["name"] = CaseStateMachine.StepLabel(no), ["working_days"] = days };
    }

    /// <summary>Vai của người lập hồ sơ theo hình thức.</summary>
    public static CasePartyRole SubjectRole(CaseType type) => type switch
    {
        CaseType.Transfer => CasePartyRole.Transferor,
        CaseType.Gift => CasePartyRole.Donor,
        CaseType.Mortgage => CasePartyRole.Mortgagor,
        CaseType.Lease => CasePartyRole.Lessor,
        _ => CasePartyRole.Heir,
    };

    /// <summary>Vai hợp lệ theo hình thức (docs/04, bảng vai của PATCH /cases/{id}).</summary>
    public static IReadOnlySet<CasePartyRole> AllowedRoles(CaseType type)
    {
        var extra = new[] { CasePartyRole.CoOwner, CasePartyRole.Delegate, CasePartyRole.NotaryOffice };
        CasePartyRole[] pair = type switch
        {
            CaseType.Transfer => [CasePartyRole.Transferor, CasePartyRole.Transferee],
            CaseType.Gift => [CasePartyRole.Donor, CasePartyRole.Donee],
            CaseType.Inheritance => [CasePartyRole.Decedent, CasePartyRole.Heir],
            CaseType.Mortgage => [CasePartyRole.Mortgagor, CasePartyRole.Mortgagee],
            _ => [CasePartyRole.Lessor, CasePartyRole.Lessee],
        };
        return pair.Concat(extra).ToHashSet();
    }

    /// <summary>Che số định danh: 4 số đầu, xxxxx, 3 số cuối.</summary>
    public static string MaskNationalId(string nationalId)
    {
        ArgumentNullException.ThrowIfNull(nationalId);
        var v = nationalId.Trim();
        return v.Length <= 7 ? new string('x', v.Length) : v[..4] + "xxxxx" + v[^3..];
    }
}

/// <summary>Kết quả đối chiếu giá khai với giá tham chiếu (CasePriceAssessment, QT-C6).</summary>
public sealed record PriceAssessment(long? ReferencePriceVnd, decimal? DeviationPct, string? Assessment, string? Message)
{
    /// <summary>Chưa đối chiếu được.</summary>
    public static PriceAssessment None { get; } = new(null, null, null, null);

    /// <summary>(khai - tham chiếu) / tham chiếu x 100, hai chữ số thập phân.</summary>
    public static decimal Deviation(long declared, long reference) =>
        reference == 0 ? 0m : Math.Round((declared - reference) * 100m / reference, 2, MidpointRounding.AwayFromZero);

    /// <summary>Phân loại theo ngưỡng price_underreport_pct.</summary>
    public static PriceAssessment From(decimal declared, decimal reference, decimal? deviation, decimal underreportPct)
    {
        var d = deviation ?? Deviation((long)declared, (long)reference);
        var pct = RiskFlagEvaluator.Percent(d);
        var (assessment, message) = d < -underreportPct
            ? ("below_table", $"Giá khai thấp hơn giá tham chiếu nhà nước {pct}%. Giá khai thấp hơn bảng giá có thể bị cơ quan thuế ấn định lại.")
            : d > underreportPct
                ? ("above_table", $"Giá khai cao hơn giá tham chiếu nhà nước {pct}%. Giá khai thấp hơn bảng giá có thể bị cơ quan thuế ấn định lại.")
                : ("near_table", $"Giá khai gần giá tham chiếu nhà nước (lệch {pct}%).");
        return new PriceAssessment((long)reference, d, assessment, message);
    }
}
