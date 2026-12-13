using System.Collections;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Gddd.Errors;

/// <summary>
/// Ánh xạ lỗi ràng buộc và lỗi tuần tự hoá của PostgreSQL sang mã đã có trong danh mục docs/04 mục 1.5
/// (QT-ER1, QT-ER3). Dùng chung cho mọi service .NET thay cho bộ dịch riêng từng service:
/// <list type="table">
/// Theo bảng "Ánh xạ lỗi cơ sở dữ liệu dùng chung" ở docs/04 mục 1.5 (task T2.C3). Bản Go tương ứng:
/// <c>libs/go/apperr/pgerr</c>. 42501 do <see cref="DatabaseErrors"/> xử lý.
/// <item><term>23000 integrity_constraint_violation, P0001 raise_exception</term><description>trigger của db/shared, db/transaction:
/// khớp đoạn nguyên văn của <c>RAISE EXCEPTION</c> sang một trong chín mã nhóm ràng buộc cơ sở dữ liệu, kèm
/// <c>reason</c> nguyên văn. Không khớp đoạn nào thì <see cref="ErrorCodes.InternalError"/> kèm <c>reason</c>
/// nguyên văn (QT-ER3: không đoán một trong chín mã).</description></item>
/// <item><term>23505 unique_violation</term><description><see cref="ErrorCodes.ConflictDuplicate"/>; riêng chỉ
/// mục <c>uq_case_exclusive_open</c> (hai hồ sơ độc quyền mở đồng thời trên một thửa) là
/// <see cref="ErrorCodes.CaseTypeIncompatible"/>.</description></item>
/// <item><term>23514 check_violation</term><description><see cref="ErrorCodes.ValidationFailed"/>, trường là tên
/// ràng buộc nếu có, <c>reason</c> nguyên văn tên ràng buộc; riêng <c>chk_case_partial</c> là <see cref="ErrorCodes.CasePartialScopeUndefined"/>.
/// Ba nhánh của db/transaction V007 (docs/04 mục 1.5, task T2.C13) áp trước dòng chung: <c>chk_reject_not_return_group</c>
/// là <see cref="ErrorCodes.ValidationFailed"/> với <c>details</c> <c>is_active</c>/<c>return_group</c>; trigger
/// <c>trg_csh_reject_reason_active</c> (không mang tên ràng buộc, khớp theo đoạn đầu thông điệp) là
/// <see cref="ErrorCodes.CaseRejectReasonRequired"/> với <c>details</c> <c>reject_reason_code</c>/<c>inactive</c>;
/// <c>chk_csh_reject_to_rejected</c>, <c>chk_csh_return_to_returned</c>, <c>chk_csh_returned_not_reject</c> là lỗi lập
/// trình của service nên <see cref="ErrorCodes.InternalError"/> kèm <c>reason</c> nguyên văn tên ràng buộc.</description></item>
/// <item><term>23503 foreign_key_violation</term><description><see cref="ErrorCodes.ValidationFailed"/>: tham
/// chiếu tới đối tượng không có (hoặc xoá đối tượng còn được tham chiếu).</description></item>
/// <item><term>23502 not_null_violation</term><description><see cref="ErrorCodes.ValidationFailed"/>, trường là
/// tên cột (<c>ColumnName</c>).</description></item>
/// <item><term>40001 serialization_failure, 40P01 deadlock_detected</term><description><see cref="ErrorCodes.ConflictStaleVersion"/>:
/// giao dịch đồng thời đã đổi dữ liệu, người dùng tải lại rồi xác nhận lại.</description></item>
/// </list>
/// Chỉ dựa vào <see cref="DbException.SqlState"/>, văn bản thông điệp và <see cref="Exception.Data"/> (Npgsql ghi
/// <c>ConstraintName</c>, <c>MessageText</c> của <c>PostgresException</c> vào đó), không phụ thuộc Npgsql.
/// Thông điệp trigger khớp theo đoạn nguyên văn trong migration: đổi thông điệp ở db/ thì phải sửa bảng dưới.
/// </summary>
public static class DatabaseConstraintErrors
{
    /// <summary>SQLSTATE integrity_constraint_violation (dùng cho RAISE EXCEPTION của trigger).</summary>
    public const string IntegrityConstraintViolation = "23000";

