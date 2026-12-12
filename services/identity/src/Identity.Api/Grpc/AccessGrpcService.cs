using Gddd.Common.V1;
using Gddd.Errors;
using Gddd.Identity.V1;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Identity.Application;
using DomainAccountStatus = Identity.Domain.AccountStatus;
using DomainCaseType = Identity.Domain.CaseType;
using ProtoAccountStatus = Gddd.Identity.V1.AccountStatus;
using ProtoCaseType = Gddd.Common.V1.CaseType;

namespace Identity.Api.Grpc;

/// <summary>
/// Server <c>gddd.identity.v1.AccessService</c>: service khác hỏi quyền, phạm vi dữ liệu, hình thức giao dịch
/// được giao của một cán bộ ở mỗi yêu cầu (AC-005). Đọc từ CSDL mỗi lần gọi, không lưu đệm.
/// CẦN CHỐT: CC-106 (T0.5-INTERNAL-AUTH) — xác thực lời gọi gRPC nội bộ; cổng gRPC chỉ mở trong mạng cụm.
/// GetCitizenContactPreferences trả địa chỉ liên hệ đã giải mã và theo proto chỉ tài khoản dịch vụ
/// notification-service được gọi (mTLS, docs/09); chưa có cơ chế định danh bên gọi nên chưa chặn theo bên gọi
/// (CẦN CHỐT: CC-106). Không ghi nhật ký giá trị trả về.
/// </summary>
public sealed class AccessGrpcService(OfficerAccessService access, CitizenService citizens) : AccessService.AccessServiceBase
{
    /// <inheritdoc />
    public override async Task<GetOfficerAccessContextResponse> GetOfficerAccessContext(GetOfficerAccessContextRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var officerId = ParseOfficerId(request.OfficerId);
        var result = await access.GetAsync(officerId, context.CancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        return ToResponse(result);
    }

    /// <inheritdoc />
    public override async Task<GetOfficerAccessContextByExternalIdResponse> GetOfficerAccessContextByExternalId(
        GetOfficerAccessContextByExternalIdRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var (result, sessionActive) = await access.GetByExternalIdAsync(
            request.ExternalId, request.HasSid ? request.Sid : null, context.CancellationToken).ConfigureAwait(false);
        var response = new GetOfficerAccessContextByExternalIdResponse { AccessContext = ToResponse(result) };
        if (sessionActive is { } active)
        {
            response.SessionActive = active;
        }

        return response;
    }

    /// <inheritdoc />
    public override async Task<ResolveCitizenBySubjectResponse> ResolveCitizenBySubject(ResolveCitizenBySubjectRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var citizen = await citizens.ResolveBySubjectAsync(request.VneidSubjectId, context.CancellationToken).ConfigureAwait(false);
        var response = new ResolveCitizenBySubjectResponse
        {
            CitizenId = citizen.Id.ToString("D"),
            AccountStatus = ToProto(citizen.AccountStatus),
        };
        if (citizen.RepresentedOrganizationId is { } org)
        {
            response.RepresentedOrganizationId = org.ToString("D");
        }

        return response;
    }

    /// <inheritdoc />
    public override async Task<GetCitizenContactPreferencesResponse> GetCitizenContactPreferences(GetCitizenContactPreferencesRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var citizenId = Guid.TryParse(request.CitizenId, out var id)
            ? id
            : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("citizen_id", "invalid_uuid")]);
        var prefs = await citizens.ContactPreferencesAsync(citizenId, context.CancellationToken).ConfigureAwait(false);
        var response = new GetCitizenContactPreferencesResponse
        {
            CitizenId = prefs.CitizenId.ToString("D"),
            AccountStatus = ToProto(prefs.AccountStatus),
        };
        response.NotificationChannels.AddRange(prefs.NotificationChannels);
        response.NotificationTopics.AddRange(prefs.NotificationTopics);
        if (prefs.Phone is { } phone)
        {
            response.Phone = phone;
        }

        if (prefs.Email is { } email)
        {
            response.Email = email;
        }

