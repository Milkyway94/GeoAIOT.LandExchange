using System.Collections.Concurrent;
using Gddd.Common.V1;
using Gddd.Identity.V1;
using Gddd.Outbox;
using Gddd.Transaction.V1;
using Grpc.Core;

namespace Gddd.Document.Integration.Tests;

internal static class Calls
{
    public static AsyncUnaryCall<T> Ok<T>(T response) =>
        new(Task.FromResult(response), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { });

    public static AsyncUnaryCall<T> Fail<T>(StatusCode code) =>
        new(Task.FromException<T>(new RpcException(new Status(code, "giả lập"))), Task.FromResult(new Metadata()),
            () => new Status(code, "giả lập"), () => [], () => { });
}

/// <summary>Giả lập CaseAccessService của transaction-service. Hồ sơ là dữ liệu giả lập.</summary>
public sealed class FakeCaseAccessClient : CaseAccessService.CaseAccessServiceClient
{
    private readonly ConcurrentDictionary<string, GetCaseAccessContextResponse> _cases = new(StringComparer.Ordinal);

    /// <summary>Tạo hồ sơ giả lập do <paramref name="citizen"/> lập.</summary>
    public Guid Create(Guid citizen, CaseType type = CaseType.Transfer, CaseState state = CaseState.Draft)
    {
        var id = Guid.CreateVersion7();
        var response = new GetCaseAccessContextResponse
        {
            CaseId = id.ToString("D"),
            CaseCode = "HS-GIA-LAP-" + id.ToString("N")[^6..],
            CaseType = type,
            State = state,
            ParcelId = Guid.CreateVersion7().ToString("D"),
            AdminUnitCode = TestData.Ward,
            RegistryBranchId = Guid.CreateVersion7().ToString("D"),
            CreatedByCitizenId = citizen.ToString("D"),
            Version = 1,
        };
        _cases[response.CaseId] = response;
        return id;
    }

    public void SetState(Guid caseId, CaseState state) => _cases[caseId.ToString("D")].State = state;

    /// <summary>Mốc hoàn tất, ban hành quyết định (T4.C1, QT-RT8).</summary>
    public void SetFacts(Guid caseId, DateTimeOffset? completedAt, DateTimeOffset? decisionIssuedAt)
    {
        var response = _cases[caseId.ToString("D")];
        response.CompletedAt = completedAt is { } c ? Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(c) : null;
        response.DecisionIssuedAt = decisionIssuedAt is { } d ? Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(d) : null;
    }

    /// <summary>Đổi phường, xã của hồ sơ giả lập.</summary>
    public void SetWard(Guid caseId, string ward) => _cases[caseId.ToString("D")].AdminUnitCode = ward;

    /// <summary>Thêm một bên trực tiếp (không uỷ quyền) vào hồ sơ giả lập.</summary>
    public void AddParty(Guid caseId, Guid citizen) =>
        _cases[caseId.ToString("D")].Parties.Add(new CasePartyRef { Id = Guid.CreateVersion7().ToString("D"), CitizenId = citizen.ToString("D") });

    public override AsyncUnaryCall<GetCaseAccessContextResponse> GetCaseAccessContextAsync(GetCaseAccessContextRequest request, CallOptions options) =>
        _cases.TryGetValue(request.CaseId, out var found) ? Calls.Ok(found) : Calls.Fail<GetCaseAccessContextResponse>(StatusCode.NotFound);
}

/// <summary>Giả lập AccessService của identity-service. Cán bộ, vai trò là dữ liệu giả lập.</summary>
internal sealed class FakeAccessClient : AccessService.AccessServiceClient
{
    public static GetOfficerAccessContextResponse Context(Guid officer, string role, bool canViewContent, bool cityWide = false)
    {
        var response = new GetOfficerAccessContextResponse
        {
            OfficerId = officer.ToString("D"),
            AccountStatus = AccountStatus.Active,
            IsCityWide = cityWide,
            CanViewCaseContent = canViewContent,
        };
        response.Roles.Add(new OfficerRole { RoleCode = role, CanViewCaseContent = canViewContent, RequiresDataScope = !cityWide });
        if (!cityWide)
        {
            response.EffectiveAdminUnitCodes.Add(TestData.Ward);
        }

        return response;
    }

