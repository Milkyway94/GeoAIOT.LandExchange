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
    public async Task Co_party_upload_of_same_type_takes_next_version_from_head()
    {
        var party = Guid.CreateVersion7();
        _cases.Case = _cases.Case! with { Parties = [new CaseParty(party, null)] };
        var first = await Handler().HandleAsync(Command("certificate_scan", TestPdf.Create("ben a")), CancellationToken.None);

        _actor = new ActorContext();
        _actor.SetCitizen(party);
        var second = await Handler().HandleAsync(Command("certificate_scan", TestPdf.Create("ben b")), CancellationToken.None);
        Assert.Equal(2, second.Document.VersionNo);
        Assert.Equal(first.Document.Id, second.Document.SupersedesId);
        Assert.Equal(AuditSource.ServiceName, _store.Audits[^1].SourceService);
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

    [Fact]
    public async Task Delegated_agent_uploads_while_delegation_allows_and_is_denied_otherwise()
    {
        var principal = Guid.CreateVersion7();
        var agent = Guid.CreateVersion7();
        var delegationId = Guid.CreateVersion7();
        var parcelId = Guid.CreateVersion7();
        _cases.Case = _cases.Case! with
        {
            CreatedByCitizenId = agent,
            CreatedViaDelegationId = delegationId,
            Parties = [new CaseParty(principal, delegationId)],
            ParcelId = parcelId,
        };
        _actor = new ActorContext();
        _actor.SetCitizen(agent);
        var checker = new FakeDelegationChecker(true, delegationId);
        var handler = new UploadCaseDocumentHandler(_store, _cases, _storage, new FakeVerifier(PdfSignatureOutcome.Valid), _actor, TimeProvider.System, checker);

        var uploaded = await handler.HandleAsync(Command("certificate_scan", TestPdf.Create("uy quyen")), CancellationToken.None);
        Assert.Equal("certificate_scan", uploaded.Document.DocumentTypeCode);
        Assert.Equal((principal, agent, "upload_document", (Guid?)parcelId), checker.LastCall);

        checker.Allowed = false;
        checker.DelegationId = null;
        var ex = await Assert.ThrowsAsync<GdddException>(() => handler.HandleAsync(Command("certificate_scan", TestPdf.Create("da thu hoi")), CancellationToken.None));
        Assert.Equal(ErrorCodes.PermissionDenied, ex.Code);
    }

    private sealed class FakeDelegationChecker(bool allowed, Guid? delegationId) : IDelegationChecker
    {
        public bool Allowed { get; set; } = allowed;

        public Guid? DelegationId { get; set; } = delegationId;

        public (Guid Principal, Guid Agent, string Action, Guid? Parcel)? LastCall { get; private set; }

        public Task<DelegationCheck> CheckAsync(Guid principalCitizenId, Guid agentCitizenId, string action, Guid? parcelId, CancellationToken cancellationToken)
        {
            LastCall = (principalCitizenId, agentCitizenId, action, parcelId);
            return Task.FromResult(new DelegationCheck(Allowed, Allowed ? DelegationId : null));
        }
    }

    private sealed class FakeVerifier(PdfSignatureOutcome outcome) : IPdfSignatureVerifier
    {
        public Task<PdfSignatureVerification> VerifyAsync(ReadOnlyMemory<byte> pdf, CancellationToken cancellationToken) =>
            Task.FromResult(new PdfSignatureVerification(outcome, new JsonObject { ["signatures"] = new JsonArray(new JsonObject { ["certificate_serial"] = "0a" }) }));
    }
}
