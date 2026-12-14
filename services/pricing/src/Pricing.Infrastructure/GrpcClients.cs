using System.Globalization;
using Gddd.Identity.V1;
using Gddd.Landparcel.V1;
using Gddd.Pricing.Application;
using Gddd.Time;
using Grpc.Core;
using Microsoft.Extensions.Options;

namespace Gddd.Pricing.Infrastructure;

/// <summary>
/// Tên hiển thị địa bàn trước sắp xếp đơn vị hành chính 01/7/2025 theo legacy_province_code (mục
/// <c>Gddd:LegacyProvinceNames</c>, khoá là mã, giá trị là tên). Lược đồ chưa có cột tên; giá trị thuộc cấu hình
/// của bản triển khai, không viết cứng trong mã (common.yaml AdminUnitRef). CẦN CHỐT: CC-99 — mã và tên chính thức.
/// </summary>
public sealed class LegacyProvinceNameOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Gddd:LegacyProvinceNames";

    /// <summary>Ánh xạ legacy_province_code sang tên hiển thị.</summary>
    public Dictionary<string, string> Names { get; } = new(StringComparer.Ordinal);

    /// <summary>Tên ứng với mã; null khi mã trống hoặc không có cấu hình (client không tự suy tên).</summary>
    public string? Find(string? code) =>
        code is not null && Names.TryGetValue(code, out var name) && !string.IsNullOrWhiteSpace(name) ? name : null;
}

/// <summary>
/// Thửa đất qua gRPC <c>gddd.landparcel.v1.LandParcelService</c> (land-parcel-service). pricing-service
/// không đọc schema land_parcel hay shared (ADR-001 hệ quả 1).
/// </summary>
public sealed class LandParcelGrpcDirectory(
    LandParcelService.LandParcelServiceClient client,
    IOptions<LegacyProvinceNameOptions> legacyNames) : ILandParcelDirectory
{
    /// <inheritdoc />
    public async Task<ParcelSnapshot?> FindParcelAsync(Guid parcelId, CancellationToken cancellationToken)
    {
        try
        {
            var response = await client.GetParcelAsync(new GetParcelRequest { ParcelId = parcelId.ToString("D") }, cancellationToken: cancellationToken)
                .ResponseAsync.ConfigureAwait(false);
            return ToSnapshot(response.Parcel);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
    }

    /// <summary>
    /// Tra thửa theo parcel_code qua RPC GetParcelByCode (thêm ở T2.C1; so khớp nguyên văn). NOT_FOUND trả null,
    /// không suy đoán thửa.
    /// </summary>
    public async Task<ParcelSnapshot?> FindParcelByCodeAsync(string parcelCode, CancellationToken cancellationToken)
    {
        try
        {
            var response = await client.GetParcelByCodeAsync(new GetParcelByCodeRequest { ParcelCode = parcelCode }, cancellationToken: cancellationToken)
                .ResponseAsync.ConfigureAwait(false);
            return ToSnapshot(response.Parcel);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
    }

    private static ParcelSnapshot ToSnapshot(Parcel? parcel)
    {
        if (parcel is null)
        {
            throw new InvalidOperationException("LandParcelService trả phản hồi không có thửa.");
        }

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

            var legacyCode = unit.HasLegacyProvinceCode ? unit.LegacyProvinceCode : null;
            return new AdminUnitInfo(unit.Code, unit.Name, ToLevel(unit.Level), legacyCode, legacyNames.Value.Find(legacyCode));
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
    public async Task<OfficerLookup?> GetByExternalIdAsync(string externalId, string? sid, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(externalId);
        var request = new GetOfficerAccessContextByExternalIdRequest { ExternalId = externalId };
        if (sid is not null)
        {
            request.Sid = sid;
        }

        GetOfficerAccessContextByExternalIdResponse response;
        try
        {
            response = await client.GetOfficerAccessContextByExternalIdAsync(request, cancellationToken: cancellationToken)
                .ResponseAsync.ConfigureAwait(false);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }

        var context = response.AccessContext;
        if (context is null || !Guid.TryParse(context.OfficerId, out var officerId))
        {
            return null;
        }

        var active = context.AccountStatus == AccountStatus.Active;
        var access = new OfficerAccess(
            officerId,
            active,
            active ? context.Roles.Select(r => r.RoleCode).Order(StringComparer.Ordinal).ToList() : [],
            active ? context.PermissionCodes.ToHashSet(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal));
        return new OfficerLookup(access, response.HasSessionActive ? response.SessionActive : null);
    }

    /// <inheritdoc />
    public async Task<string?> GetOfficerNameAsync(Guid officerId, CancellationToken cancellationToken)
    {
        var request = new BatchGetOfficerNamesRequest();
        request.OfficerIds.Add(officerId.ToString("D"));
        try
        {
            var response = await client.BatchGetOfficerNamesAsync(request, cancellationToken: cancellationToken).ResponseAsync.ConfigureAwait(false);
            return response.Officers.FirstOrDefault(o => Guid.TryParse(o.OfficerId, out var id) && id == officerId)?.FullName is { Length: > 0 } name ? name : null;
        }
        catch (RpcException)
        {
            // Họ tên chỉ phục vụ nhãn hiển thị: identity-service tạm lỗi thì ghi tên vai trò, không chặn thao tác.
            return null;
        }
    }
}
