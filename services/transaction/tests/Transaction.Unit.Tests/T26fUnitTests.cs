using System.Text.Json.Nodes;
using Gddd.Document.V1;
using Gddd.Errors;
using Gddd.Signing;
using Grpc.Core;
using Microsoft.Extensions.Options;
using Transaction.Application;
using Transaction.Domain;
using Transaction.Infrastructure.Integration;

namespace Transaction.Unit.Tests;

/// <summary>Nhóm thứ 3 của mã hồ sơ (docs/03 mục 2.2, docs/04 QT-C4a, task T2.6f).</summary>
public sealed class CaseCodeSheetGroupTests
{
    [Theory]
    [InlineData("25", "025")]
    [InlineData("025", "025")]
    [InlineData(" 25 ", "025")]
    [InlineData("08", "008")]
    [InlineData("1", "001")]
    [InlineData("999", "999")]
    [InlineData("000999", "999")]
    public void Normalizes(string sheet, string expected)
    {
        Assert.True(CaseCode.TryNormalizeSheetGroup(sheet, out var group));
        Assert.Equal(expected, group);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0")]
    [InlineData("000")]
    [InlineData("1000")]
    [InlineData("1024")]
    [InlineData("42a")]
    [InlineData("GL01")]
    [InlineData("-5")]
    [InlineData("+5")]
    [InlineData("1 2")]
    [InlineData("١٢")]
    public void RejectsUnsupported(string? sheet) => Assert.False(CaseCode.TryNormalizeSheetGroup(sheet, out _));

    [Fact]
    public void Format_UsesNormalizedGroup() => Assert.Equal("CT-NK-025-001", CaseCode.Format("CT", "NK", "0025", 1));
}

/// <summary>Vai trò thẩm quyền ghi vào actor_role_code (docs/06 AC-060, task T2.6f).</summary>
public sealed class AuthorityRolesTests
{
    private static readonly string[] Receiving = ["case.list", "case.read", "case.intake", "case.reject"];
    private static readonly string[] Verification = ["case.list", "case.read", "case.verify.claim", "case.approve", "case.reject"];
    private static readonly string[] Leader = ["case.read", "case.approve", "case.approve.dual", "case.reject", "case.intake"];

    [Theory]
    [InlineData("case.approve", "verification_officer")]
    [InlineData("case.reject", "receiving_officer")]
    [InlineData("case.intake", "receiving_officer")]
    [InlineData("case.approve.dual", "unit_leader")]
    public void ChoosesFirstRoleInFixedOrderHavingPermission(string permission, string expected)
    {
        // Thứ tự đưa vào cố ý khác thứ tự AC-060 và khác thứ tự chữ cái.
        IReadOnlyList<OfficerRoleGrant> roles =
        [
            new("unit_leader", Leader), new("verification_officer", Verification), new("receiving_officer", Receiving),
        ];
        Assert.Equal(expected, AuthorityRoles.Choose(roles, permission));
    }

    [Fact]
    public void VerifierAndLeader_ApproveIsVerifier_DualIsLeader()
    {
        IReadOnlyList<OfficerRoleGrant> roles = [new("unit_leader", Leader), new("verification_officer", Verification)];
        Assert.Equal("verification_officer", AuthorityRoles.Choose(roles, "case.approve"));
        Assert.Equal("unit_leader", AuthorityRoles.Choose(roles, "case.approve.dual"));
    }

    [Fact]
    public void EmptyPermissionCodes_SingleRole_UsesThatRole() =>
        Assert.Equal("verification_officer", AuthorityRoles.Choose([new("verification_officer", [])], "case.approve"));

    [Fact]
    public void EmptyPermissionCodes_ManyRoles_DoesNotGuess() =>
        Assert.Null(AuthorityRoles.Choose([new("receiving_officer", []), new("verification_officer", [])], "case.approve"));

    [Fact]
    public void ActorContext_RecordsRoleOfLastRequiredPermission()
    {
        var actor = new ActorContext();
        actor.SetOfficer(Guid.CreateVersion7(),
            [new OfficerRoleGrant("receiving_officer", Receiving), new OfficerRoleGrant("verification_officer", Verification)],
            [.. Receiving, .. Verification], [CaseType.Transfer]);
        Assert.Null(actor.ActorRoleCode);
        actor.Require("case.approve");
        Assert.Equal("verification_officer", actor.ActorRoleCode);
        actor.Require("case.intake");
        Assert.Equal("receiving_officer", actor.ActorRoleCode);
    }

