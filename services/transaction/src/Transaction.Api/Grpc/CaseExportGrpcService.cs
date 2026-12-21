using Gddd.DataScope;
using Gddd.Errors;
using Gddd.Transaction.V1;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Transaction.Application;
using Transaction.Infrastructure.Integration;
using Cm = Gddd.Common.V1;
using Domain = Transaction.Domain;
using Idn = Gddd.Identity.V1;

namespace Transaction.Api.Grpc;

/// <summary>
/// gddd.transaction.v1.CaseExportService: dựng tệp kết xuất danh sách hồ sơ cho reporting-service (case_list).
/// Quyền case.list, trạng thái tài khoản và phạm vi dữ liệu của cán bộ yêu cầu do transaction-service tra từ
/// identity-service và áp ở tầng truy vấn; từ chối system_admin (ràng buộc 9). Mỗi lời gọi chạy trong scope riêng
/// để đặt phạm vi và tác nhân cán bộ thay cho ngữ cảnh tài khoản dịch vụ của InternalCallInterceptor.
/// </summary>
public sealed class CaseExportGrpcService(IServiceScopeFactory scopes, IOfficerAccessProvider officerAccess)
    : CaseExportService.CaseExportServiceBase
{
    /// <inheritdoc />
    public override async Task<ExportCaseListResponse> ExportCaseList(ExportCaseListRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        if (!Guid.TryParse(request.RequestingOfficerId, out var officerId))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("requesting_officer_id", "invalid")]);
        }

        if (!Guid.TryParse(request.ExportRequestId, out _))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("export_request_id", "invalid")]);
        }

        if (!string.Equals(request.Format, CaseListExportRules.XlsxFormat, StringComparison.Ordinal))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("format", "not_supported")]);
        }

        var filter = CaseListExportFilters.Parse(request.FiltersJson);
        var lookup = await officerAccess.GetByOfficerIdAsync(officerId, context.CancellationToken)
            ?? throw new GdddException(ErrorCodes.PermissionDenied);
        var access = lookup.Access;
        if (access.AccountStatus != Idn.AccountStatus.Active
            || !access.PermissionCodes.Any(p => string.Equals(p, Permissions.CaseList, StringComparison.Ordinal))
            || access.Roles.Any(r => string.Equals(r.RoleCode, "system_admin", StringComparison.Ordinal)))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }

        var scopeContext = DataScopeContext.FromAccessContext(access);
        if (scopeContext.Kind == DataScopeKind.None)
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }

        var allowedUnits = access.IsCityWide ? null : access.EffectiveAdminUnitCodes.ToHashSet(StringComparer.Ordinal);
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<DataScopeAccessor>().Set(scopeContext);
        var actor = services.GetRequiredService<ActorContext>();
        actor.SetOfficer(
            officerId,
            access.Roles.Select(r => new OfficerRoleGrant(r.RoleCode, [.. r.PermissionCodes])),
            access.PermissionCodes,
            access.AssignedCaseTypes
                .Where(t => t != Cm.CaseType.Unspecified)
                .Select(t => ProtoEnums.To<Cm.CaseType, Domain.CaseType>(t)));
        actor.RequestId = context.GetHttpContext()?.TraceIdentifier ?? request.ExportRequestId;

        var result = await services.GetRequiredService<CaseListExportService>()
            .ExportAsync(filter, allowedUnits, request.CountOnly, context.CancellationToken);
        return new ExportCaseListResponse
        {
            File = ByteString.CopyFrom(result.File),
            FileName = result.FileName,
            ContentType = result.ContentType,
            RowCount = result.RowCount,
        };
    }
}
