using System.Text.Json.Nodes;
using Gddd.Errors;
using Microsoft.EntityFrameworkCore;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Thân PUT /cases/{id}/mortgage-detail (QT-MD1–QT-MD4).</summary>
public sealed record MortgageDetailInput(
    Guid MortgageePartyId, string CreditInstitutionName, string? CreditInstitutionCode, long SecuredAmountVnd,
    DateOnly TermFrom, DateOnly? TermTo, string? TermNote)
{
    /// <summary>Chi nhánh, phòng giao dịch (QT-MD7).</summary>
    public string? CreditInstitutionBranch { get; init; }

    /// <summary>Mục đích vay: business, housing, consumption, other (QT-MD7).</summary>
    public string? LoanPurpose { get; init; }
}

/// <summary>Thân PUT /cases/{id}/lease-detail (QT-LD1–QT-LD3).</summary>
public sealed record LeaseDetailInput(
    Guid LesseePartyId, DateOnly LeaseFrom, DateOnly LeaseTo, long RentAmountVnd, LeaseRentCycle RentCycle, string? RentNote, bool SubleaseAllowed)
{
    /// <summary>Mục đích sử dụng đất trong thời gian thuê (QT-LD5).</summary>
    public string? LandUsePurpose { get; init; }
}

/// <summary>Thân PUT /cases/{id}/inheritance-detail (QT-ID1b–QT-ID4b).</summary>
public sealed record InheritanceDetailInput(
    Guid DecedentPartyId, InheritanceBasis Basis, string? WillDocumentNo, string? WillNotaryOrganization,
    string? DeclarationDocumentNo, DateTimeOffset? DeclarationNotarizedAt, string ShareMode)
{
    /// <summary>Ngày mất của người để lại di sản (QT-ID6b, CC-207).</summary>
    public DateOnly? DecedentDiedOn { get; init; }

    /// <summary>Nơi thường trú cuối cùng (QT-ID6b).</summary>
    public string? DecedentLastResidenceText { get; init; }
}

/// <summary>
/// Khai điều khoản theo hình thức trên hồ sơ nháp (docs/04 mục 3.4, task T3.4): thế chấp, cho thuê, căn cứ thừa kế. Chỉ
/// người lập hồ sơ, chỉ khi draft và đúng case_type. If-Match là version của hồ sơ; mỗi lần ghi tăng version hồ sơ.
/// Ràng buộc liên bảng (thời hạn thuê trong thời hạn sử dụng đất, BR-082) do trigger CSDL chặn và ánh xạ sang mã lỗi hợp đồng.
/// </summary>
public sealed class CaseDetailCommands(ITransactionDb db, CaseStore store, CaseWorkflow workflow, IParcelDirectory parcels)
{
    /// <summary>Giá trị loan_purpose (chk_mortgage_loan_purpose, transaction V009).</summary>
    public static readonly IReadOnlySet<string> LoanPurposes = new HashSet<string>(StringComparer.Ordinal) { "business", "housing", "consumption", "other" };

    // Độ dài tối đa theo contracts/openapi (CaseMortgageDetail, CaseLeaseDetail, CaseInheritanceDetail).
    private const int MaxBranchLength = 200;
    private const int MaxLandUsePurposeLength = 500;
    private const int MaxResidenceLength = 300;

