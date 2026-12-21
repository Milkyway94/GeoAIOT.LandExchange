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

    /// <summary>
    /// Khoá phiếu quyết định đã ký: một quyết định (case_state_history) một tệp. Cùng bucket với giấy tờ hồ
    /// sơ, tiền tố riêng. Không trả ra ngoài API (QT-C11).
    /// </summary>
    public static string DecisionDocumentKey(Guid caseId, Guid caseStateHistoryId) =>
        "decision-documents/" + caseId.ToString("D") + "/" + caseStateHistoryId.ToString("D") + ".pdf";

    /// <summary>
    /// Khoá bản scan văn bản ngăn chặn: theo mã văn bản và băm của khoá chống lặp, để gọi lại cùng khoá trúng
    /// đúng đối tượng đã ghi. Không chứa tên tệp hay dữ liệu cá nhân.
    /// </summary>
    public static string RestrictionScanKey(Guid restrictionId, string idempotencyKeyHash) =>
        "restriction-scans/" + restrictionId.ToString("D") + "/" + idempotencyKeyHash[..32];

    /// <summary>
    /// Khoá văn bản uỷ quyền đã công chứng: theo mã uỷ quyền và băm của khoá chống lặp; không chứa tên tệp hay
    /// dữ liệu cá nhân. Không trả ra ngoài API (QT-C11); identity-service chỉ lưu khoá này trên delegation.
    /// </summary>
    public static string DelegationDeedKey(Guid delegationId, string idempotencyKeyHash) =>
        "delegation-deeds/" + delegationId.ToString("D") + "/" + idempotencyKeyHash[..32] + ".pdf";

    /// <summary>Trạng thái hồ sơ cho phép công dân tải giấy tờ: nháp, hoặc đang chờ bổ sung.</summary>
    public static bool AcceptsUpload(CaseState state) => state is CaseState.Draft or CaseState.AwaitingSupplement;
}

/// <summary>Nguồn của bản ghi kiểm toán (audit.entry_recorded source_service, T2.C2).</summary>
public static class AuditSource
{
    /// <summary>Tên service trong contracts/events/catalog.yaml.</summary>
    public const string ServiceName = "document-service";
}
