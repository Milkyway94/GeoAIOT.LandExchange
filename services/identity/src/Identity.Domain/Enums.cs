namespace Identity.Domain;

// Giá trị enum lấy đúng từ db/identity/migrations/V001__init.sql và db/common/migrations/V001__init.sql.
// Chuỗi lưu trong cơ sở dữ liệu là snake_case của tên thành viên (EnumText).

/// <summary>account_status.</summary>
public enum AccountStatus
{
    /// <summary>active</summary>
    Active,

    /// <summary>locked</summary>
    Locked,

    /// <summary>suspended</summary>
    Suspended,

    /// <summary>revoked: thu hồi khi chuyển công tác hoặc nghỉ việc (AC-038).</summary>
    Revoked,
}

/// <summary>identity_level.</summary>
public enum IdentityLevel
{
    /// <summary>level_1</summary>
    Level1,

    /// <summary>level_2</summary>
    Level2,
}

/// <summary>consent_purpose.</summary>
public enum ConsentPurpose
{
    /// <summary>case_processing (bắt buộc, QT-ID2).</summary>
    CaseProcessing,

    /// <summary>case_notification</summary>
    CaseNotification,

    /// <summary>policy_newsletter</summary>
    PolicyNewsletter,

    /// <summary>price_publication</summary>
    PricePublication,

    /// <summary>analytics</summary>
    Analytics,
}

/// <summary>consent_status.</summary>
public enum ConsentStatus
{
    /// <summary>granted</summary>
    Granted,

    /// <summary>withdrawn</summary>
    Withdrawn,
}

/// <summary>notification_channel (schema common).</summary>
public enum NotificationChannel
{
    /// <summary>zalo</summary>
    Zalo,

    /// <summary>sms</summary>
    Sms,

    /// <summary>email</summary>
    Email,

    /// <summary>in_app</summary>
    InApp,
}

/// <summary>case_type (schema common).</summary>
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

/// <summary>officer_identity_source. Theo D-08 chỉ dùng keycloak.</summary>
public enum OfficerIdentitySource
{
    /// <summary>keycloak</summary>
    Keycloak,

    /// <summary>platform_db (bị chk_officer_credential cấm).</summary>
    PlatformDb,

    /// <summary>agency_directory (chưa dùng).</summary>
    AgencyDirectory,

    /// <summary>city_sso (chưa dùng).</summary>
    CitySso,
}

/// <summary>second_factor_method.</summary>
public enum SecondFactorMethod
{
    /// <summary>totp</summary>
    Totp,

    /// <summary>security_key</summary>
    SecurityKey,

    /// <summary>sms</summary>
    Sms,
}

/// <summary>second_factor_status.</summary>
public enum SecondFactorStatus
{
    /// <summary>pending_enrollment</summary>
    PendingEnrollment,

    /// <summary>active</summary>
    Active,

    /// <summary>revoked</summary>
    Revoked,
}

/// <summary>officer_session_end_reason.</summary>
public enum OfficerSessionEndReason
{
    /// <summary>logout</summary>
    Logout,

    /// <summary>revoked_self</summary>
    RevokedSelf,

    /// <summary>revoked_by_other</summary>
    RevokedByOther,

    /// <summary>idle_timeout</summary>
    IdleTimeout,

    /// <summary>absolute_timeout</summary>
    AbsoluteTimeout,

    /// <summary>ip_out_of_range</summary>
    IpOutOfRange,

    /// <summary>permission_changed</summary>
    PermissionChanged,

    /// <summary>account_revoked</summary>
    AccountRevoked,
}

/// <summary>Giá trị cột text officer_data_scope.scope_kind (CHECK chk_scope_kind).</summary>
public static class ScopeKinds
{
    /// <summary>Toàn thành phố.</summary>
    public const string City = "city";

    /// <summary>Theo chi nhánh khu vực.</summary>
    public const string Branch = "branch";