    /// <summary>PUT /cases/{id}/mortgage-detail.</summary>
    public async Task<(TransactionCase Case, JsonObject Detail)> PutMortgageAsync(Guid id, int? expectedVersion, MortgageDetailInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var c = await LoadDraftAsync(id, expectedVersion, CaseType.Mortgage, cancellationToken);
        await RequirePartyAsync(c.Id, input.MortgageePartyId, CasePartyRole.Mortgagee, "mortgagee_party_id", cancellationToken);
        var issues = new List<ErrorDetail>();
        if (string.IsNullOrWhiteSpace(input.CreditInstitutionName))
        {
            issues.Add(Errors.Detail("credit_institution_name", "required"));
        }

        if (input.SecuredAmountVnd <= 0)
        {
            issues.Add(Errors.Detail("secured_amount_vnd", "out_of_range"));
        }

        // QT-MD3: không có ngày kết thúc thì phải ghi thời hạn theo nghĩa vụ được bảo đảm.
        if (input.TermTo is null && string.IsNullOrWhiteSpace(input.TermNote))
        {
            issues.Add(Errors.Detail("term_note", "required_when_term_to_null"));
        }

        if (input.TermTo is { } to && to <= input.TermFrom)
        {
            issues.Add(Errors.Detail("term_to", "must_be_after_term_from"));
        }

        if (input.LoanPurpose is { } purpose && !LoanPurposes.Contains(purpose))
        {
            issues.Add(Errors.Detail("loan_purpose", "invalid"));
        }

        if (input.CreditInstitutionBranch is { Length: > MaxBranchLength })
        {
            issues.Add(Errors.Detail("credit_institution_branch", "max_length"));
        }

        ThrowIfAny(issues);
        var now = workflow.Now();
        var row = await db.MortgageDetails.IgnoreQueryFilters().FirstOrDefaultAsync(d => d.CaseId == c.Id, cancellationToken);
        if (row is null)
        {
            row = new CaseMortgageDetail { Id = Guid.CreateVersion7(), CaseId = c.Id, CreatedAt = now };
            db.MortgageDetails.Add(row);
        }
        else
        {
            row.Version++;
        }

        row.MortgageePartyId = input.MortgageePartyId;
        row.CreditInstitutionName = input.CreditInstitutionName.Trim();
        row.CreditInstitutionCode = Clean(input.CreditInstitutionCode);
        row.SecuredAmountVnd = input.SecuredAmountVnd;
        row.TermFrom = input.TermFrom;
        row.TermTo = input.TermTo;
        row.TermNote = Clean(input.TermNote);
        row.CreditInstitutionBranch = Clean(input.CreditInstitutionBranch);
        row.LoanPurpose = input.LoanPurpose;
        row.UpdatedAt = now;
        await SaveAsync(c, now, cancellationToken);
        return (c, MortgageView(row));
    }

    /// <summary>PUT /cases/{id}/lease-detail.</summary>
    public async Task<(TransactionCase Case, JsonObject Detail)> PutLeaseAsync(Guid id, int? expectedVersion, LeaseDetailInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var c = await LoadDraftAsync(id, expectedVersion, CaseType.Lease, cancellationToken);
        await RequirePartyAsync(c.Id, input.LesseePartyId, CasePartyRole.Lessee, "lessee_party_id", cancellationToken);
        var issues = new List<ErrorDetail>();
        if (input.LeaseTo <= input.LeaseFrom)
        {
            issues.Add(Errors.Detail("lease_to", "must_be_after_lease_from"));
        }

        if (input.RentAmountVnd <= 0)
        {
            issues.Add(Errors.Detail("rent_amount_vnd", "out_of_range"));
        }

        if (input.LandUsePurpose is { Length: > MaxLandUsePurposeLength })
        {
            issues.Add(Errors.Detail("land_use_purpose", "max_length"));
        }

        ThrowIfAny(issues);
        var parcel = await parcels.GetParcelAsync(c.ParcelId, cancellationToken);
        var landTermEnd = parcel?.TermType == LandUseTermType.FixedTerm ? parcel.TermEndDate : null;
        var now = workflow.Now();
        var row = await db.LeaseDetails.IgnoreQueryFilters().FirstOrDefaultAsync(d => d.CaseId == c.Id, cancellationToken);
        if (row is null)
        {
            row = new CaseLeaseDetail { Id = Guid.CreateVersion7(), CaseId = c.Id, CreatedAt = now };
            db.LeaseDetails.Add(row);
        }
        else
        {
            row.Version++;
        }

        row.LesseePartyId = input.LesseePartyId;
        row.LeaseFrom = input.LeaseFrom;
        row.LeaseTo = input.LeaseTo;
        row.RentAmountVnd = input.RentAmountVnd;
        row.RentCycle = input.RentCycle;
        row.RentNote = Clean(input.RentNote);
        row.SubleaseAllowed = input.SubleaseAllowed;
        row.LandUsePurpose = Clean(input.LandUsePurpose);
        row.UpdatedAt = now;

        // BR-082, QT-LD2: trg_lease_within_parcel_term chặn ở CSDL (thửa có thời hạn trên shared.land_parcel), ánh xạ sang
        // 422 CASE_LEASE_TERM_EXCEEDS_LAND_TERM kèm reason nguyên văn; không kiểm trước ở tầng ứng dụng để chỉ có một nguồn.
        await SaveAsync(c, now, cancellationToken);
        return (c, LeaseView(row, landTermEnd));
    }

