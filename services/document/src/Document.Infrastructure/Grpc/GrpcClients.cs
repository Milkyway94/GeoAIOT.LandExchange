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
                p.HasDelegationId && Guid.TryParse(p.DelegationId, out var delegation) ? delegation : null))]);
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

/// <summary>Ngữ cảnh truy cập của cán bộ, đọc từ identity-service ở MỖI yêu cầu (AC-005).</summary>
public interface IOfficerAccessProvider
{
    /// <summary>Ngữ cảnh của cán bộ.</summary>
    Task<GetOfficerAccessContextResponse> GetAsync(Guid officerId, CancellationToken cancellationToken);
}

/// <summary>Gọi <c>gddd.identity.v1.AccessService/GetOfficerAccessContext</c>.</summary>
public sealed class GrpcOfficerAccessProvider(AccessService.AccessServiceClient client) : IOfficerAccessProvider
{
    /// <inheritdoc />
    public async Task<GetOfficerAccessContextResponse> GetAsync(Guid officerId, CancellationToken cancellationToken)
    {
        try
        {
            return await client.GetOfficerAccessContextAsync(
                new GetOfficerAccessContextRequest { OfficerId = officerId.ToString("D") }, cancellationToken: cancellationToken);
        }
        catch (RpcException ex)
        {
            throw GrpcErrors.FromRpcException(ex);
        }
    }
}