    /// <summary>Theo phường, xã.</summary>
    public const string AdminUnit = "admin_unit";

    /// <summary>Chỉ dữ liệu của chính mình.</summary>
    public const string Self = "self";

    /// <summary>Bốn giá trị hợp lệ.</summary>
    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal) { City, Branch, AdminUnit, Self };
}

/// <summary>Mã vai trò có trong bảng identity.role (D-01).</summary>
public static class RoleCodes
{
    /// <summary>Cán bộ tiếp nhận.</summary>
    public const string ReceivingOfficer = "receiving_officer";

    /// <summary>Cán bộ xác thực.</summary>
    public const string VerificationOfficer = "verification_officer";

    /// <summary>Lãnh đạo đơn vị.</summary>
    public const string UnitLeader = "unit_leader";

    /// <summary>Quản trị hệ thống.</summary>
    public const string SystemAdmin = "system_admin";
}

/// <summary>delegation_status (db/identity V001).</summary>
public enum DelegationStatus
{
    /// <summary>pending_verification: chờ cán bộ kiểm văn bản công chứng (QT-ID8).</summary>
    PendingVerification,

    /// <summary>active.</summary>
    Active,

    /// <summary>expired: hết valid_to (AC-042).</summary>
    Expired,

    /// <summary>revoked.</summary>
    Revoked,
}

/// <summary>document_signature_status (db/common V001), dùng cho deed_signature_status của uỷ quyền.</summary>
public enum DocumentSignatureStatus
{
    /// <summary>valid.</summary>
    Valid,

    /// <summary>invalid.</summary>
    Invalid,

    /// <summary>expired.</summary>
    Expired,

    /// <summary>not_applicable: tệp không có chữ ký số nhận dạng được.</summary>
    NotApplicable,
}

/// <summary>Đổi enum sang chuỗi snake_case của Postgres và ngược lại.</summary>
public static class EnumText
{
    /// <summary>Tên thành viên PascalCase thành snake_case (Level1 → level_1, InApp → in_app).</summary>
    public static string ToSnake(string memberName)
    {
        ArgumentException.ThrowIfNullOrEmpty(memberName);
        if (Exceptions.TryGetValue(memberName, out var fixedName))
        {
            return fixedName;
        }

        var builder = new System.Text.StringBuilder(memberName.Length + 4);
        for (var i = 0; i < memberName.Length; i++)
        {
            var c = memberName[i];
            if (i > 0 && (char.IsUpper(c) || (char.IsDigit(c) && !char.IsDigit(memberName[i - 1]))))
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(c));
        }

        return builder.ToString();
    }

    /// <summary>
    /// Tên không suy được bằng quy tắc chữ hoa, chữ số (số liền nhau thuộc hai nhóm khác nhau): hai giá trị của
    /// data_subject_request_due_basis.
    /// </summary>
    private static readonly Dictionary<string, string> Exceptions = new(StringComparer.Ordinal)
    {
        [nameof(DataSubjectRequestDueBasis.Khoan5Dieu16Nd132023)] = "khoan_5_dieu_16_nd_13_2023",
        [nameof(DataSubjectRequestDueBasis.Khoan6Dieu9Nd132023)] = "khoan_6_dieu_9_nd_13_2023",
    };

    /// <summary>Giá trị chuỗi của một enum.</summary>
    public static string Of<TEnum>(TEnum value)
        where TEnum : struct, Enum => ToSnake(value.ToString());

    /// <summary>Đọc chuỗi snake_case; không khớp thì trả false.</summary>
    public static bool TryParse<TEnum>(string? text, out TEnum value)
        where TEnum : struct, Enum
    {
        foreach (var candidate in Enum.GetValues<TEnum>())
        {
            if (string.Equals(Of(candidate), text, StringComparison.Ordinal))
            {
                value = candidate;
                return true;
            }
        }

        value = default;
        return false;
    }
}
