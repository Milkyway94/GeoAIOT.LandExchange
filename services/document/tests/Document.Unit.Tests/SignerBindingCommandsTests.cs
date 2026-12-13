using Gddd.Document.Application;
using Gddd.Document.Application.Signing;
using Gddd.Document.Domain;
using Gddd.Errors;

namespace Gddd.Document.Tests;

/// <summary>Khai, thu hồi gắn chứng thư cán bộ (docs/04 QT-SB1–QT-SB5, task T2.5g). Dữ liệu giả lập.</summary>
public sealed class SignerBindingCommandsTests
{
    private static readonly Guid Admin = Guid.CreateVersion7();
    private static readonly Guid Officer = Guid.CreateVersion7();

    private readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 13, 8, 0, 0, TimeSpan.Zero));
    private readonly FakeSigningStore _store = new();
    private readonly FakeProvider _provider = new();
    private readonly FakeCertificateSource _certificates = new();
    private readonly FakeOfficers _officers = new();

    public SignerBindingCommandsTests()
    {
        _officers.Active.Add(Officer);
        _officers.Active.Add(Admin);
        _certificates.Results["officer-valid"] = new CertificateInspection(null, Facts("1a2b"));
        _certificates.Results["officer-valid-2"] = new CertificateInspection(null, Facts("3c4d"));
        _certificates.Results["officer-revoked"] = new CertificateInspection("certificate_revoked", null);
    }

    private CertificateFacts Facts(string serial) =>
        new(serial, "CN=CA GIA LAP", "CN=CAN BO GIA LAP", _time.Now.AddYears(-1), _time.Now.AddYears(1));

    private SignerBindingCommands Commands(Guid actorId, bool manager = true)
    {
        var actor = new ActorContext();
        actor.SetOfficer(actorId, manager ? ["system_admin"] : ["verification_officer"], manager ? [SignerBindingCommands.UserManagePermission] : []);
        return new SignerBindingCommands(_store, _provider, _certificates, _officers, actor, _time);
    }

    private static SignerBindingDeclaration Declaration(string signerRef = "officer-valid", Guid? officer = null, string provider = "ca_mock") =>
        new(officer ?? Officer, provider, signerRef, "Quyết định giao chứng thư giả lập");

    [Fact]
    public async Task Declare_stores_certificate_from_provider_and_audits_in_same_save()
    {
        var view = await Commands(Admin).DeclareAsync(Declaration(), CancellationToken.None);

        var b = view.Binding;
        Assert.Equal((Officer, Admin, "1a2b", SignerCertificateBinding.StatusActive, 1), (b.OfficerId, b.DeclaredBy, b.CertificateSerial, b.Status, b.Version));
        Assert.Equal("CN=CA GIA LAP", b.CertificateIssuer);
        var audit = Assert.Single(_store.Audits);
        Assert.Equal(SignerBindingCommands.DeclareAction, audit.ActionCode);
        Assert.Equal(b.Id, audit.TargetId);
        Assert.True(audit.IsSensitive);
        Assert.Equal(1, _store.Saves);
    }

    [Fact]
    public async Task Cannot_declare_for_self_or_without_user_manage()
    {
        var self = await Assert.ThrowsAsync<GdddException>(() => Commands(Admin).DeclareAsync(Declaration(officer: Admin), CancellationToken.None));
        var noPermission = await Assert.ThrowsAsync<GdddException>(() => Commands(Admin, manager: false).DeclareAsync(Declaration(), CancellationToken.None));

        Assert.Equal(ErrorCodes.PermissionDenied, self.Code);
        Assert.Equal(ErrorCodes.PermissionDenied, noPermission.Code);
        Assert.Empty(_store.Bindings);
        Assert.Empty(_store.Audits);
    }

    [Fact]
    public async Task Unusable_certificate_unknown_officer_and_unknown_provider_are_refused()
    {
        var revoked = await Assert.ThrowsAsync<GdddException>(() => Commands(Admin).DeclareAsync(Declaration("officer-revoked"), CancellationToken.None));
        var missing = await Assert.ThrowsAsync<GdddException>(() => Commands(Admin).DeclareAsync(Declaration("khong-co"), CancellationToken.None));
        var officer = await Assert.ThrowsAsync<GdddException>(() => Commands(Admin).DeclareAsync(Declaration(officer: Guid.CreateVersion7()), CancellationToken.None));
        var provider = await Assert.ThrowsAsync<GdddException>(() => Commands(Admin).DeclareAsync(Declaration(provider: "ca_khac"), CancellationToken.None));

        Assert.Equal(ErrorCodes.SignerCertificateNotRegistered, revoked.Code);
        Assert.Equal(ErrorCodes.SignerCertificateNotRegistered, missing.Code);
        Assert.Equal(("provider_signer_ref", "certificate_revoked"), (revoked.Details![0].Field, revoked.Details[0].Issue));
        Assert.Equal(("provider_signer_ref", ISignerCertificateSource.NotFoundAtProvider), (missing.Details![0].Field, missing.Details[0].Issue));
        Assert.Equal(ErrorCodes.NotFound, officer.Code);
        Assert.Equal(("provider_code", "unknown_provider"), (provider.Details![0].Field, provider.Details[0].Issue));
        Assert.Empty(_store.Bindings);
    }

    [Fact]
    public async Task Same_certificate_or_account_cannot_be_bound_twice_while_active()
    {
        await Commands(Admin).DeclareAsync(Declaration(), CancellationToken.None);

        var again = await Assert.ThrowsAsync<GdddException>(() => Commands(Admin).DeclareAsync(Declaration(), CancellationToken.None));

        Assert.Equal(ErrorCodes.ConflictDuplicate, again.Code);
        Assert.Single(_store.Bindings);
        Assert.Single(_store.Audits);
    }

    [Fact]
    public async Task Revoke_needs_matching_version_and_happens_once()
    {
        var b = (await Commands(Admin).DeclareAsync(Declaration(), CancellationToken.None)).Binding;

        var stale = await Assert.ThrowsAsync<GdddException>(() => Commands(Admin).RevokeAsync(b.Id, 7, "Chuyển công tác", CancellationToken.None));
        Assert.Equal(ErrorCodes.ConflictStaleVersion, stale.Code);

        var revoked = (await Commands(Admin).RevokeAsync(b.Id, 1, "Chuyển công tác", CancellationToken.None)).Binding;
        Assert.Equal((SignerCertificateBinding.StatusRevoked, Admin, 2), (revoked.Status, revoked.RevokedBy, revoked.Version));
        Assert.Equal(SignerBindingCommands.RevokeAction, _store.Audits[^1].ActionCode);

        var audits = _store.Audits.Count;
        var twice = await Assert.ThrowsAsync<GdddException>(() => Commands(Admin).RevokeAsync(b.Id, 2, "Lần nữa", CancellationToken.None));
        Assert.Equal(ErrorCodes.ConflictDuplicate, twice.Code);
        Assert.Equal(("status", "already_revoked"), (twice.Details![0].Field, twice.Details[0].Issue));

        // Thao tác lặp mang If-Match của lần đầu (đã cũ): vẫn already_revoked, không phải CONFLICT_STALE_VERSION (QT-SB5).
        var repeated = await Assert.ThrowsAsync<GdddException>(() => Commands(Admin).RevokeAsync(b.Id, 1, "Chuyển công tác", CancellationToken.None));
        Assert.Equal(ErrorCodes.ConflictDuplicate, repeated.Code);
        Assert.Equal("already_revoked", repeated.Details![0].Issue);
        Assert.Equal(audits, _store.Audits.Count);

        var unknown = await Assert.ThrowsAsync<GdddException>(() => Commands(Admin).RevokeAsync(Guid.CreateVersion7(), 1, "x", CancellationToken.None));
        Assert.Equal(ErrorCodes.NotFound, unknown.Code);

        // Sau thu hồi được khai lại cùng chứng thư (chỉ mục duy nhất chỉ áp cho dòng active).
        await Commands(Admin).DeclareAsync(Declaration(), CancellationToken.None);
        Assert.Equal(2, _store.Bindings.Count);
    }

    [Fact]
    public async Task Officer_without_user_manage_only_lists_own_bindings()
    {
        await Commands(Admin).DeclareAsync(Declaration(), CancellationToken.None);
        _officers.Active.Add(Guid.Empty);
        var other = Guid.CreateVersion7();
        _officers.Active.Add(other);
        await Commands(Admin).DeclareAsync(Declaration("officer-valid-2", other), CancellationToken.None);

        var (all, total) = await Commands(Admin).ListAsync(null, null, PageRequest.From(null, null), CancellationToken.None);
        var (own, ownTotal) = await Commands(Officer, manager: false).ListAsync(other, null, PageRequest.From(null, null), CancellationToken.None);

        Assert.Equal(2, total);
        Assert.Equal(2, all.Count);
        Assert.Equal(1, ownTotal);
        Assert.Equal(Officer, Assert.Single(own).Binding.OfficerId);
    }
}
