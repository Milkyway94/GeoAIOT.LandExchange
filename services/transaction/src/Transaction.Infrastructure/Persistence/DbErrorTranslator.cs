using Gddd.Errors;
using Npgsql;

namespace Transaction.Infrastructure.Persistence;

/// <summary>
/// Dịch lỗi trigger và ràng buộc của db/shared, db/transaction sang chín mã nhóm ràng buộc cơ sở dữ liệu, kèm
/// reason nguyên văn từ cơ sở dữ liệu (QT-ER1). Gddd.Errors.DatabaseErrors chỉ dịch 42501, nên phần này viết ở
/// service (ghi ở "Cần sửa hợp đồng" của báo cáo T2.6: nên chuyển vào thư viện dùng chung).
/// Thông điệp khớp theo tiền tố nguyên văn trong RAISE EXCEPTION của migration; đổi thông điệp ở db/ thì phải sửa ở đây.
/// </summary>
public static class DbErrorTranslator
{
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

    /// <summary>Lỗi đã dịch, hoặc null khi không thuộc nhóm đã biết.</summary>
    public static GdddException? Translate(PostgresException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var message = exception.MessageText;
        switch (exception.SqlState)
        {
            case PostgresErrorCodes.IntegrityConstraintViolation:
                foreach (var (fragment, code) in TriggerMessages)
                {
                    if (message.Contains(fragment, StringComparison.Ordinal))
                    {
                        return new GdddException(code, reason: message, innerException: exception);
                    }
                }

                return null;
            case PostgresErrorCodes.UniqueViolation when exception.ConstraintName == "uq_case_exclusive_open":
                return new GdddException(ErrorCodes.CaseTypeIncompatible, reason: message, innerException: exception);
            case PostgresErrorCodes.UniqueViolation when exception.ConstraintName == "uq_listing_case":
                return new GdddException(ErrorCodes.ConflictDuplicate, innerException: exception);
            case PostgresErrorCodes.CheckViolation when exception.ConstraintName == "chk_case_partial":
                return new GdddException(ErrorCodes.CasePartialScopeUndefined, reason: message, innerException: exception);
            case PostgresErrorCodes.CheckViolation:
                return new GdddException(ErrorCodes.ValidationFailed,
                    details: [new ErrorDetail(exception.ConstraintName ?? "constraint", "check_violation")], innerException: exception);
            default:
                return null;
        }
    }
}