    [Fact]
    public void ActorContext_CitizenAndSystemCodes()
    {
        var citizen = new ActorContext();
        citizen.SetCitizen(Guid.CreateVersion7());
        Assert.Equal("citizen", citizen.ActorRoleCode);
        var system = new ActorContext();
        system.SetSystem("transaction-timers");
        Assert.Equal("service_account", system.ActorRoleCode);
    }
}

/// <summary>Bước kiểm chữ ký (docs/04 QT-SIG1–QT-SIG5) và client gRPC VerifySignature, trên CallInvoker giả (task T2.6f).</summary>
public sealed class SignatureVerificationTests
{
    private static readonly Guid CaseId = Guid.Parse("0195f200-0000-7000-8000-0000000000f1");
    private static readonly Guid PersonId = Guid.Parse("0195f200-0000-7000-8000-0000000000f2");

    private static SignedRequest Request(string? ifMatch = "\"3\"") => new("S-1", "SERIAL-1", new JsonObject
    {
        ["reject_reason_code"] = "no_certificate",
        ["signature"] = new JsonObject { ["signature_id"] = "S-1", ["certificate_serial"] = "SERIAL-1" },
    }, ifMatch);

    private static GrpcSignatureVerifier Verifier(FakeCallInvoker invoker) =>
        new(new DocumentService.DocumentServiceClient(invoker), Options.Create(new ServiceEndpointsOptions()));

    private sealed class StubVerifier(SignatureCheck result) : ISignatureVerifier
    {
        public int Calls { get; private set; }

        public Task<SignatureCheck> VerifyAsync(SignedRequest signature, Signer signer, SignedAction action, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(result);
        }
    }

    private static ActorContext Officer()
    {
        var actor = new ActorContext();
        actor.SetOfficer(PersonId, ["verification_officer"], ["case.reject"], [CaseType.Transfer]);
        return actor;
    }

    [Fact]
    public async Task Gate_Invalid_Throws403_WithReasonInDetails()
    {
        var gate = new SignatureGate(new StubVerifier(new SignatureCheck(false, "signer_mismatch")), Officer());
        var ex = await Assert.ThrowsAsync<GdddException>(() => gate.VerifyAsync(Request(), "case.reject", CaseId, CancellationToken.None));
        Assert.Equal(ErrorCodes.AuthSignatureInvalid, ex.Code);
        Assert.Equal("signer_mismatch", Assert.Single(ex.Details!).Issue);
    }

    [Fact]
    public async Task Gate_Missing_ThrowsRequired_WithoutCalling()
    {
        var stub = new StubVerifier(new SignatureCheck(true, null));
        var gate = new SignatureGate(stub, Officer());
        var ex = await Assert.ThrowsAsync<GdddException>(() => gate.VerifyAsync(null, "case.reject", CaseId, CancellationToken.None));
        Assert.Equal(ErrorCodes.AuthSignatureRequired, ex.Code);
        Assert.Equal(0, stub.Calls);
    }

    [Theory]
    [InlineData("\"007\"")]
    [InlineData("*")]
    public async Task Gate_BadIfMatch_ThrowsValidation_WithoutCalling(string ifMatch)
    {
        var stub = new StubVerifier(new SignatureCheck(true, null));
        var gate = new SignatureGate(stub, Officer());
        var ex = await Assert.ThrowsAsync<GdddException>(() => gate.VerifyAsync(Request(ifMatch), "case.reject", CaseId, CancellationToken.None));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        Assert.Equal(0, stub.Calls);
    }

    [Fact]
    public async Task Gate_Valid_ReturnsSignatureId()
    {
        var gate = new SignatureGate(new StubVerifier(new SignatureCheck(true, null)), Officer());
        Assert.Equal("S-1", await gate.VerifyAsync(Request(), "case.reject", CaseId, CancellationToken.None));
    }

