namespace Identity.Domain;

// Yêu cầu của chủ thể dữ liệu theo Nghị định 13/2023/NĐ-CP (docs/03 mục 10.11, 10.12; docs/04 mục 3.21).
// Giá trị enum lấy đúng từ db/identity/migrations/V001__init.sql.

/// <summary>data_subject_request_type (QT-PR10).</summary>
public enum DataSubjectRequestType
{
    /// <summary>access: yêu cầu xem.</summary>
    Access,

    /// <summary>export: yêu cầu cung cấp bản sao.</summary>
    Export,

    /// <summary>correction: yêu cầu sửa.</summary>
    Correction,

    /// <summary>deletion: yêu cầu xoá.</summary>
    Deletion,

    /// <summary>restriction: yêu cầu hạn chế xử lý.</summary>
    Restriction,

    /// <summary>objection: phản đối việc xử lý.</summary>
    Objection,

    /// <summary>consent_withdrawal: rút lại đồng ý.</summary>
    ConsentWithdrawal,
}

/// <summary>data_subject_request_status.</summary>
public enum DataSubjectRequestStatus
{
    /// <summary>submitted</summary>
    Submitted,

    /// <summary>assigned</summary>
    Assigned,

    /// <summary>processing</summary>
    Processing,

    /// <summary>answered</summary>
    Answered,

    /// <summary>refused</summary>
    Refused,

    /// <summary>overdue: do tác vụ nhắc hạn đặt; không đổi due_at, không đóng yêu cầu (docs/03 mục 10.11).</summary>
    Overdue,
}

/// <summary>data_subject_request_due_basis: căn cứ thời hạn 72 giờ của chính bản ghi.</summary>
public enum DataSubjectRequestDueBasis
{
    /// <summary>khoan_5_dieu_16_nd_13_2023: yêu cầu xoá dữ liệu.</summary>
    Khoan5Dieu16Nd132023,

    /// <summary>khoan_6_dieu_9_nd_13_2023: yêu cầu hạn chế xử lý.</summary>
    Khoan6Dieu9Nd132023,
}

/// <summary>data_subject_request_action_code.</summary>
public enum DataSubjectRequestActionCode
{
    /// <summary>received</summary>
    Received,

    /// <summary>assigned</summary>
    Assigned,

    /// <summary>reassigned</summary>
    Reassigned,

    /// <summary>personal_data_viewed</summary>
    PersonalDataViewed,

    /// <summary>copy_generated</summary>
    CopyGenerated,

    /// <summary>answered</summary>
    Answered,

    /// <summary>refused</summary>
    Refused,

    /// <summary>reminder_sent</summary>
    ReminderSent,

    /// <summary>overdue_flagged</summary>
    OverdueFlagged,
}

/// <summary>
/// Thời hạn trả lời yêu cầu của chủ thể dữ liệu. 72 GIỜ LIÊN TỤC là thời hạn luật định theo khoản 5 Điều 16 (yêu cầu
/// xoá) và khoản 6 Điều 9 (yêu cầu hạn chế xử lý) Nghị định 13/2023/NĐ-CP (QT-PR1, QT-PR2, QT-PR4): không phải ngày làm
/// việc, không trừ ngày nghỉ, ngày lễ, ngoài giờ hành chính, không dừng khi chờ phối hợp nội bộ. KHÔNG PHẢI THAM SỐ
/// CẤU HÌNH: viết cứng ở đây, không đọc từ system_setting, biến môi trường hay tệp cấu hình; CSDL giữ cùng giá trị bằng
/// CHECK chk_dsr_deadline_hours, chk_dsr_due_at và trigger trg_dsr_set_deadline, trg_dsr_forbid_deadline_change.
/// Không có hàm nào gia hạn (QT-PR6).
/// </summary>
public static class PrivacyDeadline
{
    /// <summary>72 giờ liên tục (khoản 5 Điều 16, khoản 6 Điều 9 Nghị định 13/2023/NĐ-CP). Hằng, không cấu hình được.</summary>
    public const int StatutoryHours = 72;

    /// <summary>Mốc nhắc trước hạn mặc định khi chưa đọc được system_setting (docs/03 mục 10.11: mặc định 12 giờ).</summary>
    public const int DefaultReminderHours = 12;

    /// <summary>Hạn trả lời: <paramref name="receivedAt"/> cộng đúng 72 giờ liên tục (cùng công thức trigger CSDL).</summary>
    public static DateTimeOffset DueAt(DateTimeOffset receivedAt) => receivedAt.AddHours(StatutoryHours);

