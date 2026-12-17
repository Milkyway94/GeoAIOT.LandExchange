using System.Globalization;
using System.Text.RegularExpressions;
using Gddd.DataScope;

namespace Transaction.Domain;

/// <summary>transaction.complaint_type (db/transaction V001).</summary>
public enum ComplaintType
{
    /// <summary>Phản ánh, kiến nghị.</summary>
    Feedback,

    /// <summary>Khiếu nại.</summary>
    Appeal,

    /// <summary>Tố cáo.</summary>
    Denunciation,
}

/// <summary>transaction.complaint_status (db/transaction V001). Không thêm trạng thái.</summary>
public enum ComplaintStatus
{
    /// <summary>Nháp.</summary>
    Draft,

    /// <summary>Đã gửi, đã cấp giấy biên nhận.</summary>
    Submitted,

    /// <summary>Đã chuyển đơn vị giải trình, đang xử lý.</summary>
    Processing,

    /// <summary>Đã có văn bản trả lời cuối cùng.</summary>
    Answered,

    /// <summary>Đã đóng (ví dụ công dân đã khiếu nại lần hai trên văn bản này).</summary>
    Closed,

    /// <summary>Không thụ lý.</summary>
    Rejected,
}

/// <summary>
/// transaction.complaint. Nội dung nghiệp vụ (ICaseContent): quản trị hệ thống không đọc được ở lớp truy vấn (ràng buộc 9);
/// chính sách hàng p_complaint_officer giới hạn theo hồ sơ trong phạm vi, khiếu nại không gắn hồ sơ chỉ phạm vi toàn thành
/// phố thấy (ràng buộc 10); công dân chỉ thấy văn bản mình gửi (p_complaint_citizen).
/// </summary>
public sealed class Complaint : ICaseContent
{
    public Guid Id { get; set; }

    public string ComplaintCode { get; set; } = string.Empty;

    public ComplaintType ComplaintType { get; set; }

    public Guid? CaseId { get; set; }

    /// <summary>Người gửi. Với tố cáo là danh tính được bảo vệ: chỉ trả qua phép chiếu có điều kiện ở tầng truy vấn.</summary>
    public Guid ReporterCitizenId { get; set; }

    public byte[]? ReporterPhoneEnc { get; set; }

