using Gddd.Errors;
using Gddd.Identity.V1;
using Grpc.Core;
using LandParcel.Application;
using LandParcel.Domain;

namespace LandParcel.Infrastructure.Identity;

/// <summary>Ngữ cảnh truy cập tra theo claim sub, kèm trạng thái phiên khi có sid.</summary>
/// <param name="Access">Ngữ cảnh truy cập của cán bộ.</param>
/// <param name="SessionActive">Phiên còn hiệu lực; null khi không gửi sid.</param>
public sealed record OfficerAccessLookup(GetOfficerAccessContextResponse Access, bool? SessionActive);

/// <summary>
/// Ngữ cảnh truy cập của cán bộ đọc từ identity-service ở MỖI yêu cầu (docs/06 mục 5.3, AC-005: đổi
/// phạm vi có hiệu lực ngay; quyền và phạm vi không đọc từ token).
/// </summary>
public interface IOfficerAccessProvider
{
    /// <summary>Ngữ cảnh của cán bộ <paramref name="officerId"/> (khi cấu hình claim mang officer.id).</summary>
    Task<GetOfficerAccessContextResponse> GetAsync(Guid officerId, CancellationToken cancellationToken);

    /// <summary>
    /// Ngữ cảnh của cán bộ có officer.external_id = claim sub (GetOfficerAccessContextByExternalId, CC-106),
    /// kèm trạng thái phiên theo claim sid. Không có cán bộ thì AUTH_REQUIRED.
    /// </summary>
    Task<OfficerAccessLookup> GetByExternalIdAsync(string externalId, string? sid, CancellationToken cancellationToken);

    /// <summary>
    /// Họ tên cán bộ (BatchGetOfficerNames) cho nhãn actor_label theo docs/04 QT-AA1; không tra được thì null (nhãn chỉ ghi
    /// tên vai trò). Mặc định null cho bản hiện thực không tra tên.
    /// </summary>
    Task<string?> GetOfficerNameAsync(Guid officerId, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
}

/// <summary>Kết quả tra công dân theo claim vneid_subject_id.</summary>
/// <param name="CitizenId">identity.citizen.id.</param>
/// <param name="Active">account_status = active.</param>
/// <param name="NationalIdHash">
/// citizen.national_id_hash (proto trường 4, task T2.C11) để gắn parcel_owner.citizen_id theo docs/04 QT-P1a; null khi
/// identity-service không trả (bản cũ hơn T2.C11) hoặc khi đọc mã công dân thẳng từ claim. Không ghi nhật ký.
/// </param>
public sealed record CitizenIdentity(Guid CitizenId, bool Active, byte[]? NationalIdHash = null);

/// <summary>Tra công dân theo claim vneid_subject_id (ResolveCitizenBySubject, CC-106).</summary>
public interface ICitizenResolver
{
    /// <summary>Công dân có citizen.vneid_subject_id = <paramref name="vneidSubjectId"/>; không có thì AUTH_REQUIRED.</summary>
    Task<CitizenIdentity> ResolveAsync(string vneidSubjectId, CancellationToken cancellationToken);
}

/// <summary>Cấu hình gọi identity-service.</summary>
public sealed class IdentityOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Identity";

    /// <summary>Địa chỉ gRPC của identity-service.</summary>
    public Uri? GrpcAddress { get; set; }
}

/// <summary>Gọi <c>gddd.identity.v1.AccessService</c>.</summary>
public sealed class GrpcOfficerAccessProvider(AccessService.AccessServiceClient client) : IOfficerAccessProvider, ICitizenResolver, ICitizenDirectory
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
            throw Translate(ex);
        }
    }

    /// <inheritdoc />
    public async Task<OfficerAccessLookup> GetByExternalIdAsync(string externalId, string? sid, CancellationToken cancellationToken)
    {
        var request = new GetOfficerAccessContextByExternalIdRequest { ExternalId = externalId };
        if (!string.IsNullOrEmpty(sid))
        {
            request.Sid = sid;
        }

        try
        {
            var response = await client.GetOfficerAccessContextByExternalIdAsync(request, cancellationToken: cancellationToken);
            return new OfficerAccessLookup(response.AccessContext, response.HasSessionActive ? response.SessionActive : null);
        }
        catch (RpcException ex)
        {
            throw Translate(ex);
        }
    }

    /// <inheritdoc />
    public async Task<string?> GetOfficerNameAsync(Guid officerId, CancellationToken cancellationToken)
    {
        var request = new BatchGetOfficerNamesRequest();
        request.OfficerIds.Add(officerId.ToString("D"));
        try
        {
            var response = await client.BatchGetOfficerNamesAsync(request, cancellationToken: cancellationToken);
            return response.Officers.FirstOrDefault(o => Guid.TryParse(o.OfficerId, out var id) && id == officerId)?.FullName is { Length: > 0 } name ? name : null;
        }
        catch (RpcException)
        {
            // Họ tên chỉ phục vụ nhãn hiển thị: identity-service tạm lỗi thì ghi tên vai trò, không chặn thao tác.
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<CitizenIdentity> ResolveAsync(string vneidSubjectId, CancellationToken cancellationToken)
    {
        try
        {
            var response = await client.ResolveCitizenBySubjectAsync(
                new ResolveCitizenBySubjectRequest { VneidSubjectId = vneidSubjectId }, cancellationToken: cancellationToken);
            var hash = response.HasNationalIdHash && response.NationalIdHash.Length == ParcelOwner.NationalIdHashLength
                ? response.NationalIdHash.ToByteArray()
                : null;
            return Guid.TryParse(response.CitizenId, out var id)
                ? new CitizenIdentity(id, response.AccountStatus == AccountStatus.Active, hash)
                : throw new GdddException(ErrorCodes.AuthRequired);
        }
        catch (RpcException ex)
        {
            throw Translate(ex);
        }
    }

    /// <inheritdoc />
    /// <remarks>ResolveCitizenByNationalId với khoá national_id_hash (task T2.C11, docs/04 QT-P1a). Không ghi nhật ký băm.</remarks>
    public async Task<Guid?> FindCitizenIdByNationalIdHashAsync(byte[] nationalIdHash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(nationalIdHash);
        try
        {
            var response = await client.ResolveCitizenByNationalIdAsync(
                new ResolveCitizenByNationalIdRequest { NationalIdHash = Google.Protobuf.ByteString.CopyFrom(nationalIdHash) }, cancellationToken: cancellationToken);
            return Guid.TryParse(response.CitizenId, out var id) ? id : null;
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
        catch (RpcException ex)
        {
            throw GrpcErrors.FromRpcException(ex);
        }
    }

    // Không có tài khoản ứng với token: 401, không lộ là "không tìm thấy".
    private static GdddException Translate(RpcException ex) =>
        ex.StatusCode == StatusCode.NotFound ? new GdddException(ErrorCodes.AuthRequired, innerException: ex) : GrpcErrors.FromRpcException(ex);
}
