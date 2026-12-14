using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Outbox;

namespace Gddd.Document.Application.Commands;

/// <summary>Ký phiếu quyết định (gRPC SignDocument, QT-AC12).</summary>
/// <param name="CaseId">shared.transaction_case.id.</param>
/// <param name="CaseStateHistoryId">transaction.case_state_history.id của quyết định.</param>
/// <param name="DecidedByOfficerId">Cán bộ ra quyết định.</param>
/// <param name="Pdf">PDF chưa ký.</param>
/// <param name="FileName">Tên tệp hiển thị.</param>
/// <param name="IdempotencyKey">Khoá chống lặp của bên gọi.</param>
public sealed record SignDecisionDocumentCommand(
    Guid CaseId,
    Guid CaseStateHistoryId,
    Guid DecidedByOfficerId,
    byte[] Pdf,
    string? FileName,
    string? IdempotencyKey);

/// <summary>
/// Ký PAdES phiếu quyết định do transaction-service dựng, đóng dấu thời gian RFC 3161, lưu vào kho đối tượng
/// và trả khoá cho case_state_history.signed_document_key. Một quyết định một tệp; gọi lại cùng khoá chống
/// lặp trả đúng kết quả lần đầu, khoá khác thì CONFLICT_DUPLICATE. Mỗi lần ký ghi kiểm toán kèm số sê-ri
/// chứng thư (docs/05 mục 5.16) trong cùng giao dịch cơ sở dữ liệu; ghi kiểm toán lỗi thì xoá tệp vừa ghi.
/// <para>
/// Người ký và chứng thư: CẦN CHỐT: CC-150 — tới khi chốt, ký bằng chứng thư tổ chức (hồ sơ khoá cấu hình
/// <c>Signatures:DecisionSigningKeyId</c>), người quyết định ghi vào /Reason của chữ ký, không thay người ký.
/// </para>
/// </summary>
public sealed class SignDecisionDocumentHandler(
    IDecisionDocumentSigner signer,
    IObjectStorage storage,
    IDocumentStore store,
    InternalFileLimits limits,
    ActorContext actor,
    TimeProvider time)
{
    /// <summary>Mã hành động trong nhật ký kiểm toán.</summary>
    public const string AuditAction = "decision_document.sign";

    /// <summary>Chạy lệnh.</summary>
    public async Task<StoredInternalObject> HandleAsync(SignDecisionDocumentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        InternalObjectIdempotency.RequireId(command.CaseId, "case_id");
        InternalObjectIdempotency.RequireId(command.CaseStateHistoryId, "case_state_history_id");
        InternalObjectIdempotency.RequireId(command.DecidedByOfficerId, "decided_by_officer_id");
        var idempotencyHash = InternalObjectIdempotency.HashKey(command.IdempotencyKey);
        InternalObjectIdempotency.RequireSize(command.Pdf, limits.DecisionPdfMaxBytes, "pdf");
        if (FileContentSniffer.Detect(command.Pdf.AsSpan(0, Math.Min(command.Pdf.Length, FileContentSniffer.HeaderLength))) != FileContentSniffer.Pdf)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("pdf", "not_pdf")]);
        }

        var key = DocumentRules.DecisionDocumentKey(command.CaseId, command.CaseStateHistoryId);
        var replay = await InternalObjectIdempotency.ReplayAsync(storage, key, idempotencyHash, ErrorCodes.ConflictDuplicate, cancellationToken).ConfigureAwait(false);
        if (replay is not null)
        {
            return replay;
        }

        // CẦN CHỐT: CC-150 — người quyết định ghi trong lý do ký, chữ ký là của chứng thư tổ chức giả lập.
        var reason = string.Create(CultureInfo.InvariantCulture,
            $"Phiếu quyết định hồ sơ {command.CaseId:D}; người quyết định {command.DecidedByOfficerId:D}");
        var signature = await signer.SignAsync(command.Pdf, reason, cancellationToken).ConfigureAwait(false);
        var sha256 = SHA256.HashData(signature.SignedPdf);
        var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [InternalObjectIdempotency.IdempotencyMeta] = idempotencyHash,
            [InternalObjectIdempotency.Sha256Meta] = Convert.ToHexStringLower(sha256),
            [InternalObjectIdempotency.SignedAtMeta] = signature.TimestampedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
        };
        InternalObjectIdempotency.AddFileName(metadata, command.FileName);
        var raced = await InternalObjectIdempotency.PutOrReplayAsync(
            storage, key, signature.SignedPdf, FileContentSniffer.Pdf, sha256, metadata, ErrorCodes.ConflictDuplicate, cancellationToken).ConfigureAwait(false);
        if (raced is not null)
        {
            return raced;
        }

        try
        {
            store.RecordAudit(BuildAudit(command, signature, sha256), actor.ToEventActor(), actor.RequestId, time.GetUtcNow());
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Không để tệp đã ký mà không có bản ghi kiểm toán; bên gọi thử lại sẽ ký lại.
            await storage.DeleteAsync(key, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        return new StoredInternalObject(key, sha256, signature.TimestampedAt, Replayed: false);
    }

    private static AuditEntry BuildAudit(SignDecisionDocumentCommand command, DecisionSignature signature, byte[] sha256) => new()
    {
        Category = AuditCategory.DataEdit,
        ActionCode = AuditAction,
        ActionLabel = "Ký số phiếu quyết định",
        TargetType = "case_state_history",
        TargetId = command.CaseStateHistoryId,
        SourceService = AuditSource.ServiceName,
        Details = new JsonObject
        {
            ["case_id"] = command.CaseId.ToString("D"),
            ["decided_by_officer_id"] = command.DecidedByOfficerId.ToString("D"),
            ["key_id"] = signature.KeyId,
            ["certificate_serial"] = signature.CertificateSerial,
            ["certificate_subject"] = signature.CertificateSubject,
            ["timestamped_at"] = signature.TimestampedAt.ToString("O", CultureInfo.InvariantCulture),
            ["tsa_subject"] = signature.TsaSubject,
            ["sha256"] = Convert.ToHexStringLower(sha256),
            ["size_bytes"] = signature.SignedPdf.Length,
            ["signer_basis"] = "CC-150",
        },
    };
}
