using Gddd.Document.Domain;

namespace Gddd.Document.Application;

/// <summary>
/// Giấy tờ trả cho công dân (common.yaml CaseDocument). Không có storage_key (QT-C11); liên kết tải là
/// presigned URL thời hạn 5 phút.
/// </summary>
/// <param name="Document">Giấy tờ.</param>
/// <param name="TypeName">document_type.name.</param>
/// <param name="DownloadUrl">Liên kết tải.</param>
/// <param name="DownloadUrlExpiresAt">Hết hạn liên kết.</param>
public sealed record CaseDocumentView(CaseDocument Document, string TypeName, Uri DownloadUrl, DateTimeOffset DownloadUrlExpiresAt);

/// <summary>Hằng số của giấy tờ.</summary>
public static class DocumentRules
{
    /// <summary>Thời hạn presigned URL: 5 phút (QT-C11), không phải tham số cấu hình.</summary>
    public static readonly TimeSpan DownloadUrlLifetime = TimeSpan.FromMinutes(5);

    /// <summary>Khoá đối tượng: theo mã hồ sơ và mã giấy tờ; không chứa tên tệp hay dữ liệu cá nhân.</summary>
    public static string StorageKey(Guid caseId, Guid documentId) =>
        "case-documents/" + caseId.ToString("D") + "/" + documentId.ToString("D");

    /// <summary>Trạng thái hồ sơ cho phép công dân tải giấy tờ: nháp, hoặc đang chờ bổ sung.</summary>
    public static bool AcceptsUpload(CaseState state) => state is CaseState.Draft or CaseState.AwaitingSupplement;
}