    /// <summary>SQLSTATE raise_exception (RAISE EXCEPTION không đặt ERRCODE).</summary>
    public const string RaiseException = "P0001";

    /// <summary>SQLSTATE not_null_violation.</summary>
    public const string NotNullViolation = "23502";

    /// <summary>SQLSTATE deadlock_detected.</summary>
    public const string DeadlockDetected = "40P01";

    /// <summary>SQLSTATE foreign_key_violation.</summary>
    public const string ForeignKeyViolation = "23503";

    /// <summary>SQLSTATE unique_violation.</summary>
    public const string UniqueViolation = "23505";

    /// <summary>SQLSTATE check_violation.</summary>
    public const string CheckViolation = "23514";

    /// <summary>SQLSTATE serialization_failure.</summary>
    public const string SerializationFailure = "40001";

    /// <summary>Chỉ mục duy nhất chặn hai hồ sơ độc quyền mở đồng thời trên một thửa (db/shared).</summary>
    public const string ExclusiveOpenCaseIndex = "uq_case_exclusive_open";

    /// <summary>Ràng buộc hồ sơ một phần thửa phải có diện tích và mô tả phần (db/shared).</summary>
    public const string PartialCaseCheck = "chk_case_partial";

    /// <summary>Mẫu lý do <c>supplement_expired</c> (nhóm trả lại) không được bật lại (db/transaction V007).</summary>
    public const string RejectNotReturnGroupCheck = "chk_reject_not_return_group";

    /// <summary>
    /// Đoạn đầu cố định của thông điệp trigger <c>trg_csh_reject_reason_active</c> (hàm
    /// <c>guard_reject_reason_active</c>, db/transaction V007). Trigger không mang tên ràng buộc.
    /// </summary>
    public const string InactiveRejectReasonMessagePrefix = "case_state_history: ly do tu choi";

    /// <summary>
    /// Ràng buộc hình dạng dòng lịch sử (db/transaction V007): chỉ vi phạm khi service tự ghi sai (lỗi lập trình),
    /// người gọi không gây ra được, nên trả INTERNAL_ERROR.
    /// </summary>
    public static readonly IReadOnlySet<string> CaseHistoryShapeChecks = new HashSet<string>(StringComparer.Ordinal)
    {
        "chk_csh_reject_to_rejected",
        "chk_csh_return_to_returned",
        "chk_csh_returned_not_reject",
    };

    private static readonly (string Fragment, string Code)[] TriggerMessages =
    [
        ("Chua nap ma tran tuong thich", ErrorCodes.CompatibilityMatrixNotLoaded),
        ("Thua dat dang co ho so", ErrorCodes.CaseTypeIncompatible),
        ("Hai ho so cung ton tai tren thua dat nay phai la ho so mot phan", ErrorCodes.CasePartialScopeRequired),
        ("Tong dien tich cac phan dang bi rang buoc", ErrorCodes.CasePartialAreaExceeded),
        ("thieu ben tham gia vai", ErrorCodes.CasePartyRoleMissing),
        ("thieu dieu khoan", ErrorCodes.CaseTypeDetailMissing),
        ("thieu can cu thua ke", ErrorCodes.CaseTypeDetailMissing),
        ("tong ty le phan nhan", ErrorCodes.CaseInheritanceShareInvalid),
        ("tong dien tich phan nhan", ErrorCodes.CaseInheritanceShareInvalid),
        ("Thoi han thue den", ErrorCodes.CaseLeaseTermExceedsLandTerm),
    ];

