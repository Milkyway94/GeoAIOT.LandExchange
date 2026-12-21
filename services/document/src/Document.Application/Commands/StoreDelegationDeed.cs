using System.Security.Cryptography;
using Gddd.Document.Domain;
using Gddd.Errors;

namespace Gddd.Document.Application.Commands;

/// <summary>Lưu và kiểm chữ ký số văn bản uỷ quyền công chứng (gRPC StoreDelegationDeed, QT-ID7).</summary>
/// <param name="DelegationId">identity.delegation.id.</param>
/// <param name="PrincipalCitizenId">identity.citizen.id của người uỷ quyền.</param>
/// <param name="Content">Nội dung PDF.</param>
/// <param name="MimeType">Kiểu MIME bên gọi khai.</param>
/// <param name="FileName">Tên tệp gốc.</param>
/// <param name="IdempotencyKey">Khoá chống lặp.</param>
public sealed record StoreDelegationDeedCommand(
    Guid DelegationId,
    Guid PrincipalCitizenId,
    byte[] Content,
    string? MimeType,
    string? FileName,
    string? IdempotencyKey);

/// <summary>Kết quả lưu văn bản uỷ quyền.</summary>
/// <param name="Key">Khoá lưu trong kho đối tượng (không rời khỏi document-service).</param>
/// <param name="Sha256">SHA-256 nội dung tệp.</param>
/// <param name="SignatureStatus">valid, invalid, expired hoặc not_applicable.</param>
public sealed record StoredDelegationDeed(string Key, byte[] Sha256, string SignatureStatus);

/// <summary>
/// Ghi văn bản uỷ quyền công chứng vào kho đối tượng của document-service và kiểm chữ ký PAdES (QT-ID7):
/// chữ ký không hợp lệ, hết hạn hoặc tệp không có chữ ký vẫn được lưu và trả trạng thái tương ứng để
/// identity-service giữ uỷ quyền ở pending_verification cho cán bộ xác nhận thủ công. Gọi lại cùng khoá chống
/// lặp trả đúng kết quả lần đầu; cùng khoá mà nội dung khác trả IDEMPOTENCY_KEY_REUSED.
/// </summary>
public sealed class StoreDelegationDeedHandler(IObjectStorage storage, IPdfSignatureVerifier verifier, InternalFileLimits limits)
{
    private const string SignatureStatusMeta = "delegation-signature-status";

    /// <summary>Chạy lệnh.</summary>
    public async Task<StoredDelegationDeed> HandleAsync(StoreDelegationDeedCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        InternalObjectIdempotency.RequireId(command.DelegationId, "delegation_id");
        InternalObjectIdempotency.RequireId(command.PrincipalCitizenId, "principal_citizen_id");
        var idempotencyHash = InternalObjectIdempotency.HashKey(command.IdempotencyKey);
        InternalObjectIdempotency.RequireSize(command.Content, limits.DelegationDeedMaxBytes, "content");
        var mime = FileContentSniffer.Detect(command.Content.AsSpan(0, Math.Min(command.Content.Length, FileContentSniffer.HeaderLength)));
        if (!string.Equals(mime, FileContentSniffer.Pdf, StringComparison.Ordinal))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("content", "pdf_required")]);
        }

        var sha256 = SHA256.HashData(command.Content);
        var key = DocumentRules.DelegationDeedKey(command.DelegationId, idempotencyHash);
        if (await storage.HeadAsync(key, cancellationToken).ConfigureAwait(false) is { } head)
        {
            return Replay(key, head.Metadata, idempotencyHash, sha256);
        }

        var verification = await verifier.VerifyAsync(command.Content, cancellationToken).ConfigureAwait(false);
        var status = verification.Outcome switch
        {
            PdfSignatureOutcome.Valid => "valid",
            PdfSignatureOutcome.Invalid => "invalid",
            PdfSignatureOutcome.Expired => "expired",
            _ => "not_applicable",
        };
        var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [InternalObjectIdempotency.IdempotencyMeta] = idempotencyHash,
            [InternalObjectIdempotency.Sha256Meta] = Convert.ToHexStringLower(sha256),
            [SignatureStatusMeta] = status,
        };
        try
        {
            using var stream = new MemoryStream(command.Content, writable: false);
            await storage.PutAsync(key, stream, command.Content.Length, FileContentSniffer.Pdf, sha256, metadata, cancellationToken).ConfigureAwait(false);
            return new StoredDelegationDeed(key, sha256, status);
        }
        catch (GdddException ex) when (ex.Code == ErrorCodes.ConflictDuplicate)
        {
            var raced = await storage.HeadAsync(key, cancellationToken).ConfigureAwait(false)
                ?? throw new GdddException(ErrorCodes.IdempotencyKeyReused, innerException: ex);
            return Replay(key, raced.Metadata, idempotencyHash, sha256);
        }
    }

    private static StoredDelegationDeed Replay(string key, IReadOnlyDictionary<string, string> metadata, string idempotencyHash, byte[] sha256)
    {
        if (!metadata.TryGetValue(InternalObjectIdempotency.IdempotencyMeta, out var storedIdempotency)
            || !string.Equals(storedIdempotency, idempotencyHash, StringComparison.Ordinal)
            || !metadata.TryGetValue(InternalObjectIdempotency.Sha256Meta, out var sha)
            || !string.Equals(sha, Convert.ToHexStringLower(sha256), StringComparison.Ordinal))
        {
            throw new GdddException(ErrorCodes.IdempotencyKeyReused);
        }

        return new StoredDelegationDeed(key, sha256, metadata.GetValueOrDefault(SignatureStatusMeta, "not_applicable"));
    }
}
