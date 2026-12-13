using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Gddd.Errors;

namespace Gddd.Document.Application.Commands;

/// <summary>Khoá lưu và băm của một đối tượng ghi qua gRPC nội bộ.</summary>
/// <param name="Key">Khoá lưu (không trả ra ngoài API, QT-C11).</param>
/// <param name="Sha256">SHA-256 nội dung, 32 byte.</param>
/// <param name="SignedAt">Thời điểm ký theo TSA (chỉ phiếu quyết định).</param>
/// <param name="Replayed">true khi là kết quả của lần gọi đầu cùng khoá chống lặp.</param>
public sealed record StoredInternalObject(string Key, byte[] Sha256, DateTimeOffset? SignedAt, bool Replayed);

/// <summary>
/// Chống lặp cho hai RPC ghi kho đối tượng (SignDocument, StoreRestrictionScan). Schema document không có bảng
/// khoá chống lặp, nên khoá chống lặp (dạng băm) ghi vào siêu dữ liệu của chính đối tượng; khoá đối tượng tất
/// định theo yêu cầu, ghi bằng If-None-Match nên hai lời gọi đồng thời chỉ một lời ghi được.
/// </summary>
internal static class InternalObjectIdempotency
{
    public const string IdempotencyMeta = "idempotency-key-sha256";
    public const string Sha256Meta = "content-sha256";
    public const string SignedAtMeta = "signed-at";

    /// <summary>Tên tệp hiển thị, mã hoá phần trăm (RFC 3986) vì siêu dữ liệu S3 chỉ nhận ASCII (GetDownloadUrl).</summary>
    public const string FileNameMeta = "file-name";

    /// <summary>Độ dài tối đa của một giá trị siêu dữ liệu (S3ObjectStorage).</summary>
    public const int MaxMetadataValueLength = 256;

    public const int MaxIdempotencyKeyLength = 200;

    /// <summary>
    /// Ghi tên tệp hiển thị vào siêu dữ liệu nếu có và vừa giới hạn sau khi mã hoá; không vừa thì bỏ (bên đọc dùng
    /// tên mặc định), không làm hỏng lời ký.
    /// </summary>
    public static void AddFileName(Dictionary<string, string> metadata, string? fileName)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return;
        }

        var encoded = Uri.EscapeDataString(Path.GetFileName(fileName.Trim()));
        if (encoded.Length is > 0 and <= MaxMetadataValueLength)
        {
            metadata[FileNameMeta] = encoded;
        }
    }

    /// <summary>Băm hex chữ thường của khoá chống lặp; thiếu thì IDEMPOTENCY_KEY_REQUIRED.</summary>
    public static string HashKey(string? idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            throw new GdddException(ErrorCodes.IdempotencyKeyRequired, details: [new ErrorDetail("idempotency_key", "required")]);
        }

        if (idempotencyKey.Length > MaxIdempotencyKeyLength)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("idempotency_key", "too_long")]);
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(idempotencyKey)));
    }

    /// <summary>
    /// Kết quả của lần gọi trước nếu đối tượng đã có. Đối tượng đã có mà khoá chống lặp khác thì
    /// <paramref name="conflictCode"/>.
    /// </summary>
    public static async Task<StoredInternalObject?> ReplayAsync(
        IObjectStorage storage, string key, string idempotencyHash, string conflictCode, CancellationToken cancellationToken)
    {
        var existing = await storage.HeadAsync(key, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return null;
        }

        if (!existing.Metadata.TryGetValue(IdempotencyMeta, out var stored) || !string.Equals(stored, idempotencyHash, StringComparison.Ordinal)
            || !existing.Metadata.TryGetValue(Sha256Meta, out var sha))
        {
            throw new GdddException(conflictCode);
        }

        DateTimeOffset? signedAt = existing.Metadata.TryGetValue(SignedAtMeta, out var at)
            ? DateTimeOffset.Parse(at, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            : null;
        return new StoredInternalObject(key, Convert.FromHexString(sha), signedAt, Replayed: true);
    }

    /// <summary>Ghi đối tượng; thua cuộc đua ghi đồng thời thì trả kết quả của lời ghi thắng.</summary>
    public static async Task<StoredInternalObject?> PutOrReplayAsync(
        IObjectStorage storage,
        string key,
        byte[] content,
        string contentType,
        byte[] sha256,
        Dictionary<string, string> metadata,
        string conflictCode,
        CancellationToken cancellationToken)
    {
        try
        {
            using var stream = new MemoryStream(content, writable: false);
            await storage.PutAsync(key, stream, content.Length, contentType, sha256, metadata, cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (GdddException ex) when (ex.Code == ErrorCodes.ConflictDuplicate)
        {
            return await ReplayAsync(storage, key, metadata[IdempotencyMeta], conflictCode, cancellationToken).ConfigureAwait(false)
                ?? throw new GdddException(conflictCode, innerException: ex);
        }
    }

    /// <summary>Kiểm mã dạng UUID khác rỗng.</summary>
    public static void RequireId(Guid value, string field)
    {
        if (value == Guid.Empty)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, "invalid_uuid")]);
        }
    }

    /// <summary>Kiểm kích thước nội dung.</summary>
    public static void RequireSize(byte[]? content, long max, string field)
    {
        if (content is null || content.Length == 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, "required")]);
        }

        if (content.Length > max)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, "too_large")]);
        }
    }
}
