using Identity.Application;
using Identity.Domain;

namespace Identity.Unit.Tests;

/// <summary>Dựng ngữ cảnh phân quyền và kiểm phạm vi (docs/06 mục 3, 7.1). Dữ liệu giả lập.</summary>
public sealed class OfficerAccessTests
{
    private static readonly DateOnly Today = new(2026, 12, 12);
    private static readonly Guid Branch = Guid.Parse("0193b7c2-0000-7000-8000-0000000000b1");

    [Fact]
    public void SystemAdmin_NeverViewsCaseContent_EvenIfRoleRowSaysSo()
    {
        var officer = NewOfficer();
        var data = Data(officer, [("system_admin", true)], ["user.manage"], [Scope(officer, ScopeKinds.City)]);
        var access = OfficerAccessBuilder.Build(officer, data, Today);
        Assert.False(access.CanViewCaseContent);
        Assert.True(access.IsCityWide);
        Assert.Empty(access.EffectiveAdminUnitCodes);
    }

    [Fact]
    public void InactiveOrExpiredAccount_HasNoPermissions()
    {
        var expired = NewOfficer();
        expired.AccountValidTo = Today.AddDays(-1);
        var access = OfficerAccessBuilder.Build(expired, Data(expired, [("unit_leader", true)], ["case.read"], [Scope(expired, ScopeKinds.City)]), Today);
        Assert.Equal(AccountStatus.Suspended, access.AccountStatus);
        Assert.Empty(access.PermissionCodes);
        Assert.False(access.Covers("99001"));

        var locked = NewOfficer();
        locked.AccountStatus = AccountStatus.Locked;
        Assert.Empty(OfficerAccessBuilder.Build(locked, Data(locked, [("unit_leader", true)], ["case.read"], []), Today).Roles);
    }

    [Fact]
    public void ScopeUnits_IgnoresAccountStatus_ForAlertAdminUnit()
    {
        // security.alert_raised v2 admin_unit_code (task T2.C5): tài khoản đang khoá vẫn có địa bàn theo dòng phạm vi.
        var locked = NewOfficer();
        locked.AccountStatus = AccountStatus.Locked;
        var data = Data(locked, [("verification_officer", true)], ["case.read"], [Scope(locked, ScopeKinds.AdminUnit, "99001")]);
        var (cityWide, units) = OfficerAccessBuilder.ScopeUnits(locked.Id, data, Today);
        Assert.False(cityWide);
        Assert.Equal(["99001"], units);

        var admin = NewOfficer();
        var (adminCity, adminUnits) = OfficerAccessBuilder.ScopeUnits(admin.Id, Data(admin, [("system_admin", false)], [], [Scope(admin, ScopeKinds.City)]), Today);
        Assert.True(adminCity);
        Assert.Empty(adminUnits);
    }

    [Fact]
    public void BranchScope_ResolvesCurrentCoverageOnly()
    {
        var officer = NewOfficer();
        var scope = Scope(officer, ScopeKinds.Branch, branch: Branch);
        var coverage = new List<RegistryBranchCoverage>
        {
            new() { BranchId = Branch, AdminUnitCode = "99001", ValidFrom = Today.AddYears(-1) },
            new() { BranchId = Branch, AdminUnitCode = "99002", ValidFrom = Today.AddYears(-1), ValidTo = Today },
            new() { BranchId = Branch, AdminUnitCode = "99003", ValidFrom = Today.AddDays(1) },
        };
        var data = Data(officer, [("verification_officer", true)], ["case.read"], [scope]) with { Coverage = coverage };
        var access = OfficerAccessBuilder.Build(officer, data, Today);
        Assert.Equal(["99001"], access.EffectiveAdminUnitCodes);
        Assert.True(access.CanViewCaseContent);
    }

    [Fact]
    public void EndedRoleAndFutureScope_AreIgnored()
    {
        var officer = NewOfficer();
        var data = new AccessData(
            [(new OfficerRole { OfficerId = officer.Id, RoleCode = "unit_leader", ValidFrom = Today.AddDays(-10), ValidTo = Today }, Role("unit_leader", true))],
            [new RoleGrant { RoleCode = "unit_leader", PermissionCode = "case.read" }],
            [Scope(officer, ScopeKinds.AdminUnit, "99001", validFrom: Today.AddDays(1))],
            [],
            []);
        var access = OfficerAccessBuilder.Build(officer, data, Today);
        Assert.Empty(access.Roles);
        Assert.Empty(access.PermissionCodes);
        Assert.Empty(access.Scopes);
    }

    [Fact]
    public void ScopeCheck_AllowsProvisionalUnitAndChecksCaseType()
    {
        var officer = NewOfficer();
        var data = Data(officer, [("receiving_officer", true)], ["case.intake"], [Scope(officer, ScopeKinds.AdminUnit, "99001", personal: false)]) with
        {
            AssignedCaseTypes = [CaseType.Transfer],
        };
        var access = OfficerAccessBuilder.Build(officer, data, Today);

        var outside = ScopeCheck.Evaluate(access, "case.intake", "99009", [], CaseType.Transfer);
        Assert.False(outside.Allowed);
        Assert.False(outside.InScope);

        var provisional = ScopeCheck.Evaluate(access, "case.intake", "99009", ["99001"], CaseType.Transfer);
        Assert.True(provisional.Allowed);
        Assert.Equal(ScopeKinds.AdminUnit, provisional.MatchedScopeKind);
        Assert.False(provisional.AllowPersonalData);

        var gift = ScopeCheck.Evaluate(access, "case.intake", "99001", [], CaseType.Gift);
        Assert.False(gift.Allowed);
        Assert.False(gift.CaseTypeAssigned);

        var noPermission = ScopeCheck.Evaluate(access, "case.approve", "99001", [], null);
        Assert.False(noPermission.Allowed);
        Assert.False(noPermission.HasPermission);
        Assert.True(noPermission.InScope);
    }

