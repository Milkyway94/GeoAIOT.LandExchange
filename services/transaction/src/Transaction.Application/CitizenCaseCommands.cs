using Gddd.DataMasking;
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
public sealed record CreateCaseInput(string ParcelCode, CaseType CaseType, bool IsPartial, decimal? PartialAreaM2, string? PartialDescription, Guid? ActingViaDelegationId)
{
    /// <summary>Số định danh người để lại di sản (QT-C2a); chỉ với inheritance. Chỉ băm, không lưu số rõ.</summary>
    public string? DecedentNationalId { get; init; }
}

/// <summary>
/// Một bên tham gia trong PATCH /cases/{id} (QT-C9f). Có <see cref="Id"/> thì sửa dòng đã lưu, chỉ các trường có trong
/// <see cref="Present"/>; không có thì thêm dòng mới.
/// </summary>
public sealed record PartyInput(CasePartyRole Role, PartyKind PartyKind, string? NationalId, string? TaxCode, decimal? SharePct, decimal? ShareAreaM2, string? RelationToSubject)
{
    /// <summary>case_party.id của dòng đã lưu.</summary>
    public Guid? Id { get; init; }

    /// <summary>Tên tổ chức (bắt buộc với dòng mới party_kind = organization).</summary>
    public string? FullName { get; init; }

    /// <summary>Người đại diện theo pháp luật (tổ chức).</summary>
    public string? RepresentativeName { get; init; }

    /// <summary>Địa chỉ trụ sở (tổ chức).</summary>
    public string? HeadOfficeAddress { get; init; }

    /// <summary>Đang ở nước ngoài, công dân khai.</summary>
    public bool? ResidesAbroad { get; init; }

    /// <summary>Tên các trường client đã gửi (kể cả null); null là coi như gửi đủ mọi trường.</summary>
    public IReadOnlySet<string>? Present { get; init; }

