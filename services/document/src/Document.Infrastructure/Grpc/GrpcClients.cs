using Gddd.Document.Application;
using Gddd.Errors;
using Gddd.Identity.V1;
using Gddd.Transaction.V1;
using Grpc.Core;
using CaseState = Gddd.Document.Domain.CaseState;
using CaseType = Gddd.Document.Domain.CaseType;
using ProtoCaseState = Gddd.Common.V1.CaseState;
using ProtoCaseType = Gddd.Common.V1.CaseType;

namespace Gddd.Document.Infrastructure.Grpc;

/// <summary>
/// Khoá kiểm quyền của hồ sơ qua <c>gddd.transaction.v1.CaseAccessService</c> (transaction-service).
/// document-service không đọc schema transaction hay shared (ADR-001 hệ quả 1).
/// </summary>
public sealed class GrpcCaseAccessDirectory(CaseAccessService.CaseAccessServiceClient client) : ICaseAccessDirectory
{
    /// <inheritdoc />
    public async Task<CaseAccess?> FindAsync(Guid caseId, CancellationToken cancellationToken)
    {
        GetCaseAccessContextResponse response;
        try
        {
            response = await client.GetCaseAccessContextAsync(
                new GetCaseAccessContextRequest { CaseId = caseId.ToString("D") }, cancellationToken: cancellationToken);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
        catch (RpcException ex)
        {
            throw GrpcErrors.FromRpcException(ex);
        }

        return new CaseAccess(
            Guid.Parse(response.CaseId),
            response.CaseCode,
            ToCaseType(response.CaseType),
            ToCaseState(response.State),
            response.AdminUnitCode,
            response.HasCreatedByCitizenId && Guid.TryParse(response.CreatedByCitizenId, out var creator) ? creator : null,
            [.. response.Parties.Select(p => new CaseParty(
                p.HasCitizenId && Guid.TryParse(p.CitizenId, out var citizen) ? citizen : null,
                p.HasDelegationId && Guid.TryParse(p.DelegationId, out var delegation) ? delegation : null))],
            response.CompletedAt?.ToDateTimeOffset(),
            response.DecisionIssuedAt?.ToDateTimeOffset(),
            Guid.TryParse(response.ParcelId, out var parcel) ? parcel : null,
            response.HasCreatedViaDelegationId && Guid.TryParse(response.CreatedViaDelegationId, out var viaDelegation) ? viaDelegation : null);
    }

    /// <summary>Đổi enum proto sang miền; UNSPECIFIED là lỗi hợp đồng.</summary>
    public static CaseType ToCaseType(ProtoCaseType value) => value switch
    {
        ProtoCaseType.Transfer => CaseType.Transfer,
        ProtoCaseType.Gift => CaseType.Gift,
        ProtoCaseType.Mortgage => CaseType.Mortgage,
        ProtoCaseType.Inheritance => CaseType.Inheritance,
        ProtoCaseType.Lease => CaseType.Lease,
        _ => throw new GdddException(ErrorCodes.InternalError, "transaction-service trả hình thức giao dịch không xác định."),
    };

    /// <summary>Đổi enum miền sang proto.</summary>
    public static ProtoCaseType ToProto(CaseType value) => value switch
    {
        CaseType.Transfer => ProtoCaseType.Transfer,
        CaseType.Gift => ProtoCaseType.Gift,
        CaseType.Mortgage => ProtoCaseType.Mortgage,
        CaseType.Inheritance => ProtoCaseType.Inheritance,
        CaseType.Lease => ProtoCaseType.Lease,
        _ => ProtoCaseType.Unspecified,
    };

    /// <summary>Đổi trạng thái hồ sơ; UNSPECIFIED là lỗi hợp đồng.</summary>
    public static CaseState ToCaseState(ProtoCaseState value) => value switch
    {
        ProtoCaseState.Draft => CaseState.Draft,
        ProtoCaseState.Submitted => CaseState.Submitted,
        ProtoCaseState.Received => CaseState.Received,
        ProtoCaseState.Verifying => CaseState.Verifying,
        ProtoCaseState.PendingLeaderApproval => CaseState.PendingLeaderApproval,
        ProtoCaseState.Published => CaseState.Published,
        ProtoCaseState.DepositHeld => CaseState.DepositHeld,
        ProtoCaseState.ContractSigning => CaseState.ContractSigning,
        ProtoCaseState.Registering => CaseState.Registering,
        ProtoCaseState.Completed => CaseState.Completed,
        ProtoCaseState.AwaitingSupplement => CaseState.AwaitingSupplement,
        ProtoCaseState.Suspended => CaseState.Suspended,
        ProtoCaseState.Rejected => CaseState.Rejected,
        ProtoCaseState.Returned => CaseState.Returned,
        ProtoCaseState.Cancelled => CaseState.Cancelled,
        _ => throw new GdddException(ErrorCodes.InternalError, "transaction-service trả trạng thái hồ sơ không xác định."),
    };
}

/// <summary>Cán bộ tra theo claim sub của token.</summary>
/// <param name="OfficerId">officer.id.</param>
/// <param name="Access">Ngữ cảnh truy cập (vai trò, phạm vi), đọc mới ở mỗi yêu cầu (AC-005).</param>
/// <param name="SessionActive">Phiên sid còn hiệu lực; null khi không gửi sid.</param>
public sealed record OfficerResolution(Guid OfficerId, GetOfficerAccessContextResponse Access, bool? SessionActive);

/// <summary>Ngữ cảnh truy cập của cán bộ, đọc từ identity-service ở MỖI yêu cầu (AC-005).</summary>
public interface IOfficerAccessProvider
{
    /// <summary>Cán bộ theo officer.external_id (claim sub); null khi identity-service không biết cán bộ này.</summary>
    Task<OfficerResolution?> ResolveByExternalIdAsync(string externalId, string? sessionId, CancellationToken cancellationToken);
}

/// <summary>Gọi <c>gddd.identity.v1.AccessService/GetOfficerAccessContextByExternalId</c> (T2.C2).</summary>
public sealed class GrpcOfficerAccessProvider(AccessService.AccessServiceClient client) : IOfficerAccessProvider
{
    /// <inheritdoc />
    public async Task<OfficerResolution?> ResolveByExternalIdAsync(string externalId, string? sessionId, CancellationToken cancellationToken)
    {
        var request = new GetOfficerAccessContextByExternalIdRequest { ExternalId = externalId };
        if (!string.IsNullOrEmpty(sessionId))
        {
            request.Sid = sessionId;
        }

        GetOfficerAccessContextByExternalIdResponse response;
        try
        {
            response = await client.GetOfficerAccessContextByExternalIdAsync(request, cancellationToken: cancellationToken);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
        catch (RpcException ex)
        {
            throw GrpcErrors.FromRpcException(ex);
        }

        var access = response.AccessContext
            ?? throw new GdddException(ErrorCodes.InternalError, "identity-service trả ngữ cảnh cán bộ rỗng.");
        if (!Guid.TryParse(access.OfficerId, out var officerId))
        {
            throw new GdddException(ErrorCodes.InternalError, "identity-service trả officer_id không hợp lệ.");
        }

        return new OfficerResolution(officerId, access, response.HasSessionActive ? response.SessionActive : null);
    }
}

/// <summary>Công dân tra theo claim vneid_subject_id của token.</summary>
/// <param name="CitizenId">citizen.id.</param>
/// <param name="IsActive">account_status = active.</param>
public sealed record CitizenResolution(Guid CitizenId, bool IsActive);

/// <summary>Tra công dân qua identity-service.</summary>
public interface ICitizenDirectory
{
    /// <summary>Công dân theo vneid_subject_id; null khi chưa có (chưa đăng nhập lần đầu qua identity-service).</summary>
    Task<CitizenResolution?> ResolveBySubjectAsync(string vneidSubjectId, CancellationToken cancellationToken);
}

/// <summary>Gọi <c>gddd.identity.v1.AccessService/ResolveCitizenBySubject</c> (T2.C2, CC-106).</summary>
public sealed class GrpcCitizenDirectory(AccessService.AccessServiceClient client) : ICitizenDirectory
{
    /// <inheritdoc />
    public async Task<CitizenResolution?> ResolveBySubjectAsync(string vneidSubjectId, CancellationToken cancellationToken)
    {
        ResolveCitizenBySubjectResponse response;
        try
        {
            response = await client.ResolveCitizenBySubjectAsync(
                new ResolveCitizenBySubjectRequest { VneidSubjectId = vneidSubjectId }, cancellationToken: cancellationToken);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
        catch (RpcException ex)
        {
            throw GrpcErrors.FromRpcException(ex);
        }

        return Guid.TryParse(response.CitizenId, out var citizenId)
            ? new CitizenResolution(citizenId, response.AccountStatus == AccountStatus.Active)
            : throw new GdddException(ErrorCodes.InternalError, "identity-service trả citizen_id không hợp lệ.");
    }
}


/// <summary>Kiểm uỷ quyền công dân qua identity-service (AccessService.CheckDelegation).</summary>
public sealed class GrpcDelegationChecker(AccessService.AccessServiceClient client) : IDelegationChecker
{
    /// <inheritdoc />
    public async Task<DelegationCheck> CheckAsync(
        Guid principalCitizenId, Guid agentCitizenId, string action, Guid? parcelId, CancellationToken cancellationToken)
    {
        var request = new CheckDelegationRequest
        {
            PrincipalCitizenId = principalCitizenId.ToString("D"),
            AgentCitizenId = agentCitizenId.ToString("D"),
            Action = action,
        };
        if (parcelId is { } parcel)
        {
            request.ParcelId = parcel.ToString("D");
        }

        try
        {
            var response = await client.CheckDelegationAsync(request, cancellationToken: cancellationToken).ConfigureAwait(false);
            return new DelegationCheck(
                response.Allowed,
                response.HasDelegationId && Guid.TryParse(response.DelegationId, out var id) ? id : null);
        }
        catch (RpcException ex)
        {
            throw GrpcErrors.FromRpcException(ex);
        }
    }
}
