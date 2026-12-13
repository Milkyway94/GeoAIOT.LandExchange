using Gddd.Document.V1;
using Gddd.Errors;
using Google.Protobuf;
using Grpc.Core;
using LandParcel.Application;
using LandParcel.Infrastructure.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LandParcel.Infrastructure.Integration;

/// <summary>Cấu hình gọi document-service (mục <c>Document</c>).</summary>
public sealed class DocumentOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Document";

    /// <summary>Địa chỉ gRPC của document-service.</summary>
    public Uri? GrpcAddress { get; set; }

    /// <summary>Hạn mỗi lời gọi.</summary>
    public TimeSpan CallTimeout { get; set; } = TimeSpan.FromSeconds(15);
}

/// <summary>
/// Kiểm chữ ký số qua <c>gddd.document.v1.DocumentService/VerifySignature</c> (docs/04 QT-R7). Gửi
/// <c>signed_digest</c> kèm <c>signed_object</c> (đối tượng năm khoá của docs/09 mục 9.4a) để document-service tự
/// tuần tự hoá JCS, băm, so và lưu chuỗi JCS (task T2.C5). <c>valid = false</c> (kể cả <c>digest_mismatch</c>)
/// trả về cho tầng ứng dụng, thành 403 AUTH_SIGNATURE_INVALID. Mọi lỗi gọi (không phản hồi, chưa kiểm được thu
/// hồi CC-148, chưa hiện thực) đều là INTEGRATION_UNAVAILABLE (502): không kiểm được thì không gỡ chặn, không có
/// đường bỏ qua bước kiểm.
/// </summary>
public sealed class GrpcSignatureVerifier(DocumentService.DocumentServiceClient client, IOptions<DocumentOptions> options) : ISignatureVerifier
{
    /// <inheritdoc />
    public async Task<SignatureVerification> VerifyAsync(
        string signatureId, string certificateSerial, Guid officerId, SignedActionDigest signedAction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(signedAction);
        try
        {
            var response = await client.VerifySignatureAsync(
                BuildRequest(signatureId, certificateSerial, officerId, signedAction),
                deadline: DateTime.UtcNow.Add(options.Value.CallTimeout),
                cancellationToken: cancellationToken);
            return new SignatureVerification(
                response.Valid, response.HasFailureReason ? response.FailureReason : null, response.SignedAt?.ToDateTimeOffset());
        }
        catch (RpcException ex) when (ex.StatusCode != StatusCode.Cancelled)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Không kiểm được chữ ký số.", innerException: ex);
        }
    }

    /// <summary>Thông điệp gửi đi: mã băm 32 byte và đối tượng được ký (thân đã bỏ khối signature, dạng JCS).</summary>
    public static VerifySignatureRequest BuildRequest(string signatureId, string certificateSerial, Guid officerId, SignedActionDigest signedAction)
    {
        ArgumentNullException.ThrowIfNull(signedAction);
        var signedObject = new SignedObject
        {
            ActionCode = signedAction.Action.ActionCode,
            TargetType = signedAction.Action.TargetType,
            TargetId = signedAction.Action.TargetId,
            BodyJson = signedAction.BodyJson(),
        };
        if (signedAction.Action.TargetVersion is { } version)
        {
            signedObject.TargetVersion = version; // vắng mặt ứng với null (proto optional)
        }

        return new VerifySignatureRequest
        {
            SignatureId = signatureId,
            CertificateSerial = certificateSerial,
            OfficerId = officerId.ToString("D"),
            SignedDigest = ByteString.CopyFrom(signedAction.Digest),
            SignedObject = signedObject,
        };
    }
}

/// <summary>
/// Lưu bản scan văn bản ngăn chặn qua <c>DocumentService/StoreRestrictionScan</c> (task T2.C2): document-service
/// là chủ kho tệp, trả khoá cho parcel_restriction.scanned_document_key. Idempotent theo restriction_id.
/// Phương án dự phòng: CHỈ khi document-service trả UNIMPLEMENTED (RPC chưa sẵn ở bản đang chạy) và
/// <see cref="RestrictionScanOptions.S3FallbackWhenUnimplemented"/> bật, ghi thẳng MinIO bằng
/// <see cref="S3RestrictionScanStore"/> như T2.7. Lỗi khác (không phản hồi, từ chối) không rơi về MinIO.
/// CẦN CHỐT: CC-163 — tệp lớn hơn giới hạn thông điệp gRPC.
/// </summary>
public sealed partial class DocumentServiceScanStore(
    DocumentService.DocumentServiceClient client,
    S3RestrictionScanStore fallback,
    IOptions<RestrictionScanOptions> scanOptions,
    IOptions<DocumentOptions> options,
    ILogger<DocumentServiceScanStore> logger) : IRestrictionScanStore
{
    /// <inheritdoc />
    public async Task<string> StoreAsync(Guid restrictionId, Guid parcelId, ScanUpload file, Guid enteredByOfficerId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        try
        {
            var response = await client.StoreRestrictionScanAsync(
                new StoreRestrictionScanRequest
                {
                    RestrictionId = restrictionId.ToString("D"),
                    Content = ByteString.CopyFrom(file.Content.Span),
                    MimeType = file.ContentType,
                    FileName = file.FileName,
                    EnteredByOfficerId = enteredByOfficerId.ToString("D"),
                    IdempotencyKey = "restriction-scan/" + restrictionId.ToString("D"),
                },
                deadline: DateTime.UtcNow.Add(options.Value.CallTimeout),
                cancellationToken: cancellationToken);
            return string.IsNullOrWhiteSpace(response.ScannedDocumentKey)
                ? throw new GdddException(ErrorCodes.IntegrationUnavailable, "Kho tệp không trả khoá lưu bản scan.")
                : response.ScannedDocumentKey;
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.Unimplemented && scanOptions.Value.S3FallbackWhenUnimplemented)
        {
            LogFallback(logger, restrictionId);
            var key = $"restriction-scans/{parcelId:D}/{restrictionId:D}/{file.Sha256Hex()}";
            await fallback.PutAsync(key, file, cancellationToken);
            return key;
        }
        catch (RpcException ex) when (ex.StatusCode != StatusCode.Cancelled)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Không lưu được bản scan văn bản.", innerException: ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "document-service chưa hiện thực StoreRestrictionScan; bản scan của văn bản {RestrictionId} ghi thẳng MinIO (phương án dự phòng)")]
    private static partial void LogFallback(ILogger logger, Guid restrictionId);
}