    /// <summary>
    /// Căn cứ thời hạn của bản ghi theo loại yêu cầu (QT-PR1): xoá theo khoản 5 Điều 16, hạn chế xử lý theo khoản 6
    /// Điều 9. Năm loại còn lại thuộc quyền của chủ thể dữ liệu ở Điều 9 nên ghi khoản 6 Điều 9.
    /// CẦN CHỐT: T4.2-DSR-DUE-BASIS — enum chỉ có hai căn cứ; căn cứ của access, export, correction, objection,
    /// consent_withdrawal chưa được tài liệu nêu. Thời hạn vẫn đúng 72 giờ với mọi loại.
    /// </summary>
    public static DataSubjectRequestDueBasis BasisFor(DataSubjectRequestType type) =>
        type == DataSubjectRequestType.Deletion
            ? DataSubjectRequestDueBasis.Khoan5Dieu16Nd132023
            : DataSubjectRequestDueBasis.Khoan6Dieu9Nd132023; // CẦN CHỐT: T4.2-DSR-DUE-BASIS

    /// <summary>Làm tròn xuống micro giây (độ phân giải timestamptz), để due_at tính ở ứng dụng trùng với CSDL.</summary>
    public static DateTimeOffset TruncateToMicroseconds(DateTimeOffset value) =>
        new(value.UtcTicks - (value.UtcTicks % 10), TimeSpan.Zero);
}

/// <summary>identity.data_subject_request (docs/03 mục 10.11).</summary>
public sealed class DataSubjectRequest
{
    /// <summary>id.</summary>
    public Guid Id { get; set; }

    /// <summary>request_code, dạng YC-CTDL-2026-00418.</summary>
    public string RequestCode { get; set; } = string.Empty;

    /// <summary>citizen_id.</summary>
    public Guid? CitizenId { get; set; }

    /// <summary>organization_id.</summary>
    public Guid? OrganizationId { get; set; }

    /// <summary>request_type.</summary>
    public DataSubjectRequestType RequestType { get; set; }

    /// <summary>status.</summary>
    public DataSubjectRequestStatus Status { get; set; } = DataSubjectRequestStatus.Submitted;

    /// <summary>subject_scope.</summary>
    public string SubjectScope { get; set; } = string.Empty;

    /// <summary>request_text.</summary>
    public string RequestText { get; set; } = string.Empty;

    /// <summary>related_case_id.</summary>
    public Guid? RelatedCaseId { get; set; }

    /// <summary>admin_unit_code: để áp phạm vi dữ liệu.</summary>
    public string? AdminUnitCode { get; set; }

    /// <summary>received_at: mốc bắt đầu đếm 72 giờ. Không sửa được sau khi ghi.</summary>
    public DateTimeOffset ReceivedAt { get; set; }

    /// <summary>due_at: do trigger CSDL tính; ứng dụng đặt cùng giá trị để đọc lại không cần truy vấn.</summary>
    public DateTimeOffset DueAt { get; set; }

    /// <summary>due_basis.</summary>
    public DataSubjectRequestDueBasis DueBasis { get; set; }

    /// <summary>deadline_hours: luôn 72.</summary>
    public short DeadlineHours { get; set; } = PrivacyDeadline.StatutoryHours;

    /// <summary>deadline_counts_calendar_hours: luôn true.</summary>
    public bool DeadlineCountsCalendarHours { get; set; } = true;

    /// <summary>reminder_sent_at.</summary>
    public DateTimeOffset? ReminderSentAt { get; set; }

    /// <summary>assigned_officer_id.</summary>
    public Guid? AssignedOfficerId { get; set; }

    /// <summary>assigned_by_officer_id.</summary>
    public Guid? AssignedByOfficerId { get; set; }

    /// <summary>assigned_at.</summary>
    public DateTimeOffset? AssignedAt { get; set; }

    /// <summary>answered_at.</summary>
    public DateTimeOffset? AnsweredAt { get; set; }

    /// <summary>answered_by_officer_id.</summary>
    public Guid? AnsweredByOfficerId { get; set; }

    /// <summary>response_text.</summary>
    public string? ResponseText { get; set; }

    /// <summary>response_document_key.</summary>
    public string? ResponseDocumentKey { get; set; }

    /// <summary>refusal_legal_basis.</summary>
    public string? RefusalLegalBasis { get; set; }

    /// <summary>version.</summary>
    public int Version { get; set; } = 1;

    /// <summary>Chưa trả lời, chưa từ chối. Yêu cầu quá hạn vẫn mở (không tự đóng, QT-PR6).</summary>
    public bool IsOpen => Status is not (DataSubjectRequestStatus.Answered or DataSubjectRequestStatus.Refused);

    /// <summary>Đã hoặc đang quá hạn: trả lời sau due_at, hoặc còn mở khi đã qua due_at.</summary>
    public bool IsOverdueAt(DateTimeOffset now) =>
        Status == DataSubjectRequestStatus.Overdue || (AnsweredAt ?? now) > DueAt;

