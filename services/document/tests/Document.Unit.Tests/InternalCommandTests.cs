using System.Security.Cryptography;
using Gddd.Document.Application;
using Gddd.Document.Application.Commands;
using Gddd.Document.Domain;
using Gddd.Errors;

namespace Gddd.Document.Tests;

public sealed class WithdrawHandlerTests
{
    private static readonly Guid CaseId = Guid.CreateVersion7();
    private static readonly Guid Owner = Guid.CreateVersion7();
    private static readonly Guid Party = Guid.CreateVersion7();

    private readonly FakeStore _store = new();
    private readonly FakeCases _cases = new();
    private readonly CaseDocument _document;

    public WithdrawHandlerTests()
    {
        _cases.Case = new CaseAccess(CaseId, "HS-GIA-LAP-0002", CaseType.Transfer, CaseState.Draft, "99001", Owner, [new CaseParty(Party, null)]);
        var id = Guid.CreateVersion7();
        _document = CaseDocument.UploadByCitizen(id, CaseId, DomainTests.Type(), VersionHead.Empty,
            new StoredFile("tep.pdf", "case-documents/x/" + id, "application/pdf", 10, new byte[32]),
            SignatureCheck.NotApplicable, null, Owner, DateTimeOffset.UtcNow);
        _store.Documents.Add(_document);
    }

    private WithdrawCaseDocumentHandler Handler(Guid citizen)
    {
        var actor = new ActorContext();
        actor.SetCitizen(citizen);
        _store.VisibleToCitizen = citizen;
        return new WithdrawCaseDocumentHandler(_store, _cases, actor, TimeProvider.System);
    }

    [Fact]
    public async Task Uploader_withdraws_in_draft_with_audit_in_same_save()
    {
        var result = await Handler(Owner).HandleAsync(new WithdrawCaseDocumentCommand(CaseId, _document.Id), CancellationToken.None);

        Assert.Equal(_document.Id, result.DocumentId);
        Assert.True(_document.IsWithdrawn);
        Assert.Equal(1, _store.Saves);
        var audit = Assert.Single(_store.Audits);
        Assert.Equal(WithdrawCaseDocumentHandler.AuditAction, audit.ActionCode);
        Assert.Equal(AuditSource.ServiceName, audit.SourceService);
        Assert.Equal("99001", audit.AdminUnitCode);
        Assert.Empty(await _store.ListCaseDocumentsAsync(CaseId, CancellationToken.None));
    }

    [Fact]
    public async Task Allowed_in_awaiting_supplement()
    {
        _cases.Case = _cases.Case! with { State = CaseState.AwaitingSupplement };
        await Handler(Owner).HandleAsync(new WithdrawCaseDocumentCommand(CaseId, _document.Id), CancellationToken.None);
        Assert.True(_document.IsWithdrawn);
    }

    [Theory]
    [InlineData(CaseState.Submitted)]
    [InlineData(CaseState.Verifying)]
    [InlineData(CaseState.Rejected)]
    [InlineData(CaseState.Returned)]
    public async Task Other_states_are_invalid_transition(CaseState state)
    {
        _cases.Case = _cases.Case! with { State = state };
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            Handler(Owner).HandleAsync(new WithdrawCaseDocumentCommand(CaseId, _document.Id), CancellationToken.None));
        Assert.Equal(ErrorCodes.CaseInvalidTransition, ex.Code);
        Assert.False(_document.IsWithdrawn);
        Assert.Empty(_store.Audits);
    }

    [Fact]
    public async Task Co_party_cannot_withdraw_document_of_other_party()
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            Handler(Party).HandleAsync(new WithdrawCaseDocumentCommand(CaseId, _document.Id), CancellationToken.None));
        Assert.Equal(ErrorCodes.NotFound, ex.Code);
        Assert.False(_document.IsWithdrawn);
    }

    [Fact]
    public async Task Document_of_other_case_or_unrelated_citizen_is_not_found()
    {
        var other = Guid.CreateVersion7();
        _cases.Case = _cases.Case! with { CaseId = other };
        var wrongCase = await Assert.ThrowsAsync<GdddException>(() =>
            Handler(Owner).HandleAsync(new WithdrawCaseDocumentCommand(other, _document.Id), CancellationToken.None));
        Assert.Equal(ErrorCodes.NotFound, wrongCase.Code);

        var stranger = await Assert.ThrowsAsync<GdddException>(() =>
            Handler(Guid.CreateVersion7()).HandleAsync(new WithdrawCaseDocumentCommand(other, _document.Id), CancellationToken.None));
        Assert.Equal(ErrorCodes.NotFound, stranger.Code);
    }

    [Fact]
    public async Task Officer_cannot_use_citizen_command()
    {
        var actor = new ActorContext();
        actor.SetOfficer(Guid.CreateVersion7(), ["verification_officer"]);
        var handler = new WithdrawCaseDocumentHandler(_store, _cases, actor, TimeProvider.System);
        var ex = await Assert.ThrowsAsync<GdddException>(() => handler.HandleAsync(new WithdrawCaseDocumentCommand(CaseId, _document.Id), CancellationToken.None));
        Assert.Equal(ErrorCodes.AuthRequired, ex.Code);
    }
}

