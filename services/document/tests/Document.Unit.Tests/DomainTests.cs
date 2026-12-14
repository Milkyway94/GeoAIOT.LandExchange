using Gddd.Document.Domain;
using Gddd.Errors;

namespace Gddd.Document.Tests;

public sealed class DomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid CaseId = Guid.CreateVersion7();
    private static readonly Guid Citizen = Guid.CreateVersion7();

    internal static DocumentType Type(string code = "certificate_scan", bool signature = false, CaseType[]? appliesTo = null, int maxMb = 10) =>
        new(code, "Loại giấy tờ giả lập", appliesTo ?? [], true, signature, false, maxMb, ["application/pdf", "image/jpeg", "image/png"]);

    private static StoredFile File(Guid id) => new("tep.pdf", "case-documents/x/" + id, "application/pdf", 100, new byte[32]);

    private static CaseDocument Upload(DocumentType type, CaseDocument? previous, SignatureCheck? signature = null)
    {
        var id = Guid.CreateVersion7();
        var head = previous is null ? VersionHead.Empty : new VersionHead(previous.Id, previous.VersionNo);
        return CaseDocument.UploadByCitizen(id, CaseId, type, head, File(id), signature ?? SignatureCheck.NotApplicable, null, Citizen, Now);
    }

    [Fact]
    public void Reupload_creates_next_version_and_points_to_previous_without_changing_it()
    {
        var type = Type();
        var first = Upload(type, null);
        var second = Upload(type, first);

        Assert.Equal(1, first.VersionNo);
        Assert.Null(first.SupersedesId);
        Assert.Equal(2, second.VersionNo);
        Assert.Equal(first.Id, second.SupersedesId);
        Assert.Equal(DocumentReviewStatus.Pending, second.ReviewStatus);
    }

    [Fact]
    public void Version_head_must_be_consistent()
    {
        Assert.Throws<ArgumentException>(() => new VersionHead(null, 2));
        Assert.Throws<ArgumentException>(() => new VersionHead(Guid.CreateVersion7(), 0));
        Assert.Equal(1, VersionHead.Empty.NextVersionNo);
        Assert.Equal(4, new VersionHead(Guid.CreateVersion7(), 3).NextVersionNo);
    }

    [Fact]
    public void Withdraw_sets_soft_delete_once_by_uploader_only()
    {
        var doc = Upload(Type(), null);
        var other = Assert.Throws<GdddException>(() => doc.Withdraw(Guid.CreateVersion7(), Now));
        Assert.Equal(ErrorCodes.NotFound, other.Code);

        doc.Withdraw(Citizen, Now);
        Assert.True(doc.IsWithdrawn);
        Assert.Equal(Now, doc.WithdrawnAt);
        Assert.Equal(Citizen, doc.WithdrawnByCitizenId);
        Assert.Equal(2, doc.Version);

        var again = Assert.Throws<GdddException>(() => doc.Withdraw(Citizen, Now.AddMinutes(1)));
        Assert.Equal(ErrorCodes.NotFound, again.Code);
        Assert.Equal(Now, doc.WithdrawnAt);
    }

    [Fact]
    public void Withdrawn_document_cannot_be_linked_to_supplement()
    {
        var doc = Upload(Type(), null);
        doc.Withdraw(Citizen, Now);
        var ex = Assert.Throws<GdddException>(() => doc.LinkSupplement(Guid.CreateVersion7()));
        Assert.Equal(ErrorCodes.CaseInvalidTransition, ex.Code);
    }

    [Fact]
    public void Document_marked_resubmit_by_system_can_still_be_withdrawn()
    {
        var doc = Upload(Type("change_registration_form", signature: true), null, new SignatureCheck(DocumentSignatureStatus.Expired, "{}"));
        doc.Withdraw(Citizen, Now);
        Assert.True(doc.IsWithdrawn);
    }

    [Fact]
    public void Expired_signature_marks_document_resubmit_required()
    {
        var doc = Upload(Type("change_registration_form", signature: true), null, new SignatureCheck(DocumentSignatureStatus.Expired, "{}"));
        Assert.Equal(DocumentSignatureStatus.Expired, doc.SignatureStatus);
        Assert.Equal(DocumentReviewStatus.ResubmitRequired, doc.ReviewStatus);
    }

    [Fact]
    public void Signature_status_must_match_type_requirement()
    {
        Assert.Throws<ArgumentException>(() => Upload(Type(signature: true), null, SignatureCheck.NotApplicable));
        Assert.Throws<ArgumentException>(() => Upload(Type(signature: false), null, new SignatureCheck(DocumentSignatureStatus.Valid, "{}")));
    }

    [Fact]
    public void Ocr_confidence_is_always_null_in_phase_one()
    {
        Assert.Null(Upload(Type(), null).OcrConfidence);
    }

    [Fact]
    public void Link_supplement_is_idempotent_and_refuses_other_request()
    {
        var doc = Upload(Type(), null);
        var request = Guid.CreateVersion7();

        Assert.True(doc.LinkSupplement(request));
        Assert.Equal(2, doc.Version);
        Assert.False(doc.LinkSupplement(request));
        Assert.Equal(2, doc.Version);
        var ex = Assert.Throws<GdddException>(() => doc.LinkSupplement(Guid.CreateVersion7()));
        Assert.Equal(ErrorCodes.CaseInvalidTransition, ex.Code);
    }

    [Fact]
    public void Empty_applies_to_means_every_case_type()
    {
        Assert.True(Type().AppliesTo(CaseType.Mortgage));
        var marital = Type("marital_status_cert", appliesTo: [CaseType.Transfer, CaseType.Gift]);
        Assert.True(marital.AppliesTo(CaseType.Gift));
        Assert.False(marital.AppliesTo(CaseType.Mortgage));
    }
}