    /// <summary>PUT /cases/{id}/inheritance-detail.</summary>
    public async Task<(TransactionCase Case, JsonObject Detail)> PutInheritanceAsync(Guid id, int? expectedVersion, InheritanceDetailInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var c = await LoadDraftAsync(id, expectedVersion, CaseType.Inheritance, cancellationToken);
        await RequirePartyAsync(c.Id, input.DecedentPartyId, CasePartyRole.Decedent, "decedent_party_id", cancellationToken);
        if (input.ShareMode is not (CaseInheritanceDetail.PercentageMode or CaseInheritanceDetail.AreaMode))
        {
            throw Errors.Validation("share_mode", "invalid");
        }

        // QT-ID1b: theo di chúc thì số di chúc bắt buộc (chk_inheritance_will).
        if (input.Basis == InheritanceBasis.Will && string.IsNullOrWhiteSpace(input.WillDocumentNo))
        {
            throw Errors.Validation("will_document_no", "required_when_basis_will");
        }

        if (input.DecedentLastResidenceText is { Length: > MaxResidenceLength })
        {
            throw Errors.Validation("decedent_last_residence_text", "max_length");
        }

        if (input.DecedentDiedOn is { } died && died > DateOnly.FromDateTime(Gddd.Time.VietnamTime.ToDisplay(workflow.Now()).DateTime))
        {
            throw Errors.Validation("decedent_died_on", "in_future");
        }

        // QT-ID4b: đổi chế độ chia khi các dòng heir đã khai trường của chế độ kia thì từ chối.
        var heirs = await HeirRowsAsync(c.Id, cancellationToken);
        var mismatched = HeirShares.MismatchedRows(input.ShareMode, [.. heirs.Select(h => (h.SharePct, h.ShareAreaM2))]);
        if (mismatched.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details:
                [.. mismatched.Select(i => Errors.Detail("share_mode", "heir_share_field_mismatch", heirs[i].Id.ToString("D")))]);
        }

        var now = workflow.Now();
        var row = await db.InheritanceDetails.IgnoreQueryFilters().FirstOrDefaultAsync(d => d.CaseId == c.Id, cancellationToken);
        if (row is null)
        {
            row = new CaseInheritanceDetail { Id = Guid.CreateVersion7(), CaseId = c.Id, CreatedAt = now };
            db.InheritanceDetails.Add(row);
        }
        else
        {
            row.Version++;
        }