public sealed class SignDecisionHandlerTests
{
    private static readonly DateTimeOffset StampedAt = new(2026, 12, 13, 2, 0, 0, TimeSpan.Zero);

    private readonly FakeStore _store = new();
    private readonly FakeStorage _storage = new();
    private readonly FakeSigner _signer = new();
    private readonly ActorContext _actor = new();

    public SignDecisionHandlerTests() => _actor.SetSystem("grpc-internal");

    private SignDecisionDocumentHandler Handler(long max = InternalFileLimits.GrpcDefaultMessageBytes) =>
        new(_signer, _storage, _store, new InternalFileLimits { DecisionPdfMaxBytes = max }, _actor, TimeProvider.System);

    private static SignDecisionDocumentCommand Command(Guid caseId, Guid historyId, string key = "khoa-1", byte[]? pdf = null) =>
        new(caseId, historyId, Guid.CreateVersion7(), pdf ?? TestPdf.Create("phieu quyet dinh"), "phieu.pdf", key);

    [Fact]
    public async Task Signs_stores_and_audits_with_certificate_serial()
    {
        var caseId = Guid.CreateVersion7();
        var history = Guid.CreateVersion7();
        var result = await Handler().HandleAsync(Command(caseId, history), CancellationToken.None);

        Assert.Equal(DocumentRules.DecisionDocumentKey(caseId, history), result.Key);
        Assert.Equal(StampedAt, result.SignedAt);
        Assert.False(result.Replayed);
        Assert.Equal(SHA256.HashData(_storage.Objects[result.Key]), result.Sha256);
        var audit = Assert.Single(_store.Audits);
        Assert.Equal(SignDecisionDocumentHandler.AuditAction, audit.ActionCode);
        Assert.Equal(AuditSource.ServiceName, audit.SourceService);
        Assert.Equal(history, audit.TargetId);
        Assert.Equal("0a1b", audit.Details!["certificate_serial"]!.GetValue<string>());
        Assert.Contains("người quyết định", _signer.LastReason, StringComparison.Ordinal);
        Assert.Equal("phieu.pdf", _storage.Metadata[result.Key]["file-name"]);
    }

    [Theory]
    [InlineData("Phiếu tiếp nhận hồ sơ.pdf", "Phi%E1%BA%BFu%20ti%E1%BA%BFp%20nh%E1%BA%ADn%20h%E1%BB%93%20s%C6%A1.pdf")]
    [InlineData("thu-muc/../phieu.pdf", "phieu.pdf")]
    [InlineData(null, null)]
    [InlineData(" ", null)]
    public async Task File_name_is_percent_encoded_or_omitted(string? fileName, string? expected)
    {
        var command = Command(Guid.CreateVersion7(), Guid.CreateVersion7()) with { FileName = fileName };
        var result = await Handler().HandleAsync(command, CancellationToken.None);
        Assert.Equal(expected, _storage.Metadata[result.Key].GetValueOrDefault("file-name"));
    }

