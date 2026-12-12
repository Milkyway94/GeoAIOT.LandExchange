using System.Globalization;
using Gddd.Errors;
using Gddd.Integrationgateway.V1;
using Grpc.Core;
using LandParcel.Application;
using LandParcel.Domain;
using Microsoft.Extensions.Options;

namespace LandParcel.Infrastructure.Integration;

/// <summary>Cấu hình gọi integration-gateway.</summary>
public sealed class IntegrationGatewayOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "IntegrationGateway";

    /// <summary>Địa chỉ gRPC của integration-gateway.</summary>
    public Uri? GrpcAddress { get; set; }

    /// <summary>Hạn chờ một lời gọi. Tham số kỹ thuật, đề xuất của service.</summary>
    public TimeSpan CallTimeout { get; set; } = TimeSpan.FromSeconds(10);
}

/// <summary>
/// Đọc chủ sử dụng qua <c>gddd.integrationgateway.v1.IlisService/GetIlisParcelSnapshot</c> (kênh nội bộ;
/// integration-gateway gọi iLIS, ở môi trường phát triển là giả lập infra/mocks/). Họ tên đầy đủ là dữ
/// liệu cá nhân: không ghi vào log kỹ thuật.
/// </summary>
public sealed class GrpcIlisLandUserSource(IlisService.IlisServiceClient client, IOptions<IntegrationGatewayOptions> options) : IIlisLandUserSource
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<IlisLandUserDetail>> GetLandUsersAsync(string ilisParcelId, CancellationToken cancellationToken)
    {
        GetIlisParcelSnapshotResponse response;
        try
        {
            response = await client.GetIlisParcelSnapshotAsync(
                new GetIlisParcelSnapshotRequest { IlisParcelId = ilisParcelId },
                deadline: DateTime.UtcNow.Add(options.Value.CallTimeout),
                cancellationToken: cancellationToken);
        }
        catch (RpcException ex)
        {
            throw GrpcErrors.FromRpcException(ex);
        }

        return [.. response.LandUsers.Select(u => new IlisLandUserDetail(
            u.OwnerKind switch
            {
                Gddd.Common.V1.PartyKind.Citizen => PartyKind.Citizen,
                Gddd.Common.V1.PartyKind.Organization => PartyKind.Organization,
                _ => throw new InvalidOperationException("IlisService trả owner_kind không xác định."),
            },
            u.FullName,
            u.HasNationalIdHash && !u.NationalIdHash.IsEmpty ? u.NationalIdHash.ToByteArray() : null,
            u.HasShareRatio ? decimal.Parse(u.ShareRatio, NumberStyles.Number, CultureInfo.InvariantCulture) : null))];
    }
}