public sealed class UploadPolicyTests
{
    [Theory]
    [InlineData(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x37 }, "application/pdf")]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, "image/png")]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0 }, "image/jpeg")]
    [InlineData(new byte[] { 0x4D, 0x5A, 0x90, 0, 3, 0, 0, 0 }, null)]
    public void Sniffer_detects_type_from_content_not_from_name(byte[] header, string? expected)
    {
        Assert.Equal(expected, FileContentSniffer.Detect(header));
    }

    [Theory]
    [InlineData("citizen_id_card", "Căn cước công dân")]
    [InlineData("household_book", "Sổ hộ khẩu")]
    [InlineData("old_id", "Chứng minh nhân dân")]
    [InlineData("passport_copy", "Hộ chiếu")]
    public void Identity_documents_are_recognised(string code, string name)
    {
        Assert.True(IdentityDocumentGuard.IsIdentityDocument(code, name));
    }

    [Fact]
    public void Identity_document_type_is_refused_with_vneid_issue()
    {
        var type = DomainTests.Type("cccd_scan");
        var ex = Assert.Throws<GdddException>(() => UploadPolicy.EnsureTypeAccepted(type, CaseType.Transfer));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        Assert.Contains(ex.Details ?? [], d => d.Issue == UploadPolicy.IssueIdentityDocument);
    }

    [Fact]
    public void Seed_document_types_are_not_identity_documents()
    {
        string[][] seed =
        [
            ["certificate_scan", "Giấy chứng nhận quyền sử dụng đất (bản scan)"],
            ["change_registration_form", "Đơn đề nghị đăng ký biến động"],
            ["cadastral_extract", "Trích lục bản đồ địa chính"],
            ["marital_status_cert", "Giấy xác nhận tình trạng hôn nhân"],
            ["delegation_deed", "Văn bản uỷ quyền đã công chứng"],
            ["notarized_contract", "Hợp đồng đã công chứng"],
            ["mortgage_release", "Văn bản giải chấp"],
            ["inheritance_document", "Văn bản phân chia di sản thừa kế"],
        ];
        Assert.All(seed, s => Assert.False(IdentityDocumentGuard.IsIdentityDocument(s[0], s[1])));
    }

    [Fact]
    public void Not_applicable_and_unknown_types_are_validation_errors()
    {
        var marital = DomainTests.Type("marital_status_cert", appliesTo: [CaseType.Transfer]);
        var ex = Assert.Throws<GdddException>(() => UploadPolicy.EnsureTypeAccepted(marital, CaseType.Mortgage));
        Assert.Contains(ex.Details ?? [], d => d.Issue == UploadPolicy.IssueNotApplicable);
        ex = Assert.Throws<GdddException>(() => UploadPolicy.EnsureTypeAccepted(null, CaseType.Mortgage));
        Assert.Contains(ex.Details ?? [], d => d.Issue == UploadPolicy.IssueUnknownType);
    }

    [Fact]
    public void File_checks_size_and_content_type()
    {
        var type = DomainTests.Type(maxMb: 1);
        var pdf = TestPdf.Create();
        Assert.Equal("application/pdf", UploadPolicy.EnsureFileAccepted(type, pdf.Length, pdf.AsSpan(0, 8)));

        var tooBig = Assert.Throws<GdddException>(() => UploadPolicy.EnsureFileAccepted(type, (1024 * 1024) + 1, pdf.AsSpan(0, 8)));
        Assert.Contains(tooBig.Details ?? [], d => d.Issue == UploadPolicy.IssueTooLarge);
        var empty = Assert.Throws<GdddException>(() => UploadPolicy.EnsureFileAccepted(type, 0, []));
        Assert.Contains(empty.Details ?? [], d => d.Issue == UploadPolicy.IssueEmpty);
        var exe = Assert.Throws<GdddException>(() => UploadPolicy.EnsureFileAccepted(type, 8, new byte[] { 0x4D, 0x5A, 0x90, 0, 3, 0, 0, 0 }));
        Assert.Contains(exe.Details ?? [], d => d.Issue == UploadPolicy.IssueMimeNotAllowed);
    }

    [Fact]
    public void File_name_is_sanitised()
    {
        var name = UploadPolicy.SanitizeFileName("../../etc/passwd\u0000.pdf", "application/pdf");
        Assert.DoesNotContain("/", name, StringComparison.Ordinal);
        Assert.DoesNotContain("\u0000", name, StringComparison.Ordinal);
    }
}
