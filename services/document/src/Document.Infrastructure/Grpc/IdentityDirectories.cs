using Gddd.Document.Application.Signing;
using Gddd.Errors;
using Gddd.Identity.V1;
using Grpc.Core;
using Microsoft.Extensions.Logging;
using OfficerName = Gddd.Document.Application.Signing.OfficerName;

namespace Gddd.Document.Infrastructure.Grpc;

/// <summary>
/// Gọi <c>AccessService.GetCitizenSignerIdentity</c> (thêm ở T2.C11): số định danh của công dân cho yêu cầu ký từ xa
/// (QT-SR3) và kiểm gắn chứng thư (QT-SIG6). Chỉ tài khoản dịch vụ document-service được gọi (mTLS; CẦN CHỐT: CC-106
/// T0.5-INTERNAL-AUTH). Không ghi nhật ký giá trị trả về.
/// </summary>
public sealed partial class GrpcCitizenSignerDirectory(AccessService.AccessServiceClient client, ILogger<GrpcCitizenSignerDirectory> logger)
    : ICitizenSignerDirectory
{
    /// <inheritdoc />
    public async Task<CitizenSignerIdentity?> GetAsync(Guid citizenId, CancellationToken cancellationToken)
    {
        GetCitizenSignerIdentityResponse response;
        try
        {
            response = await client.GetCitizenSignerIdentityAsync(
                new GetCitizenSignerIdentityRequest { CitizenId = citizenId.ToString("D") }, cancellationToken: cancellationToken);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded)
        {
            // OpenAPI POST /signing-requests 502: identity-service không phản hồi.
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Chưa tra được danh tính người ký; vui lòng thử lại.", innerException: ex);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.PermissionDenied)
        {
            // identity-service không nhận document-service là bên gọi (cấu hình mTLS sai): lỗi cấu hình, không phải lỗi
            // quyền của công dân.
            LogCallerRejected(logger, ex);
            throw new GdddException(ErrorCodes.InternalError, innerException: ex);
        }
        catch (RpcException ex)
        {
            throw GrpcErrors.FromRpcException(ex);
        }

        // Không có số định danh (tài khoản chưa định danh mức 2): không có danh tính ký, bên dùng quyết theo QT-SR3, QT-SIG6
        // (task T2.C12), không phải lỗi hệ thống.
        return new CitizenSignerIdentity(
            string.IsNullOrEmpty(response.NationalId) ? null : response.NationalId, response.AccountStatus == AccountStatus.Active);
    }

    [LoggerMessage(EventId = 5410, Level = LogLevel.Error, Message = "identity-service từ chối document-service khi gọi GetCitizenSignerIdentity (kiểm cấu hình mTLS, CC-106).")]
    private static partial void LogCallerRejected(ILogger logger, Exception exception);
}

/// <summary>Cán bộ qua <c>AccessService.GetOfficerAccessContext</c> và <c>BatchGetOfficerNames</c>.</summary>
public sealed class GrpcOfficerDirectory(AccessService.AccessServiceClient client) : IOfficerDirectory
{
    /// <summary>Số id tối đa mỗi lời gọi BatchGetOfficerNames (proto).</summary>
    public const int BatchLimit = 200;

    /// <inheritdoc />
    public async Task<bool> IsActiveAsync(Guid officerId, CancellationToken cancellationToken)
    {
        try
        {
            var response = await client.GetOfficerAccessContextAsync(
                new GetOfficerAccessContextRequest { OfficerId = officerId.ToString("D") }, cancellationToken: cancellationToken);
            return response.AccountStatus == AccountStatus.Active;
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return false;
        }
        catch (RpcException ex)
        {
            throw GrpcErrors.FromRpcException(ex);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, OfficerName>> GetNamesAsync(IReadOnlyCollection<Guid> officerIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(officerIds);
        var result = officerIds.Distinct().ToDictionary(id => id, id => new OfficerName(id, null, null));
        foreach (var chunk in result.Keys.ToList().Chunk(BatchLimit))
        {
            var request = new BatchGetOfficerNamesRequest();
            request.OfficerIds.AddRange(chunk.Select(id => id.ToString("D")));
            try
            {
                var response = await client.BatchGetOfficerNamesAsync(request, cancellationToken: cancellationToken);
                foreach (var officer in response.Officers)
                {
                    if (Guid.TryParse(officer.OfficerId, out var id) && result.ContainsKey(id))
                    {
                        result[id] = new OfficerName(id, NullIfEmpty(officer.FullName), NullIfEmpty(officer.UnitName));
                    }
                }
            }
            catch (RpcException)
            {
                // common.yaml OfficerRef: không lấy được tên thì chỉ trả id.
            }
        }

        return result;
    }

    private static string? NullIfEmpty(string value) => string.IsNullOrEmpty(value) ? null : value;
}
