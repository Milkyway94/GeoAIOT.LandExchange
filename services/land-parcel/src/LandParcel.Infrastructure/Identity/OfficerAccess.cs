using Gddd.Errors;
using Gddd.Identity.V1;
using Grpc.Core;

namespace LandParcel.Infrastructure.Identity;

/// <summary>
/// Ngữ cảnh truy cập của cán bộ đọc từ identity-service ở MỖI yêu cầu (docs/06 mục 5.3, AC-005: đổi
/// phạm vi có hiệu lực ngay; quyền và phạm vi không đọc từ token).
/// </summary>
public interface IOfficerAccessProvider
{
    /// <summary>Ngữ cảnh của cán bộ <paramref name="officerId"/>.</summary>
    Task<GetOfficerAccessContextResponse> GetAsync(Guid officerId, CancellationToken cancellationToken);
}

/// <summary>Cấu hình gọi identity-service.</summary>
public sealed class IdentityOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Identity";

    /// <summary>Địa chỉ gRPC của identity-service.</summary>
    public Uri? GrpcAddress { get; set; }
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
