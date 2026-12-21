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
public sealed class AccessGrpcService(
    OfficerAccessService access, CitizenService citizens, AccessDirectoryService directory, IGrpcCallerResolver callers) : AccessService.AccessServiceBase
{
    /// <inheritdoc />
    public override async Task<ListOfficersForAssignmentResponse> ListOfficersForAssignment(ListOfficersForAssignmentRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        DomainCaseType? caseType = request.CaseType == ProtoCaseType.Unspecified ? null : FromProto(request.CaseType);
        var officers = await directory.ListForAssignmentAsync(request.RoleCode, request.AdminUnitCode, caseType, context.CancellationToken).ConfigureAwait(false);
        var response = new ListOfficersForAssignmentResponse();
        response.Officers.AddRange(officers.Select(ToName));
        return response;
    }

    /// <inheritdoc />
    /// <remarks>Task T4.C2 phần E: người nhận thông báo cấp thành phố; phản hồi không có thông tin liên hệ.</remarks>
    public override async Task<ListCityWideOfficersByRoleResponse> ListCityWideOfficersByRole(ListCityWideOfficersByRoleRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var officers = await directory.ListCityWideByRoleAsync(request.RoleCode, context.CancellationToken).ConfigureAwait(false);
        var response = new ListCityWideOfficersByRoleResponse();
        response.Officers.AddRange(officers.Select(ToName));
        return response;
    }

    /// <inheritdoc />
    public override async Task<BatchGetOfficerNamesResponse> BatchGetOfficerNames(BatchGetOfficerNamesRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var officers = await directory.BatchNamesAsync(request.OfficerIds, context.CancellationToken).ConfigureAwait(false);
        var response = new BatchGetOfficerNamesResponse();
        response.Officers.AddRange(officers.Select(ToName));
        return response;
    }

    /// <inheritdoc />
    public override async Task<GetDelegationResponse> GetDelegation(GetDelegationRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var info = await directory.GetDelegationAsync(request.DelegationId, context.CancellationToken).ConfigureAwait(false);
        var response = new GetDelegationResponse
        {
            Id = info.Id.ToString("D"),
            PrincipalCitizenId = info.PrincipalCitizenId.ToString("D"),
            AgentCitizenId = info.AgentCitizenId.ToString("D"),
            Status = info.Status,
            ValidFrom = ToProto(info.ValidFrom),
            ValidTo = ToProto(info.ValidTo),
            PrincipalFullName = info.PrincipalFullName,
            PrincipalNationalIdHash = Google.Protobuf.ByteString.CopyFrom(info.PrincipalNationalIdHash),
            PrincipalNationalIdMasked = info.PrincipalNationalIdMasked,
        };
        if (info.ScopeParcelId is { } parcel)
        {
            response.ScopeParcelId = parcel.ToString("D");
        }

        response.ScopeActions.AddRange(info.ScopeActions);
        return response;
    }

    /// <inheritdoc />
    public override async Task<CheckDelegationResponse> CheckDelegation(CheckDelegationRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        DateOnly? onDate = null;
        if (request.OnDate is { } d)
        {
            onDate = d.Year is >= 1 and <= 9999 && d.Month is >= 1 and <= 12 && d.Day >= 1 && d.Day <= DateTime.DaysInMonth(d.Year, d.Month)
                ? new DateOnly(d.Year, d.Month, d.Day)
                : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("on_date", "invalid")]);
        }

        var decision = await directory.CheckDelegationAsync(
            request.PrincipalCitizenId, request.AgentCitizenId, request.Action, request.HasParcelId ? request.ParcelId : null, onDate, context.CancellationToken)
            .ConfigureAwait(false);
        var response = new CheckDelegationResponse { Allowed = decision.Allowed };
        if (decision.DelegationId is { } id)
        {
            response.DelegationId = id.ToString("D");
        }

        if (decision.ValidTo is { } to)
        {
            response.ValidTo = ToProto(to);
        }

        return response;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Proto: họ tên chỉ trả cho bên gọi là transaction-service. CẦN CHỐT: CC-106 — chưa có cơ chế định danh bên gọi
    /// gRPC nội bộ (mTLS hay token tài khoản dịch vụ) nên chưa chặn được theo bên gọi; cổng gRPC chỉ mở trong mạng cụm.
    /// Không ghi nhật ký số định danh gửi lên hay giá trị trả về.
    /// </remarks>
    public override async Task<ResolveCitizenByNationalIdResponse> ResolveCitizenByNationalId(ResolveCitizenByNationalIdRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var byHash = request.HasNationalIdHash;
        var citizen = await directory.ResolveCitizenByNationalIdAsync(
            request.NationalId, byHash ? request.NationalIdHash.ToByteArray() : null, context.CancellationToken).ConfigureAwait(false);
        // Proto (T2.C11): tra theo national_id_hash thì full_name là chuỗi rỗng.
        return new ResolveCitizenByNationalIdResponse
        {
            CitizenId = citizen.Id.ToString("D"),
            FullName = byHash ? string.Empty : citizen.FullName,
            NationalIdMasked = citizen.NationalIdMasked,
            AccountStatus = ToProto(citizen.AccountStatus),
        };
    }

    /// <inheritdoc />
    /// <remarks>
    /// Task T2.C11 (docs/04 mục 3.6a QT-SR3, QT-SIG6). Chỉ document-service được gọi: bên gọi xác định theo chứng thư
    /// mTLS (<see cref="IGrpcCallerResolver"/>), sai bên gọi thì PERMISSION_DENIED; CẦN CHỐT: CC-106. Trả số định danh
    /// dạng rõ: không ghi nhật ký giá trị trả về.
    /// </remarks>
    public override async Task<GetCitizenSignerIdentityResponse> GetCitizenSignerIdentity(GetCitizenSignerIdentityRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        InternalCallerPolicy.EnsureSignerIdentityCaller(callers.Resolve(context));
        var identity = await citizens.SignerIdentityAsync(request.CitizenId, context.CancellationToken).ConfigureAwait(false);
        return new GetCitizenSignerIdentityResponse
        {
            CitizenId = identity.CitizenId.ToString("D"),
            NationalId = identity.NationalId,
            FullName = identity.FullName,
            AccountStatus = ToProto(identity.AccountStatus),
        };
    }

    /// <inheritdoc />
    public override async Task<ResolveRegistryBranchResponse> ResolveRegistryBranch(ResolveRegistryBranchRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var branch = await directory.ResolveRegistryBranchAsync(request.AdminUnitCode, context.CancellationToken).ConfigureAwait(false);
        var response = new ResolveRegistryBranchResponse { RegistryBranchId = branch.Id.ToString("D"), BranchCode = branch.BranchCode, Name = branch.Name };
        if (branch.Address is { } address)
        {
            response.Address = address;
        }

        // Task T4.C2: số điện thoại công khai của chi nhánh (RegistryBranchContact); vắng khi chưa nạp.
        if (branch.Phone is { } phone)
        {
            response.Phone = phone;
        }

        return response;
    }

    /// <summary>OfficerName: họ tên, đơn vị; không có thông tin liên hệ, không có vai trò.</summary>
    private static OfficerName ToName(Identity.Domain.Officer officer)
    {
        var name = new OfficerName
        {
            OfficerId = officer.Id.ToString("D"),
            FullName = officer.FullName,
            UnitName = officer.UnitName,
            AccountStatus = ToProto(officer.AccountStatus),
        };
        if (officer.RegistryBranchId is { } branch)
        {
            name.RegistryBranchId = branch.ToString("D");
        }

        return name;
    }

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

        // Proto trường 5, 6 (T3.C3, docs/04 QT-C2a): họ tên và số định danh đã che lấy từ dữ liệu VNeID đã lưu khi đăng
        // nhập; transaction-service ghi vào dòng heir của người lập hồ sơ thừa kế. Không có số định danh rõ, không ghi nhật ký.
        if (!string.IsNullOrEmpty(citizen.FullName))
        {
            response.FullName = citizen.FullName;
        }

        if (!string.IsNullOrEmpty(citizen.NationalIdMasked))
        {
            response.NationalIdMasked = citizen.NationalIdMasked;
        }

        // Proto trường 4 (T2.C11): băm số định danh cho land-parcel-service gắn parcel_owner.citizen_id (QT-P1a).
        if (citizen.NationalIdHash is { Length: > 0 } hash)
        {
            response.NationalIdHash = Google.Protobuf.ByteString.CopyFrom(hash);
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
                // Proto trường 7 (task T3.C2): tên hiển thị từ identity.role.name, bên gọi dựng actor_label theo QT-AA1.
                RoleName = role.RoleName,
            };
            if (role.ValidTo is { } to)
            {
                r.ValidTo = ToProto(to);
            }

            // Mã quyền của riêng vai trò (proto trường 6, task T2.C10): bên gọi chọn vai trò thẩm quyền theo AC-060.
            r.PermissionCodes.AddRange(role.PermissionCodes);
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