    [Fact]
    public async Task Client_SendsOfficerSignedObjectAndDigest()
    {
        var invoker = new FakeCallInvoker();
        invoker.On<VerifySignatureRequest, VerifySignatureResponse>("VerifySignature", _ => new VerifySignatureResponse { Valid = false, FailureReason = "digest_mismatch" });
        var action = SignatureGate.BuildAction(Request(), "case.reject", CaseId);

        var result = await Verifier(invoker).VerifyAsync(Request(), new Signer(PersonId, null), action, CancellationToken.None);

        Assert.False(result.Valid);
        Assert.Equal("digest_mismatch", result.FailureReason);
        var sent = Assert.IsType<VerifySignatureRequest>(Assert.Single(invoker.Requests));
        Assert.Equal(PersonId.ToString("D"), sent.OfficerId);
        Assert.Equal(string.Empty, sent.CitizenId);
        Assert.Equal("case.reject", sent.SignedObject.ActionCode);
        Assert.Equal("transaction_case", sent.SignedObject.TargetType);
        Assert.Equal(CaseId.ToString("D"), sent.SignedObject.TargetId);
        Assert.Equal("3", sent.SignedObject.TargetVersion);
        Assert.Equal("{\"reject_reason_code\":\"no_certificate\"}", sent.SignedObject.BodyJson);

        // Bên nhận tuần tự hoá lại signed_object phải ra đúng signed_digest (docs/09 mục 9.4a).
        var o = sent.SignedObject;
        Assert.Equal(sent.SignedDigest.ToByteArray(),
            new SignedAction(o.ActionCode, o.TargetType, o.TargetId, o.TargetVersion, JsonNode.Parse(o.BodyJson)!.AsObject()).Digest());
    }

    [Fact]
    public void Client_Citizen_NoTargetVersion()
    {
        var request = Request(null);
        var sent = GrpcSignatureVerifier.BuildRequest(request, new Signer(null, PersonId), SignatureGate.BuildAction(request, "case.submit", CaseId));
        Assert.Equal(PersonId.ToString("D"), sent.CitizenId);
        Assert.Equal(string.Empty, sent.OfficerId);
        Assert.False(sent.SignedObject.HasTargetVersion);
    }

    [Fact]
    public void Client_RequiresExactlyOneSigner() =>
        Assert.Throws<ArgumentException>(() => GrpcSignatureVerifier.BuildRequest(Request(), new Signer(PersonId, PersonId), SignatureGate.BuildAction(Request(), "case.reject", CaseId)));

    [Theory]
    [InlineData(StatusCode.Unavailable, ErrorCodes.IntegrationUnavailable)]
    [InlineData(StatusCode.DeadlineExceeded, ErrorCodes.IntegrationUnavailable)]
    [InlineData(StatusCode.Unimplemented, ErrorCodes.IntegrationUnavailable)]
    [InlineData(StatusCode.Internal, ErrorCodes.IntegrationUnavailable)]
    [InlineData(StatusCode.InvalidArgument, ErrorCodes.ValidationFailed)]
    public async Task Client_MapsRpcErrors(StatusCode status, string expected)
    {
        var invoker = new FakeCallInvoker();
        invoker.On<VerifySignatureRequest, VerifySignatureResponse>("VerifySignature", _ => throw new RpcException(new Status(status, "giả lập")));
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            Verifier(invoker).VerifyAsync(Request(), new Signer(PersonId, null), SignatureGate.BuildAction(Request(), "case.reject", CaseId), CancellationToken.None));
        Assert.Equal(expected, ex.Code);
    }
}

/// <summary>CallInvoker giả: trả lời theo tên phương thức, ghi lại thông điệp gửi đi.</summary>
internal sealed class FakeCallInvoker : CallInvoker
{
    private readonly Dictionary<string, Func<object, object>> _handlers = new(StringComparer.Ordinal);

    public List<object> Requests { get; } = [];

    public void On<TRequest, TResponse>(string method, Func<TRequest, TResponse> handler)
        where TResponse : class =>
        _handlers[method] = r => handler((TRequest)r);

    public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(
        Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request)
    {
        Requests.Add(request);
        Task<TResponse> response;
        try
        {
            response = _handlers.TryGetValue(method.Name, out var handler)
                ? Task.FromResult((TResponse)handler(request))
                : throw new RpcException(new Status(StatusCode.Unimplemented, method.Name));
        }
        catch (RpcException ex)
        {
            response = Task.FromException<TResponse>(ex);
        }

        return new AsyncUnaryCall<TResponse>(response, Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { });
    }