        return response;
    }

    private static GetOfficerAccessContextResponse ToResponse(OfficerAccess result)
    {
        var response = new GetOfficerAccessContextResponse
        {
            OfficerId = result.OfficerId.ToString("D"),
            AccountStatus = ToProto(result.AccountStatus),
            IsCityWide = result.IsCityWide,
            CanViewCaseContent = result.CanViewCaseContent,
        };
        if (result.RegistryBranchId is { } branch)
        {
            response.RegistryBranchId = branch.ToString("D");
        }

        foreach (var role in result.Roles)
        {
            var r = new OfficerRole
            {
                RoleCode = role.RoleCode,
                CanViewCaseContent = role.CanViewCaseContent,
                RequiresDataScope = role.RequiresDataScope,
                ValidFrom = ToProto(role.ValidFrom),
            };
            if (role.ValidTo is { } to)
            {
                r.ValidTo = ToProto(to);
            }

            response.Roles.Add(r);
        }

        response.PermissionCodes.AddRange(result.PermissionCodes);
        foreach (var scope in result.Scopes)
        {
            var s = new DataScope
            {
                Id = scope.Id.ToString("D"),
                ScopeKind = scope.ScopeKind,
                AllowPersonalData = scope.AllowPersonalData,
                ValidFrom = ToProto(scope.ValidFrom),
            };
            if (scope.AdminUnitCode is { } unit)
            {
                s.AdminUnitCode = unit;
            }

            if (scope.RegistryBranchId is { } b)
            {
                s.RegistryBranchId = b.ToString("D");
            }

            if (scope.ValidTo is { } to)
            {
                s.ValidTo = ToProto(to);
            }

            response.DataScopes.Add(s);
        }

        response.EffectiveAdminUnitCodes.AddRange(result.EffectiveAdminUnitCodes);
        response.AssignedCaseTypes.AddRange(result.AssignedCaseTypes.Select(ToProto));
        return response;
    }

    /// <inheritdoc />
    public override async Task<CheckDataScopeResponse> CheckDataScope(CheckDataScopeRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var officerId = ParseOfficerId(request.OfficerId);
        DomainCaseType? caseType = request.CaseType == ProtoCaseType.Unspecified ? null : FromProto(request.CaseType);
        var decision = await access.CheckAsync(
            officerId, request.PermissionCode, request.AdminUnitCode, request.ProvisionalAdminUnitCodes, caseType, context.CancellationToken).ConfigureAwait(false);
        var response = new CheckDataScopeResponse
        {
            Allowed = decision.Allowed,
            HasPermission = decision.HasPermission,
            InScope = decision.InScope,
            CaseTypeAssigned = decision.CaseTypeAssigned,
            AllowPersonalData = decision.AllowPersonalData,
            AccountStatus = ToProto(decision.AccountStatus),
        };
        if (decision.MatchedScopeKind is { } kind)
        {
            response.MatchedScopeKind = kind;
        }

        return response;
    }

    private static Guid ParseOfficerId(string value) =>
        Guid.TryParse(value, out var id)
            ? id
            : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("officer_id", "invalid_uuid")]);

    private static CalendarDate ToProto(DateOnly date) => new() { Year = date.Year, Month = date.Month, Day = date.Day };

    private static ProtoAccountStatus ToProto(DomainAccountStatus status) => status switch
    {
        DomainAccountStatus.Active => ProtoAccountStatus.Active,
        DomainAccountStatus.Locked => ProtoAccountStatus.Locked,
        DomainAccountStatus.Suspended => ProtoAccountStatus.Suspended,
        DomainAccountStatus.Revoked => ProtoAccountStatus.Revoked,
        _ => ProtoAccountStatus.Unspecified,
    };

    private static ProtoCaseType ToProto(DomainCaseType type) => type switch
    {
        DomainCaseType.Transfer => ProtoCaseType.Transfer,
        DomainCaseType.Gift => ProtoCaseType.Gift,
        DomainCaseType.Mortgage => ProtoCaseType.Mortgage,
        DomainCaseType.Inheritance => ProtoCaseType.Inheritance,
        DomainCaseType.Lease => ProtoCaseType.Lease,
        _ => ProtoCaseType.Unspecified,
    };

    private static DomainCaseType FromProto(ProtoCaseType type) => type switch
    {
        ProtoCaseType.Transfer => DomainCaseType.Transfer,
        ProtoCaseType.Gift => DomainCaseType.Gift,
        ProtoCaseType.Mortgage => DomainCaseType.Mortgage,
        ProtoCaseType.Inheritance => DomainCaseType.Inheritance,
        ProtoCaseType.Lease => DomainCaseType.Lease,
        _ => throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("case_type", "invalid")]),
    };
}

/// <summary>Đổi <see cref="GdddException"/> thành mã trạng thái gRPC (Gddd.Errors.GrpcErrors).</summary>
public sealed class GdddGrpcExceptionInterceptor : Interceptor
{
    /// <inheritdoc />
    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request, ServerCallContext context, UnaryServerMethod<TRequest, TResponse> continuation)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        try
        {
            return await continuation(request, context).ConfigureAwait(false);
        }
        catch (GdddException ex)
        {
            throw GrpcErrors.ToRpcException(ex);
        }
    }
}