    /// <summary>Client có gửi trường <paramref name="name"/> không.</summary>
    public bool Has(string name) => Present is null || Present.Contains(name);
}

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
    IDelegationDirectory delegations,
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
        DelegationDetails? delegation = null;
        if (input.ActingViaDelegationId is { } actingDelegationId)
        {
            delegation = await delegations.GetAsync(actingDelegationId, cancellationToken).ConfigureAwait(false)
                ?? throw new GdddException(ErrorCodes.PermissionDenied);
            if (delegation.AgentCitizenId != citizenId || delegation.Id != actingDelegationId)
            {
                throw new GdddException(ErrorCodes.PermissionDenied);
            }
        }

        if (input.IsPartial && !CompatibilityMatrix.PartialAllowed(input.CaseType))
        {
            throw Errors.Validation("is_partial", "only_mortgage_or_lease");
        }

        var isInheritance = input.CaseType == CaseType.Inheritance;
        if (isInheritance != input.DecedentNationalId is not null)
        {
            // QT-C2a: bắt buộc với thừa kế, gửi kèm hình thức khác thì 400.
            throw Errors.Validation("decedent_national_id", isInheritance ? "required" : "only_inheritance");
        }

        if (input.DecedentNationalId is { } decedentId && !IsNationalId(decedentId))
        {
            throw Errors.Validation("decedent_national_id", "invalid");
        }

        var parcel = await parcels.GetParcelByCodeAsync(input.ParcelCode, cancellationToken) ?? throw Errors.NotFound();
        OwnerInfo owner;
        if (delegation is not null)
        {
            var check = await delegations.CheckAsync(delegation.PrincipalCitizenId, citizenId, "submit_case", parcel.Id, cancellationToken)
                .ConfigureAwait(false);
            if (!check.Allowed || check.DelegationId != delegation.Id)
            {
                throw new GdddException(ErrorCodes.PermissionDenied);
            }
        }

        if (isInheritance)
        {
            // QT-C2a (T3.C3): thân (400, đã kiểm ở trên) → đối chiếu người để lại di sản (403 không details) → QT-C1 và ma trận
            // tương thích (422). Người không khớp không đọc được tình trạng thửa và hồ sơ đang mở.
            var owners = await parcels.ListOwnersAsync(parcel.Id, cancellationToken);
            owner = MatchDecedent(owners, hasher.Hash(input.DecedentNationalId!));
            EnsureTradable(parcel);
            await EnsureCompatibleAsync(parcel.Id, citizenId, input.CaseType, cancellationToken);
            EnsureCreatorVneidData();
        }
        else
        {
            EnsureTradable(parcel);
            var owners = await parcels.ListOwnersAsync(parcel.Id, cancellationToken);
            var principalId = delegation?.PrincipalCitizenId ?? citizenId;
            owner = owners.FirstOrDefault(o => o.IsCurrent && o.CitizenId == principalId) ?? throw new GdddException(ErrorCodes.PermissionDenied);
        }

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
            CreatedViaDelegationId = input.ActingViaDelegationId,
            CurrentCertificateId = CurrentCertificate(parcel),
            CreatedAt = now,
            UpdatedAt = now,
        };

        await using var transaction = await db.Context.Database.BeginTransactionAsync(cancellationToken);
        var sequence = await db.NextCaseSequenceAsync(parcel.AdminUnitCode, sheetGroup, cancellationToken);
        c.CaseCode = CaseCode.Format(settings.CaseCodePrefix, shortCode, sheetGroup, sequence);
        db.Cases.Add(c);
        if (isInheritance)
        {
            AddInheritanceParties(c, owner, delegation, citizenId, now);
        }
        else
        {
            db.Parties.Add(new CaseParty
            {
                Id = Guid.CreateVersion7(),
                CaseId = c.Id,
                Role = SubjectRole(input.CaseType),
                PartyKind = PartyKind.Citizen,
                CitizenId = delegation?.PrincipalCitizenId ?? citizenId,
                DelegationId = delegation?.Id,
                // docs/04 QT-C19: người lập hồ sơ tự là một bên (CẦN CHỐT: CC-204); có uỷ quyền thì bên chủ sử dụng là
                // người uỷ quyền (principal) và agent ghi ở created_by_citizen_id/created_via_delegation_id.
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
        }

        if (AmbiguousCertificateNote(parcel) is { } certificateNote)
        {
            // V3 G-17 (task T3.14): current_certificate_id null theo QT-F15a; ghi chú nội bộ để cán bộ biết bước hoàn tất không
            // kiểm được same_as_current và tự đối chiếu Giấy chứng nhận với iLIS. Công dân không thấy.
            await workflow.AddHistoryAsync(c, "note", certificateNote, true, false, cancellationToken);
        }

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

    /// <summary>
    /// QT-F15a (T3.C3, shared V005): Giấy chứng nhận hiện có lúc lập hồ sơ là giấy status issued duy nhất của thửa; không có
    /// hoặc có từ hai giấy issued thì null (bỏ kiểm same_as_current khi hoàn tất).
    /// </summary>
    public static Guid? CurrentCertificate(ParcelInfo parcel)
    {
        ArgumentNullException.ThrowIfNull(parcel);
        var issued = parcel.Certificates.Where(x => x.Status == "issued").Take(2).ToList();
        return issued.Count == 1 ? issued[0].Id : null;
    }

    /// <summary>
    /// Ghi chú nội bộ khi thửa có từ hai Giấy chứng nhận issued lúc lập hồ sơ (V3 G-17, task T3.14): không chọn được giấy hiện
    /// có nên current_certificate_id null (QT-F15a, không đoán), và bước hoàn tất bỏ kiểm same_as_current. Không có hoặc chỉ một
    /// giấy issued thì null (không ghi gì).
    /// </summary>
    public static string? AmbiguousCertificateNote(ParcelInfo parcel)
    {
        ArgumentNullException.ThrowIfNull(parcel);
        var issued = parcel.Certificates.Where(x => x.Status == "issued").OrderBy(x => x.CertificateNo, StringComparer.Ordinal).ToList();
        if (issued.Count < 2)
        {
            return null;
        }

        return $"Thửa đất có {issued.Count} Giấy chứng nhận đang ở trạng thái đã cấp ({string.Join(", ", issued.Select(x => x.CertificateNo))}) "
            + "nên không xác định được Giấy chứng nhận hiện có lúc lập hồ sơ. Khi hoàn tất đăng ký, hệ thống không kiểm được Giấy chứng nhận mới "
            + "có trùng giấy cũ hay không; cán bộ đối chiếu với iLIS.";
    }

    /// <summary>
    /// QT-C2a (T3.C3): ma trận tương thích kiểm khi tạo hồ sơ thừa kế, sau bước đối chiếu người để lại di sản. Đọc mọi hồ sơ
    /// mở trên thửa trong phạm vi tiến trình hệ thống; mã hồ sơ chặn chỉ trả khi người gọi lập hồ sơ đó hoặc là một bên
    /// (QT-ATC3). Trigger CSDL vẫn là phán quyết cuối khi gửi hồ sơ.
    /// </summary>
    private async Task EnsureCompatibleAsync(Guid parcelId, Guid citizenId, CaseType caseType, CancellationToken cancellationToken)
    {
        var view = await system.RunAsync("transaction-case-compatibility",
            sp => sp.GetRequiredService<CatalogQueries>().AllowedCaseTypesAsync(parcelId, null, CancellationToken.None));
        var entry = view["allowed"]!.AsArray().OfType<JsonObject>()
            .Single(a => a["case_type"]!.GetValue<string>() == EnumText.Of(caseType));
        if (entry["allowed"]!.GetValue<bool>())
        {
            return;
        }

        var reason = entry["reason"]?.GetValue<string>() ?? string.Empty;
        var blocking = entry["blocking_case_code"]?.GetValue<string>();
        var visible = blocking is not null
            && await store.CitizenVisible(citizenId).AnyAsync(c => c.CaseCode == blocking, cancellationToken);
        // Lý do dựng theo đúng mẫu câu của trigger check_case_type_compatibility; mã hồ sơ chỉ có khi người gọi được xem.
        var text = visible
            ? $"Thua dat dang co ho so {blocking}, khong mo duoc ho so hinh thuc {EnumText.Of(caseType)}: {reason}"
            : $"Thua dat dang co ho so khong tuong thich, khong mo duoc ho so hinh thuc {EnumText.Of(caseType)}: {reason}";
        throw new GdddException(ErrorCodes.CaseTypeIncompatible, reason: text,
            details: [Errors.Detail("case_type", "incompatible", visible ? blocking : null)]);
    }

    /// <summary>
    /// QT-C2a: băm số định danh người để lại di sản phải khớp đúng một chủ sử dụng đang đứng tên. Không khớp (hoặc khớp nhiều)
    /// trả 403 không kèm details, như người không có quyền, để không dò được ai đứng tên thửa nào.
    /// </summary>
    public static OwnerInfo MatchDecedent(IReadOnlyList<OwnerInfo> owners, byte[] decedentHash)
    {
        ArgumentNullException.ThrowIfNull(owners);
        ArgumentNullException.ThrowIfNull(decedentHash);
        var matches = owners.Where(o => o.IsCurrent && o.NationalIdHash is { } h && h.AsSpan().SequenceEqual(decedentHash)).ToList();
        return matches.Count == 1 ? matches[0] : throw new GdddException(ErrorCodes.PermissionDenied);
    }

    /// <summary>
    /// QT-C2a: dòng decedent từ dữ liệu chủ sử dụng (citizen_id rỗng) và dòng heir của người lập hồ sơ (citizen_link_method =
    /// creator). Họ tên, băm và số che của người lập hồ sơ lấy từ identity-service (ResolveCitizenBySubject trường 4, 5, 6;
    /// dữ liệu VNeID đã lưu, ràng buộc 8), không ghi nhãn chờ xác minh. identity-service không trả đủ thì 502
    /// INTEGRATION_UNAVAILABLE, không tạo nháp (không đoán họ tên).
    /// </summary>
    private void AddInheritanceParties(TransactionCase c, OwnerInfo decedent, DelegationDetails? delegation, Guid citizenId, DateTimeOffset now)
    {
        db.Parties.Add(new CaseParty
        {
            Id = Guid.CreateVersion7(),
            CaseId = c.Id,
            Role = CasePartyRole.Decedent,
            PartyKind = PartyKind.Citizen,
            FullName = decedent.FullName,
            NationalIdHash = decedent.NationalIdHash,
            NationalIdMasked = decedent.NationalIdMasked,
            OwnerMatchStatus = "matched",
            CreatedAt = now,
        });
        db.Parties.Add(new CaseParty
        {
            Id = Guid.CreateVersion7(),
            CaseId = c.Id,
            Role = CasePartyRole.Heir,
            PartyKind = PartyKind.Citizen,
            CitizenId = delegation?.PrincipalCitizenId ?? citizenId,
            DelegationId = delegation?.Id,
            CitizenLinkedAt = now,
            CitizenLinkMethod = PartyLinker.CreatorMethod,
            FullName = delegation?.PrincipalFullName ?? actor.CitizenFullName!,
            NationalIdHash = delegation?.PrincipalNationalIdHash ?? actor.NationalIdHash,
            NationalIdMasked = delegation?.PrincipalNationalIdMasked ?? actor.CitizenNationalIdMasked,
            VneidVerified = true,
            VneidVerifiedAt = now,
            OwnerMatchStatus = "pending",
            // Tạo sau dòng decedent để thứ tự hiển thị ổn định.
            CreatedAt = now.AddTicks(10),
        });
    }

    // Kiểm trước khi mở giao dịch CSDL để không cấp số thứ tự mã hồ sơ khi lỗi.
    private void EnsureCreatorVneidData()
    {
        if (actor.CitizenFullName is null || actor.NationalIdHash is null || actor.CitizenNationalIdMasked is null)
        {
            LogCreatorVneidDataMissing(logger);
            throw new GdddException(ErrorCodes.IntegrationUnavailable);
        }
    }

    /// <summary>Số định danh cá nhân 12 chữ số.</summary>
    public static bool IsNationalId(string? value) => value is { Length: 12 } v && v.All(char.IsAsciiDigit);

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

    /// <summary>
    /// Trạng thái hồ sơ nhận tiền kiểm của công dân (V4 L5). docs/04 mô tả precheck là "tiền kiểm sơ bộ … cán bộ
    /// xác thực lại chính thức ở bước 3" và docs/07 chỉ gọi precheck trong các bước lập hồ sơ, nhưng không liệt kê
    /// trạng thái; giữ ở trạng thái công dân còn chỉnh hồ sơ: draft và awaiting_supplement.
    /// CẦN CHỐT: T4.26-PRECHECK-STATES
    /// </summary>
    internal static readonly IReadOnlySet<CaseState> PrecheckStates = new HashSet<CaseState> { CaseState.Draft, CaseState.AwaitingSupplement };

    /// <summary>
    /// POST /cases/{id}/precheck: tiền kiểm sơ bộ (is_preliminary = true). Chỉ nhận ở <see cref="PrecheckStates"/>;
    /// trạng thái khác (đã tiếp nhận, đã có kết luận chính thức, đã công bố…) trả 422 CASE_INVALID_TRANSITION.
    /// </summary>
    public async Task<JsonObject> PrecheckAsync(Guid id, CancellationToken cancellationToken)
    {
        var c = await store.ForCitizenWriteAsync(id, cancellationToken);
        if (!PrecheckStates.Contains(c.State))
        {
            throw Errors.ActionNotAllowedInState(c.State);
        }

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
            .OrderByDescending(h => h.Seq)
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
        Message = "identity-service không trả họ tên hoặc số định danh của người lập hồ sơ thừa kế (ResolveCitizenBySubject trường 4, 5, 6; QT-C2a)")]
    private static partial void LogCreatorVneidDataMissing(ILogger logger);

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
        if (c.CaseType == CaseType.Inheritance || newType == CaseType.Inheritance)
        {
            // QT-C2a: người lập hồ sơ thừa kế là người thừa kế (đối chiếu người để lại di sản khi tạo), hình thức khác là chủ
            // sử dụng; không đổi qua lại bằng PATCH, phải tạo hồ sơ mới.
            throw Errors.Validation("case_type", "inheritance_fixed_at_creation");
        }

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

    /// <summary>
    /// QT-C9f: danh sách bên theo id. Có id: giữ dòng, sửa trường gửi kèm (role, số định danh không đổi). Không id: thêm dòng
    /// mới; nếu cùng vai, cùng băm số định danh với một dòng đã lưu thì coi là dòng đó (giữ phần gắn công dân). Dòng đã lưu
    /// vắng mặt thì xoá, trừ dòng người lập hồ sơ, dòng decedent của thừa kế và dòng *-detail đang trỏ tới (vắng thì 400
    /// party_referenced). Trùng người cùng vai do chỉ mục uq_case_party_* của CSDL chặn (409, transaction V009).
    /// </summary>
    private async Task ReplacePartiesAsync(TransactionCase c, IReadOnlyList<PartyInput> parties, CancellationToken cancellationToken)
    {
        ValidateParties(c.CaseType, parties);
        var existing = await db.Parties.IgnoreQueryFilters().Where(p => p.CaseId == c.Id).OrderBy(p => p.CreatedAt).ToListAsync(cancellationToken);
        var referenced = await ReferencedPartyIdsAsync(c, cancellationToken);
        var kept = new HashSet<Guid>();
        var issues = new List<ErrorDetail>();
        var now = workflow.Now();
        var added = new List<CaseParty>();
        for (var i = 0; i < parties.Count; i++)
        {
            var p = parties[i];
            var hash = p.Id is null && p.PartyKind == PartyKind.Citizen ? hasher.Hash(p.NationalId!) : null;
            var row = p.Id is { } id
                ? existing.FirstOrDefault(e => e.Id == id)
                : existing.FirstOrDefault(e => !kept.Contains(e.Id) && e.Role == p.Role && hash is not null && e.NationalIdHash is { } h && h.AsSpan().SequenceEqual(hash));
            if (p.Id is not null && row is null)
            {
                issues.Add(Errors.Detail($"parties[{i}].id", "not_found"));
                continue;
            }

            if (row is not null)
            {
                if (!kept.Add(row.Id))
                {
                    issues.Add(Errors.Detail($"parties[{i}].id", "duplicate"));
                    continue;
                }

                if (c.CaseType == CaseType.Inheritance && row.Role == CasePartyRole.Decedent && SentBeyond(p, KeyFields))
                {
                    // QT-C2a (T3.C3): dòng decedent do hệ thống quản lý, không sửa trường nào ngoài id, role, party_kind.
                    issues.Add(Errors.Detail($"parties[{i}]", "decedent_managed_by_system"));
                    continue;
                }

                if (row.Role != p.Role || row.PartyKind != p.PartyKind)
                {
                    issues.Add(Errors.Detail($"parties[{i}].role", "immutable"));
                    continue;
                }

                if (ImmutableField(c, row, p) is { } field)
                {
                    // QT-C2a, QT-C9f (T3.C3): dòng heir của người lập hồ sơ thừa kế chỉ sửa phần nhận, quan hệ, resides_abroad;
                    // trường của tổ chức không sửa được trên dòng cá nhân.
                    issues.Add(Errors.Detail($"parties[{i}].{field}", "immutable"));
                    continue;
                }

                if (p.Id is not null && p.NationalId is { } nid && (row.NationalIdHash is not { } own || !own.AsSpan().SequenceEqual(hasher.Hash(nid))))
                {
                    issues.Add(Errors.Detail($"parties[{i}].national_id", "immutable"));
                    continue;
                }

                ApplyPartyFields(row, p);
                row.Version++;
                continue;
            }

            if (c.CaseType == CaseType.Inheritance && p.Role == CasePartyRole.Decedent)
            {
                // QT-C2a: dòng decedent do hệ thống tạo từ chủ sử dụng, công dân không khai thêm.
                issues.Add(Errors.Detail($"parties[{i}].role", "decedent_managed_by_system"));
                continue;
            }

            var created = new CaseParty
            {
                Id = Guid.CreateVersion7(),
                CaseId = c.Id,
                Role = p.Role,
                PartyKind = p.PartyKind,
                // CẦN CHỐT: T2.6-PARTY-NAME — họ tên cá nhân tra từ Cơ sở dữ liệu quốc gia về dân cư qua vneid-connector; chưa
                // có RPC nên ghi nhãn chờ xác minh, không lưu số định danh rõ (national_id_enc chờ khoá KMS, CC-123).
                FullName = p.PartyKind == PartyKind.Citizen ? PendingName : p.FullName!.Trim(),
                NationalIdHash = hash,
                NationalIdMasked = p.PartyKind == PartyKind.Citizen ? Masking.NationalId(p.NationalId!) : null,
                OwnerMatchStatus = "pending",
                CreatedAt = now.AddTicks(10 * (i + 1)),
            };
            ApplyPartyFields(created, p);
            added.Add(created);
        }

        var removed = existing.Where(e => !kept.Contains(e.Id) && !IsProtected(c, e)).ToList();
        issues.AddRange(removed.Where(e => referenced.Contains(e.Id)).Select(e => Errors.Detail("parties", "party_referenced", e.Id.ToString("D"))));
        if (issues.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: issues);
        }

        db.Parties.RemoveRange(removed);
        db.Parties.AddRange(added);
    }

    // Khoá nhận diện dòng: luôn được gửi kèm id.
    private static readonly string[] KeyFields = ["id", "role", "party_kind"];

    // Trường sửa được trên dòng heir của người lập hồ sơ thừa kế (QT-C2a, T3.C3).
    private static readonly string[] CreatorHeirEditable = [.. KeyFields, "share_pct", "share_area_m2", "relation_to_subject", "resides_abroad"];

    // Trường chỉ dòng tổ chức mới có (chk_party_org_fields).
    private static readonly string[] OrganizationFields = ["tax_code", "representative_name", "head_office_address"];

    // Client gửi kèm trường nào ngoài danh sách cho phép (Present null là coi như gửi đủ mọi trường).
    private static bool SentBeyond(PartyInput p, string[] allowed) =>
        p.Present is null || p.Present.Any(k => !allowed.Contains(k, StringComparer.Ordinal));

    /// <summary>
    /// Trường không sửa được trên dòng đã lưu (QT-C2a, QT-C9f, T3.C3): dòng heir của người lập hồ sơ thừa kế chỉ sửa
    /// share_pct, share_area_m2, relation_to_subject, resides_abroad; dòng cá nhân không nhận trường của tổ chức. Trả tên
    /// trường đầu tiên vi phạm, null nếu không có.
    /// </summary>
    public static string? ImmutableField(TransactionCase c, CaseParty row, PartyInput p)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(p);
        var creatorHeir = c.CaseType == CaseType.Inheritance && row.Role == CasePartyRole.Heir
            && row.CitizenLinkMethod == PartyLinker.CreatorMethod && row.CitizenId == c.CreatedByCitizenId;
        if (creatorHeir && SentBeyond(p, CreatorHeirEditable))
        {
            return p.Present?.Where(k => !CreatorHeirEditable.Contains(k, StringComparer.Ordinal)).Order(StringComparer.Ordinal).First() ?? "full_name";
        }

        return row.PartyKind != PartyKind.Organization ? OrganizationFields.FirstOrDefault(p.Has) : null;
    }

    // Dòng không bị xoá khi vắng trong mảng: dòng người lập hồ sơ và dòng decedent của thừa kế (QT-C9f, QT-C2a).
    private static bool IsProtected(TransactionCase c, CaseParty row) =>
        (row.CitizenLinkMethod == PartyLinker.CreatorMethod && row.CitizenId == c.CreatedByCitizenId)
        || (c.CaseType == CaseType.Inheritance && row.Role == CasePartyRole.Decedent);

    private static void ApplyPartyFields(CaseParty row, PartyInput p)
    {
        if (p.Has("share_pct"))
        {
            row.SharePct = p.SharePct;
        }

        if (p.Has("share_area_m2"))
        {
            row.ShareAreaM2 = p.ShareAreaM2;
        }

        if (p.Has("relation_to_subject"))
        {
            row.RelationToSubject = p.RelationToSubject;
        }

        if (p.Has("resides_abroad"))
        {
            row.ResidesAbroad = p.ResidesAbroad;
        }

        if (row.PartyKind != PartyKind.Organization)
        {
            return;
        }

        if (p.Has("full_name") && !string.IsNullOrWhiteSpace(p.FullName))
        {
            row.FullName = p.FullName.Trim();
        }

        if (p.Has("tax_code"))
        {
            row.TaxCode = Trimmed(p.TaxCode);
        }

        if (p.Has("representative_name"))
        {
            row.RepresentativeName = Trimmed(p.RepresentativeName);
        }

        if (p.Has("head_office_address"))
        {
            row.HeadOfficeAddress = Trimmed(p.HeadOfficeAddress);
        }
    }

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // Dòng bên tham gia mà bảng chi tiết đang trỏ tới (mortgagee_party_id, lessee_party_id, decedent_party_id).
    private async Task<HashSet<Guid>> ReferencedPartyIdsAsync(TransactionCase c, CancellationToken cancellationToken)
    {
        var ids = new List<Guid>();
        ids.AddRange(await db.MortgageDetails.IgnoreQueryFilters().Where(d => d.CaseId == c.Id).Select(d => d.MortgageePartyId).ToListAsync(cancellationToken));
        ids.AddRange(await db.LeaseDetails.IgnoreQueryFilters().Where(d => d.CaseId == c.Id).Select(d => d.LesseePartyId).ToListAsync(cancellationToken));
        ids.AddRange(await db.InheritanceDetails.IgnoreQueryFilters().Where(d => d.CaseId == c.Id).Select(d => d.DecedentPartyId).ToListAsync(cancellationToken));
        return [.. ids];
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

            if (p.NationalId is { } nid && !IsNationalId(nid))
            {
                issues.Add(Errors.Detail($"parties[{i}].national_id", "invalid"));
            }

            if (p.Id is null && p.PartyKind == PartyKind.Citizen && string.IsNullOrWhiteSpace(p.NationalId))
            {
                issues.Add(Errors.Detail($"parties[{i}].national_id", "required"));
            }

            if (p.Id is null && p.PartyKind == PartyKind.Organization && string.IsNullOrWhiteSpace(p.FullName))
            {
                issues.Add(Errors.Detail($"parties[{i}].full_name", "required"));
            }

            if (p.Id is null && p.PartyKind != PartyKind.Organization
                && (p.TaxCode is not null || p.RepresentativeName is not null || p.HeadOfficeAddress is not null))
            {
                // chk_party_org_fields: trường của tổ chức chỉ với party_kind = organization.
                issues.Add(Errors.Detail($"parties[{i}].tax_code", "only_organization"));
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
