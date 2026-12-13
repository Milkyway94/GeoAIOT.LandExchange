using System.Text;
using Gddd.Errors;
using Gddd.Signing;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.Extensions.Options;
using Transaction.Application;
using Doc = Gddd.Document.V1;

namespace Transaction.Infrastructure.Integration;

/// <summary>
/// ISignatureVerifier qua <c>gddd.document.v1.DocumentService/VerifySignature</c> (docs/04 QT-SIG1–QT-SIG3, task T2.C10).
/// Luôn gửi <c>signed_object</c> cùng <c>signed_digest</c>; người ký là officer_id hoặc citizen_id (đúng một). INVALID_ARGUMENT
/// thành VALIDATION_FAILED; mọi lỗi gọi khác (UNAVAILABLE, DEADLINE_EXCEEDED, không gọi được, lỗi máy chủ) thành
/// INTEGRATION_UNAVAILABLE: không kiểm được thì không ghi, không có đường bỏ qua bước kiểm.
/// </summary>
public sealed class GrpcSignatureVerifier(Doc.DocumentService.DocumentServiceClient client, IOptions<ServiceEndpointsOptions> options) : ISignatureVerifier
{
    /// <inheritdoc />
    public async Task<SignatureCheck> VerifyAsync(SignedRequest signature, Signer signer, SignedAction action, CancellationToken cancellationToken)
    {
        var request = BuildRequest(signature, signer, action);
        try
        {
            var response = await client.VerifySignatureAsync(request,
                new CallOptions(deadline: DateTime.UtcNow.Add(options.Value.Timeout), cancellationToken: cancellationToken));
            return new SignatureCheck(response.Valid, response.HasFailureReason ? response.FailureReason : null);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.InvalidArgument)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("signature", "invalid_argument")], innerException: ex);
        }
        catch (RpcException ex) when (ex.StatusCode != StatusCode.Cancelled || !cancellationToken.IsCancellationRequested)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Không kiểm được chữ ký số.", innerException: ex);
        }
    }

    /// <summary>Thông điệp gửi đi: mã băm 32 byte của chuỗi JCS và đối tượng được ký năm khoá (docs/09 mục 9.4a).</summary>
    public static Doc.VerifySignatureRequest BuildRequest(SignedRequest signature, Signer signer, SignedAction action)
    {
        ArgumentNullException.ThrowIfNull(signature);
        ArgumentNullException.ThrowIfNull(signer);
        ArgumentNullException.ThrowIfNull(action);
        if ((signer.OfficerId is null) == (signer.CitizenId is null))
        {
            throw new ArgumentException("Đúng một trong officer_id, citizen_id phải có giá trị.", nameof(signer));
        }

        var signedObject = new Doc.SignedObject
        {
            ActionCode = action.ActionCode,
            TargetType = action.TargetType,
            TargetId = action.TargetId,
            BodyJson = Encoding.UTF8.GetString(JsonCanonicalizer.Canonicalize(BodyWithoutSignature(action))),
        };
        if (action.TargetVersion is { } version)
        {
            signedObject.TargetVersion = version; // vắng mặt ứng với null (proto optional)
        }

        return new Doc.VerifySignatureRequest
        {
            SignatureId = signature.SignatureId,
            CertificateSerial = signature.CertificateSerial,
            OfficerId = signer.OfficerId?.ToString("D") ?? string.Empty,
            CitizenId = signer.CitizenId?.ToString("D") ?? string.Empty,
            SignedDigest = ByteString.CopyFrom(action.Digest()),
            SignedObject = signedObject,
        };
    }

    private static System.Text.Json.Nodes.JsonObject BodyWithoutSignature(SignedAction action)
    {
        var body = new System.Text.Json.Nodes.JsonObject();
        foreach (var (name, value) in action.Body ?? [])
        {
            if (!string.Equals(name, SignedAction.SignatureProperty, StringComparison.Ordinal))
            {
                body[name] = value?.DeepClone();
            }
        }

        return body;
    }
}
