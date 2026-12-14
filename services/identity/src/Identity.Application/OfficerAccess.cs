using Identity.Domain;

namespace Identity.Application;

/// <summary>Một vai trò đang hiệu lực của cán bộ (officer_role nối role).</summary>
/// <param name="RoleCode">role.code.</param>
/// <param name="CanViewCaseContent">role.can_view_case_content.</param>
/// <param name="RequiresDataScope">role.requires_data_scope.</param>
/// <param name="ValidFrom">officer_role.valid_from.</param>
/// <param name="ValidTo">officer_role.valid_to.</param>
/// <param name="PermissionCodes">
/// Mã quyền của riêng vai trò này theo role_permission, sắp xếp (proto OfficerRole.permission_codes, task T2.C10);
/// bên gọi chọn vai trò thẩm quyền theo docs/06 AC-060.
/// </param>
/// <param name="RoleName">
/// role.name: tên hiển thị tiếng Việt từ danh mục vai trò trong CSDL identity (proto OfficerRole.role_name, task T3.C2;
/// docs/04 QT-AA1).
/// </param>
public sealed record EffectiveRole(
    string RoleCode, bool CanViewCaseContent, bool RequiresDataScope, DateOnly ValidFrom, DateOnly? ValidTo, IReadOnlyList<string> PermissionCodes,
    string RoleName);

/// <summary>Dữ liệu thô để dựng ngữ cảnh phân quyền, đọc từ cơ sở dữ liệu ở mỗi lời gọi (AC-005).</summary>
public sealed record AccessData(
    IReadOnlyList<(OfficerRole Assignment, Role Role)> Roles,
    IReadOnlyList<RoleGrant> RolePermissions,
    IReadOnlyList<OfficerDataScope> Scopes,
    IReadOnlyList<RegistryBranchCoverage> Coverage,
    IReadOnlyList<CaseType> AssignedCaseTypes);

/// <summary>
/// Ngữ cảnh phân quyền hiện hành của một cán bộ: vai trò, mã quyền, phạm vi dữ liệu, hình thức giao dịch được
/// giao (AccessService.GetOfficerAccessContext). Tài khoản không active thì mọi danh sách rỗng.
/// </summary>
public sealed record OfficerAccess
{
    /// <summary>identity.officer.id.</summary>
    public required Guid OfficerId { get; init; }

    /// <summary>officer.account_status.</summary>
    public required AccountStatus AccountStatus { get; init; }

    /// <summary>officer.registry_branch_id.</summary>
    public Guid? RegistryBranchId { get; init; }

    /// <summary>Vai trò đang hiệu lực.</summary>
    public IReadOnlyList<EffectiveRole> Roles { get; init; } = [];

    /// <summary>Hợp các mã quyền của vai trò đang hiệu lực, sắp xếp.</summary>
    public IReadOnlyList<string> PermissionCodes { get; init; } = [];

    /// <summary>Dòng officer_data_scope đang hiệu lực.</summary>
    public IReadOnlyList<OfficerDataScope> Scopes { get; init; } = [];

    /// <summary>Có dòng scope_kind = city.</summary>
    public bool IsCityWide { get; init; }

    /// <summary>Mã phường, xã đã giải (admin_unit và branch). Rỗng khi toàn thành phố.</summary>
    public IReadOnlyList<string> EffectiveAdminUnitCodes { get; init; } = [];

    /// <summary>Chi nhánh trong phạm vi (dòng branch).</summary>
    public IReadOnlyList<Guid> ScopeBranchIds { get; init; } = [];

    /// <summary>Hình thức giao dịch được giao.</summary>
    public IReadOnlyList<CaseType> AssignedCaseTypes { get; init; } = [];

    /// <summary>Có vai trò với can_view_case_content = true; luôn false khi có system_admin (ràng buộc 9, AC-010, AC-012).</summary>
    public bool CanViewCaseContent { get; init; }

