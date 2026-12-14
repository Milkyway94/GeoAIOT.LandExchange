using Gddd.Identity.V1;
using Gddd.Landparcel.V1;
using Grpc.Core;

namespace Gddd.Pricing.Integration.Tests;

/// <summary>Giả lập land-parcel-service: thửa và phường, xã là dữ liệu giả lập.</summary>
internal sealed class FakeLandParcelClient : LandParcelService.LandParcelServiceClient
{
    private readonly Dictionary<string, Parcel> _parcels = new(StringComparer.Ordinal);

    public void Add(Parcel parcel) => _parcels[parcel.Id] = parcel;

    public override AsyncUnaryCall<GetParcelResponse> GetParcelAsync(GetParcelRequest request, CallOptions options) =>
        _parcels.TryGetValue(request.ParcelId, out var parcel)
            ? Ok(new GetParcelResponse { Parcel = parcel })
            : Fail<GetParcelResponse>(StatusCode.NotFound);

    public override AsyncUnaryCall<GetParcelByCodeResponse> GetParcelByCodeAsync(GetParcelByCodeRequest request, CallOptions options) =>
        _parcels.Values.SingleOrDefault(p => p.ParcelCode == request.ParcelCode) is { } parcel
            ? Ok(new GetParcelByCodeResponse { Parcel = parcel })
            : Fail<GetParcelByCodeResponse>(StatusCode.NotFound);

    public override AsyncUnaryCall<GetAdminUnitResponse> GetAdminUnitAsync(GetAdminUnitRequest request, CallOptions options) =>
        request.Code == TestData.Ward
            ? Ok(new GetAdminUnitResponse { AdminUnit = new AdminUnit { Code = TestData.Ward, Name = "Phường giả lập", Level = AdminUnitLevel.Ward, LegacyProvinceCode = TestData.LegacyProvince } })
            : Fail<GetAdminUnitResponse>(StatusCode.NotFound);

    internal static AsyncUnaryCall<T> Ok<T>(T response) =>
        new(Task.FromResult(response), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { });

    internal static AsyncUnaryCall<T> Fail<T>(StatusCode code) =>
        new(Task.FromException<T>(new RpcException(new Status(code, "giả lập"))), Task.FromResult(new Metadata()),
            () => new Status(code, "giả lập"), () => [], () => { });
}

/// <summary>
/// Giả lập AccessService của identity-service: cán bộ, vai trò, mã quyền là dữ liệu giả lập. Tra theo external_id
/// (claim sub, dạng "kc-" + officer.id không gạch); sid bắt đầu bằng <see cref="TestData.RevokedSidPrefix"/> là phiên
/// đã thu hồi.
/// </summary>
internal sealed class FakeAccessClient : AccessService.AccessServiceClient
{
    public override AsyncUnaryCall<GetOfficerAccessContextByExternalIdResponse> GetOfficerAccessContextByExternalIdAsync(
        GetOfficerAccessContextByExternalIdRequest request, CallOptions options)
    {
        if (!request.ExternalId.StartsWith("kc-", StringComparison.Ordinal) || !Guid.TryParseExact(request.ExternalId[3..], "N", out var officerId))
        {
            return FakeLandParcelClient.Fail<GetOfficerAccessContextByExternalIdResponse>(StatusCode.NotFound);
        }

        var context = Context(officerId);
        if (context is null)
        {
            return FakeLandParcelClient.Fail<GetOfficerAccessContextByExternalIdResponse>(StatusCode.NotFound);
        }

        var response = new GetOfficerAccessContextByExternalIdResponse { AccessContext = context };
        if (request.HasSid)
        {
            response.SessionActive = !request.Sid.StartsWith(TestData.RevokedSidPrefix, StringComparison.Ordinal);
        }

        return FakeLandParcelClient.Ok(response);
    }

    /// <summary>Họ tên giả lập cho nhãn actor_label (QT-AA1); cán bộ khác vắng mặt như identity-service.</summary>
    public override AsyncUnaryCall<BatchGetOfficerNamesResponse> BatchGetOfficerNamesAsync(BatchGetOfficerNamesRequest request, CallOptions options)
    {
        var response = new BatchGetOfficerNamesResponse();
        if (request.OfficerIds.Contains(TestData.AdminOfficer.ToString("D")))
        {
            response.Officers.Add(new OfficerName { OfficerId = TestData.AdminOfficer.ToString("D"), FullName = "Quản Trị Giả Lập", UnitName = "Sở giả lập" });
        }

        return FakeLandParcelClient.Ok(response);
    }

    private static GetOfficerAccessContextResponse? Context(Guid officerId)
    {
        var id = officerId.ToString("D");
        if (officerId == TestData.AdminOfficer)
        {
            var response = new GetOfficerAccessContextResponse { OfficerId = id, AccountStatus = AccountStatus.Active, IsCityWide = true };
            response.Roles.Add(new OfficerRole { RoleCode = "system_admin" });
            response.PermissionCodes.Add("config.land_price");
            return response;
        }

        if (officerId == TestData.ClerkOfficer)
        {
            var response = new GetOfficerAccessContextResponse { OfficerId = id, AccountStatus = AccountStatus.Active };
            response.Roles.Add(new OfficerRole { RoleCode = "verification_officer" });
            response.PermissionCodes.Add("case.read");
            return response;
        }

        // Tài khoản bị khoá: identity-service trả danh sách rỗng (proto access_service.proto).
        return officerId == TestData.LockedAdmin
            ? new GetOfficerAccessContextResponse { OfficerId = id, AccountStatus = AccountStatus.Locked }
            : null;
    }
}