    [Fact]
    public async Task Too_long_encoded_file_name_is_omitted_not_failing()
    {
        var command = Command(Guid.CreateVersion7(), Guid.CreateVersion7()) with { FileName = new string('ệ', 100) + ".pdf" };
        var result = await Handler().HandleAsync(command, CancellationToken.None);
        Assert.False(_storage.Metadata[result.Key].ContainsKey("file-name"));
    }

    [Fact]
    public async Task Same_idempotency_key_returns_first_result_without_signing_again()
    {
        var command = Command(Guid.CreateVersion7(), Guid.CreateVersion7());
        var first = await Handler().HandleAsync(command, CancellationToken.None);
        var second = await Handler().HandleAsync(command, CancellationToken.None);

        Assert.True(second.Replayed);
        Assert.Equal(first.Key, second.Key);
        Assert.Equal(first.Sha256, second.Sha256);
        Assert.Equal(first.SignedAt, second.SignedAt);
        Assert.Equal(1, _signer.Calls);
        Assert.Single(_store.Audits);
    }

    [Fact]
    public async Task Other_idempotency_key_for_same_decision_is_duplicate()
    {
        var caseId = Guid.CreateVersion7();
        var history = Guid.CreateVersion7();
        await Handler().HandleAsync(Command(caseId, history, "khoa-1"), CancellationToken.None);
        var ex = await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(Command(caseId, history, "khoa-2"), CancellationToken.None));
        Assert.Equal(ErrorCodes.ConflictDuplicate, ex.Code);
    }

    [Fact]
    public async Task Concurrent_winner_is_returned_when_put_races()
    {
        var command = Command(Guid.CreateVersion7(), Guid.CreateVersion7());
        var winner = await new SignDecisionDocumentHandler(_signer, new FakeStorage(), new FakeStore(), new InternalFileLimits(), _actor, TimeProvider.System)
            .HandleAsync(command, CancellationToken.None);
        var meta = new Dictionary<string, string>
        {
            ["idempotency-key-sha256"] = Convert.ToHexStringLower(SHA256.HashData("khoa-1"u8)),
            ["content-sha256"] = Convert.ToHexStringLower(winner.Sha256),
            ["signed-at"] = StampedAt.ToString("O"),
        };
        _storage.RaceWinner = (winner.Key, [1, 2, 3], meta);

        var result = await Handler().HandleAsync(command, CancellationToken.None);
        Assert.True(result.Replayed);
        Assert.Equal(winner.Sha256, result.Sha256);
        Assert.Empty(_store.Audits);
    }

    [Fact]
    public async Task Failed_audit_save_deletes_signed_object()
    {
        _store.FailSave = true;
        await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(Command(Guid.CreateVersion7(), Guid.CreateVersion7()), CancellationToken.None));
        Assert.Empty(_storage.Objects);
    }

    [Fact]
    public async Task Invalid_input_is_rejected_before_signing()
    {
        var tooLarge = await Assert.ThrowsAsync<GdddException>(() => Handler(max: 10).HandleAsync(Command(Guid.CreateVersion7(), Guid.CreateVersion7()), CancellationToken.None));
        Assert.Equal(ErrorCodes.ValidationFailed, tooLarge.Code);

        var notPdf = await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(Command(Guid.CreateVersion7(), Guid.CreateVersion7(), pdf: TestPdf.Png), CancellationToken.None));
        Assert.Equal(ErrorCodes.ValidationFailed, notPdf.Code);

        var noKey = await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(Command(Guid.CreateVersion7(), Guid.CreateVersion7(), key: " "), CancellationToken.None));
        Assert.Equal(ErrorCodes.IdempotencyKeyRequired, noKey.Code);

        var noCase = await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(Command(Guid.Empty, Guid.CreateVersion7()), CancellationToken.None));
        Assert.Equal(ErrorCodes.ValidationFailed, noCase.Code);
        Assert.Equal(0, _signer.Calls);
    }

    private sealed class FakeSigner : IDecisionDocumentSigner
    {
        public int Calls { get; private set; }

        public string LastReason { get; private set; } = string.Empty;

        public Task<DecisionSignature> SignAsync(byte[] pdf, string reason, CancellationToken cancellationToken)
        {
            Calls++;
            LastReason = reason;
            return Task.FromResult(new DecisionSignature([.. pdf, .. "%ky"u8.ToArray()], "to-chuc-gia-lap", "0a1b", "CN=TO CHUC GIA LAP", StampedAt, "CN=TSA GIA LAP"));
        }
    }
}

