using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Outbox;

namespace Gddd.Document.Application.Commands;

/// <summary>Lưu bản scan văn bản ngăn chặn nhập tay (gRPC StoreRestrictionScan, QT-R2).</summary>
/// <param name="RestrictionId">land_parcel.parcel_restriction.id.</param>
/// <param name="Content">Nội dung tệp.</param>
/// <param name="MimeType">Kiểu MIME bên gọi khai.</param>
/// <param name="FileName">Tên tệp gốc.</param>
/// <param name="EnteredByOfficerId">Cán bộ nhập.</param>
/// <param name="IdempotencyKey">Khoá chống lặp.</param>
public sealed record StoreRestrictionScanCommand(
    Guid RestrictionId,
    byte[] Content,
    string? MimeType,
    string? FileName,
    Guid EnteredByOfficerId,
    string? IdempotencyKey);

/// <summary>
/// Ghi bản scan vào kho đối tượng của document-service (land-parcel-service không ghi thẳng kho), băm SHA-256,
/// kiểu nội dung theo byte đầu tệp (PDF, JPEG, PNG), giới hạn kích thước <see cref="InternalFileLimits"/>
/// (CẦN CHỐT: T2.7-SCAN-STORAGE, CC-163). Gọi lại cùng khoá chống lặp trả đúng khoá lưu lần đầu; cùng khoá
/// mà nội dung khác thì IDEMPOTENCY_KEY_REUSED. Bản ghi kiểm toán ghi cùng giao dịch.
/// </summary>
public sealed class StoreRestrictionScanHandler(
    IObjectStorage storage,
    IDocumentStore store,
    InternalFileLimits limits,
    ActorContext actor,
    TimeProvider time)
{
    /// <summary>Mã hành động trong nhật ký kiểm toán.</summary>
    public const string AuditAction = "parcel_restriction.store_scan";

    /// <summary>Chạy lệnh.</summary>
    public async Task<StoredInternalObject> HandleAsync(StoreRestrictionScanCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        InternalObjectIdempotency.RequireId(command.RestrictionId, "restriction_id");
        InternalObjectIdempotency.RequireId(command.EnteredByOfficerId, "entered_by_officer_id");
        var idempotencyHash = InternalObjectIdempotency.HashKey(command.IdempotencyKey);
        InternalObjectIdempotency.RequireSize(command.Content, limits.RestrictionScanMaxBytes, "content");
        var mime = FileContentSniffer.Detect(command.Content.AsSpan(0, Math.Min(command.Content.Length, FileContentSniffer.HeaderLength)))
            ?? throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("content", "unsupported_type")]);
        if (!string.IsNullOrWhiteSpace(command.MimeType) && !string.Equals(command.MimeType.Trim(), mime, StringComparison.OrdinalIgnoreCase))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("mime_type", "mismatch")]);
        }

        var sha256 = SHA256.HashData(command.Content);
        var key = DocumentRules.RestrictionScanKey(command.RestrictionId, idempotencyHash);
        var replay = await InternalObjectIdempotency.ReplayAsync(storage, key, idempotencyHash, ErrorCodes.IdempotencyKeyReused, cancellationToken).ConfigureAwait(false)
            ?? await PutAsync(key, mime, sha256, idempotencyHash, command, cancellationToken).ConfigureAwait(false);
        if (replay is not null)
        {
            return replay.Sha256.AsSpan().SequenceEqual(sha256) ? replay : throw new GdddException(ErrorCodes.IdempotencyKeyReused);
        }

        try
        {
            store.RecordAudit(new AuditEntry
            {
                Category = AuditCategory.DataEdit,
                ActionCode = AuditAction,
                ActionLabel = "Lưu bản scan văn bản ngăn chặn",
                TargetType = "parcel_restriction",
                TargetId = command.RestrictionId,
                SourceService = AuditSource.ServiceName,
                Details = new JsonObject
                {
                    ["entered_by_officer_id"] = command.EnteredByOfficerId.ToString("D"),
                    ["sha256"] = Convert.ToHexStringLower(sha256),
                    ["size_bytes"] = command.Content.Length,
                    ["mime_type"] = mime,
                    ["file_name"] = UploadPolicy.SanitizeFileName(command.FileName, mime),
                },
            }, actor.ToEventActor(), actor.RequestId, time.GetUtcNow());
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await storage.DeleteAsync(key, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        return new StoredInternalObject(key, sha256, null, Replayed: false);
    }

    // null khi ghi mới thành công; khác null khi thua cuộc đua và trả kết quả của lời ghi thắng.
    private Task<StoredInternalObject?> PutAsync(
        string key, string mime, byte[] sha256, string idempotencyHash, StoreRestrictionScanCommand command, CancellationToken cancellationToken) =>
        InternalObjectIdempotency.PutOrReplayAsync(
            storage,
            key,
            command.Content,
            mime,
            sha256,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [InternalObjectIdempotency.IdempotencyMeta] = idempotencyHash,
                [InternalObjectIdempotency.Sha256Meta] = Convert.ToHexStringLower(sha256),
            },
            ErrorCodes.IdempotencyKeyReused,
            cancellationToken);
}