    public const string ActiveSid = "phien-kiem-thu";
    public const string RevokedSid = "phien-da-thu-hoi";
    public const string UnknownSubject = "vneid-chua-dang-nhap";

    public static string OfficerExternalId(Guid officer) => "kc-" + officer.ToString("N");

    public static string CitizenSubject(Guid citizen) => "vneid-" + citizen.ToString("N");

    public static string LockedCitizenSubject(Guid citizen) => "vneid-khoa-" + citizen.ToString("N");

    /// <summary>Cán bộ theo sub; phiên sid khác <see cref="ActiveSid"/> là đã thu hồi.</summary>
    public override AsyncUnaryCall<GetOfficerAccessContextByExternalIdResponse> GetOfficerAccessContextByExternalIdAsync(
        GetOfficerAccessContextByExternalIdRequest request, CallOptions options)
    {
        if (!request.ExternalId.StartsWith("kc-", StringComparison.Ordinal) || !Guid.TryParseExact(request.ExternalId[3..], "N", out var officer)
            || Lookup(officer.ToString("D")) is not { } context)
        {
            return Calls.Fail<GetOfficerAccessContextByExternalIdResponse>(StatusCode.NotFound);
        }

        var response = new GetOfficerAccessContextByExternalIdResponse { AccessContext = context };
        if (request.HasSid)
        {
            response.SessionActive = request.Sid == ActiveSid;
        }

        return Calls.Ok(response);
    }

    /// <summary>Công dân theo vneid_subject_id (dữ liệu giả lập).</summary>
    public override AsyncUnaryCall<ResolveCitizenBySubjectResponse> ResolveCitizenBySubjectAsync(ResolveCitizenBySubjectRequest request, CallOptions options)
    {
        var subject = request.VneidSubjectId;
        var locked = subject.StartsWith("vneid-khoa-", StringComparison.Ordinal);
        var raw = locked ? subject["vneid-khoa-".Length..] : subject.StartsWith("vneid-", StringComparison.Ordinal) ? subject["vneid-".Length..] : string.Empty;
        return Guid.TryParseExact(raw, "N", out var citizen)
            ? Calls.Ok(new ResolveCitizenBySubjectResponse { CitizenId = citizen.ToString("D"), AccountStatus = locked ? AccountStatus.Locked : AccountStatus.Active })
            : Calls.Fail<ResolveCitizenBySubjectResponse>(StatusCode.NotFound);
    }

    /// <summary>Số định danh giả lập của công dân thử (GetCitizenSignerIdentity, T2.C11). Không phải số thật.</summary>
    public static ConcurrentDictionary<Guid, string> NationalIds { get; } = new();

    /// <summary>Lời gọi GetCitizenSignerIdentity (đếm để kiểm không gọi thừa).</summary>
    public static int SignerIdentityCalls => _signerIdentityCalls;

    private static int _signerIdentityCalls;

    public override AsyncUnaryCall<GetCitizenSignerIdentityResponse> GetCitizenSignerIdentityAsync(GetCitizenSignerIdentityRequest request, CallOptions options)
    {
        Interlocked.Increment(ref _signerIdentityCalls);
        return Guid.TryParse(request.CitizenId, out var citizen) && NationalIds.TryGetValue(citizen, out var nationalId)
            ? Calls.Ok(new GetCitizenSignerIdentityResponse
            {
                CitizenId = request.CitizenId,
                NationalId = nationalId,
                FullName = "Công dân giả lập",
                AccountStatus = AccountStatus.Active,
            })
            : Calls.Fail<GetCitizenSignerIdentityResponse>(StatusCode.NotFound);
    }

