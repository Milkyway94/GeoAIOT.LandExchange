namespace Transaction.Application;

/// <summary>Một vai trò đang hiệu lực của cán bộ cùng mã quyền của riêng vai trò đó (identity OfficerRole.permission_codes).</summary>
/// <param name="RoleCode">role.code.</param>
/// <param name="PermissionCodes">Mã quyền theo role_permission; rỗng khi identity-service chưa trả trường này.</param>
public sealed record OfficerRoleGrant(string RoleCode, IReadOnlyCollection<string> PermissionCodes);

/// <summary>
/// Chọn vai trò thẩm quyền ghi vào actor_role_code theo docs/06 AC-060 (task T2.C10, đề xuất của tài liệu): trong các vai
/// trò đang hiệu lực, vai trò đầu tiên theo thứ tự cố định có mã quyền chặng 2 đã kiểm cho thao tác. Danh sách quyền của
/// từng vai trò lấy từ identity-service, không viết cứng ở đây; chỉ thứ tự ưu tiên là cố định (do AC-060 quy định).
/// </summary>
public static class AuthorityRoles
{
    /// <summary>Mã ghi cho công dân (docs/06 mục 1.2, AC-060).</summary>
    public const string Citizen = "citizen";

    /// <summary>Mã ghi khi công dân thao tác nhân danh tổ chức (docs/06 mục 1.2, AC-060).</summary>
    public const string OrganizationRep = "organization_rep";

    /// <summary>Mã ghi cho tiến trình nền, tài khoản dịch vụ (docs/06 mục 1.3).</summary>
    public const string ServiceAccount = "service_account";

    /// <summary>Thứ tự cố định của AC-060, từ vai trò hẹp tới vai trò rộng.</summary>
    public static readonly IReadOnlyList<string> Order =
        ["receiving_officer", "verification_officer", "unit_leader", "statistics_officer", "system_admin"];

    /// <summary>
    /// Vai trò thẩm quyền cho <paramref name="permission"/>. Vai trò ngoài thứ tự cố định xếp sau, theo thứ tự chữ cái.
    /// identity-service chưa trả mã quyền theo vai trò (mọi danh sách rỗng): chỉ chọn được khi tài khoản có đúng một vai
    /// trò (vai trò đó chắc chắn có mã quyền vì chặng 2 đã đạt); nhiều vai trò thì null, không đoán vai trò đầu tiên
    /// (đó là lỗi G4 của báo cáo V2).
    /// </summary>
    public static string? Choose(IReadOnlyList<OfficerRoleGrant> roles, string permission)
    {
        ArgumentNullException.ThrowIfNull(roles);
        var ordered = roles
            .OrderBy(r => Rank(r.RoleCode))
            .ThenBy(r => r.RoleCode, StringComparer.Ordinal)
            .ToList();
        var match = ordered.FirstOrDefault(r => r.PermissionCodes.Contains(permission, StringComparer.Ordinal));
        if (match is not null)
        {
            return match.RoleCode;
        }

        return ordered.Count == 1 && ordered[0].PermissionCodes.Count == 0 ? ordered[0].RoleCode : null;
    }

    private static int Rank(string roleCode)
    {
        for (var i = 0; i < Order.Count; i++)
        {
            if (string.Equals(Order[i], roleCode, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return Order.Count;
    }
}