    /// <summary>
    /// Tìm trong chuỗi lỗi (kể cả <see cref="Exception.InnerException"/>) một <see cref="DbException"/> có SQLSTATE
    /// 23000, P0001, 23502, 23503, 23505, 23514, 40001 hoặc 40P01 và dựng lỗi nghiệp vụ tương ứng. SQLSTATE khác thì trả false.
    /// </summary>
    public static bool TryTranslate(Exception exception, [NotNullWhen(true)] out GdddException? error)
    {
        ArgumentNullException.ThrowIfNull(exception);
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException db && Translate(db, exception) is { } translated)
            {
                error = translated;
                return true;
            }
        }

        error = null;
        return false;
    }

    private static GdddException? Translate(DbException db, Exception original)
    {
        var reason = MessageText(db);
        var constraint = DataString(db.Data, "ConstraintName");
        return db.SqlState switch
        {
            IntegrityConstraintViolation or RaiseException => FromTrigger(reason, original),
            UniqueViolation when constraint == ExclusiveOpenCaseIndex =>
                new GdddException(ErrorCodes.CaseTypeIncompatible, reason: reason, innerException: original),
            UniqueViolation => new GdddException(ErrorCodes.ConflictDuplicate, details: null, innerException: original),
            CheckViolation when constraint == PartialCaseCheck =>
                new GdddException(ErrorCodes.CasePartialScopeUndefined, reason: reason, innerException: original),
            CheckViolation when constraint == RejectNotReturnGroupCheck => new GdddException(ErrorCodes.ValidationFailed,
                reason: constraint, details: [new ErrorDetail("is_active", "return_group")], innerException: original),
            CheckViolation when constraint is null && reason.StartsWith(InactiveRejectReasonMessagePrefix, StringComparison.Ordinal) =>
                new GdddException(ErrorCodes.CaseRejectReasonRequired, details: [new ErrorDetail("reject_reason_code", "inactive")], innerException: original),
            CheckViolation when constraint is not null && CaseHistoryShapeChecks.Contains(constraint) =>
                new GdddException(ErrorCodes.InternalError, reason: constraint, innerException: original),
            CheckViolation => new GdddException(ErrorCodes.ValidationFailed, reason: constraint ?? "constraint",
                details: [new ErrorDetail(constraint ?? "constraint", "check_violation")], innerException: original),
            NotNullViolation => new GdddException(ErrorCodes.ValidationFailed,
                details: [new ErrorDetail(DataString(db.Data, "ColumnName") ?? "field", "not_null_violation")],
                innerException: original),
            ForeignKeyViolation => new GdddException(ErrorCodes.ValidationFailed,
                details: [new ErrorDetail(constraint ?? "reference", "foreign_key_violation")], innerException: original),
            SerializationFailure or DeadlockDetected => new GdddException(ErrorCodes.ConflictStaleVersion, details: null, innerException: original),
            _ => null,
        };
    }

    private static GdddException FromTrigger(string reason, Exception original)
    {
        foreach (var (fragment, code) in TriggerMessages)
        {
            if (reason.Contains(fragment, StringComparison.Ordinal))
            {
                return new GdddException(code, reason: reason, innerException: original);
            }
        }

        // QT-ER3: không nhận ra thì INTERNAL_ERROR kèm reason nguyên văn.
        return new GdddException(ErrorCodes.InternalError, reason: reason, innerException: original);
    }

    // PostgresException.Message có tiền tố "23000: "; MessageText (trong Data) là nguyên văn của RAISE EXCEPTION.
    private static string MessageText(DbException db)
    {
        var text = DataString(db.Data, "MessageText");
        if (text is not null)
        {
            return text;
        }

        var prefix = db.SqlState + ": ";
        return db.SqlState is not null && db.Message.StartsWith(prefix, StringComparison.Ordinal)
            ? db.Message[prefix.Length..]
            : db.Message;
    }

    private static string? DataString(IDictionary data, string key) =>
        data.Contains(key) && data[key] is string { Length: > 0 } value ? value : null;
}
