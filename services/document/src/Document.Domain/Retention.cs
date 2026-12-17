using Gddd.Errors;

namespace Gddd.Document.Domain;

/// <summary>Mốc bắt đầu tính thời hạn lưu trữ (enum Postgres document.retention_start_event).</summary>
public enum RetentionStartEvent
{
    /// <summary>case_completed: ngày hoàn tất hồ sơ.</summary>
    CaseCompleted,

    /// <summary>decision_issued: ngày ra quyết định.</summary>
    DecisionIssued,

    /// <summary>fiscal_year_end: ngày kết thúc năm.</summary>
    FiscalYearEnd,

    /// <summary>record_created: ngày tạo bản ghi.</summary>
    RecordCreated,
}

/// <summary>Hành động khi hết thời hạn (enum Postgres document.retention_expiry_action).</summary>
public enum RetentionExpiryAction
{
    /// <summary>archive: chuyển sang lưu trữ, không tiêu huỷ.</summary>
    Archive,

    /// <summary>review: chờ xét.</summary>
    Review,

    /// <summary>destroy: đề nghị tiêu huỷ.</summary>
    Destroy,
}

/// <summary>Trạng thái một mục đến hạn (enum Postgres document.retention_due_status).</summary>
public enum RetentionDueStatus
{
    /// <summary>due: đã tính thời hạn, chờ xét khi đến hạn.</summary>
    Due,

    /// <summary>confirmed: lãnh đạo đã xác nhận tiêu huỷ, tệp chưa xoá xong.</summary>
    Confirmed,

    /// <summary>destroyed: đã tiêu huỷ tệp.</summary>
    Destroyed,

    /// <summary>on_hold: giữ lại vì lý do pháp lý (legal_hold).</summary>
    OnHold,
}

/// <summary>Giá trị text của enum thời hạn lưu trữ, đúng chính tả Postgres.</summary>
public static class RetentionText
{
    /// <summary>retention_due_status.</summary>
    public static string ToText(RetentionDueStatus value) => value switch
    {
        RetentionDueStatus.Due => "due",
        RetentionDueStatus.Confirmed => "confirmed",
        RetentionDueStatus.Destroyed => "destroyed",
        RetentionDueStatus.OnHold => "on_hold",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    /// <summary>retention_start_event.</summary>
    public static string ToText(RetentionStartEvent value) => value switch
    {
        RetentionStartEvent.CaseCompleted => "case_completed",
        RetentionStartEvent.DecisionIssued => "decision_issued",
        RetentionStartEvent.FiscalYearEnd => "fiscal_year_end",
        RetentionStartEvent.RecordCreated => "record_created",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    /// <summary>retention_expiry_action.</summary>
    public static string ToText(RetentionExpiryAction value) => value switch
    {
        RetentionExpiryAction.Archive => "archive",
        RetentionExpiryAction.Review => "review",
        RetentionExpiryAction.Destroy => "destroy",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    /// <summary>Đọc retention_start_event; null khi không phải giá trị của enum.</summary>
    public static RetentionStartEvent? ParseStartEvent(string? text) => text switch
    {
        "case_completed" => RetentionStartEvent.CaseCompleted,
        "decision_issued" => RetentionStartEvent.DecisionIssued,
        "fiscal_year_end" => RetentionStartEvent.FiscalYearEnd,
        "record_created" => RetentionStartEvent.RecordCreated,
        _ => null,
    };

    /// <summary>Đọc retention_expiry_action; null khi không phải giá trị của enum.</summary>
    public static RetentionExpiryAction? ParseExpiryAction(string? text) => text switch
    {
        "archive" => RetentionExpiryAction.Archive,
        "review" => RetentionExpiryAction.Review,
        "destroy" => RetentionExpiryAction.Destroy,
        _ => null,
    };
}