    /// <summary>Mã vai trò, sắp xếp.</summary>
    public IReadOnlyList<string> RoleCodes => Roles.Select(r => r.RoleCode).ToList();

    /// <summary>Có mã quyền.</summary>
    public bool Has(string permissionCode) => PermissionCodes.Contains(permissionCode, StringComparer.Ordinal);

    /// <summary>Đơn vị hành chính nằm trong phạm vi.</summary>
    public bool Covers(string? adminUnitCode) =>
        AccountStatus == AccountStatus.Active
        && (IsCityWide || (adminUnitCode is not null && EffectiveAdminUnitCodes.Contains(adminUnitCode, StringComparer.Ordinal)));

    /// <summary>Có cờ allow_personal_data trên mọi dòng phạm vi khớp; không có dòng nào thì false.</summary>
    public bool AllowPersonalData => Scopes.Count > 0 && Scopes.All(s => s.AllowPersonalData);

    /// <summary>Vai trò đầu tiên (ghi vào audit_log.actor_role_code).</summary>
    public string? PrimaryRole => Roles.Count == 0 ? null : Roles[0].RoleCode;
}

/// <summary>Dựng <see cref="OfficerAccess"/> từ dữ liệu thô; thuần, không truy cập cơ sở dữ liệu.</summary>
public static class OfficerAccessBuilder
{
    /// <summary>Dựng ngữ cảnh ở ngày <paramref name="today"/> (giờ Việt Nam).</summary>
    public static OfficerAccess Build(Officer officer, AccessData data, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(officer);
        ArgumentNullException.ThrowIfNull(data);

        // Tài khoản quá hạn hiệu lực (AC-070) xử lý như không active: không có quyền nào.
        var status = officer.AccountStatus == AccountStatus.Active && !officer.IsUsableOn(today)
            ? AccountStatus.Suspended
            : officer.AccountStatus;
        if (status != AccountStatus.Active)
        {
            return new OfficerAccess { OfficerId = officer.Id, AccountStatus = status, RegistryBranchId = officer.RegistryBranchId };
        }

        var roles = data.Roles
            .Where(r => r.Assignment.OfficerId == officer.Id && r.Assignment.IsEffectiveOn(today))
            .Select(r => new EffectiveRole(
                r.Role.Code, r.Role.CanViewCaseContent, r.Role.RequiresDataScope, r.Assignment.ValidFrom, r.Assignment.ValidTo,
                PermissionsOf(r.Role.Code, data.RolePermissions), r.Role.Name))
            .OrderBy(r => r.RoleCode, StringComparer.Ordinal)
            .ToList();
        var roleCodes = roles.Select(r => r.RoleCode).ToHashSet(StringComparer.Ordinal);
        var permissions = roles
            .SelectMany(r => r.PermissionCodes)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        var scopes = EffectiveScopes(officer.Id, data, today);
        var (cityWide, units) = ScopeUnits(officer.Id, data, today);
        var branchIds = BranchIds(scopes);

        var isSystemAdmin = roleCodes.Contains(RoleCodes.SystemAdmin);
        return new OfficerAccess
        {
            OfficerId = officer.Id,
            AccountStatus = status,
            RegistryBranchId = officer.RegistryBranchId,
            Roles = roles,
            PermissionCodes = permissions,
            Scopes = scopes,
            IsCityWide = cityWide,
            EffectiveAdminUnitCodes = cityWide ? [] : units,
            ScopeBranchIds = branchIds,
            AssignedCaseTypes = data.AssignedCaseTypes.Distinct().Order().ToList(),
            // Ràng buộc 9: quản trị hệ thống không xem nội dung hồ sơ dù dữ liệu vai trò ghi gì.
            CanViewCaseContent = !isSystemAdmin && roles.Any(r => r.CanViewCaseContent),
        };
    }

