using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Gddd.Errors;

/// <summary>
/// Ánh xạ lỗi quyền của PostgreSQL (SQLSTATE <c>42501</c>, insufficient_privilege) về mã chương 04,
/// để lỗi của lớp 2 (chính sách hàng, quyền theo tài khoản service; docs/06 mục 3.3) không lộ ra 500:
/// <list type="bullet">
/// <item>Chính sách hàng chặn ghi ("new row violates row-level security policy ...") →
/// <see cref="ErrorCodes.DataScopeDenied"/>.</item>
/// <item>42501 khác (thiếu GRANT trên bảng, không được SET ROLE...) → <see cref="ErrorCodes.PermissionDenied"/>.</item>
/// </list>
/// Quy tắc theo docs/06 mục 3.3 và bảng "Ánh xạ lỗi cơ sở dữ liệu dùng chung" ở docs/04 mục 1.5 (thống nhất ở
/// task T2.C4); bản Go (libs/go/apperr/pgerr) cùng kết quả.
/// Chỉ dựa vào <see cref="DbException.SqlState"/> và văn bản thông điệp, không phụ thuộc Npgsql. Văn
/// bản "row-level security" là thông điệp tiếng Anh của máy chủ: cụm phải để <c>lc_messages</c> mặc
/// định (C hoặc en), nếu không lỗi chính sách hàng sẽ rơi về PERMISSION_DENIED (vẫn là 403, vẫn đóng).
/// </summary>
public static class DatabaseErrors
{
    /// <summary>SQLSTATE insufficient_privilege.</summary>
    public const string InsufficientPrivilege = "42501";

    private const string RowLevelSecurityMarker = "row-level security";

    /// <summary>
    /// Tìm trong chuỗi lỗi (kể cả <see cref="Exception.InnerException"/>) một <see cref="DbException"/>
    /// SQLSTATE 42501 và dựng lỗi nghiệp vụ tương ứng. Không phải lỗi quyền thì trả false.
    /// </summary>
    public static bool TryTranslate(Exception exception, [NotNullWhen(true)] out GdddException? error)
    {
        ArgumentNullException.ThrowIfNull(exception);
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException { SqlState: InsufficientPrivilege } db)
            {
                var code = db.Message.Contains(RowLevelSecurityMarker, StringComparison.OrdinalIgnoreCase)
                    ? ErrorCodes.DataScopeDenied
                    : ErrorCodes.PermissionDenied;
                error = new GdddException(code, details: null, innerException: exception);
                return true;
            }
        }

        error = null;
        return false;
    }
}