    [Fact]
    public void OfficerListScope_LeaderIsLimitedToOwnBranchAndUnits()
    {
        var officer = NewOfficer();
        officer.RegistryBranchId = Branch;
        var access = OfficerAccessBuilder.Build(officer, Data(officer, [("unit_leader", true)], ["user.list"], [Scope(officer, ScopeKinds.AdminUnit, "99001")]), Today);
        var scope = OfficerListScope.From(access);
        Assert.False(scope.CityWide);
        Assert.Equal([Branch], scope.BranchIds);
        Assert.Equal(["99001"], scope.AdminUnitCodes);

        var admin = NewOfficer();
        var adminAccess = OfficerAccessBuilder.Build(admin, Data(admin, [("system_admin", false)], ["user.list"], []), Today);
        Assert.True(OfficerListScope.From(adminAccess).CityWide);
    }

    [Fact]
    public void EachRole_CarriesOnlyItsOwnPermissionCodes_AndUnionStaysOnAccess()
    {
        // proto OfficerRole.permission_codes (task T2.C10): mã quyền của riêng từng vai trò, để bên gọi chọn vai trò
        // thẩm quyền theo AC-060; PermissionCodes của ngữ cảnh vẫn là hợp, sắp xếp.
        var officer = NewOfficer();
        var data = new AccessData(
            [
                (new OfficerRole { OfficerId = officer.Id, RoleCode = "verification_officer", ValidFrom = Today.AddDays(-30) }, Role("verification_officer", true)),
                (new OfficerRole { OfficerId = officer.Id, RoleCode = "unit_leader", ValidFrom = Today.AddDays(-30) }, Role("unit_leader", true)),
                (new OfficerRole { OfficerId = officer.Id, RoleCode = "receiving_officer", ValidFrom = Today.AddDays(-30), ValidTo = Today }, Role("receiving_officer", true)),
            ],
            [
                new RoleGrant { RoleCode = "verification_officer", PermissionCode = "case.read" },
                new RoleGrant { RoleCode = "verification_officer", PermissionCode = "case.approve" },
                new RoleGrant { RoleCode = "unit_leader", PermissionCode = "case.read" },
                new RoleGrant { RoleCode = "unit_leader", PermissionCode = "case.leader_approve" },
                new RoleGrant { RoleCode = "receiving_officer", PermissionCode = "case.receive" },
                new RoleGrant { RoleCode = "system_admin", PermissionCode = "user.manage" },
            ],
            [Scope(officer, ScopeKinds.City)],
            [],
            Enum.GetValues<CaseType>());

        var access = OfficerAccessBuilder.Build(officer, data, Today);

        Assert.Equal(["unit_leader", "verification_officer"], access.RoleCodes);
        Assert.Equal(["case.leader_approve", "case.read"], access.Roles[0].PermissionCodes);
        Assert.Equal(["case.approve", "case.read"], access.Roles[1].PermissionCodes);
        Assert.Equal(["case.approve", "case.leader_approve", "case.read"], access.PermissionCodes);
    }

    [Fact]
    public void EachRole_CarriesRoleNameFromCatalog()
    {
        // proto OfficerRole.role_name (task T3.C2, docs/04 QT-AA1): tên hiển thị lấy từ role.name, không ghép từ mã.
        var officer = NewOfficer();
        var role = new Role { Code = "verification_officer", Name = "Cán bộ xác thực", CanViewCaseContent = true, RequiresDataScope = true };
        var data = new AccessData(
            [(new OfficerRole { OfficerId = officer.Id, RoleCode = role.Code, ValidFrom = Today.AddDays(-1) }, role)],
            [new RoleGrant { RoleCode = role.Code, PermissionCode = "case.read" }],
            [Scope(officer, ScopeKinds.City)],
            [],
            []);

        var access = OfficerAccessBuilder.Build(officer, data, Today);

        Assert.Equal("Cán bộ xác thực", Assert.Single(access.Roles).RoleName);
    }

    private static Officer NewOfficer() => new() { Id = Guid.CreateVersion7(), Username = "can-bo-gia-lap", AccountStatus = AccountStatus.Active };

    private static Role Role(string code, bool content) => new() { Code = code, Name = code, CanViewCaseContent = content, RequiresDataScope = code != "system_admin" };

    private static AccessData Data(Officer officer, (string Code, bool Content)[] roles, string[] permissions, List<OfficerDataScope> scopes) => new(
        roles.Select(r => (new OfficerRole { OfficerId = officer.Id, RoleCode = r.Code, ValidFrom = Today.AddDays(-30) }, Role(r.Code, r.Content))).ToList(),
        roles.SelectMany(r => permissions.Select(p => new RoleGrant { RoleCode = r.Code, PermissionCode = p })).ToList(),
        scopes,
        [],
        Enum.GetValues<CaseType>());

    private static OfficerDataScope Scope(
        Officer officer, string kind, string? unit = null, Guid? branch = null, bool personal = true, DateOnly? validFrom = null) => new()
        {
            Id = Guid.CreateVersion7(),
            OfficerId = officer.Id,
            ScopeKind = kind,
            AdminUnitCode = unit,
            RegistryBranchId = branch,
            AllowPersonalData = personal,
            ValidFrom = validFrom ?? Today.AddDays(-30),
        };
}
