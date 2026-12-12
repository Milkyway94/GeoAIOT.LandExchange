using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Gddd.Document.Application;
using Gddd.Document.Application.Commands;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Outbox;

namespace Gddd.Document.Tests;

public sealed class UploadHandlerTests
{
    private static readonly Guid CaseId = Guid.CreateVersion7();
    private static readonly Guid Owner = Guid.CreateVersion7();

    private readonly FakeStore _store = new();
    private readonly FakeCases _cases = new();
    private readonly FakeStorage _storage = new();
    private ActorContext _actor = new();

    public UploadHandlerTests()
    {
        _store.Types.Add(DomainTests.Type("certificate_scan"));
        _store.Types.Add(DomainTests.Type("change_registration_form", signature: true));
        _cases.Case = new CaseAccess(CaseId, "HS-GIA-LAP-0001", CaseType.Transfer, CaseState.Draft, "99001", Owner, []);
        _actor.SetCitizen(Owner);
    }

    private UploadCaseDocumentHandler Handler(PdfSignatureOutcome outcome = PdfSignatureOutcome.Valid) =>
        new(_store, _cases, _storage, new FakeVerifier(outcome), _actor, TimeProvider.System);

    private static UploadCaseDocumentCommand Command(string type, byte[] content, Guid? supplement = null) =>
        new(CaseId, type, supplement, "tep.pdf", content.Length, () => new MemoryStream(content));

