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

    public override AsyncUnaryCall<GetAdminUnitResponse> GetAdminUnitAsync(GetAdminUnitRequest request, CallOptions options) =>
        request.Code == TestData.Ward
            ? Ok(new GetAdminUnitResponse { AdminUnit = new AdminUnit { Code = TestData.Ward, Name = "Phường giả lập", Level = AdminUnitLevel.Ward } })
            : Fail<GetAdminUnitResponse>(StatusCode.NotFound);

    internal static AsyncUnaryCall<T> Ok<T>(T response) =>
        new(Task.FromResult(response), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { });

    internal static AsyncUnaryCall<T> Fail<T>(StatusCode code) =>
        new(Task.FromException<T>(new RpcException(new Status(code, "giả lập"))), Task.FromResult(new Metadata()),
            () => new Status(code, "giả lập"), () => [], () => { });
}

/// <summary>Giả lập AccessService của identity-service: cán bộ, vai trò, mã quyền là dữ liệu giả lập.</summary>
internal sealed class FakeAccessClient : AccessService.AccessServiceClient
{
    public override AsyncUnaryCall<GetOfficerAccessContextResponse> GetOfficerAccessContextAsync(GetOfficerAccessContextRequest request, CallOptions options)
    {
        if (request.OfficerId == TestData.AdminOfficer.ToString("D"))
        {
            var response = new GetOfficerAccessContextResponse { OfficerId = request.OfficerId, AccountStatus = AccountStatus.Active, IsCityWide = true };
            response.Roles.Add(new OfficerRole { RoleCode = "system_admin" });
            response.PermissionCodes.Add("config.land_price");
            return FakeLandParcelClient.Ok(response);
        }

        if (request.OfficerId == TestData.ClerkOfficer.ToString("D"))
        {
            var response = new GetOfficerAccessContextResponse { OfficerId = request.OfficerId, AccountStatus = AccountStatus.Active };
            response.Roles.Add(new OfficerRole { RoleCode = "verification_officer" });
            response.PermissionCodes.Add("case.read");
            return FakeLandParcelClient.Ok(response);
        }

        if (request.OfficerId == TestData.LockedAdmin.ToString("D"))
        {
            // Tài khoản bị khoá: identity-service trả danh sách rỗng (proto access_service.proto).
            return FakeLandParcelClient.Ok(new GetOfficerAccessContextResponse { OfficerId = request.OfficerId, AccountStatus = AccountStatus.Locked });
        }

        return FakeLandParcelClient.Fail<GetOfficerAccessContextResponse>(StatusCode.NotFound);
    }
}
