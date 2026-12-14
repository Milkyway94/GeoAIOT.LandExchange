using System.Globalization;
using System.Text.Json.Nodes;
using Transaction.Api.Auth;
using Transaction.Application;
using Transaction.Domain;

namespace Transaction.Api.Endpoints;

/// <summary>
/// PUT điều khoản theo hình thức trên hồ sơ nháp (docs/04 mục 3.4 QT-MD*, QT-LD*, QT-ID*; task T3.4). If-Match là version
/// hồ sơ; ETag phản hồi là version hồ sơ sau khi ghi.
/// </summary>
internal static class CaseDetailEndpoints
{
    // QT-MD5: trường chỉ đọc; công dân gửi lên thì bỏ qua, liệt kê ở meta.ignored_fields.
    private static readonly string[] MortgageReadOnly = ["id", "case_id", "registration_no", "registered_at", "release_document_no", "released_at", "version"];
    private static readonly string[] LeaseReadOnly = ["id", "case_id", "land_term_end_date", "version"];
    private static readonly string[] InheritanceReadOnly = ["id", "case_id", "heir_share_total", "version"];

    public static void MapCaseDetailEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1").AsCitizen();

        g.MapPut("/cases/{id:guid}/mortgage-detail", async (Guid id, HttpContext http, CaseDetailCommands commands) =>
        {
            var version = Http.IfMatch(http);
            var body = await Http.BodyAsync(http);
            Http.RequireOnly(body, [.. MortgageReadOnly, "mortgagee_party_id", "credit_institution_name", "credit_institution_code",
                "credit_institution_branch", "loan_purpose", "secured_amount_vnd", "term_from", "term_to", "term_note"]);
            var input = new MortgageDetailInput(
                Http.Uuid(body, "mortgagee_party_id") ?? throw CitizenEndpoints.Required("mortgagee_party_id"),
                Http.RequiredStr(body, "credit_institution_name"),
                Http.Str(body, "credit_institution_code"),
                Http.Long(body, "secured_amount_vnd") ?? throw CitizenEndpoints.Required("secured_amount_vnd"),
                Http.Date(body, "term_from") ?? throw CitizenEndpoints.Required("term_from"),
                Http.Date(body, "term_to"),
                Http.Str(body, "term_note"))
            {
                CreditInstitutionBranch = Http.Str(body, "credit_institution_branch"),
                LoanPurpose = Http.Str(body, "loan_purpose"),
            };
            var (c, detail) = await commands.PutMortgageAsync(id, version, input, http.RequestAborted);
            return Http.Envelope(detail, Http.IgnoredFieldsMeta(body, MortgageReadOnly), c.Version.ToString(CultureInfo.InvariantCulture));
        });

        g.MapPut("/cases/{id:guid}/lease-detail", async (Guid id, HttpContext http, CaseDetailCommands commands) =>
        {
            var version = Http.IfMatch(http);
            var body = await Http.BodyAsync(http);
            Http.RequireOnly(body, [.. LeaseReadOnly, "lessee_party_id", "lease_from", "lease_to", "rent_amount_vnd", "rent_cycle", "rent_note", "sublease_allowed", "land_use_purpose"]);
            var input = new LeaseDetailInput(
                Http.Uuid(body, "lessee_party_id") ?? throw CitizenEndpoints.Required("lessee_party_id"),
                Http.Date(body, "lease_from") ?? throw CitizenEndpoints.Required("lease_from"),
                Http.Date(body, "lease_to") ?? throw CitizenEndpoints.Required("lease_to"),
                Http.Long(body, "rent_amount_vnd") ?? throw CitizenEndpoints.Required("rent_amount_vnd"),
                Http.Enum<LeaseRentCycle>(Http.Str(body, "rent_cycle"), "rent_cycle") ?? throw CitizenEndpoints.Required("rent_cycle"),
                Http.Str(body, "rent_note"),
                Http.Bool(body, "sublease_allowed") ?? false)
            {
                LandUsePurpose = Http.Str(body, "land_use_purpose"),
            };
            var (c, detail) = await commands.PutLeaseAsync(id, version, input, http.RequestAborted);
            return Http.Envelope(detail, Http.IgnoredFieldsMeta(body, LeaseReadOnly), c.Version.ToString(CultureInfo.InvariantCulture));
        });

        g.MapPut("/cases/{id:guid}/inheritance-detail", async (Guid id, HttpContext http, CaseDetailCommands commands) =>
        {
            var version = Http.IfMatch(http);
            var body = await Http.BodyAsync(http);
            Http.RequireOnly(body, [.. InheritanceReadOnly, "decedent_party_id", "basis", "will_document_no", "will_notary_organization",
                "declaration_document_no", "declaration_notarized_at", "share_mode", "decedent_died_on", "decedent_last_residence_text"]);
            var input = new InheritanceDetailInput(
                Http.Uuid(body, "decedent_party_id") ?? throw CitizenEndpoints.Required("decedent_party_id"),
                Http.Enum<InheritanceBasis>(Http.Str(body, "basis"), "basis") ?? throw CitizenEndpoints.Required("basis"),
                Http.Str(body, "will_document_no"),
                Http.Str(body, "will_notary_organization"),
                Http.Str(body, "declaration_document_no"),
                DateTime(body, "declaration_notarized_at"),
                Http.Str(body, "share_mode") ?? CaseInheritanceDetail.PercentageMode)
            {
                DecedentDiedOn = Http.Date(body, "decedent_died_on"),
                DecedentLastResidenceText = Http.Str(body, "decedent_last_residence_text"),
            };
            var (c, detail) = await commands.PutInheritanceAsync(id, version, input, http.RequestAborted);
            return Http.Envelope(detail, Http.IgnoredFieldsMeta(body, InheritanceReadOnly), c.Version.ToString(CultureInfo.InvariantCulture));
        });
    }

    private static DateTimeOffset? DateTime(JsonObject body, string name) =>
        Http.Str(body, name) is { } s
            ? (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) && HasOffset(s) ? at : throw Http.Invalid(name))
            : null;

    // RFC 3339 bắt buộc có múi giờ (Z hoặc ±hh:mm); thiếu thì không đoán.
    private static bool HasOffset(string s) =>
        s.EndsWith('Z') || (s.Length > 6 && s[^6] is '+' or '-' && s[^3] == ':');
}