    [Fact]
    public async Task Upload_stores_object_with_sha256_and_records_audit_in_same_save()
    {
        var pdf = TestPdf.Create();
        var view = await Handler().HandleAsync(Command("certificate_scan", pdf), CancellationToken.None);

        Assert.Equal(SHA256.HashData(pdf), view.Document.Sha256);
        Assert.Equal(1, view.Document.VersionNo);
        Assert.Equal(DocumentSignatureStatus.NotApplicable, view.Document.SignatureStatus);
        Assert.Single(_storage.Objects);
        Assert.Equal(1, _store.Saves);
        var audit = Assert.Single(_store.Audits);
        Assert.Equal(UploadCaseDocumentHandler.AuditAction, audit.ActionCode);
        Assert.Equal("99001", audit.AdminUnitCode);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(pdf)), audit.Details!["sha256"]!.GetValue<string>());
    }

    [Fact]
    public async Task Second_upload_creates_version_two()
    {
        await Handler().HandleAsync(Command("certificate_scan", TestPdf.Create("ban 1")), CancellationToken.None);
        var second = await Handler().HandleAsync(Command("certificate_scan", TestPdf.Create("ban 2")), CancellationToken.None);
        Assert.Equal(2, second.Document.VersionNo);
        Assert.Equal(2, _storage.Objects.Count);
    }

    [Fact]
    public async Task Unrelated_citizen_gets_not_found()
    {
        _actor = new ActorContext();
        _actor.SetCitizen(Guid.CreateVersion7());
        var ex = await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(Command("certificate_scan", TestPdf.Create()), CancellationToken.None));
        Assert.Equal(ErrorCodes.NotFound, ex.Code);
        Assert.Empty(_storage.Objects);
    }

    [Fact]
    public async Task Delegated_party_is_refused_until_delegation_check_exists()
    {
        var delegate_ = Guid.CreateVersion7();
        _cases.Case = _cases.Case! with { Parties = [new CaseParty(delegate_, Guid.CreateVersion7())] };
        _actor = new ActorContext();
        _actor.SetCitizen(delegate_);
        var ex = await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(Command("certificate_scan", TestPdf.Create()), CancellationToken.None));
        Assert.Equal(ErrorCodes.PermissionDenied, ex.Code);
    }

    [Theory]
    [InlineData(CaseState.Submitted)]
    [InlineData(CaseState.Rejected)]
    [InlineData(CaseState.Returned)]
    public async Task Case_not_open_for_documents_is_invalid_transition(CaseState state)
    {
        _cases.Case = _cases.Case! with { State = state };
        var ex = await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(Command("certificate_scan", TestPdf.Create()), CancellationToken.None));
        Assert.Equal(ErrorCodes.CaseInvalidTransition, ex.Code);
    }

    [Fact]
    public async Task Supplement_upload_requires_awaiting_supplement()
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            Handler().HandleAsync(Command("certificate_scan", TestPdf.Create(), Guid.CreateVersion7()), CancellationToken.None));
        Assert.Equal(ErrorCodes.CaseInvalidTransition, ex.Code);

        _cases.Case = _cases.Case! with { State = CaseState.AwaitingSupplement };
        var supplement = Guid.CreateVersion7();
        var view = await Handler().HandleAsync(Command("certificate_scan", TestPdf.Create(), supplement), CancellationToken.None);
        Assert.Equal(supplement, view.Document.SupplementRequestId);
    }

    [Theory]
    [InlineData(PdfSignatureOutcome.Valid, DocumentSignatureStatus.Valid, DocumentReviewStatus.Pending)]
    [InlineData(PdfSignatureOutcome.Invalid, DocumentSignatureStatus.Invalid, DocumentReviewStatus.Pending)]
    [InlineData(PdfSignatureOutcome.NotSigned, DocumentSignatureStatus.Invalid, DocumentReviewStatus.Pending)]
    [InlineData(PdfSignatureOutcome.Expired, DocumentSignatureStatus.Expired, DocumentReviewStatus.ResubmitRequired)]
    public async Task Signature_outcome_maps_to_status(PdfSignatureOutcome outcome, DocumentSignatureStatus status, DocumentReviewStatus review)
    {
        var view = await Handler(outcome).HandleAsync(Command("change_registration_form", TestPdf.Create()), CancellationToken.None);
        Assert.Equal(status, view.Document.SignatureStatus);
        Assert.Equal(review, view.Document.ReviewStatus);
    }

    [Fact]
    public async Task Image_for_signature_type_is_invalid_signature()
    {
        var view = await Handler().HandleAsync(Command("change_registration_form", TestPdf.Png), CancellationToken.None);
        Assert.Equal(DocumentSignatureStatus.Invalid, view.Document.SignatureStatus);
    }

    [Fact]
    public async Task Failed_save_deletes_the_orphan_object()
    {
        _store.FailSave = true;
        await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(Command("certificate_scan", TestPdf.Create()), CancellationToken.None));
        Assert.Empty(_storage.Objects);
    }

    [Fact]
    public async Task Officer_cannot_upload_through_citizen_command()
    {
        _actor = new ActorContext();
        _actor.SetOfficer(Guid.CreateVersion7(), ["verification_officer"]);
        var ex = await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(Command("certificate_scan", TestPdf.Create()), CancellationToken.None));
        Assert.Equal(ErrorCodes.AuthRequired, ex.Code);
        Assert.Empty(_storage.Objects);
    }

    private sealed class FakeVerifier(PdfSignatureOutcome outcome) : IPdfSignatureVerifier
    {
        public Task<PdfSignatureVerification> VerifyAsync(ReadOnlyMemory<byte> pdf, CancellationToken cancellationToken) =>
            Task.FromResult(new PdfSignatureVerification(outcome, new JsonObject { ["signatures"] = new JsonArray(new JsonObject { ["certificate_serial"] = "0a" }) }));
    }

    private sealed class FakeCases : ICaseAccessDirectory
    {
        public CaseAccess? Case { get; set; }

        public Task<CaseAccess?> FindAsync(Guid caseId, CancellationToken cancellationToken) =>
            Task.FromResult(Case?.CaseId == caseId ? Case : null);
    }

    private sealed class FakeStorage : IObjectStorage
    {
        public Dictionary<string, byte[]> Objects { get; } = new(StringComparer.Ordinal);

        public async Task PutAsync(string key, Stream content, long length, string contentType, ReadOnlyMemory<byte> sha256, CancellationToken cancellationToken)
        {
            using var copy = new MemoryStream();
            await content.CopyToAsync(copy, cancellationToken);
            Assert.Equal(SHA256.HashData(copy.ToArray()), sha256.ToArray());
            Objects.Add(key, copy.ToArray());
        }

        public Task DeleteAsync(string key, CancellationToken cancellationToken)
        {
            Objects.Remove(key);
            return Task.CompletedTask;
        }

        public Task<byte[]> GetAsync(string key, CancellationToken cancellationToken) => Task.FromResult(Objects[key]);

        public Uri PresignGet(string key, TimeSpan lifetime, DateTimeOffset now) => new("http://minio.invalid/" + key);

        public Task<bool> IsReadyAsync(CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class FakeStore : IDocumentStore
    {
        public List<DocumentType> Types { get; } = [];

        public List<CaseDocument> Documents { get; } = [];

        public List<AuditEntry> Audits { get; } = [];

        public int Saves { get; private set; }

        public bool FailSave { get; set; }

        private readonly List<CaseDocument> _pending = [];

        public Task<DocumentType?> FindDocumentTypeAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult(Types.FirstOrDefault(t => t.Code == code));

        public Task<PageResult<DocumentType>> ListDocumentTypesAsync(PageRequest page, CancellationToken cancellationToken) =>
            Task.FromResult(new PageResult<DocumentType>(Types, Types.Count));

        public Task<IReadOnlyList<DocumentType>> ListDocumentTypesForAsync(CaseType caseType, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DocumentType>>([.. Types.Where(t => t.AppliesTo(caseType))]);

        public Task<CaseDocument?> FindLatestVersionAsync(Guid caseId, string documentTypeCode, CancellationToken cancellationToken) =>
            Task.FromResult(Documents.Where(d => d.CaseId == caseId && d.DocumentTypeCode == documentTypeCode).MaxBy(d => d.VersionNo));

        public Task<IReadOnlyList<CaseDocument>> ListCaseDocumentsAsync(Guid caseId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CaseDocument>>([.. Documents.Where(d => d.CaseId == caseId)]);

        public Task<IReadOnlyList<CaseDocument>> FindDocumentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CaseDocument>>([.. Documents.Where(d => ids.Contains(d.Id))]);

        public void Add(CaseDocument document) => _pending.Add(document);

        public Guid RecordAudit(AuditEntry entry, EventActor actor, string? requestId, DateTimeOffset occurredAt)
        {
            Audits.Add(entry);
            return Guid.CreateVersion7();
        }

        public Task SaveChangesAsync(CancellationToken cancellationToken)
        {
            if (FailSave)
            {
                throw new GdddException(ErrorCodes.ConflictDuplicate);
            }

            Saves++;
            Documents.AddRange(_pending);
            _pending.Clear();
            return Task.CompletedTask;
        }
    }
}
