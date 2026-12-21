using Gddd.DataScope;
using Gddd.Document.Application;
using Gddd.Document.Application.Commands;
using Gddd.Document.Application.Queries;
using Gddd.Document.Domain;
using Gddd.Document.Infrastructure.Grpc;
using Gddd.Document.V1;
using Gddd.Errors;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Core.Interceptors;
using ProtoCaseDocument = Gddd.Document.V1.CaseDocument;
using ProtoDocumentType = Gddd.Document.V1.DocumentType;
using ProtoReviewStatus = Gddd.Document.V1.DocumentReviewStatus;
using ProtoSignatureStatus = Gddd.Common.V1.DocumentSignatureStatus;

namespace Gddd.Document.Api.Grpc;

/// <summary>
/// <c>gddd.document.v1.DocumentService</c> cho transaction-service. Chạy bằng tài khoản dịch vụ
/// (<see cref="InternalCallInterceptor"/>); bên gọi đã kiểm phạm vi hồ sơ trước khi hỏi giấy tờ.
/// </summary>
public sealed class DocumentGrpcService(
    DocumentQueries queries,
    LinkSupplementDocumentsHandler link,
    SignDecisionDocumentHandler sign,
    StoreRestrictionScanHandler scans,
    StoreDelegationDeedHandler delegationDeeds,
    VerifyOfficerSignatureHandler verify,
    GetDownloadUrlHandler downloads) : DocumentService.DocumentServiceBase
{
    /// <inheritdoc />
    public override async Task<GetDownloadUrlResponse> GetDownloadUrl(GetDownloadUrlRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var link = await downloads.HandleAsync(
            new GetDownloadUrlQuery(ParseId(request.CaseId, "case_id"), request.StorageKey), context.CancellationToken);
        var response = new GetDownloadUrlResponse
        {
            DownloadUrl = link.DownloadUrl.AbsoluteUri,
            ExpiresAt = Timestamp.FromDateTimeOffset(link.ExpiresAt),
            FileName = link.FileName,
        };
        if (link.SignedAt is { } signedAt)
        {
            response.SignedAt = Timestamp.FromDateTimeOffset(signedAt);
        }

        return response;
    }

    /// <inheritdoc />
    public override async Task<SignDocumentResponse> SignDocument(SignDocumentRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var result = await sign.HandleAsync(
            new SignDecisionDocumentCommand(
                ParseId(request.CaseId, "case_id"),
                ParseId(request.CaseStateHistoryId, "case_state_history_id"),
                ParseId(request.DecidedByOfficerId, "decided_by_officer_id"),
                request.Pdf.ToByteArray(),
                request.FileName,
                request.IdempotencyKey),
            context.CancellationToken);
        return new SignDocumentResponse
        {
            SignedDocumentKey = result.Key,
            Sha256 = ByteString.CopyFrom(result.Sha256),
            SignedAt = Timestamp.FromDateTimeOffset(result.SignedAt ?? throw new InvalidOperationException("Thiếu thời điểm ký.")),
        };
    }

    /// <inheritdoc />
    public override async Task<StoreRestrictionScanResponse> StoreRestrictionScan(StoreRestrictionScanRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var result = await scans.HandleAsync(
            new StoreRestrictionScanCommand(
                ParseId(request.RestrictionId, "restriction_id"),
                request.Content.ToByteArray(),
                request.MimeType,
                request.FileName,
                ParseId(request.EnteredByOfficerId, "entered_by_officer_id"),
                request.IdempotencyKey),
            context.CancellationToken);
        return new StoreRestrictionScanResponse { ScannedDocumentKey = result.Key, Sha256 = ByteString.CopyFrom(result.Sha256) };
    }

    /// <inheritdoc />
    public override async Task<StoreDelegationDeedResponse> StoreDelegationDeed(StoreDelegationDeedRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var result = await delegationDeeds.HandleAsync(
            new StoreDelegationDeedCommand(
                ParseId(request.DelegationId, "delegation_id"),
                ParseId(request.PrincipalCitizenId, "principal_citizen_id"),
                request.Content.ToByteArray(),
                request.MimeType,
                request.FileName,
                request.IdempotencyKey),
            context.CancellationToken);
        return new StoreDelegationDeedResponse
        {
            DeedDocumentKey = result.Key,
            Sha256 = ByteString.CopyFrom(result.Sha256),
            DeedSignatureStatus = result.SignatureStatus,
        };
    }

    /// <inheritdoc />
    public override async Task<VerifySignatureResponse> VerifySignature(VerifySignatureRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var result = await verify.HandleAsync(
            new VerifyOfficerSignatureQuery(
                request.SignatureId,
                request.CertificateSerial,
                ParseOptionalId(request.OfficerId, "officer_id"),
                request.SignedDigest.ToByteArray(),
                ToInput(request.SignedObject),
                ParseOptionalId(request.CitizenId, "citizen_id")),
            context.CancellationToken);
        var response = new VerifySignatureResponse { Valid = result.Valid };
        if (result.FailureReason is { } reason)
        {
            response.FailureReason = reason;
        }

        if (result.SignedAt is { } signedAt)
        {
            response.SignedAt = Timestamp.FromDateTimeOffset(signedAt);
        }

        return response;
    }

    /// <inheritdoc />
    public override async Task<ListCaseDocumentsResponse> ListCaseDocuments(ListCaseDocumentsRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var documents = await queries.ListCaseDocumentsAsync(ParseId(request.CaseId, "case_id"), request.IncludeSuperseded, context.CancellationToken);
        var response = new ListCaseDocumentsResponse();
        response.Documents.AddRange(documents.Select(ToProto));
        return response;
    }

    /// <inheritdoc />
    public override async Task<GetCaseDocumentResponse> GetCaseDocument(GetCaseDocumentRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var document = await queries.GetCaseDocumentAsync(ParseId(request.DocumentId, "document_id"), context.CancellationToken);
        return new GetCaseDocumentResponse { Document = ToProto(document) };
    }

    /// <inheritdoc />
    public override async Task<ListDocumentTypesResponse> ListDocumentTypes(ListDocumentTypesRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        if (request.CaseType == Gddd.Common.V1.CaseType.Unspecified)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("case_type", "required")]);
        }

        var types = await queries.ListDocumentTypesForAsync(GrpcCaseAccessDirectory.ToCaseType(request.CaseType), context.CancellationToken);
        var response = new ListDocumentTypesResponse();
        response.DocumentTypes.AddRange(types.Select(ToProto));
        return response;
    }

    /// <inheritdoc />
    public override async Task<LinkSupplementDocumentsResponse> LinkSupplementDocuments(LinkSupplementDocumentsRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var ids = request.DocumentIds.Select(id => ParseId(id, "document_ids")).ToList();
        var documents = await link.HandleAsync(
            new LinkSupplementDocumentsCommand(ParseId(request.CaseId, "case_id"), ParseId(request.SupplementRequestId, "supplement_request_id"), ids),
            context.CancellationToken);
        var response = new LinkSupplementDocumentsResponse();
        response.Documents.AddRange(documents.Select(ToProto));
        return response;
    }

    private static SignedObjectInput? ToInput(SignedObject? signed) => signed is null
        ? null
        : new SignedObjectInput(signed.ActionCode, signed.TargetType, signed.TargetId, signed.HasTargetVersion ? signed.TargetVersion : null, signed.BodyJson);

    // Trường chuỗi proto3: chuỗi rỗng là vắng mặt (VerifySignatureRequest, T2.C10).
    private static Guid? ParseOptionalId(string value, string field) =>
        string.IsNullOrEmpty(value) ? null : ParseId(value, field);

    private static Guid ParseId(string value, string field) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty
            ? id
            : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, "invalid_uuid")]);

    /// <summary>Đổi giấy tờ sang thông điệp proto (không có storage_key, signature_info, ocr).</summary>
    public static ProtoCaseDocument ToProto(Domain.CaseDocument d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var message = new ProtoCaseDocument
        {
            Id = d.Id.ToString("D"),
            CaseId = d.CaseId.ToString("D"),
            DocumentTypeCode = d.DocumentTypeCode,
            VersionNo = d.VersionNo,
            FileName = d.FileName,
            MimeType = d.MimeType,
            SizeBytes = d.SizeBytes,
            Sha256 = ByteString.CopyFrom(d.Sha256),
            SignatureStatus = d.SignatureStatus switch
            {
                DocumentSignatureStatus.Valid => ProtoSignatureStatus.Valid,
                DocumentSignatureStatus.Invalid => ProtoSignatureStatus.Invalid,
                DocumentSignatureStatus.Expired => ProtoSignatureStatus.Expired,
                _ => ProtoSignatureStatus.NotApplicable,
            },
            ReviewStatus = d.ReviewStatus switch
            {
                Domain.DocumentReviewStatus.Pending => ProtoReviewStatus.Pending,
                Domain.DocumentReviewStatus.Accepted => ProtoReviewStatus.Accepted,
                Domain.DocumentReviewStatus.Rejected => ProtoReviewStatus.Rejected,
                _ => ProtoReviewStatus.ResubmitRequired,
            },
            UploadedAt = Timestamp.FromDateTimeOffset(d.UploadedAt),
            Version = d.Version,
        };
        if (d.SupersedesId is { } supersedes)
        {
            message.SupersedesId = supersedes.ToString("D");
        }

        if (d.ReviewNote is { } note)
        {
            message.ReviewNote = note;
        }

        if (d.ReviewedBy is { } reviewer)
        {
            message.ReviewedBy = reviewer.ToString("D");
        }

        if (d.ReviewedAt is { } reviewedAt)
        {
            message.ReviewedAt = Timestamp.FromDateTimeOffset(reviewedAt);
        }

        if (d.SupplementRequestId is { } supplement)
        {
            message.SupplementRequestId = supplement.ToString("D");
        }

        if (d.UploadedByCitizenId is { } citizen)
        {
            message.UploadedByCitizenId = citizen.ToString("D");
        }

        if (d.UploadedByOfficerId is { } officer)
        {
            message.UploadedByOfficerId = officer.ToString("D");
        }

        if (d.WithdrawnAt is { } withdrawnAt)
        {
            message.WithdrawnAt = Timestamp.FromDateTimeOffset(withdrawnAt);
        }

        if (d.DestroyedAt is { } destroyedAt)
        {
            // QT-RT11: dòng vẫn trả để giữ dấu vết; bên gọi không xin đường tải cho giấy tờ này.
            message.DestroyedAt = Timestamp.FromDateTimeOffset(destroyedAt);
        }

        return message;
    }

    /// <summary>Đổi loại giấy tờ sang proto.</summary>
    public static ProtoDocumentType ToProto(Domain.DocumentType t)
    {
        ArgumentNullException.ThrowIfNull(t);
        var message = new ProtoDocumentType
        {
            Code = t.Code,
            Name = t.Name,
            IsRequired = t.IsRequired,
            RequiresDigitalSignature = t.RequiresDigitalSignature,
            RequiresNotarization = t.RequiresNotarization,
            MaxFileSizeMb = t.MaxFileSizeMb,
            SortOrder = t.SortOrder,
        };
        message.AppliesToCaseTypes.AddRange(t.AppliesToCaseTypes.Select(GrpcCaseAccessDirectory.ToProto));
        message.AllowedMimeTypes.AddRange(t.AllowedMimeTypes);
        if (t.LegalBasis is { } basis)
        {
            message.LegalBasis = basis;
        }

        return message;
    }
}

