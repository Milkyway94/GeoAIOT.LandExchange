namespace Gddd.Document.Domain;

/// <summary>Hình thức giao dịch (enum Postgres common.case_type, db/common/migrations/V001__init.sql).</summary>
public enum CaseType
{
    /// <summary>transfer</summary>
    Transfer,

    /// <summary>gift</summary>
    Gift,

    /// <summary>mortgage</summary>
    Mortgage,

    /// <summary>inheritance</summary>
    Inheritance,

    /// <summary>lease</summary>
    Lease,
}

/// <summary>Trạng thái hồ sơ (enum Postgres common.case_state). Chỉ đọc qua CaseAccessService, không lưu ở đây.</summary>
public enum CaseState
{
    /// <summary>draft</summary>
    Draft,

    /// <summary>submitted</summary>
    Submitted,

    /// <summary>received</summary>
    Received,

    /// <summary>verifying</summary>
    Verifying,

    /// <summary>pending_leader_approval</summary>
    PendingLeaderApproval,

    /// <summary>published</summary>
    Published,

    /// <summary>deposit_held</summary>
    DepositHeld,

    /// <summary>contract_signing</summary>
    ContractSigning,

    /// <summary>registering</summary>
    Registering,

    /// <summary>completed</summary>
    Completed,

    /// <summary>awaiting_supplement</summary>
    AwaitingSupplement,

    /// <summary>suspended</summary>
    Suspended,

    /// <summary>rejected: từ chối về nội dung (khác returned).</summary>
    Rejected,

    /// <summary>returned: trả lại vì quá hạn bổ sung (khác rejected).</summary>
    Returned,

    /// <summary>cancelled</summary>
    Cancelled,
}

/// <summary>Kết quả kiểm chữ ký số của tệp (enum Postgres common.document_signature_status).</summary>
public enum DocumentSignatureStatus
{
    /// <summary>valid: chữ ký số hợp lệ.</summary>
    Valid,

    /// <summary>invalid: chữ ký không hợp lệ (sai, bị thu hồi, chuỗi không tin cậy, thiếu chữ ký).</summary>
    Invalid,

    /// <summary>expired: chứng thư hết hạn tại thời điểm kiểm.</summary>
    Expired,

    /// <summary>not_applicable: loại giấy tờ không yêu cầu ký số.</summary>
    NotApplicable,
}

/// <summary>Kết quả xét giấy tờ (enum Postgres document.document_review_status).</summary>
public enum DocumentReviewStatus
{
    /// <summary>pending</summary>
    Pending,

    /// <summary>accepted</summary>
    Accepted,

    /// <summary>rejected</summary>
    Rejected,

    /// <summary>resubmit_required</summary>
    ResubmitRequired,
}

/// <summary>Giá trị text của enum, đúng chính tả Postgres.</summary>
public static class EnumText
{
    /// <summary>document_signature_status.</summary>
    public static string ToText(DocumentSignatureStatus value) => value switch
    {
        DocumentSignatureStatus.Valid => "valid",
        DocumentSignatureStatus.Invalid => "invalid",
        DocumentSignatureStatus.Expired => "expired",
        DocumentSignatureStatus.NotApplicable => "not_applicable",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    /// <summary>document_review_status.</summary>
    public static string ToText(DocumentReviewStatus value) => value switch
    {
        DocumentReviewStatus.Pending => "pending",
        DocumentReviewStatus.Accepted => "accepted",
        DocumentReviewStatus.Rejected => "rejected",
        DocumentReviewStatus.ResubmitRequired => "resubmit_required",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    /// <summary>Đọc case_type từ chuỗi đúng giá trị Postgres; sai hoặc trống trả null.</summary>
    public static CaseType? TryParseCaseType(string? value) => value switch
    {
        "transfer" => CaseType.Transfer,
        "gift" => CaseType.Gift,
        "mortgage" => CaseType.Mortgage,
        "inheritance" => CaseType.Inheritance,
        "lease" => CaseType.Lease,
        _ => null,
    };

    /// <summary>case_type.</summary>
    public static string ToText(CaseType value) => value switch
    {
        CaseType.Transfer => "transfer",
        CaseType.Gift => "gift",
        CaseType.Mortgage => "mortgage",
        CaseType.Inheritance => "inheritance",
        CaseType.Lease => "lease",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
}
