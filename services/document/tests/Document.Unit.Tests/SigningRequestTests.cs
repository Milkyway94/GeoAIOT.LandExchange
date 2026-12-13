using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Gddd.Document.Application;
using Gddd.Document.Application.Signing;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Signing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Gddd.Document.Tests;

/// <summary>
/// Vòng đời yêu cầu ký từ xa (docs/04 QT-SR1–QT-SR8, task T2.5g theo hợp đồng T2.C11). Nhà cung cấp, identity-service
/// và CSDL là giả lập trong bộ nhớ; dữ liệu là dữ liệu giả lập.
/// </summary>
public sealed class SigningRequestTests
{
    private const string NationalId = "001099000123";
    private static readonly Guid Officer = Guid.CreateVersion7();
    private static readonly Guid Citizen = Guid.CreateVersion7();

    private readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 13, 8, 0, 0, TimeSpan.Zero));
    private readonly FakeSigningStore _store = new();
    private readonly FakeProvider _provider = new();
    private readonly FakeInspector _inspector = new();
    private readonly FakeCitizenSigners _citizens = new();
    private readonly SigningRequestOptions _options = new();

    public SigningRequestTests()
    {
        _provider.Clock = () => _time.Now;
        _citizens.Identities[Citizen] = new CitizenSignerIdentity(NationalId, true);
        _provider.Accounts.Add(NationalId);
    }

    private SigningRequestCommands Commands(ActorContext actor) =>
        new(_store, _provider, _inspector, _citizens, actor, Options.Create(_options), _time, NullLogger<SigningRequestCommands>.Instance);

    private static ActorContext AsCitizen(Guid? id = null)
    {
        var actor = new ActorContext();
        actor.SetCitizen(id ?? Citizen);
        return actor;
    }

    private static ActorContext AsOfficer(Guid? id = null)
    {
        var actor = new ActorContext();
        actor.SetOfficer(id ?? Officer, ["verification_officer"]);
        return actor;
    }

    private static SigningRequestInput Input(string note = "Duyệt hồ sơ giả lập", string? display = null, Guid? bindingId = null, string? version = "4") =>
        new(new SignedObjectKeys("case.approve", "transaction_case", "0193b7c2-0000-7000-8000-00000000c001", version),
            new JsonObject { ["note"] = note }, display, bindingId);

    private static byte[] Digest(SigningRequestInput input) =>
        new SignedAction(input.Target.ActionCode, input.Target.TargetType, input.Target.TargetId, input.Target.TargetVersion, input.Body).Digest();

    private SignerCertificateBinding Bind(Guid officer, string signerRef, DateTimeOffset? validTo = null)
    {
        var binding = SignerCertificateBinding.Declare(
            officer, "ca_mock", signerRef,
            new CertificateFacts("1a2b" + _store.Bindings.Count.ToString("x", System.Globalization.CultureInfo.InvariantCulture), "CN=CA GIA LAP", "CN=CAN BO GIA LAP",
                _time.Now.AddYears(-1), validTo ?? _time.Now.AddYears(1)),
            Guid.CreateVersion7(), "Căn cứ giả lập", _time.Now);
        _store.Bindings.Add(binding);
        _provider.Accounts.Add(signerRef);
        return binding;
    }

    [Fact]
    public async Task Citizen_request_sends_hash_of_jcs_with_national_id_and_stays_pending()
    {
        var input = Input();
        var result = await Commands(AsCitizen()).CreateAsync(input, CancellationToken.None);

        Assert.True(result.Created);
        var r = result.Request;
        Assert.Equal(SigningRequestStatus.PendingStatus, r.Status);
        Assert.Equal(Citizen, r.CitizenId);
        Assert.Null(r.OfficerId);
        Assert.Null(r.BindingId);
        Assert.Equal(Digest(input), r.SignedDigest);
        Assert.Equal(SHA256.HashData(r.CanonicalJson), r.SignedDigest);
        Assert.Equal("jcs-v1", r.CanonicalizationVersion);
        Assert.Equal(_time.Now.AddMinutes(5), r.ExpiresAt);
        Assert.Equal("Duyệt hồ sơ", r.DisplayText);
        var sent = Assert.Single(_provider.Created);
        Assert.Equal(NationalId, sent.SignerRef);
        Assert.Equal(r.SignedDigest, sent.Digest);
        Assert.Equal(TimeSpan.FromMinutes(5), sent.ExpiresIn);
        Assert.Single(_store.Requests);
    }

    [Fact]
    public async Task Same_signer_same_digest_returns_pending_request_without_new_invitation()
    {
        var first = await Commands(AsCitizen()).CreateAsync(Input(), CancellationToken.None);
        var again = await Commands(AsCitizen()).CreateAsync(Input(), CancellationToken.None);

        Assert.False(again.Created);
        Assert.Equal(first.Request.Id, again.Request.Id);
        Assert.Single(_provider.Created);

        var other = await Commands(AsCitizen()).CreateAsync(Input("Nội dung khác"), CancellationToken.None);
        Assert.True(other.Created);
        Assert.Equal(2, _provider.Created.Count);
    }

    [Fact]
    public async Task Concurrent_click_losing_the_unique_index_cancels_its_invitation_and_returns_winner()
    {
        var input = Input();
        var winner = SigningRequest.Create(
            SignatureSigner.Citizen(Citizen), null, "ca_mock", "sr-thang", input.Target,
            new SignedAction(input.Target.ActionCode, input.Target.TargetType, input.Target.TargetId, input.Target.TargetVersion, input.Body).ToCanonicalJson(),
            "jcs-v1", "Duyệt hồ sơ", _time.Now, _time.Now.AddMinutes(5));
        _store.RaceWinner = winner;

        var result = await Commands(AsCitizen()).CreateAsync(input, CancellationToken.None);

        Assert.False(result.Created);
        Assert.Equal(winner.Id, result.Request.Id);
        Assert.Single(_provider.Cancelled);
    }

    [Fact]
    public async Task Poll_until_signed_returns_provider_signature_id_and_canonical_serial()
    {
        var created = (await Commands(AsCitizen()).CreateAsync(Input(), CancellationToken.None)).Request;
        var commands = Commands(AsCitizen());

        _time.Now = _time.Now.AddSeconds(2);
        Assert.Equal(SigningRequestStatus.PendingStatus, (await commands.GetAsync(created.Id, CancellationToken.None)).Status);

        _provider.States[created.ProviderRequestRef] = new ProviderSignStatus("signed", "sig-nha-cung-cap-1", null);
        _inspector.Results["sig-nha-cung-cap-1"] = new SignatureInspection(true, null, "1a2b3c", _time.Now);
        var signed = await commands.GetAsync(created.Id, CancellationToken.None);

        Assert.Equal(SigningRequestStatus.SignedStatus, signed.Status);
        Assert.Equal("sig-nha-cung-cap-1", signed.SignatureId);
        Assert.Equal("1a2b3c", signed.CertificateSerial);
        Assert.Equal(_time.Now, signed.CompletedAt);
        Assert.Null(signed.StatusReason);
        var call = Assert.Single(_inspector.Calls);
        Assert.Equal(created.SignedDigest, call.Digest);
        Assert.Equal(Citizen, call.Signer.CitizenId);

        // Trạng thái cuối không đổi nữa, không hỏi nhà cung cấp.
        _provider.Down = true;
        Assert.Equal(SigningRequestStatus.SignedStatus, (await commands.GetAsync(created.Id, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task Signature_record_not_matching_is_rejected_as_provider_mismatch_without_signature_id()
    {
        var created = (await Commands(AsCitizen()).CreateAsync(Input(), CancellationToken.None)).Request;
        _provider.States[created.ProviderRequestRef] = new ProviderSignStatus("signed", "sig-lech", null);
        _inspector.Results["sig-lech"] = new SignatureInspection(false, "signer_mismatch", null, null);

        var result = await Commands(AsCitizen()).GetAsync(created.Id, CancellationToken.None);

        Assert.Equal((SigningRequestStatus.RejectedStatus, SigningRequestReasons.ProviderMismatch), (result.Status, result.StatusReason));
        Assert.Null(result.SignatureId);
        Assert.Null(result.CertificateSerial);
    }

    [Theory]
    [InlineData("signer_identity_unverifiable", "signer_identity_unverifiable")]
    [InlineData("signer_mismatch", "provider_mismatch")]
    [InlineData("digest_mismatch", "provider_mismatch")]
    [InlineData("signature_not_found", "provider_mismatch")]
    public async Task Inspection_failure_maps_to_status_reason_qt_sr6(string inspectionReason, string expected)
    {
        // QT-SR6, QT-SR10 (task T2.C13): QT-SIG6 bước c tách thành signer_identity_unverifiable, lệch khác vẫn provider_mismatch.
        var created = (await Commands(AsCitizen()).CreateAsync(Input(), CancellationToken.None)).Request;
        _provider.States[created.ProviderRequestRef] = new ProviderSignStatus("signed", "sig-kiem", null);
        _inspector.Results["sig-kiem"] = new SignatureInspection(false, inspectionReason, null, null);

        var result = await Commands(AsCitizen()).GetAsync(created.Id, CancellationToken.None);

        Assert.Equal((SigningRequestStatus.RejectedStatus, expected), (result.Status, result.StatusReason));
        Assert.Null(result.SignatureId);
        Assert.Null(result.CertificateSerial);
        Assert.Matches("^[a-z][a-z0-9_]*$", result.StatusReason!);
    }

    [Theory]
    [InlineData("declined_by_signer", "declined_by_signer")]
    [InlineData("declined", "declined_by_signer")]
    [InlineData("policy", "provider_rejected")]
    [InlineData(null, "provider_rejected")]
    public async Task Rejection_maps_to_machine_reason(string? providerReason, string expected)
    {
        var created = (await Commands(AsCitizen()).CreateAsync(Input(), CancellationToken.None)).Request;
        _provider.States[created.ProviderRequestRef] = new ProviderSignStatus("rejected", null, providerReason);

        var result = await Commands(AsCitizen()).GetAsync(created.Id, CancellationToken.None);

        Assert.Equal((SigningRequestStatus.RejectedStatus, expected), (result.Status, result.StatusReason));
    }

    [Fact]
    public async Task Provider_expired_and_local_timeout_both_end_as_expired_unconfirmed()
    {
        var a = (await Commands(AsCitizen()).CreateAsync(Input("a"), CancellationToken.None)).Request;
        var b = (await Commands(AsCitizen()).CreateAsync(Input("b"), CancellationToken.None)).Request;
        _provider.States[a.ProviderRequestRef] = new ProviderSignStatus("expired", null, null);

        Assert.Equal(SigningRequestStatus.ExpiredStatus, (await Commands(AsCitizen()).GetAsync(a.Id, CancellationToken.None)).Status);
        Assert.Empty(_provider.Cancelled);

        _time.Now = b.ExpiresAt;
        var expired = await Commands(AsCitizen()).GetAsync(b.Id, CancellationToken.None);
        Assert.Equal((SigningRequestStatus.ExpiredStatus, SigningRequestReasons.ExpiredUnconfirmed), (expired.Status, expired.StatusReason));
        Assert.Equal(b.ProviderRequestRef, Assert.Single(_provider.Cancelled));
    }

    [Fact]
    public async Task Provider_down_before_expiry_is_unavailable_and_request_stays_pending()
    {
        var created = (await Commands(AsCitizen()).CreateAsync(Input(), CancellationToken.None)).Request;
        _provider.Down = true;

        var ex = await Assert.ThrowsAsync<GdddException>(() => Commands(AsCitizen()).GetAsync(created.Id, CancellationToken.None));

        Assert.Equal(ErrorCodes.IntegrationUnavailable, ex.Code);
        Assert.True(created.IsPending);
    }

    [Fact]
    public async Task Sweep_expires_overdue_requests_even_when_provider_is_down()
    {
        var created = (await Commands(AsCitizen()).CreateAsync(Input(), CancellationToken.None)).Request;
        var fresh = (await Commands(AsCitizen()).CreateAsync(Input("mới"), CancellationToken.None)).Request;
        _time.Now = created.ExpiresAt.AddSeconds(1);
        _provider.Down = true;
        var system = new ActorContext();
        system.SetSystem("signing-request-expiry");

        // Yêu cầu "mới" tạo cùng lúc nên cũng quá hạn; tạo thêm một yêu cầu sau mốc để thấy nó không bị đụng.
        _provider.Down = false;
        var later = (await Commands(AsCitizen()).CreateAsync(Input("sau"), CancellationToken.None)).Request;
        _provider.Down = true;

        var done = await Commands(system).SweepOverdueAsync(100, CancellationToken.None);

        Assert.Equal(2, done);
        Assert.Equal(SigningRequestStatus.ExpiredStatus, created.Status);
        Assert.Equal(SigningRequestStatus.ExpiredStatus, fresh.Status);
        Assert.True(later.IsPending);
    }

    [Fact]
    public async Task Signature_confirmed_after_local_deadline_is_not_accepted()
    {
        var created = (await Commands(AsCitizen()).CreateAsync(Input(), CancellationToken.None)).Request;
        _time.Now = created.ExpiresAt.AddMinutes(1);
        _provider.States[created.ProviderRequestRef] = new ProviderSignStatus("signed", "sig-tre", null);
        _inspector.Results["sig-tre"] = new SignatureInspection(true, null, "1a", created.ExpiresAt.AddSeconds(30));

        var result = await Commands(AsCitizen()).GetAsync(created.Id, CancellationToken.None);

        Assert.Equal(SigningRequestStatus.ExpiredStatus, result.Status);
        Assert.Null(result.SignatureId);
    }

    [Fact]
    public async Task Other_signer_cannot_read_the_request()
    {
        var created = (await Commands(AsCitizen()).CreateAsync(Input(), CancellationToken.None)).Request;

        var asOtherCitizen = await Assert.ThrowsAsync<GdddException>(() => Commands(AsCitizen(Guid.CreateVersion7())).GetAsync(created.Id, CancellationToken.None));
        var asOfficer = await Assert.ThrowsAsync<GdddException>(() => Commands(AsOfficer(Citizen)).GetAsync(created.Id, CancellationToken.None));

        Assert.Equal(ErrorCodes.NotFound, asOtherCitizen.Code);
        Assert.Equal(ErrorCodes.NotFound, asOfficer.Code);
    }

    [Fact]
    public async Task Ttl_is_capped_by_provider_expiry()
    {
        _provider.ProviderExpiresAt = _time.Now.AddMinutes(2);
        var r = (await Commands(AsCitizen()).CreateAsync(Input(), CancellationToken.None)).Request;
        Assert.Equal(_time.Now.AddMinutes(2), r.ExpiresAt);
    }

    [Fact]
    public async Task Citizen_without_provider_account_is_signer_certificate_not_registered()
    {
        _provider.Accounts.Clear();
        var ex = await Assert.ThrowsAsync<GdddException>(() => Commands(AsCitizen()).CreateAsync(Input(), CancellationToken.None));
        Assert.Equal(ErrorCodes.SignerCertificateNotRegistered, ex.Code);
        Assert.Equal("provider_account_not_found", Assert.Single(ex.Details!).Issue);
        Assert.Empty(_store.Requests);
    }

    [Fact]
    public async Task Inactive_or_unknown_citizen_is_permission_denied()
    {
        _citizens.Identities[Citizen] = new CitizenSignerIdentity(NationalId, false);
        var inactive = await Assert.ThrowsAsync<GdddException>(() => Commands(AsCitizen()).CreateAsync(Input(), CancellationToken.None));
        var unknown = await Assert.ThrowsAsync<GdddException>(() => Commands(AsCitizen(Guid.CreateVersion7())).CreateAsync(Input(), CancellationToken.None));
        Assert.Equal(ErrorCodes.PermissionDenied, inactive.Code);
        Assert.Equal(ErrorCodes.PermissionDenied, unknown.Code);
        Assert.Empty(_provider.Created);
    }

    [Fact]
    public async Task Active_citizen_without_national_id_is_permission_denied_no_signer_identity()
    {
        // QT-SR3 bổ sung T2.C12: tài khoản ACTIVE mà identity-service không trả số định danh; không gửi gì cho nhà cung cấp.
        _citizens.Identities[Citizen] = new CitizenSignerIdentity(null, true);
        var ex = await Assert.ThrowsAsync<GdddException>(() => Commands(AsCitizen()).CreateAsync(Input(), CancellationToken.None));
        Assert.Equal(ErrorCodes.PermissionDenied, ex.Code);
        Assert.Equal(("signer", "no_signer_identity"), (ex.Details![0].Field, ex.Details[0].Issue));
        Assert.Empty(_provider.Created);
        Assert.Empty(_store.Requests);
    }

    [Theory]
    [InlineData("cancelled_by_relying_party", "cancelled_by_relying_party")]
    [InlineData("expired_unconfirmed", "expired_unconfirmed")]
    [InlineData(null, "expired_unconfirmed")]
    [InlineData("ly_do_la", "expired_unconfirmed")]
    public void Provider_expiry_reason_maps_to_status_reason_catalog(string? providerReason, string expected) =>
        Assert.Equal(expected, SigningRequestCommands.MapExpiry(providerReason));

    [Theory]
    [InlineData("declined_by_signer", "declined_by_signer")]
    [InlineData("declined", "declined_by_signer")]
    [InlineData("provider_rejected", "provider_rejected")]
    [InlineData("ly_do_la", "provider_rejected")]
    [InlineData(null, "provider_rejected")]
    public void Provider_rejection_reason_maps_to_status_reason_catalog(string? providerReason, string expected) =>
        Assert.Equal(expected, SigningRequestCommands.MapRejection(providerReason));

    [Fact]
    public async Task Citizen_sending_binding_id_or_body_with_signature_is_validation_error()
    {
        var binding = await Assert.ThrowsAsync<GdddException>(() => Commands(AsCitizen()).CreateAsync(Input(bindingId: Guid.CreateVersion7()), CancellationToken.None));
        Assert.Equal(("binding_id", "not_allowed"), (binding.Details![0].Field, binding.Details[0].Issue));

        var input = Input() with { Body = new JsonObject { ["note"] = "x", ["signature"] = new JsonObject { ["signature_id"] = "a" } } };
        var signature = await Assert.ThrowsAsync<GdddException>(() => Commands(AsCitizen()).CreateAsync(input, CancellationToken.None));
        Assert.Equal(("signed_object.body", "signature_not_allowed"), (signature.Details![0].Field, signature.Details[0].Issue));
        Assert.Empty(_provider.Created);
    }

    [Fact]
    public async Task Officer_uses_latest_valid_binding_by_default_or_the_chosen_one()
    {
        Bind(Officer, "officer-cu", _time.Now.AddMonths(2));
        var latest = Bind(Officer, "officer-moi", _time.Now.AddYears(2));
        Bind(Officer, "officer-het-han", _time.Now.AddDays(-1));

        var byDefault = (await Commands(AsOfficer()).CreateAsync(Input("a"), CancellationToken.None)).Request;
        Assert.Equal(latest.Id, byDefault.BindingId);
        Assert.Equal("officer-moi", _provider.Created[^1].SignerRef);
        Assert.Equal(Officer, byDefault.OfficerId);
        Assert.Null(byDefault.CitizenId);

        var chosenBinding = _store.Bindings[0];
        var chosen = (await Commands(AsOfficer()).CreateAsync(Input("b", bindingId: chosenBinding.Id), CancellationToken.None)).Request;
        Assert.Equal(chosenBinding.Id, chosen.BindingId);
        Assert.Equal("officer-cu", _provider.Created[^1].SignerRef);
    }

    [Fact]
    public async Task Officer_without_usable_binding_is_signer_certificate_not_registered()
    {
        var none = await Assert.ThrowsAsync<GdddException>(() => Commands(AsOfficer()).CreateAsync(Input(), CancellationToken.None));
        Assert.Equal(ErrorCodes.SignerCertificateNotRegistered, none.Code);
        Assert.Equal(("signer", "no_active_binding"), (none.Details![0].Field, none.Details[0].Issue));

        var expired = Bind(Officer, "officer-het-han", _time.Now.AddDays(-1));
        var revoked = Bind(Officer, "officer-thu-hoi");
        revoked.Revoke(Guid.CreateVersion7(), "Thu hồi giả lập", _time.Now);
        var someoneElse = Bind(Guid.CreateVersion7(), "officer-nguoi-khac");
        foreach (var id in new[] { expired.Id, revoked.Id, someoneElse.Id })
        {
            var ex = await Assert.ThrowsAsync<GdddException>(() => Commands(AsOfficer()).CreateAsync(Input(bindingId: id), CancellationToken.None));
            Assert.Equal(ErrorCodes.SignerCertificateNotRegistered, ex.Code);
            Assert.Equal(("binding_id", "not_usable"), (ex.Details![0].Field, ex.Details[0].Issue));
        }

        Assert.Empty(_provider.Created);
    }

    [Fact]
    public async Task Custom_display_text_is_kept()
    {
        var r = (await Commands(AsCitizen()).CreateAsync(Input(display: "Nộp hồ sơ HS-GIA-LAP-01"), CancellationToken.None)).Request;
        Assert.Equal("Nộp hồ sơ HS-GIA-LAP-01", r.DisplayText);
        Assert.Equal("Nộp hồ sơ HS-GIA-LAP-01", _provider.Created[0].DisplayText);
    }

    [Fact]
    public void Domain_transitions_are_one_way()
    {
        var r = SigningRequest.Create(SignatureSigner.Citizen(Citizen), null, "ca_mock", "sr-1",
            new SignedObjectKeys("case.submit", "transaction_case", "x", null), "{}"u8.ToArray(), "jcs-v1", null, _time.Now, _time.Now.AddMinutes(5));
        r.MarkSigned("sig-1", "ab", null, _time.Now);
        Assert.Equal(2, r.Version);
        Assert.Throws<InvalidOperationException>(() => r.Expire(_time.Now));
        Assert.Throws<ArgumentException>(() => SigningRequest.Create(SignatureSigner.Officer(Officer), null, "ca_mock", "sr-2",
            new SignedObjectKeys("case.submit", "transaction_case", "x", null), "{}"u8.ToArray(), "jcs-v1", null, _time.Now, _time.Now.AddMinutes(5)));
        Assert.Throws<ArgumentException>(() => r.MarkSigned("sig", "00AB", null, _time.Now));
    }
}
