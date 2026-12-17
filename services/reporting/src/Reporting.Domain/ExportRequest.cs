using System.Globalization;
using Gddd.Errors;

namespace Gddd.Reporting.Domain;

/// <summary>
/// Yêu cầu kết xuất dữ liệu (bảng <c>reporting.report_export_request</c>, docs/03 mục 10.10).
/// <para>
/// Luồng: vượt ngưỡng <c>export_approval_records</c> thì chờ lãnh đạo phê duyệt (QT-RP3): pending_approval →
/// approved → completed hoặc failed; hoặc pending_approval → rejected. Không vượt ngưỡng thì sinh tệp ngay:
/// trạng thái ghi thẳng completed hoặc failed. <c>chk_export_approved</c> buộc approved có người duyệt, nên yêu
/// cầu nhỏ không bao giờ ở trạng thái approved.
/// </para>
/// </summary>
public sealed class ExportRequest
{
    private ExportRequest()
    {
        ExportCode = string.Empty;
        ReportCode = string.Empty;
        Filters = "{}";
        Format = string.Empty;
    }

    /// <summary>id.</summary>
    public Guid Id { get; private set; }

    /// <summary>export_code (UNIQUE).</summary>
    public string ExportCode { get; private set; }

    /// <summary>requested_by.</summary>
    public Guid RequestedBy { get; private set; }

    /// <summary>report_code.</summary>
    public string ReportCode { get; private set; }

    /// <summary>filters (jsonb, chuỗi JSON).</summary>
    public string Filters { get; private set; }

    /// <summary>format.</summary>
    public string Format { get; private set; }

    /// <summary>estimated_record_count.</summary>
    public int? EstimatedRecordCount { get; private set; }

    /// <summary>includes_personal_data.</summary>
    public bool IncludesPersonalData { get; private set; }

    /// <summary>status.</summary>
    public ExportRequestStatus Status { get; private set; }

    /// <summary>approved_by.</summary>
    public Guid? ApprovedBy { get; private set; }

    /// <summary>approved_at.</summary>
    public DateTimeOffset? ApprovedAt { get; private set; }

    /// <summary>reject_note.</summary>
    public string? RejectNote { get; private set; }

    /// <summary>file_key (khoá tệp trên MinIO; không rời service, QT-C11).</summary>
    public string? FileKey { get; private set; }

    /// <summary>actual_record_count.</summary>
    public int? ActualRecordCount { get; private set; }

    /// <summary>download_count.</summary>
    public short DownloadCount { get; private set; }

    /// <summary>expires_at.</summary>
    public DateTimeOffset? ExpiresAt { get; private set; }

    /// <summary>completed_at.</summary>
    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>created_at.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>updated_at (trigger set_updated_at).</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>version (khoá lạc quan).</summary>
    public int Version { get; private set; }

    /// <summary>Có cần lãnh đạo phê duyệt: số bản ghi dự kiến vượt ngưỡng (QT-RP3, "vượt" là lớn hơn hẳn).</summary>
    public static bool NeedsApproval(int estimatedRecordCount, int approvalThreshold) => estimatedRecordCount > approvalThreshold;

    /// <summary>
    /// Mã kết xuất. CẦN CHỐT: T4.1-EXPORT-CODE — docs/03 mục 10.10 chỉ nêu ví dụ "BC-T12-2026", không nêu quy tắc;
    /// đề xuất của service: "KX-" + ngày theo giờ Việt Nam + 12 ký tự hex cuối của id.
    /// Id là UUID v7: 12 ký tự hex đầu là mốc thời gian (ms), 8 ký tự đầu chỉ đổi sau khoảng 65 giây nên hai yêu cầu
    /// gần nhau từng trùng mã và vấp UNIQUE (T4.14). 12 ký tự hex cuối nằm trong phần ngẫu nhiên (rand_b, 48 bit);
    /// ràng buộc UNIQUE của cột export_code vẫn là lớp chặn cuối.
    /// </summary>
    public static string NewExportCode(Guid id, DateTimeOffset nowVietnam) =>
        string.Create(CultureInfo.InvariantCulture, $"KX-{nowVietnam:yyyyMMdd}-{id.ToString("N")[^RandomSuffixLength..].ToUpperInvariant()}");

    private const int RandomSuffixLength = 12;