    /// <summary>Tạo yêu cầu mới; due_at là received_at cộng đúng 72 giờ.</summary>
    public static DataSubjectRequest Receive(
        Guid citizenId, DataSubjectRequestType type, string subjectScope, string requestText, string? adminUnitCode, DateTimeOffset receivedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subjectScope);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestText);
        var received = PrivacyDeadline.TruncateToMicroseconds(receivedAt);
        return new DataSubjectRequest
        {
            Id = Guid.CreateVersion7(),
            CitizenId = citizenId,
            RequestType = type,
            SubjectScope = subjectScope,
            RequestText = requestText,
            AdminUnitCode = adminUnitCode,
            ReceivedAt = received,
            DueAt = PrivacyDeadline.DueAt(received),
            DueBasis = PrivacyDeadline.BasisFor(type),
        };
    }

    /// <summary>
    /// Phân công. Chỉ yêu cầu còn mở. Yêu cầu đã đánh dấu quá hạn giữ trạng thái overdue (vẫn vào báo cáo vi phạm thời
    /// hạn). Trả true khi là phân công lại.
    /// </summary>
    public bool Assign(Guid officerId, Guid assignedBy, DateTimeOffset now)
    {
        EnsureOpen();
        var reassigned = AssignedOfficerId is not null;
        AssignedOfficerId = officerId;
        AssignedByOfficerId = assignedBy;
        AssignedAt = now;
        if (Status is DataSubjectRequestStatus.Submitted or DataSubjectRequestStatus.Processing)
        {
            Status = DataSubjectRequestStatus.Assigned;
        }

        Version++;
        return reassigned;
    }

    /// <summary>Cán bộ được phân công mở yêu cầu lần đầu: assigned thành processing. Trả true khi có đổi.</summary>
    public bool StartProcessing(Guid officerId)
    {
        if (Status != DataSubjectRequestStatus.Assigned || AssignedOfficerId != officerId)
        {
            return false;
        }

        Status = DataSubjectRequestStatus.Processing;
        Version++;
        return true;
    }

    /// <summary>Trả lời (chk_dsr_answered: answered_at, response_text bắt buộc).</summary>
    public void Answer(Guid officerId, string responseText, string? responseDocumentKey, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(responseText);
        EnsureOpen();
        Status = DataSubjectRequestStatus.Answered;
        AnsweredAt = now;
        AnsweredByOfficerId = officerId;
        ResponseText = responseText;
        ResponseDocumentKey = responseDocumentKey;
        Version++;
    }

    /// <summary>
    /// Từ chối yêu cầu xoá vì thuộc diện lưu trữ nhà nước (QT-PR7, chk_dsr_refused: căn cứ pháp lý không rỗng). Trả
    /// lời từ chối cũng là trả lời, nên kèm văn bản trả lời.
    /// </summary>
    public void Refuse(Guid officerId, string legalBasis, string responseText, string? responseDocumentKey, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(legalBasis);
        ArgumentException.ThrowIfNullOrWhiteSpace(responseText);
        EnsureOpen();
        if (RequestType != DataSubjectRequestType.Deletion)
        {
            throw new InvalidOperationException("Chỉ từ chối được yêu cầu xoá.");
        }

        Status = DataSubjectRequestStatus.Refused;
        AnsweredAt = now;
        AnsweredByOfficerId = officerId;
        RefusalLegalBasis = legalBasis;
        ResponseText = responseText;
        ResponseDocumentKey = responseDocumentKey;
        Version++;
    }

    /// <summary>Đến mốc nhắc trước hạn mà chưa nhắc. Mốc nhắc không đổi due_at (QT-PR5).</summary>
    public bool NeedsReminder(DateTimeOffset now, int reminderBeforeHours) =>
        IsOpen && ReminderSentAt is null && Status != DataSubjectRequestStatus.Overdue
        && now >= DueAt.AddHours(-reminderBeforeHours) && now < DueAt;

    /// <summary>Ghi đã nhắc.</summary>
    public void MarkReminded(DateTimeOffset now)
    {
        ReminderSentAt = now;
        Version++;
    }

    /// <summary>Đã qua due_at mà còn mở và chưa đánh dấu: đặt overdue. Không gia hạn, không đóng (QT-PR6).</summary>
    public bool FlagOverdue(DateTimeOffset now)
    {
        if (!IsOpen || Status == DataSubjectRequestStatus.Overdue || now < DueAt)
        {
            return false;
        }

        Status = DataSubjectRequestStatus.Overdue;
        Version++;
        return true;
    }

    private void EnsureOpen()
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("Yêu cầu đã được trả lời.");
        }
    }
}

/// <summary>identity.data_subject_request_action (docs/03 mục 10.12). Bất biến: chỉ thêm.</summary>
public sealed class DataSubjectRequestAction
{
    /// <summary>id.</summary>
    public Guid Id { get; set; }

    /// <summary>request_id.</summary>
    public Guid RequestId { get; set; }

    /// <summary>action_code.</summary>
    public DataSubjectRequestActionCode ActionCode { get; set; }

    /// <summary>occurred_at.</summary>
    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>officer_id; rỗng chỉ với received, reminder_sent, overdue_flagged.</summary>
    public Guid? OfficerId { get; set; }

    /// <summary>officer_label.</summary>
    public string? OfficerLabel { get; set; }

    /// <summary>note.</summary>
    public string? Note { get; set; }

    /// <summary>audit_log_id: bản ghi kiểm toán tương ứng.</summary>
    public Guid? AuditLogId { get; set; }
}