/// <summary>
/// Gắn ngữ cảnh cho lời gọi gRPC nội bộ và đổi <see cref="GdddException"/> sang RpcException theo
/// contracts/proto/LOI.md. CẦN CHỐT: T0.5-INTERNAL-AUTH (CC-106) — xác thực giữa service chưa chốt; lời gọi
/// nội bộ dùng phạm vi tài khoản dịch vụ. Không mở cổng gRPC ra ngoài gateway.
/// </summary>
public sealed class InternalCallInterceptor : Interceptor
{
    /// <summary>Tên tiến trình trong nhật ký.</summary>
    public const string ProcessName = "grpc-internal";

    /// <inheritdoc />
    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request,
        ServerCallContext context,
        UnaryServerMethod<TRequest, TResponse> continuation)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(continuation);
        var http = context.GetHttpContext();
        http.RequestServices.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.ForServiceAccount(ProcessName));
        var actor = http.RequestServices.GetRequiredService<ActorContext>();
        actor.SetSystem(ProcessName);
        actor.RequestId = http.TraceIdentifier;
        try
        {
            return await continuation(request, context);
        }
        catch (GdddException ex)
        {
            throw GrpcErrors.ToRpcException(ex);
        }
        catch (Exception ex) when (ex is not RpcException && DatabaseErrors.TryTranslate(ex, out var translated))
        {
            throw GrpcErrors.ToRpcException(translated);
        }
    }
}