    public bool IsIdentityProtected { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Content { get; set; } = string.Empty;

    public bool DeclarationConfirmed { get; set; }

    public ComplaintStatus Status { get; set; } = ComplaintStatus.Draft;

    public DateTimeOffset? SubmittedAt { get; set; }

    public DateTimeOffset? DueAt { get; set; }

    public string? AssignedUnit { get; set; }

    public Guid? AssignedOfficerId { get; set; }

    public string? ReceiptNo { get; set; }

    public short AppealRound { get; set; } = 1;

    public Guid? RelatedDecisionStateHistoryId { get; set; }

    public DateTimeOffset? AppealDeadlineAt { get; set; }

    public DateTimeOffset? AnsweredAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    public string[] AttachmentKeys { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public int Version { get; set; } = 1;
}

/// <summary>transaction.complaint_response (văn bản trả lời, căn cứ pháp lý bắt buộc).</summary>
public sealed class ComplaintResponse : ICaseContent
{
    public Guid Id { get; set; }

    public Guid ComplaintId { get; set; }

    public string? ResponseNo { get; set; }

    public string Content { get; set; } = string.Empty;

    public string LegalBasis { get; set; } = string.Empty;

    public string Conclusion { get; set; } = string.Empty;

    public string? DocumentKey { get; set; }

    public Guid RespondedByOfficerId { get; set; }

    public string RespondedByUnit { get; set; } = string.Empty;

    public string? SignatureId { get; set; }

    public DateTimeOffset RespondedAt { get; set; }

    public bool IsFinal { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public int Version { get; set; } = 1;

    /// <summary>Thứ tự ghi do CSDL cấp (transaction V014, docs/03 mục 2.8): "mới nhất" là seq lớn nhất. Không ghi từ ứng dụng.</summary>
    public long Seq { get; set; }
}

/// <summary>Quy tắc thuần của phản ánh, kiến nghị, khiếu nại, tố cáo (docs/01 mục 11, docs/04 QT-K1–QT-K5).</summary>
public static partial class ComplaintRules
{
    /// <summary>Năm kết luận của văn bản trả lời (chk_response_conclusion).</summary>
    public static readonly IReadOnlySet<string> Conclusions = new HashSet<string>(StringComparer.Ordinal)
    {
        "upheld", "partially_accepted", "accepted", "transferred", "not_eligible",
    };

    /// <summary>Số ngày trước hạn trả lời thì phát complaint.due_soon (contracts/events/catalog.yaml: "Còn 3 ngày").</summary>
    public const int DueSoonDays = 3;

    /// <summary>Độ dài tối thiểu của tiêu đề (ComplaintCreateRequest.title minLength).</summary>
    public const int TitleMinLength = 5;

    /// <summary>Độ dài tối thiểu của nội dung (ComplaintCreateRequest.content minLength).</summary>
    public const int ContentMinLength = 20;

    /// <summary>Số thứ tự lớn nhất trong năm của dạng nnnnn (chk_complaint_code).</summary>
    public const int MaxSequence = 99_999;

    /// <summary>
    /// Tiền tố mã theo loại: PA phản ánh, KN khiếu nại, TC tố cáo (BR-070). CẦN CHỐT: BR-070 — tiền tố và quy tắc sinh mã
    /// (bản thiết kế gắn KN-2026-00112 với nhãn "Kiến nghị"); dùng mặc định của docs/01 mục 11.2.
    /// </summary>
    public static string CodePrefix(ComplaintType type) => type switch
    {
        ComplaintType.Feedback => "PA",
        ComplaintType.Appeal => "KN",
        ComplaintType.Denunciation => "TC",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    /// <summary>
    /// Mã văn bản dạng &lt;tiền tố&gt;-yyyy-nnnnn. Số thứ tự dùng chung cho ba loại trong năm, để số giấy biên nhận
    /// BN-yyyy-nnnnn (docs/04 mục 3.11, ví dụ KN-2026-00113 ↔ BN-2026-00113) không trùng giữa hai loại.
    /// </summary>
    public static string Code(ComplaintType type, int year, int sequence)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sequence);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sequence, MaxSequence);
        return string.Create(CultureInfo.InvariantCulture, $"{CodePrefix(type)}-{year:0000}-{sequence:00000}");
    }

    /// <summary>Số giấy biên nhận (QT-K5) cùng số thứ tự với mã văn bản. CẦN CHỐT: BR-070.</summary>
    public static string ReceiptNo(int year, int sequence) =>
        string.Create(CultureInfo.InvariantCulture, $"BN-{year:0000}-{sequence:00000}");

    /// <summary>
    /// code_kind của business_code_sequence cho mã văn bản và số giấy biên nhận (transaction V012, docs/04 QT-K9): một bộ đếm
    /// theo năm dùng chung cho PA-/KN-/TC- và BN-.
    /// </summary>
    public const string CodeKind = "complaint";

    /// <summary>
    /// Văn bản khiếu nại gửi sau hạn khiếu nại của quyết định bị khiếu nại (BR-074: vẫn nhận, ghi rõ quá thời hiệu, chuyển bộ
    /// phận xem xét; docs/04 QT-K2 sửa ở task T4.C2). Suy từ submitted_at và appeal_deadline_at, không lưu cột.
    /// </summary>
    public static bool FiledAfterDeadline(DateTimeOffset? submittedAt, DateTimeOffset? appealDeadlineAt) =>
        submittedAt is { } submitted && appealDeadlineAt is { } deadline && submitted > deadline;

    /// <summary>Đọc số thứ tự từ mã văn bản; không đúng dạng thì null.</summary>
    public static int? SequenceOf(string code) =>
        code is not null && CodePattern().Match(code) is { Success: true } m ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;

    /// <summary>Khoá system_setting của thời hạn trả lời theo loại (QT-K1).</summary>
    public static string DueDaysKey(ComplaintType type) => type switch
    {
        ComplaintType.Feedback => "complaint_feedback_days",
        ComplaintType.Appeal => "complaint_appeal_days",
        ComplaintType.Denunciation => "complaint_denunciation_days",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    /// <summary>Thời hạn mặc định theo loại khi khoá cấu hình thiếu (db/transaction V001: 15, 30, 30 ngày).</summary>
    public static int DefaultDueDays(ComplaintType type) => type == ComplaintType.Feedback ? 15 : 30;

    /// <summary>
    /// Hạn theo ngày lịch (BR-073): hết ngày thứ <paramref name="days"/> kể từ ngày gửi, theo giờ Việt Nam
    /// (ví dụ gửi 08/12/2026 16:10, 30 ngày, hạn 07/01/2027 23:59:59 +07:00 như docs/04 mục 3.11).
    /// </summary>
    public static DateTimeOffset EndOfDayAfter(DateTimeOffset from, int days, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentOutOfRangeException.ThrowIfNegative(days);
        var local = TimeZoneInfo.ConvertTime(from, zone);
        var endDay = DateOnly.FromDateTime(local.DateTime).AddDays(days);
        var endLocal = endDay.ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Unspecified);
        return new DateTimeOffset(endLocal, zone.GetUtcOffset(endLocal));
    }

    /// <summary>Trạng thái còn đang chờ trả lời (đếm hạn, nhắc hạn).</summary>
    public static bool IsAwaitingAnswer(ComplaintStatus status) => status is ComplaintStatus.Submitted or ComplaintStatus.Processing;

    [GeneratedRegex("^(?:PA|KN|TC)-[0-9]{4}-([0-9]{5})$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
}
