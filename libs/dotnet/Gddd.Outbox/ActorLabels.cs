namespace Gddd.Outbox;

/// <summary>
/// Nhãn hiển thị của tác nhân ghi vào actor_label của audit_log và actor.label của vỏ sự kiện (docs/04 QT-AA1, đề xuất của
/// tài liệu, task T3.C1). Chụp lúc ghi: cán bộ là "&lt;họ tên&gt; (&lt;tên vai trò thẩm quyền&gt;)", thiếu họ tên thì chỉ tên vai
/// trò; hệ thống là "Hệ thống" hoặc tên tác vụ nền. Không ghi dạng kỹ thuật officer:&lt;uuid&gt; (định danh đã nằm ở
/// actor_officer_id). Nhãn công dân theo EV-03, chưa chốt.
/// </summary>
public static class ActorLabels
{
    /// <summary>Nhãn của hệ thống khi không có tên tác vụ nền.</summary>
    public const string System = "Hệ thống";

    /// <summary>Nhãn cán bộ khi không biết vai trò thẩm quyền.</summary>
    public const string OfficerFallback = "Cán bộ";

    /// <summary>Độ dài tối đa của actor_label (cắt bớt họ tên khi vượt).</summary>
    public const int MaxLength = 200;

    // Tên vai trò theo identity.role.name (db/identity/migrations/V001__init.sql).
    private static readonly Dictionary<string, string> RoleNames = new(StringComparer.Ordinal)
    {
        ["receiving_officer"] = "Cán bộ tiếp nhận",
        ["verification_officer"] = "Cán bộ xác thực",
        ["unit_leader"] = "Lãnh đạo đơn vị",
        ["system_admin"] = "Quản trị hệ thống",
    };

    /// <summary>Tên vai trò hiển thị; mã lạ hoặc trống thì "Cán bộ".</summary>
    public static string RoleName(string? roleCode) =>
        roleCode is { Length: > 0 } code && RoleNames.TryGetValue(code, out var name) ? name : OfficerFallback;

    /// <summary>Nhãn cán bộ: "&lt;họ tên&gt; (&lt;tên vai trò&gt;)"; thiếu họ tên thì chỉ tên vai trò.</summary>
    public static string Officer(string? fullName, string? roleCode)
    {
        var role = RoleName(roleCode);
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return role;
        }

        var suffix = " (" + role + ")";
        var name = fullName.Trim();
        if (name.Length + suffix.Length > MaxLength)
        {
            name = name[..Math.Max(0, MaxLength - suffix.Length)];
        }

        return name + suffix;
    }
}
