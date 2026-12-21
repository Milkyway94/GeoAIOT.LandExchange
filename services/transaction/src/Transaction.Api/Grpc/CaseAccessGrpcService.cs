using Gddd.DataScope;
using Gddd.Errors;
using Gddd.Transaction.V1;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Microsoft.EntityFrameworkCore;
using Transaction.Application;
using Transaction.Infrastructure.Integration;
using Cm = Gddd.Common.V1;

namespace Transaction.Api.Grpc;

/// <summary>
/// gddd.transaction.v1.CaseAccessService: notification-service hỏi ai liên quan đến hồ sơ để gửi thông báo
/// (services-go/notification đọc created_by_citizen_id và parties.citizen_id); identity-service hỏi công dân còn hồ sơ
/// chưa kết thúc không (HasOpenCases, T2.C2). Chỉ trả mã định danh và số đếm, không trả họ tên hay số định danh.
/// </summary>
public sealed class CaseAccessGrpcService(ITransactionDb db) : CaseAccessService.CaseAccessServiceBase
{
    /// <inheritdoc />
    public override async Task<GetCaseAccessContextResponse> GetCaseAccessContext(GetCaseAccessContextRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        if (!Guid.TryParse(request.CaseId, out var id))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("case_id", "invalid")]);
        }

        var c = await db.Cases.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, context.CancellationToken)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var parties = await db.Parties.AsNoTracking().Where(p => p.CaseId == id).OrderBy(p => p.CreatedAt).ToListAsync(context.CancellationToken);
        var response = new GetCaseAccessContextResponse
        {
            CaseId = c.Id.ToString("D"),
            CaseCode = c.CaseCode,
            CaseType = ProtoEnums.From<Domain.CaseType, Cm.CaseType>(c.CaseType),
            State = ProtoEnums.From<Domain.CaseState, Cm.CaseState>(c.State),
            ParcelId = c.ParcelId.ToString("D"),
            AdminUnitCode = c.AdminUnitCode,
            Version = c.Version,
        };
        if (c.RegistryBranchId is { } branch)
        {
            response.RegistryBranchId = branch.ToString("D");
        }

        if (c.CreatedByCitizenId is { } creator)
        {
            response.CreatedByCitizenId = creator.ToString("D");
        }

        if (c.CreatedViaDelegationId is { } delegation)
        {
            response.CreatedViaDelegationId = delegation.ToString("D");
        }

        await FillRetentionStartsAsync(c.Id, c.State, response, context.CancellationToken);
        foreach (var p in parties)
        {
            var item = new CasePartyRef
            {
                Id = p.Id.ToString("D"),
                Role = ProtoEnums.From<Domain.CasePartyRole, Cm.CasePartyRole>(p.Role),
                PartyKind = ProtoEnums.From<Domain.PartyKind, Cm.PartyKind>(p.PartyKind),
            };
            if (p.CitizenId is { } cid)
            {
                item.CitizenId = cid.ToString("D");
            }

            if (p.OrganizationId is { } oid)
            {
                item.OrganizationId = oid.ToString("D");
            }

            if (p.DelegationId is { } did)
            {
                item.DelegationId = did.ToString("D");
            }

            response.Parties.Add(item);
        }

        return response;
    }

    /// <summary>Hành động là quyết định hành chính về nội dung hồ sơ (return không tính, QT-RT8).</summary>
    public static readonly string[] DecisionActions = ["approve", "reject", "leader_approve"];

    /// <summary>
    /// completed_at và decision_issued_at (task T4.C1, docs/04 QT-RT8) lấy từ case_state_history, không từ thời điểm gọi.
    /// completed_at: occurred_at của dòng vào completed, chỉ khi hồ sơ đang ở completed. decision_issued_at: occurred_at của
    /// dòng gần nhất có action_code approve hoặc reject; tính cả leader_approve (duyệt cấp hai là quyết định cuối cùng, dòng
    /// approve trước đó chỉ chuyển pending_leader_approval). CẦN CHỐT: T4.5-DECISION-LEADER-APPROVE — chú thích proto chỉ
    /// nêu approve, reject.
    /// </summary>
    private async Task FillRetentionStartsAsync(Guid caseId, Domain.CaseState state, GetCaseAccessContextResponse response, CancellationToken cancellationToken)
    {
        if (state == Domain.CaseState.Completed)
        {
            var completed = await db.History.AsNoTracking()
                .Where(h => h.CaseId == caseId && h.ToState == Domain.CaseState.Completed)
                .OrderByDescending(h => h.Seq).Select(h => (DateTimeOffset?)h.OccurredAt).FirstOrDefaultAsync(cancellationToken);
            if (completed is { } at)
            {
                response.CompletedAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(at);
            }
        }

        var decided = await db.History.AsNoTracking()
            .Where(h => h.CaseId == caseId && DecisionActions.Contains(h.ActionCode))
            .OrderByDescending(h => h.Seq).Select(h => (DateTimeOffset?)h.OccurredAt).FirstOrDefaultAsync(cancellationToken);
        if (decided is { } decidedAt)
        {
            response.DecisionIssuedAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(decidedAt);
        }
    }

    /// <inheritdoc />
    public override async Task<HasOpenCasesResponse> HasOpenCases(HasOpenCasesRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        if (!Guid.TryParse(request.CitizenId, out var citizenId))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("citizen_id", "invalid")]);
        }

        var count = await OpenCaseQueries.CountForCitizenAsync(db, citizenId, context.CancellationToken);
        return new HasOpenCasesResponse { HasOpenCases = count > 0, OpenCaseCount = count };
    }
}

/// <summary>
/// Gắn ngữ cảnh tài khoản dịch vụ cho lời gọi gRPC nội bộ và đổi GdddException sang RpcException theo
/// contracts/proto/LOI.md. CẦN CHỐT: T0.5-INTERNAL-AUTH — xác thực giữa service chưa chốt; cổng gRPC không mở ra gateway.
/// </summary>
public sealed class InternalCallInterceptor : Interceptor
{
    /// <summary>Tên tiến trình.</summary>
    public const string ProcessName = "grpc-internal";

    /// <inheritdoc />
    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request,
        ServerCallContext context,
        UnaryServerMethod<TRequest, TResponse> continuation)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(continuation);
        var services = context.GetHttpContext().RequestServices;
        services.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.ForServiceAccount(ProcessName));
        var actor = services.GetRequiredService<ActorContext>();
        actor.SetSystem(ProcessName);
        actor.RequestId = context.GetHttpContext().TraceIdentifier;
        try
        {
            return await continuation(request, context);
        }
        catch (GdddException ex)
        {
            throw GrpcErrors.ToRpcException(ex);
        }
        catch (Exception ex) when (ex is not RpcException && DatabaseErrors.TryTranslate(ex, out var translated))
        {
            throw GrpcErrors.ToRpcException(translated);
        }
    }
}
