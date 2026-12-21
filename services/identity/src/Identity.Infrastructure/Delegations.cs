using Gddd.Document.V1;
using Gddd.Errors;
using Gddd.Landparcel.V1;
using Grpc.Core;
using Identity.Application;

namespace Identity.Infrastructure;

/// <summary>Tra thửa và chủ sử dụng qua land-parcel-service (GetParcelByCode, ListParcelOwners).</summary>
public sealed class GrpcParcelDirectory(LandParcelService.LandParcelServiceClient client) : IParcelDirectory
{
    /// <inheritdoc />
    public async Task<ParcelOwnership?> FindByCodeAsync(string parcelCode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(parcelCode))
        {
            return null;
        }

        GetParcelByCodeResponse response;
        try
        {
            response = await client.GetParcelByCodeAsync(
                new GetParcelByCodeRequest { ParcelCode = parcelCode.Trim() }, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
        catch (RpcException ex)
        {
            throw GrpcErrors.FromRpcException(ex);
        }

        if (response.Parcel is null || !Guid.TryParse(response.Parcel.Id, out var parcelId) || parcelId == Guid.Empty)
        {
            return null;
        }

        ListParcelOwnersResponse owners;
        try
        {
            owners = await client.ListParcelOwnersAsync(
                new ListParcelOwnersRequest { ParcelId = response.Parcel.Id }, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            owners = new ListParcelOwnersResponse();
        }
        catch (RpcException ex)
        {
            throw GrpcErrors.FromRpcException(ex);
        }

        var list = owners.Owners.Select(o => new ParcelOwnerRef(
            o.HasCitizenId && Guid.TryParse(o.CitizenId, out var citizenId) ? citizenId : null,
            o.HasNationalIdHash ? o.NationalIdHash.ToByteArray() : null)).ToList();
        return new ParcelOwnership(parcelId, list);
    }
}

/// <summary>Lưu và kiểm chữ ký PAdES văn bản công chứng qua document-service (StoreDelegationDeed).</summary>
public sealed class GrpcDelegationDocumentStore(DocumentService.DocumentServiceClient client) : IDelegationDocumentStore
{
    /// <inheritdoc />
    public async Task<StoredDelegationDeed> StoreAsync(
        Guid delegationId, Guid principalCitizenId, byte[] content, string? mimeType, string? fileName, string idempotencyKey,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        try
        {
            var response = await client.StoreDelegationDeedAsync(
                new StoreDelegationDeedRequest
                {
                    DelegationId = delegationId.ToString("D"),
                    PrincipalCitizenId = principalCitizenId.ToString("D"),
                    Content = Google.Protobuf.ByteString.CopyFrom(content),
                    MimeType = mimeType ?? string.Empty,
                    FileName = fileName ?? string.Empty,
                    IdempotencyKey = idempotencyKey,
                },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(response.DeedDocumentKey))
            {
                throw new GdddException(ErrorCodes.IntegrationUnavailable, "document-service không trả khoá lưu văn bản uỷ quyền.");
            }

            return new StoredDelegationDeed(response.DeedDocumentKey, response.Sha256.ToByteArray(), response.DeedSignatureStatus);
        }
        catch (RpcException ex)
        {
            throw GrpcErrors.FromRpcException(ex);
        }
    }
}