    /// <summary>Tạo yêu cầu. Kiểm mã báo cáo, định dạng theo ràng buộc CSDL.</summary>
    public static ExportRequest Create(
        Guid id,
        string exportCode,
        Guid requestedBy,
        string reportCode,
        string filtersJson,
        string format,
        int estimatedRecordCount,
        int approvalThreshold,
        DateTimeOffset now)
    {
        if (!ReportCodes.All.Contains(reportCode))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("report_code", "invalid_value")]);
        }

        if (!ExportFormats.All.Contains(format))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("format", "invalid_value")]);
        }

        ArgumentOutOfRangeException.ThrowIfNegative(estimatedRecordCount);
        ArgumentOutOfRangeException.ThrowIfNegative(approvalThreshold);
        return new ExportRequest
        {
            Id = id,
            ExportCode = exportCode,
            RequestedBy = requestedBy,
            ReportCode = reportCode,
            Filters = filtersJson,
            Format = format,
            EstimatedRecordCount = estimatedRecordCount,
            IncludesPersonalData = ReportCodes.IncludesPersonalData(reportCode),
            Status = ExportRequestStatus.PendingApproval,
            CreatedAt = now,
            UpdatedAt = now,
            Version = 1,
        };
    }

    /// <summary>
    /// Lãnh đạo phê duyệt. Chỉ từ pending_approval; người duyệt khác người yêu cầu (đề xuất của service theo nguyên
    /// tắc AC-006: người tạo không tự duyệt việc của mình).
    /// </summary>
    public void Approve(Guid approverId, DateTimeOffset now)
    {
        EnsurePending();
        EnsureNotSelf(approverId);
        Status = ExportRequestStatus.Approved;
        ApprovedBy = approverId;
        ApprovedAt = now;
        Touch();
    }

    /// <summary>Lãnh đạo từ chối kèm ghi chú (cột reject_note).</summary>
    public void Reject(Guid approverId, string note, DateTimeOffset now)
    {
        EnsurePending();
        EnsureNotSelf(approverId);
        if (string.IsNullOrWhiteSpace(note))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("note", "required")]);
        }

        Status = ExportRequestStatus.Rejected;
        ApprovedBy = approverId;
        ApprovedAt = now;
        RejectNote = note.Trim();
        Touch();
    }

    /// <summary>Đã sinh tệp: completed. Chỉ khi chưa sinh (pending_approval với yêu cầu nhỏ, hoặc approved).</summary>
    public void Complete(string fileKey, int actualRecordCount, DateTimeOffset now, TimeSpan fileLifetime)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileKey);
        EnsureGeneratable();
        FileKey = fileKey;
        ActualRecordCount = actualRecordCount;
        CompletedAt = now;
        ExpiresAt = now + fileLifetime;
        Status = ExportRequestStatus.Completed;
        Touch();
    }

    /// <summary>Sinh tệp lỗi: failed.</summary>
    public void Fail()
    {
        EnsureGeneratable();
        Status = ExportRequestStatus.Failed;
        Touch();
    }

    /// <summary>Có được sinh tệp lúc này: đã phê duyệt, hoặc chưa vượt ngưỡng (không cần phê duyệt).</summary>
    public bool CanGenerate(int approvalThreshold) =>
        Status == ExportRequestStatus.Approved
        || (Status == ExportRequestStatus.PendingApproval && !NeedsApproval(EstimatedRecordCount ?? 0, approvalThreshold));

    /// <summary>Ghi nhận một lần tải (QT-RP4). Chỉ tệp completed, chưa hết hạn.</summary>
    public void RegisterDownload(DateTimeOffset now)
    {
        if (Status != ExportRequestStatus.Completed || FileKey is null)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, "Yêu cầu kết xuất chưa có tệp để tải.");
        }

        if (ExpiresAt is { } expires && expires <= now)
        {
            throw new GdddException(ErrorCodes.NotFound, "Tệp kết xuất đã hết hiệu lực.");
        }

        if (DownloadCount == short.MaxValue)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, "Tệp kết xuất đã vượt số lần tải cho phép.");
        }

        DownloadCount++;
        Touch();
    }

    private void EnsurePending()
    {
        if (Status != ExportRequestStatus.PendingApproval)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, "Yêu cầu kết xuất không ở trạng thái chờ phê duyệt.");
        }
    }

    private void EnsureNotSelf(Guid approverId)
    {
        if (approverId == RequestedBy)
        {
            throw new GdddException(ErrorCodes.PublishSelfApprovalForbidden, "Người yêu cầu kết xuất không được tự phê duyệt.");
        }
    }

    private void EnsureGeneratable()
    {
        if (Status is not (ExportRequestStatus.PendingApproval or ExportRequestStatus.Approved))
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, "Yêu cầu kết xuất đã kết thúc.");
        }
    }

    private void Touch() => Version++;
}