    public override TResponse BlockingUnaryCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request) =>
        throw new NotSupportedException();

    public override AsyncServerStreamingCall<TResponse> AsyncServerStreamingCall<TRequest, TResponse>(
        Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request) => throw new NotSupportedException();

    public override AsyncClientStreamingCall<TRequest, TResponse> AsyncClientStreamingCall<TRequest, TResponse>(
        Method<TRequest, TResponse> method, string? host, CallOptions options) => throw new NotSupportedException();

    public override AsyncDuplexStreamingCall<TRequest, TResponse> AsyncDuplexStreamingCall<TRequest, TResponse>(
        Method<TRequest, TResponse> method, string? host, CallOptions options) => throw new NotSupportedException();
}

/// <summary>Task T2.2h theo hợp đồng T2.C11: organization_rep (docs/06 AC-060) và details lỗi 400 của QT-SIG3.</summary>
public sealed class T22hUnitTests
{
    private static readonly Guid CitizenId = Guid.Parse("0195f000-0000-7000-8000-0000000c2201");
    private static readonly Guid Organization = Guid.Parse("0195f000-0000-7000-8000-0000000c2202");
    private static readonly Guid CaseId = Guid.Parse("0195f000-0000-7000-8000-0000000c2203");

    [Fact]
    public void Citizen_RepresentingOrganizationParty_IsOrganizationRep()
    {
        var actor = new ActorContext();
        actor.SetCitizen(CitizenId, Organization);
        Assert.Equal("citizen", actor.ActorRoleCode);

        Assert.True(actor.ActForOrganizationParty([Guid.NewGuid(), Organization]));
        Assert.Equal("organization_rep", actor.ActorRoleCode);
    }

    [Fact]
    public void Citizen_MissingEitherCondition_IsCitizen()
    {
        var noRepresentation = new ActorContext();
        noRepresentation.SetCitizen(CitizenId);
        Assert.False(noRepresentation.ActForOrganizationParty([Organization]));
        Assert.Equal("citizen", noRepresentation.ActorRoleCode);

        var noParty = new ActorContext();
        noParty.SetCitizen(CitizenId, Organization);
        Assert.False(noParty.ActForOrganizationParty([Guid.NewGuid()]));
        Assert.Equal("citizen", noParty.ActorRoleCode);
    }

    [Fact]
    public void Officer_NeverOrganizationRep()
    {
        var actor = new ActorContext();
        actor.SetOfficer(CitizenId, ["verification_officer"], ["case.reject"], [CaseType.Transfer]);
        Assert.False(actor.ActForOrganizationParty([Organization]));
    }

    [Theory]
    [InlineData("citizen_id", "conflicts_with_officer_id", "conflicts_with_officer_id")]
    [InlineData("target_version", "invalid_format", "invalid_argument")]
    [InlineData("officer_id", "conflicts_with_officer_id", "invalid_argument")]
    public async Task Client_InvalidArgument_DetailsFollowQtSig3(string field, string issue, string expected)
    {
        var invoker = new FakeCallInvoker();
        invoker.On<VerifySignatureRequest, VerifySignatureResponse>("VerifySignature",
            _ => throw GrpcErrors.ToRpcException(new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, issue)])));
        var request = new SignedRequest("S-1", "SERIAL-1", new JsonObject { ["confirm_declaration"] = true }, null);
        var verifier = new GrpcSignatureVerifier(new DocumentService.DocumentServiceClient(invoker), Options.Create(new ServiceEndpointsOptions()));

        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            verifier.VerifyAsync(request, new Signer(null, CitizenId), SignatureGate.BuildAction(request, "case.submit", CaseId), CancellationToken.None));

        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        var detail = Assert.Single(ex.Details!);
        Assert.Equal("signature", detail.Field);
        Assert.Equal(expected, detail.Issue);
    }

    [Fact]
    public async Task Client_InvalidArgument_WithoutStatusDetails_IsInvalidArgument()
    {
        var invoker = new FakeCallInvoker();
        invoker.On<VerifySignatureRequest, VerifySignatureResponse>("VerifySignature", _ => throw new RpcException(new Status(StatusCode.InvalidArgument, "giả lập")));
        var request = new SignedRequest("S-1", "SERIAL-1", new JsonObject(), null);
        var verifier = new GrpcSignatureVerifier(new DocumentService.DocumentServiceClient(invoker), Options.Create(new ServiceEndpointsOptions()));

        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            verifier.VerifyAsync(request, new Signer(null, CitizenId), SignatureGate.BuildAction(request, "case.submit", CaseId), CancellationToken.None));

        Assert.Equal(("signature", "invalid_argument"), (Assert.Single(ex.Details!).Field, ex.Details![0].Issue));
    }
}