    public override AsyncUnaryCall<BatchGetOfficerNamesResponse> BatchGetOfficerNamesAsync(BatchGetOfficerNamesRequest request, CallOptions options)
    {
        var response = new BatchGetOfficerNamesResponse();
        foreach (var id in request.OfficerIds.Where(id => Lookup(id) is not null))
        {
            response.Officers.Add(new OfficerName { OfficerId = id, FullName = "Cán bộ giả lập " + id[^2..], UnitName = "Chi nhánh giả lập" });
        }

        return Calls.Ok(response);
    }

    public override AsyncUnaryCall<GetOfficerAccessContextResponse> GetOfficerAccessContextAsync(GetOfficerAccessContextRequest request, CallOptions options) =>
        Lookup(request.OfficerId) is { } found ? Calls.Ok(found) : Calls.Fail<GetOfficerAccessContextResponse>(StatusCode.NotFound);

    private static GetOfficerAccessContextResponse? Lookup(string officerId)
    {
        var request = new GetOfficerAccessContextRequest { OfficerId = officerId };
        if (request.OfficerId == TestData.SystemAdmin.ToString("D"))
        {
            var admin = Context(TestData.SystemAdmin, "system_admin", canViewContent: false, cityWide: true);
            admin.PermissionCodes.Add("user.manage");
            return admin;
        }

        if (request.OfficerId == TestData.Verifier.ToString("D"))
        {
            // T4.13: cán bộ thẩm định có retention.read, template.read (docs/04 mục 3.19, 3.22).
            var verifier = Context(TestData.Verifier, "verification_officer", canViewContent: true);
            verifier.PermissionCodes.Add("retention.read");
            verifier.PermissionCodes.Add("template.read");
            return verifier;
        }

        if (request.OfficerId == TestData.Receiver.ToString("D"))
        {
            return Context(TestData.Receiver, "receiving_officer", canViewContent: true);
        }

        if (request.OfficerId == TestData.SecondAdmin.ToString("D"))
        {
            var admin = Context(TestData.SecondAdmin, "system_admin", canViewContent: false, cityWide: true);
            admin.PermissionCodes.Add("user.manage");
            return admin;
        }

        if (request.OfficerId == TestData.Leader.ToString("D") || request.OfficerId == TestData.FarLeader.ToString("D"))
        {
            var leader = Context(Guid.Parse(request.OfficerId), "unit_leader", canViewContent: true);
            if (request.OfficerId == TestData.FarLeader.ToString("D"))
            {
                leader.EffectiveAdminUnitCodes.Clear();
                leader.EffectiveAdminUnitCodes.Add(TestData.OtherWard);
            }

            leader.PermissionCodes.Add("retention.read");
            leader.PermissionCodes.Add("retention.destroy.confirm");
            leader.PermissionCodes.Add("template.read");
            leader.PermissionCodes.Add("template.publish");
            return leader;
        }

        if (request.OfficerId == TestData.ContentAdmin.ToString("D"))
        {
            // Có cả quyền soạn và phát hành để thử QT-TP2 (dữ liệu giả lập; thực tế admin không có template.publish).
            var admin = Context(TestData.ContentAdmin, "system_admin", canViewContent: false, cityWide: true);
            foreach (var code in new[] { "retention.read", "retention.policy.update", "template.read", "template.draft", "template.publish" })
            {
                admin.PermissionCodes.Add(code);
            }

            return admin;
        }

        if (request.OfficerId == TestData.LockedOfficer.ToString("D"))
        {
            return new GetOfficerAccessContextResponse { OfficerId = request.OfficerId, AccountStatus = AccountStatus.Locked };
        }

        return null;
    }
}

/// <summary>Bộ phát sự kiện trong bộ nhớ thay Kafka; relay outbox thật vẫn chạy.</summary>
public sealed class CapturingPublisher : IEventPublisher
{
    public ConcurrentQueue<OutboundEvent> Published { get; } = new();

    public Task PublishAsync(OutboundEvent message, CancellationToken cancellationToken)
    {
        Published.Enqueue(message);
        return Task.CompletedTask;
    }
}