public sealed class StoreRestrictionScanHandlerTests
{
    private readonly FakeStore _store = new();
    private readonly FakeStorage _storage = new();
    private readonly ActorContext _actor = new();

    public StoreRestrictionScanHandlerTests() => _actor.SetSystem("grpc-internal");

    private StoreRestrictionScanHandler Handler(long max = InternalFileLimits.GrpcDefaultMessageBytes) =>
        new(_storage, _store, new InternalFileLimits { RestrictionScanMaxBytes = max }, _actor, TimeProvider.System);

    private static StoreRestrictionScanCommand Command(Guid restriction, byte[] content, string key = "scan-1", string? mime = "application/pdf") =>
        new(restriction, content, mime, "van-ban.pdf", Guid.CreateVersion7(), key);

    [Fact]
    public async Task Stores_with_sha256_and_audit()
    {
        var restriction = Guid.CreateVersion7();
        var pdf = TestPdf.Create("van ban ngan chan");
        var result = await Handler().HandleAsync(Command(restriction, pdf), CancellationToken.None);

        Assert.StartsWith("restriction-scans/" + restriction.ToString("D") + "/", result.Key, StringComparison.Ordinal);
        Assert.Equal(SHA256.HashData(pdf), result.Sha256);
        Assert.Equal(pdf, _storage.Objects[result.Key]);
        var audit = Assert.Single(_store.Audits);
        Assert.Equal(StoreRestrictionScanHandler.AuditAction, audit.ActionCode);
        Assert.Equal("parcel_restriction", audit.TargetType);
        Assert.Equal(AuditSource.ServiceName, audit.SourceService);
    }

    [Fact]
    public async Task Replay_returns_same_key_and_changed_content_is_key_reuse()
    {
        var restriction = Guid.CreateVersion7();
        var first = await Handler().HandleAsync(Command(restriction, TestPdf.Create("a")), CancellationToken.None);
        var again = await Handler().HandleAsync(Command(restriction, TestPdf.Create("a")), CancellationToken.None);
        Assert.True(again.Replayed);
        Assert.Equal(first.Key, again.Key);
        Assert.Equal(1, _storage.Puts);

        var ex = await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(Command(restriction, TestPdf.Create("b")), CancellationToken.None));
        Assert.Equal(ErrorCodes.IdempotencyKeyReused, ex.Code);

        var other = await Handler().HandleAsync(Command(restriction, TestPdf.Create("b"), key: "scan-2"), CancellationToken.None);
        Assert.NotEqual(first.Key, other.Key);
    }

    [Fact]
    public async Task Size_type_and_mime_are_checked()
    {
        var restriction = Guid.CreateVersion7();
        var large = await Assert.ThrowsAsync<GdddException>(() => Handler(max: 20).HandleAsync(Command(restriction, TestPdf.Create()), CancellationToken.None));
        Assert.Equal("too_large", large.Details![0].Issue);

        var unknown = await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(Command(restriction, "xin chao"u8.ToArray()), CancellationToken.None));
        Assert.Equal("unsupported_type", unknown.Details![0].Issue);

        var mismatch = await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(Command(restriction, TestPdf.Png, mime: "application/pdf"), CancellationToken.None));
        Assert.Equal("mismatch", mismatch.Details![0].Issue);

        var png = await Handler().HandleAsync(Command(restriction, TestPdf.Png, key: "png", mime: "image/png"), CancellationToken.None);
        Assert.NotNull(png.Key);
        Assert.Equal("image/png", _store.Audits[^1].Details!["mime_type"]!.GetValue<string>());
    }

    [Fact]
    public async Task Failed_audit_save_deletes_object()
    {
        _store.FailSave = true;
        await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(Command(Guid.CreateVersion7(), TestPdf.Create()), CancellationToken.None));
        Assert.Empty(_storage.Objects);
    }
}