    /// <summary>
    /// Phạm vi toàn thành phố và các phường, xã hiệu lực ở ngày <paramref name="today"/> theo dòng officer_data_scope
    /// (admin_unit, và địa bàn của chi nhánh với dòng branch), không xét trạng thái tài khoản.
    /// </summary>
    public static (bool CityWide, IReadOnlyList<string> Units) ScopeUnits(Guid officerId, AccessData data, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(data);
        var scopes = EffectiveScopes(officerId, data, today);
        var branchIds = BranchIds(scopes);
        var units = scopes.Where(s => s.ScopeKind == ScopeKinds.AdminUnit && s.AdminUnitCode is not null).Select(s => s.AdminUnitCode!)
            .Concat(data.Coverage
                .Where(c => branchIds.Contains(c.BranchId) && c.ValidFrom <= today && (c.ValidTo is null || c.ValidTo.Value > today))
                .Select(c => c.AdminUnitCode))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        return (scopes.Any(s => s.ScopeKind == ScopeKinds.City), units);
    }

    private static List<string> PermissionsOf(string roleCode, IReadOnlyList<RoleGrant> grants) =>
        grants.Where(g => string.Equals(g.RoleCode, roleCode, StringComparison.Ordinal))
            .Select(g => g.PermissionCode)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

    private static List<OfficerDataScope> EffectiveScopes(Guid officerId, AccessData data, DateOnly today) =>
        data.Scopes.Where(s => s.OfficerId == officerId && s.IsEffectiveOn(today)).ToList();

    private static List<Guid> BranchIds(List<OfficerDataScope> scopes) =>
        scopes.Where(s => s.ScopeKind == ScopeKinds.Branch && s.RegistryBranchId is not null)
            .Select(s => s.RegistryBranchId!.Value).Distinct().ToList();
}

/// <summary>Kết quả kiểm phạm vi (AccessService.CheckDataScope).</summary>
public sealed record ScopeDecision(
    bool Allowed,
    bool HasPermission,
    bool InScope,
    bool CaseTypeAssigned,
    bool AllowPersonalData,
    string? MatchedScopeKind,
    AccountStatus AccountStatus);

/// <summary>Chặng 2 và 3 của docs/06 mục 7.1 trên một bản ghi đích.</summary>
public static class ScopeCheck
{
    /// <summary>Kiểm mã quyền, địa bàn (kể cả đơn vị ứng viên theo AC-002) và hình thức giao dịch được giao.</summary>
    public static ScopeDecision Evaluate(
        OfficerAccess access,
        string permissionCode,
        string adminUnitCode,
        IReadOnlyCollection<string> provisionalAdminUnitCodes,
        CaseType? caseType)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(provisionalAdminUnitCodes);
        var active = access.AccountStatus == AccountStatus.Active;
        var hasPermission = active && access.Has(permissionCode);

        OfficerDataScope? matched = null;
        if (active)
        {
            var candidates = new List<string> { adminUnitCode };
            candidates.AddRange(provisionalAdminUnitCodes.Where(c => !string.IsNullOrWhiteSpace(c)));
            matched = access.Scopes.FirstOrDefault(s => s.ScopeKind == ScopeKinds.City)
                ?? access.Scopes.FirstOrDefault(s => s.ScopeKind == ScopeKinds.AdminUnit && candidates.Contains(s.AdminUnitCode!, StringComparer.Ordinal));
            if (matched is null && candidates.Any(c => access.EffectiveAdminUnitCodes.Contains(c, StringComparer.Ordinal)))
            {
                matched = access.Scopes.FirstOrDefault(s => s.ScopeKind == ScopeKinds.Branch);
            }
        }

        var inScope = matched is not null;
        var caseTypeAssigned = caseType is null || access.AssignedCaseTypes.Contains(caseType.Value);
        return new ScopeDecision(
            active && hasPermission && inScope && caseTypeAssigned,
            hasPermission,
            inScope,
            caseTypeAssigned,
            matched?.AllowPersonalData ?? false,
            matched?.ScopeKind,
            access.AccountStatus);
    }
}
