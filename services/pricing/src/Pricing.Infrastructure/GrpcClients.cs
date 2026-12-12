using System.Globalization;
using Gddd.Identity.V1;
using Gddd.Landparcel.V1;
using Gddd.Pricing.Application;
using Gddd.Time;
using Grpc.Core;

namespace Gddd.Pricing.Infrastructure;

/// <summary>
/// Thửa đất qua gRPC <c>gddd.landparcel.v1.LandParcelService</c> (land-parcel-service). pricing-service
/// không đọc schema land_parcel hay shared (ADR-001 hệ quả 1).
/// </summary>
public sealed class LandParcelGrpcDirectory(LandParcelService.LandParcelServiceClient client) : ILandParcelDirectory
{
    /// <inheritdoc />
    public async Task<ParcelSnapshot?> FindParcelAsync(Guid parcelId, CancellationToken cancellationToken)
    {
        GetParcelResponse response;
        try
        {
            response = await client.GetParcelAsync(new GetParcelRequest { ParcelId = parcelId.ToString("D") }, cancellationToken: cancellationToken)
                .ResponseAsync.ConfigureAwait(false);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }

        var parcel = response.Parcel ?? throw new InvalidOperationException("LandParcelService trả phản hồi không có thửa.");
        if (!decimal.TryParse(parcel.AreaM2, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var area))
        {
            throw new InvalidOperationException("Diện tích thửa từ LandParcelService không đúng định dạng thập phân.");
        }

        return new ParcelSnapshot(
            Guid.Parse(parcel.Id),
            parcel.ParcelCode,
            parcel.AdminUnitCode,
            parcel.LandTypeCode,
            AreaM2.FromSquareMetres(area));
    }

    /// <summary>
    /// Chưa tra được: contracts/proto/gddd/landparcel/v1/land_parcel_service.proto không có RPC tra thửa theo
    /// parcel_code, và parcel_code (dạng số thửa-mã đơn vị-năm) không chứa số tờ bản đồ nên không dùng được
    /// GetParcelByLocation. Ghi ở "Cần sửa hợp đồng" của báo cáo T1.8b; không suy đoán thửa.
    /// </summary>
    public Task<ParcelByCodeLookup> FindParcelByCodeAsync(string parcelCode, CancellationToken cancellationToken) =>
        Task.FromResult(ParcelByCodeLookup.NotSupported);

    /// <inheritdoc />
    public async Task<AdminUnitInfo?> FindAdminUnitAsync(string adminUnitCode, CancellationToken cancellationToken)
    {
        try
        {
            var response = await client.GetAdminUnitAsync(new GetAdminUnitRequest { Code = adminUnitCode }, cancellationToken: cancellationToken)
                .ResponseAsync.ConfigureAwait(false);
            var unit = response.AdminUnit;
            if (unit is null || string.IsNullOrEmpty(unit.Name))
            {
                return null;
            }

            return new AdminUnitInfo(unit.Code, unit.Name, ToLevel(unit.Level), unit.HasLegacyProvinceCode ? unit.LegacyProvinceCode : null);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
    }

    private static string? ToLevel(AdminUnitLevel level) => level switch
    {
        AdminUnitLevel.City => "city",
        AdminUnitLevel.Ward => "ward",
        AdminUnitLevel.Commune => "commune",
        _ => null,
    };
}

/// <summary>Vai trò và mã quyền của cán bộ qua gRPC <c>gddd.identity.v1.AccessService</c>.</summary>
public sealed class IdentityAccessProvider(AccessService.AccessServiceClient client) : IOfficerAccessProvider
{
    /// <inheritdoc />
    public async Task<OfficerAccess?> GetAsync(Guid officerId, CancellationToken cancellationToken)
    {
        GetOfficerAccessContextResponse response;
        try
        {
            response = await client.GetOfficerAccessContextAsync(
                    new GetOfficerAccessContextRequest { OfficerId = officerId.ToString("D") }, cancellationToken: cancellationToken)
                .ResponseAsync.ConfigureAwait(false);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }

        var active = response.AccountStatus == AccountStatus.Active;
        return new OfficerAccess(
            officerId,
            active,
            active ? response.Roles.Select(r => r.RoleCode).Order(StringComparer.Ordinal).ToList() : [],
            active ? response.PermissionCodes.ToHashSet(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal));
    }
}
