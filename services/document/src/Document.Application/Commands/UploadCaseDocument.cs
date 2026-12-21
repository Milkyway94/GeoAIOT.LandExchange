using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Outbox;

namespace Gddd.Document.Application.Commands;

/// <summary>Công dân tải giấy tờ kèm theo hồ sơ (POST /api/v1/cases/{id}/documents).</summary>
/// <param name="CaseId">Mã hồ sơ.</param>
/// <param name="DocumentTypeCode">Mã loại giấy tờ.</param>
/// <param name="SupplementRequestId">Yêu cầu bổ sung nếu nộp theo yêu cầu.</param>
/// <param name="FileName">Tên tệp gốc.</param>
/// <param name="Length">Kích thước tệp.</param>
/// <param name="OpenRead">Mở luồng đọc nội dung (gọi được nhiều lần).</param>
public sealed record UploadCaseDocumentCommand(
    Guid CaseId,
    string? DocumentTypeCode,
    Guid? SupplementRequestId,
    string? FileName,
    long Length,
    Func<Stream> OpenRead);

/// <summary>
/// Xử lý tải giấy tờ: kiểm quyền công dân trên hồ sơ (qua transaction-service), loại giấy tờ, kích thước,
/// kiểu nội dung; băm SHA-256; kiểm chữ ký số với loại yêu cầu ký (QT-C12); ghi tệp mới lên MinIO (không
/// ghi đè, QT-C10); ghi case_document và bản ghi kiểm toán trong cùng một giao dịch.
/// </summary>
public sealed class UploadCaseDocumentHandler(
    IDocumentStore store,
    ICaseAccessDirectory cases,
    IObjectStorage storage,
    IPdfSignatureVerifier verifier,
    ActorContext actor,
    TimeProvider time,
    IDelegationChecker? delegationChecker = null)
{
    /// <summary>Mã hành động trong nhật ký kiểm toán.</summary>
    public const string AuditAction = "case_document.upload";

    /// <summary>Chạy lệnh.</summary>
    public async Task<CaseDocumentView> HandleAsync(UploadCaseDocumentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var citizenId = actor.RequireCitizenId();
        if (string.IsNullOrWhiteSpace(command.DocumentTypeCode))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("document_type_code", "required")]);
        }

        var caseAccess = await cases.FindAsync(command.CaseId, cancellationToken).ConfigureAwait(false);
        await EnsureCitizenMayUploadAsync(caseAccess, citizenId, delegationChecker, cancellationToken).ConfigureAwait(false);
        if (!DocumentRules.AcceptsUpload(caseAccess!.State)
            || (command.SupplementRequestId is not null && caseAccess.State != CaseState.AwaitingSupplement))
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition);
        }

        var type = await store.FindDocumentTypeAsync(command.DocumentTypeCode.Trim(), cancellationToken).ConfigureAwait(false);
        UploadPolicy.EnsureTypeAccepted(type, caseAccess.CaseType);

        var (sha256, header, content) = await ReadAsync(command, type!.RequiresDigitalSignature, cancellationToken).ConfigureAwait(false);
        var mime = UploadPolicy.EnsureFileAccepted(type, command.Length, header);
        var signature = type.RequiresDigitalSignature
            ? await CheckSignatureAsync(mime, content!, cancellationToken).ConfigureAwait(false)
            : SignatureCheck.NotApplicable;

        // Đầu chuỗi phiên bản tính cả bản của bên khác cùng hồ sơ (công dân không thấy dòng đó): hai bên tải
        // cùng loại giấy tờ không còn vấp uq_case_document_version (T2.C2).
        var head = await store.GetVersionHeadAsync(command.CaseId, type.Code, cancellationToken).ConfigureAwait(false);
        var documentId = Guid.CreateVersion7();
        var file = new StoredFile(
            UploadPolicy.SanitizeFileName(command.FileName, mime),
            DocumentRules.StorageKey(command.CaseId, documentId),
            mime,
            command.Length,
            sha256);
        var now = time.GetUtcNow();
        var document = CaseDocument.UploadByCitizen(
            documentId, command.CaseId, type, head, file, signature, command.SupplementRequestId, citizenId, now);

        await using (var stream = command.OpenRead())
        {
            await storage.PutAsync(file.StorageKey, stream, file.SizeBytes, mime, sha256, null, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            store.Add(document);
            store.RecordAudit(BuildAudit(document, caseAccess, file, signature), actor.ToEventActor(), actor.RequestId, now);
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Giao dịch không thành: xoá tệp mồ côi vừa ghi, không để tệp không có bản ghi.
            await storage.DeleteAsync(file.StorageKey, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        return new CaseDocumentView(
            document,
            type.Name,
            storage.PresignGet(file.StorageKey, DocumentRules.DownloadUrlLifetime, now),
            now + DocumentRules.DownloadUrlLifetime);
    }

    /// <summary>
    /// Công dân được tải khi là người lập hồ sơ hoặc là một bên trực tiếp. Hồ sơ không có hoặc không liên
    /// quan thì NOT_FOUND (không lộ sự tồn tại, docs/06 mục 7.1).
    /// </summary>
    internal static async Task EnsureCitizenMayUploadAsync(
        CaseAccess? caseAccess, Guid citizenId, IDelegationChecker? checker, CancellationToken cancellationToken)
    {
        if (caseAccess is null)
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        if (caseAccess.CreatedByCitizenId == citizenId && caseAccess.CreatedViaDelegationId is null)
        {
            return;
        }

        if (caseAccess.Parties.Any(p => p.CitizenId == citizenId && p.DelegationId is null))
        {
            return;
        }

        if (caseAccess.CreatedByCitizenId == citizenId && caseAccess.CreatedViaDelegationId is { } delegationId)
        {
            // Hồ sơ do người được uỷ quyền lập: bên chủ sử dụng trên hồ sơ là principal (CitizenId), agent là người lập.
            // Uỷ quyền phải còn hiệu lực với action upload_document (AC-046: thu hồi/hết hạn thì dừng quyền của agent).
            var granted = caseAccess.Parties.FirstOrDefault(p => p.DelegationId == delegationId && p.CitizenId is not null);
            if (granted?.CitizenId is { } principal)
            {
                var check = await (checker ?? throw new GdddException(ErrorCodes.PermissionDenied))
                    .CheckAsync(principal, citizenId, "upload_document", caseAccess.ParcelId, cancellationToken).ConfigureAwait(false);
                if (check.Allowed && check.DelegationId == delegationId)
                {
                    return;
                }
            }

            throw new GdddException(ErrorCodes.PermissionDenied);
        }

        if (caseAccess.Parties.Any(p => p.CitizenId == citizenId))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }

        throw new GdddException(ErrorCodes.NotFound);
    }

    private static async Task<(byte[] Sha256, byte[] Header, byte[]? Content)> ReadAsync(
        UploadCaseDocumentCommand command, bool keepContent, CancellationToken cancellationToken)
    {
        await using var stream = command.OpenRead();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var header = new byte[FileContentSniffer.HeaderLength];
        var headerLength = 0;
        using var copy = keepContent ? new MemoryStream() : null;
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            hash.AppendData(buffer, 0, read);
            if (headerLength < header.Length)
            {
                var take = Math.Min(header.Length - headerLength, read);
                Array.Copy(buffer, 0, header, headerLength, take);
                headerLength += take;
            }

            copy?.Write(buffer, 0, read);
        }

        return (hash.GetHashAndReset(), header[..headerLength], copy?.ToArray());
    }

    private async Task<SignatureCheck> CheckSignatureAsync(string mime, byte[] content, CancellationToken cancellationToken)
    {
        if (mime != FileContentSniffer.Pdf)
        {
            // Chữ ký PAdES chỉ có trên PDF; ảnh chụp không mang chữ ký số kiểm được.
            var info = new JsonObject { ["format"] = "none", ["reason"] = "not_pdf", ["checked_at"] = time.GetUtcNow().ToString("O") };
            return new SignatureCheck(DocumentSignatureStatus.Invalid, info.ToJsonString());
        }

        var result = await verifier.VerifyAsync(content, cancellationToken).ConfigureAwait(false);
        var status = result.Outcome switch
        {
            PdfSignatureOutcome.Valid => DocumentSignatureStatus.Valid,
            PdfSignatureOutcome.Expired => DocumentSignatureStatus.Expired,
            _ => DocumentSignatureStatus.Invalid,
        };
        return new SignatureCheck(status, result.Info.ToJsonString());
    }

    private AuditEntry BuildAudit(CaseDocument document, CaseAccess caseAccess, StoredFile file, SignatureCheck signature)
    {
        var details = new JsonObject
        {
            ["case_id"] = document.CaseId.ToString("D"),
            ["document_type_code"] = document.DocumentTypeCode,
            ["version_no"] = document.VersionNo,
            ["supersedes_id"] = document.SupersedesId?.ToString("D"),
            ["sha256"] = file.Sha256Hex,
            ["size_bytes"] = file.SizeBytes,
            ["mime_type"] = file.MimeType,
            ["signature_status"] = EnumText.ToText(signature.Status),
            ["review_status"] = EnumText.ToText(document.ReviewStatus),
        };
        if (JsonNode.Parse(signature.InfoJson) is JsonObject info && info["signatures"] is JsonArray signatures)
        {
            var serials = new JsonArray();
            foreach (var item in signatures)
            {
                if (item?["certificate_serial"]?.GetValue<string>() is { } serial)
                {
                    serials.Add((JsonNode)JsonValue.Create(serial));
                }
            }

            details["certificate_serials"] = serials;
        }

        return new AuditEntry
        {
            Category = AuditCategory.DataEdit,
            ActionCode = AuditAction,
            ActionLabel = "Tải giấy tờ kèm theo hồ sơ",
            ActorRoleCode = actor.PrimaryRole,
            TargetType = "case_document",
            TargetId = document.Id,
            TargetLabel = caseAccess.CaseCode,
            AdminUnitCode = caseAccess.AdminUnitCode,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            Details = details,
            SourceService = AuditSource.ServiceName,
        };
    }
}
