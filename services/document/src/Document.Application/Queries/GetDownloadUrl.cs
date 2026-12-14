using System.Globalization;
using Gddd.Document.Application.Commands;
using Gddd.Errors;

namespace Gddd.Document.Application.Queries;

/// <summary>Đổi khoá lưu do document-service cấp thành presigned URL (gRPC GetDownloadUrl, task T2.C5).</summary>
/// <param name="CaseId">shared.transaction_case.id mà khoá lưu thuộc về.</param>
/// <param name="StorageKey">Khoá lưu (signed_document_key).</param>
public sealed record GetDownloadUrlQuery(Guid CaseId, string? StorageKey);

/// <summary>Liên kết tải có thời hạn của một tệp do document-service cấp.</summary>
/// <param name="DownloadUrl">Presigned URL.</param>
/// <param name="ExpiresAt">Hết hạn.</param>
/// <param name="FileName">Tên tệp hiển thị.</param>
/// <param name="SignedAt">Thời điểm ký theo TSA, có khi tệp đã ký.</param>
public sealed record DownloadLink(Uri DownloadUrl, DateTimeOffset ExpiresAt, string FileName, DateTimeOffset? SignedAt);

/// <summary>
/// Cấp presigned URL cho khoá lưu do document-service trả ra ngoài service (SignDocumentResponse.signed_document_key).
/// Bên gọi (transaction-service) đã kiểm quyền người dùng trên hồ sơ (proto DocumentService.GetDownloadUrl);
/// document-service tự kiểm thêm khoá thuộc đúng <c>case_id</c>: chỉ nhận khoá phiếu quyết định đúng dạng
/// <see cref="DocumentRules.DecisionDocumentKey"/> của hồ sơ đó. Khoá giấy tờ công dân tải (QT-C11, không rời
/// service), khoá bản scan văn bản ngăn chặn (không gắn hồ sơ) và khoá của hồ sơ khác đều là NOT_FOUND, như khoá
/// không có, để không lộ khoá nào tồn tại. Thời hạn URL là <see cref="DocumentRules.DownloadUrlLifetime"/>, bên gọi
/// không đặt được.
/// </summary>
public sealed class GetDownloadUrlHandler(IObjectStorage storage, TimeProvider time)
{
    /// <summary>Độ dài tối đa của khoá lưu nhận vào.</summary>
    public const int MaxStorageKeyLength = 512;

    /// <summary>Tên hiển thị khi tệp không có tên đã lưu (tệp ký trước T2.5d).</summary>
    public const string DefaultFileName = "phieu-quyet-dinh.pdf";

    /// <summary>Chạy truy vấn.</summary>
    public async Task<DownloadLink> HandleAsync(GetDownloadUrlQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        InternalObjectIdempotency.RequireId(query.CaseId, "case_id");
        if (string.IsNullOrWhiteSpace(query.StorageKey) || query.StorageKey.Length > MaxStorageKeyLength)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("storage_key", "required")]);
        }

        if (!BelongsToCase(query.StorageKey, query.CaseId))
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        var info = await storage.HeadAsync(query.StorageKey, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var now = time.GetUtcNow();
        return new DownloadLink(
            storage.PresignGet(query.StorageKey, DocumentRules.DownloadUrlLifetime, now),
            now + DocumentRules.DownloadUrlLifetime,
            FileNameOf(info),
            SignedAtOf(info));
    }

    /// <summary>
    /// Khoá là khoá phiếu quyết định của đúng hồ sơ: dựng lại bằng <see cref="DocumentRules.DecisionDocumentKey"/>
    /// rồi so nguyên văn, nên không lọt được khoá có "..", chữ hoa hay dạng UUID khác.
    /// </summary>
    public static bool BelongsToCase(string storageKey, Guid caseId)
    {
        ArgumentNullException.ThrowIfNull(storageKey);
        var name = storageKey[(storageKey.LastIndexOf('/') + 1)..];
        return Path.GetFileNameWithoutExtension(name) is { Length: > 0 } history
            && Guid.TryParseExact(history, "D", out var historyId)
            && historyId != Guid.Empty
            && string.Equals(DocumentRules.DecisionDocumentKey(caseId, historyId), storageKey, StringComparison.Ordinal);
    }

    private static string FileNameOf(StoredObjectInfo info)
    {
        if (info.Metadata.TryGetValue(InternalObjectIdempotency.FileNameMeta, out var encoded))
        {
            try
            {
                var name = Uri.UnescapeDataString(encoded);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    return name;
                }
            }
            catch (UriFormatException)
            {
                // Siêu dữ liệu hỏng: dùng tên mặc định.
            }
        }

        return DefaultFileName;
    }

    private static DateTimeOffset? SignedAtOf(StoredObjectInfo info) =>
        info.Metadata.TryGetValue(InternalObjectIdempotency.SignedAtMeta, out var at)
        && DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var signedAt)
            ? signedAt
            : null;
}