        row.DecedentPartyId = input.DecedentPartyId;
        row.Basis = input.Basis;
        row.WillDocumentNo = Clean(input.WillDocumentNo);
        row.WillNotaryOrganization = Clean(input.WillNotaryOrganization);
        row.DeclarationDocumentNo = Clean(input.DeclarationDocumentNo);
        row.DeclarationNotarizedAt = input.DeclarationNotarizedAt is { } at ? Gddd.Time.VietnamTime.TruncateToMicroseconds(at) : null;
        row.ShareMode = input.ShareMode;
        row.DecedentDiedOn = input.DecedentDiedOn;
        row.DecedentLastResidenceText = Clean(input.DecedentLastResidenceText);
        row.UpdatedAt = now;
        await SaveAsync(c, now, cancellationToken);
        var parcel = await parcels.GetParcelAsync(c.ParcelId, cancellationToken);
        var total = HeirShares.Total(row.ShareMode, heirs.Select(h => (h.SharePct, h.ShareAreaM2)), parcel?.AreaM2 ?? 0m);
        return (c, InheritanceView(row, total));
    }

    /// <summary>Tổng phần nhận hiện tại của hồ sơ thừa kế; chưa khai căn cứ thừa kế thì null.</summary>
    public static async Task<HeirShareTotal?> HeirTotalAsync(ITransactionDb db, TransactionCase c, decimal parcelAreaM2, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(c);
        var detail = await db.InheritanceDetails.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(d => d.CaseId == c.Id, cancellationToken);
        if (detail is null)
        {
            return null;
        }

        var heirs = await db.Parties.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.CaseId == c.Id && p.Role == CasePartyRole.Heir)
            .Select(p => new { p.SharePct, p.ShareAreaM2 })
            .ToListAsync(cancellationToken);
        return HeirShares.Total(detail.ShareMode, heirs.Select(h => (h.SharePct, h.ShareAreaM2)), parcelAreaM2);
    }

    /// <summary>
    /// Kiểm tính đủ theo hình thức ở tầng ứng dụng (BR-081, BR-087, QT-C15a): bảng chi tiết bắt buộc đã khai, tổng phần nhận
    /// thừa kế đúng. Chạy ở bước gửi và chạy lại ở bước 3 trước khi duyệt; trigger CSDL vẫn chặn cuối cùng với cùng mã lỗi.
    /// Chế độ chia theo diện tích chỉ được kiểm ở đây (trigger check_case_submit_requirements chỉ xét chế độ tỷ lệ).
    /// </summary>
    public static async Task EnsureTypeRequirementsAsync(ITransactionDb db, TransactionCase c, decimal parcelAreaM2, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(c);
        switch (c.CaseType)
        {
            case CaseType.Mortgage when !await db.MortgageDetails.IgnoreQueryFilters().AnyAsync(d => d.CaseId == c.Id, cancellationToken):
                throw new GdddException(ErrorCodes.CaseTypeDetailMissing, reason: "Hồ sơ thế chấp chưa khai điều khoản thế chấp (case_mortgage_detail).");
            case CaseType.Lease when !await db.LeaseDetails.IgnoreQueryFilters().AnyAsync(d => d.CaseId == c.Id, cancellationToken):
                throw new GdddException(ErrorCodes.CaseTypeDetailMissing, reason: "Hồ sơ cho thuê chưa khai điều khoản cho thuê (case_lease_detail).");
            case CaseType.Inheritance:
                var total = await HeirTotalAsync(db, c, parcelAreaM2, cancellationToken)
                    ?? throw new GdddException(ErrorCodes.CaseTypeDetailMissing, reason: "Hồ sơ thừa kế chưa khai căn cứ thừa kế (case_inheritance_detail).");
                if (!total.IsValid)
                {
                    throw InvalidShare(total);
                }

                break;
            default:
                break;
        }
    }

    /// <summary>
    /// BR-081: tổng phần nhận phải đúng 100 (hoặc đúng diện tích thửa), kiểm ở tầng ứng dụng trước khi ghi; trigger CSDL
    /// (check_case_submit_requirements, check_heir_share_total) là chặn cuối cùng với cùng mã lỗi.
    /// </summary>
    public static GdddException InvalidShare(HeirShareTotal total)
    {
        ArgumentNullException.ThrowIfNull(total);
        var reason = total.Mode == CaseInheritanceDetail.AreaMode
            ? $"Tổng diện tích phần nhận của {total.HeirCount} người nhận là {Text(total.Total)} m², phải bằng diện tích thửa {Text(total.Expected)} m²."
            : $"Tổng tỷ lệ phần nhận của {total.HeirCount} người nhận là {Text(total.Total)}%, phải bằng 100%.";
        return new GdddException(ErrorCodes.CaseInheritanceShareInvalid, reason: reason, details:
        [
            Errors.Detail("heir_share_total", "current", Text(total.Total)),
            Errors.Detail("heir_share_total", "expected", Text(total.Expected)),
        ]);
    }

    /// <summary>Khối mortgage_detail trong chi tiết hồ sơ của công dân.</summary>
    public static JsonObject MortgageView(CaseMortgageDetail d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return new JsonObject
        {
            ["id"] = d.Id.ToString("D"),
            ["case_id"] = d.CaseId.ToString("D"),
            ["mortgagee_party_id"] = d.MortgageePartyId.ToString("D"),
            ["credit_institution_name"] = d.CreditInstitutionName,
            ["credit_institution_code"] = d.CreditInstitutionCode,
            ["credit_institution_branch"] = d.CreditInstitutionBranch,
            ["loan_purpose"] = d.LoanPurpose,
            ["secured_amount_vnd"] = (long)d.SecuredAmountVnd,
            ["term_from"] = Json.Day(d.TermFrom),
            ["term_to"] = Json.Day(d.TermTo),
            ["term_note"] = d.TermNote,
            ["registration_no"] = d.RegistrationNo,
            ["registered_at"] = Json.Time(d.RegisteredAt),
            ["release_document_no"] = d.ReleaseDocumentNo,
            ["released_at"] = Json.Time(d.ReleasedAt),
            ["version"] = d.Version,
        };
    }

    /// <summary>Khối lease_detail.</summary>
    public static JsonObject LeaseView(CaseLeaseDetail d, DateOnly? landTermEndDate)
    {
        ArgumentNullException.ThrowIfNull(d);
        return new JsonObject
        {
            ["id"] = d.Id.ToString("D"),
            ["case_id"] = d.CaseId.ToString("D"),
            ["lessee_party_id"] = d.LesseePartyId.ToString("D"),
            ["lease_from"] = Json.Day(d.LeaseFrom),
            ["lease_to"] = Json.Day(d.LeaseTo),
            ["rent_amount_vnd"] = (long)d.RentAmountVnd,
            ["rent_cycle"] = EnumText.Of(d.RentCycle),
            ["rent_note"] = d.RentNote,
            ["sublease_allowed"] = d.SubleaseAllowed,
            ["land_use_purpose"] = d.LandUsePurpose,
            ["land_term_end_date"] = Json.Day(landTermEndDate),
            ["version"] = d.Version,
        };
    }

    /// <summary>Khối inheritance_detail, kèm tổng phần nhận hiện tại để giao diện hiện phần còn thiếu.</summary>
    public static JsonObject InheritanceView(CaseInheritanceDetail d, HeirShareTotal? total)
    {
        ArgumentNullException.ThrowIfNull(d);
        return new JsonObject
        {
            ["id"] = d.Id.ToString("D"),
            ["case_id"] = d.CaseId.ToString("D"),
            ["decedent_party_id"] = d.DecedentPartyId.ToString("D"),
            ["basis"] = EnumText.Of(d.Basis),
            ["will_document_no"] = d.WillDocumentNo,
            ["will_notary_organization"] = d.WillNotaryOrganization,
            ["declaration_document_no"] = d.DeclarationDocumentNo,
            ["declaration_notarized_at"] = Json.Time(d.DeclarationNotarizedAt),
            ["decedent_died_on"] = Json.Day(d.DecedentDiedOn),
            ["decedent_last_residence_text"] = d.DecedentLastResidenceText,
            ["share_mode"] = d.ShareMode,
            ["heir_share_total"] = total is null ? null : Json.Number(total.Total),
            ["version"] = d.Version,
        };
    }

    private async Task<TransactionCase> LoadDraftAsync(Guid id, int? expectedVersion, CaseType type, CancellationToken cancellationToken)
    {
        var c = await store.ForCitizenWriteAsync(id, cancellationToken);
        CaseWorkflow.CheckVersion(c, expectedVersion);
        if (c.State != CaseState.Draft)
        {
            throw Errors.InvalidTransition(c.State, CaseState.Draft);
        }

        if (c.CaseType != type)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [Errors.Detail("case_type", "detail_not_applicable", EnumText.Of(c.CaseType))]);
        }

        return c;
    }

    private async Task RequirePartyAsync(Guid caseId, Guid partyId, CasePartyRole role, string field, CancellationToken cancellationToken)
    {
        var ok = await db.Parties.IgnoreQueryFilters().AnyAsync(p => p.Id == partyId && p.CaseId == caseId && p.Role == role, cancellationToken);
        if (!ok)
        {
            // QT-MD1, QT-ID1b: phải trỏ tới một dòng bên tham gia của chính hồ sơ, đúng vai.
            throw new GdddException(ErrorCodes.ValidationFailed, details: [Errors.Detail(field, "party_not_in_case_with_role", EnumText.Of(role))]);
        }
    }

    private async Task<List<CaseParty>> HeirRowsAsync(Guid caseId, CancellationToken cancellationToken) =>
        await db.Parties.IgnoreQueryFilters().Where(p => p.CaseId == caseId && p.Role == CasePartyRole.Heir).OrderBy(p => p.CreatedAt).ToListAsync(cancellationToken);

    private async Task SaveAsync(TransactionCase c, DateTimeOffset now, CancellationToken cancellationToken)
    {
        c.Version++;
        c.UpdatedAt = now;
        await db.SaveAsync(cancellationToken);
    }

    private static void ThrowIfAny(List<ErrorDetail> issues)
    {
        if (issues.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: issues);
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Text(decimal value) => value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
}
