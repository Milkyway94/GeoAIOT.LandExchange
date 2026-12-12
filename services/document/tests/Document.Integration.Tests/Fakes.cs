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

    public override AsyncUnaryCall<GetOfficerAccessContextResponse> GetOfficerAccessContextAsync(GetOfficerAccessContextRequest request, CallOptions options)
    {
        if (request.OfficerId == TestData.SystemAdmin.ToString("D"))
        {
            return Calls.Ok(Context(TestData.SystemAdmin, "system_admin", canViewContent: false, cityWide: true));
        }

        if (request.OfficerId == TestData.Verifier.ToString("D"))
        {
            return Calls.Ok(Context(TestData.Verifier, "verification_officer", canViewContent: true));
        }

        if (request.OfficerId == TestData.Receiver.ToString("D"))
        {
            return Calls.Ok(Context(TestData.Receiver, "receiving_officer", canViewContent: true));
        }

        if (request.OfficerId == TestData.LockedOfficer.ToString("D"))
        {
            return Calls.Ok(new GetOfficerAccessContextResponse { OfficerId = request.OfficerId, AccountStatus = AccountStatus.Locked });
        }

        return Calls.Fail<GetOfficerAccessContextResponse>(StatusCode.NotFound);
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
