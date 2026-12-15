using System.Net;
using Gddd.Identity.V1;
using Grpc.Core;
using CommonCaseType = Gddd.Common.V1.CaseType;

namespace Identity.Integration.Tests;

/// <summary>
/// Năm RPC thêm ở task T2.C3 của AccessService (contracts/proto/gddd/identity/v1/access_service.proto). Cán bộ, công
/// dân, uỷ quyền đều là dữ liệu giả lập.
/// </summary>
[Collection(IdentityAppGroup.Name)]
public sealed class AccessDirectoryGrpcTests(IdentityAppFixture app)
{
    private AccessService.AccessServiceClient Client => new(app.Channel);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ListOfficersForAssignment_FiltersByRoleScopeCaseTypeAndStatus()
    {
        var transferOnly = await SeedOfficerAsync("chi-chuyen-nhuong", "verification_officer", TestData.WardA2, "active", ["transfer"]);
        var locked = await SeedOfficerAsync("bi-khoa", "verification_officer", TestData.WardA2, "locked", ["transfer", "lease"]);

        var all = await Client.ListOfficersForAssignmentAsync(
            new ListOfficersForAssignmentRequest { RoleCode = "verification_officer", AdminUnitCode = TestData.WardA2 }, cancellationToken: Ct);
        Assert.Contains(all.Officers, o => o.OfficerId == transferOnly.ToString("D"));
        Assert.DoesNotContain(all.Officers, o => o.OfficerId == locked.ToString("D"));
        Assert.All(all.Officers, o => Assert.Equal(AccountStatus.Active, o.AccountStatus));

        var lease = await Client.ListOfficersForAssignmentAsync(
            new ListOfficersForAssignmentRequest { RoleCode = "verification_officer", AdminUnitCode = TestData.WardA2, CaseType = CommonCaseType.Lease }, cancellationToken: Ct);
        Assert.DoesNotContain(lease.Officers, o => o.OfficerId == transferOnly.ToString("D"));

        var wardA1 = await Client.ListOfficersForAssignmentAsync(
            new ListOfficersForAssignmentRequest { RoleCode = "verification_officer", AdminUnitCode = TestData.WardA1, CaseType = CommonCaseType.Transfer }, cancellationToken: Ct);
        Assert.Contains(wardA1.Officers, o => o.OfficerId == TestData.VerifierA.Id.ToString("D"));
        Assert.DoesNotContain(wardA1.Officers, o => o.OfficerId == TestData.VerifierB.Id.ToString("D"));
        Assert.DoesNotContain(wardA1.Officers, o => o.OfficerId == transferOnly.ToString("D"));

        // Phạm vi branch giải qua registry_branch_coverage.
        var leaders = await Client.ListOfficersForAssignmentAsync(
            new ListOfficersForAssignmentRequest { RoleCode = "unit_leader", AdminUnitCode = TestData.WardA1 }, cancellationToken: Ct);
        Assert.Contains(leaders.Officers, o => o.OfficerId == TestData.LeaderA.Id.ToString("D"));

        // Ràng buộc 9: không bao giờ trả quản trị hệ thống.
        var admins = await Client.ListOfficersForAssignmentAsync(
            new ListOfficersForAssignmentRequest { RoleCode = "system_admin", AdminUnitCode = TestData.WardA1 }, cancellationToken: Ct);
        Assert.Empty(admins.Officers);

        var nobody = await Client.ListOfficersForAssignmentAsync(
            new ListOfficersForAssignmentRequest { RoleCode = "receiving_officer", AdminUnitCode = "99999" }, cancellationToken: Ct);
        Assert.Empty(nobody.Officers);

        var unknown = await Assert.ThrowsAsync<RpcException>(async () => await Client.ListOfficersForAssignmentAsync(
            new ListOfficersForAssignmentRequest { RoleCode = "khong_co", AdminUnitCode = TestData.WardA1 }, cancellationToken: Ct));
        Assert.Equal(StatusCode.InvalidArgument, unknown.StatusCode);
    }

    [Fact]
    public async Task BatchGetOfficerNames_SkipsMissingIds_AndLimitsTo200()
    {
        var missing = Guid.NewGuid().ToString("D");
        var response = await Client.BatchGetOfficerNamesAsync(
            new BatchGetOfficerNamesRequest { OfficerIds = { TestData.VerifierA.Id.ToString("D"), missing, TestData.LeaderA.Id.ToString("D") } }, cancellationToken: Ct);
        Assert.Equal(2, response.Officers.Count);
        var verifier = Assert.Single(response.Officers, o => o.OfficerId == TestData.VerifierA.Id.ToString("D"));
        Assert.Equal("Đơn vị giả lập", verifier.UnitName);
        Assert.Equal(TestData.BranchA.ToString("D"), verifier.RegistryBranchId);

        var tooMany = new BatchGetOfficerNamesRequest();
        tooMany.OfficerIds.AddRange(Enumerable.Range(0, 201).Select(_ => Guid.NewGuid().ToString("D")));
        var limit = await Assert.ThrowsAsync<RpcException>(async () => await Client.BatchGetOfficerNamesAsync(tooMany, cancellationToken: Ct));
        Assert.Equal(StatusCode.InvalidArgument, limit.StatusCode);

        var bad = await Assert.ThrowsAsync<RpcException>(async () => await Client.BatchGetOfficerNamesAsync(
            new BatchGetOfficerNamesRequest { OfficerIds = { "khong-phai-uuid" } }, cancellationToken: Ct));
        Assert.Equal(StatusCode.InvalidArgument, bad.StatusCode);
    }

    [Fact]
    public async Task CheckDelegation_ActiveScopeParcelAndNeverSignContract()
    {
        var principal = await SeedCitizenAsync();
        var agent = await SeedCitizenAsync();
        var parcel = Guid.NewGuid();
        var delegation = (Guid)(await app.ScalarAsync("""
            INSERT INTO identity.delegation (principal_citizen_id, agent_citizen_id, scope_parcel_id, scope_actions, deed_document_key,
                                             valid_from, valid_to, status)
            VALUES (@p, @a, @parcel, '{submit_case,upload_document}', 'gia-lap/uy-quyen.pdf', current_date - 10, current_date + 30, 'active')
            RETURNING id
            """, ("p", principal), ("a", agent), ("parcel", parcel)))!;

        var ok = await Client.CheckDelegationAsync(new CheckDelegationRequest
        {
            PrincipalCitizenId = principal.ToString("D"),
            AgentCitizenId = agent.ToString("D"),
            Action = "submit_case",
            ParcelId = parcel.ToString("D"),
        }, cancellationToken: Ct);
        Assert.True(ok.Allowed);
        Assert.Equal(delegation.ToString("D"), ok.DelegationId);
        Assert.NotNull(ok.ValidTo);

        var otherParcel = await Client.CheckDelegationAsync(new CheckDelegationRequest
        {
            PrincipalCitizenId = principal.ToString("D"),
            AgentCitizenId = agent.ToString("D"),
            Action = "submit_case",
            ParcelId = Guid.NewGuid().ToString("D"),
        }, cancellationToken: Ct);
        Assert.False(otherParcel.Allowed);
        Assert.False(otherParcel.HasDelegationId);

        var notInScope = await Client.CheckDelegationAsync(new CheckDelegationRequest
        {
            PrincipalCitizenId = principal.ToString("D"),
            AgentCitizenId = agent.ToString("D"),
            Action = "pay_fee",
        }, cancellationToken: Ct);
        Assert.False(notInScope.Allowed);

        var reversed = await Client.CheckDelegationAsync(new CheckDelegationRequest
        {
            PrincipalCitizenId = agent.ToString("D"),
            AgentCitizenId = principal.ToString("D"),
            Action = "submit_case",
        }, cancellationToken: Ct);
        Assert.False(reversed.Allowed);

        var sign = await Client.CheckDelegationAsync(new CheckDelegationRequest
        {
            PrincipalCitizenId = principal.ToString("D"),
            AgentCitizenId = agent.ToString("D"),
            Action = "sign_contract",
        }, cancellationToken: Ct);
        Assert.False(sign.Allowed);

        var future = DateTime.UtcNow.AddDays(60);
        var expired = await Client.CheckDelegationAsync(new CheckDelegationRequest
        {
            PrincipalCitizenId = principal.ToString("D"),
            AgentCitizenId = agent.ToString("D"),
            Action = "submit_case",
            OnDate = new Gddd.Common.V1.CalendarDate { Year = future.Year, Month = future.Month, Day = future.Day },
        }, cancellationToken: Ct);
        Assert.False(expired.Allowed);

        var invalid = await Assert.ThrowsAsync<RpcException>(async () => await Client.CheckDelegationAsync(new CheckDelegationRequest
        {
            PrincipalCitizenId = principal.ToString("D"),
            AgentCitizenId = agent.ToString("D"),
            Action = "khong_co",
        }, cancellationToken: Ct));
        Assert.Equal(StatusCode.InvalidArgument, invalid.StatusCode);
    }

    [Fact]
    public async Task ResolveCitizenByNationalId_ReturnsMaskedIdOnly()
    {
        var nationalId = "0921" + Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var (login, _) = await CitizenApiTests.LoginAsync(app, "vneid-" + Guid.NewGuid().ToString("N"), nationalId, "level_2");
        using (login)
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        var found = await Client.ResolveCitizenByNationalIdAsync(new ResolveCitizenByNationalIdRequest { NationalId = nationalId }, cancellationToken: Ct);
        Assert.Equal("Nguyễn Văn Giả Lập", found.FullName);
        Assert.Equal(nationalId[..4] + "•••••" + nationalId[^3..], found.NationalIdMasked);
        Assert.Equal(AccountStatus.Active, found.AccountStatus);
        Assert.DoesNotContain(nationalId, found.ToString(), StringComparison.Ordinal);

        var none = await Assert.ThrowsAsync<RpcException>(async () => await Client.ResolveCitizenByNationalIdAsync(
            new ResolveCitizenByNationalIdRequest { NationalId = "099999999999" }, cancellationToken: Ct));
        Assert.Equal(StatusCode.NotFound, none.StatusCode);

        var bad = await Assert.ThrowsAsync<RpcException>(async () => await Client.ResolveCitizenByNationalIdAsync(
            new ResolveCitizenByNationalIdRequest { NationalId = "12345" }, cancellationToken: Ct));
        Assert.Equal(StatusCode.InvalidArgument, bad.StatusCode);
        Assert.DoesNotContain("12345", bad.Status.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResolveRegistryBranch_CurrentCoverageOrNotFound()
    {
        var branch = await Client.ResolveRegistryBranchAsync(new ResolveRegistryBranchRequest { AdminUnitCode = TestData.WardB1 }, cancellationToken: Ct);
        Assert.Equal(TestData.BranchB.ToString("D"), branch.RegistryBranchId);
        Assert.Equal("GL-B", branch.BranchCode);
        Assert.Equal("Chi nhánh giả lập B", branch.Name);

        var none = await Assert.ThrowsAsync<RpcException>(async () => await Client.ResolveRegistryBranchAsync(
            new ResolveRegistryBranchRequest { AdminUnitCode = "99999" }, cancellationToken: Ct));
        Assert.Equal(StatusCode.NotFound, none.StatusCode);
    }

    [Fact]
    public async Task ResolveRegistryBranch_ReturnsPhone_WhenLoaded()
    {
        // Task T4.C2 (RegistryBranchContact): số điện thoại công khai của chi nhánh. DỮ LIỆU GIẢ LẬP.
        await app.ScalarAsync("UPDATE identity.registry_branch SET phone = '0292 000 0000' WHERE id = @id", ("id", TestData.BranchB));
        var branch = await Client.ResolveRegistryBranchAsync(new ResolveRegistryBranchRequest { AdminUnitCode = TestData.WardB1 }, cancellationToken: Ct);
        Assert.True(branch.HasPhone);
        Assert.Equal("0292 000 0000", branch.Phone);
    }

    [Fact]
    public async Task ListCityWideOfficersByRole_OnlyActiveCityScope_NoSystemAdmin()
    {
        var role = "unit_leader";
        var city = await SeedOfficerAsync("toan-tp", role, TestData.WardA1, "active", ["transfer"], cityWide: true);
        var lockedCity = await SeedOfficerAsync("toan-tp-khoa", role, TestData.WardA1, "locked", ["transfer"], cityWide: true);
        var ward = await SeedOfficerAsync("mot-xa", role, TestData.WardA1, "active", ["transfer"]);
        var adminToo = await SeedOfficerAsync("toan-tp-qtht", role, TestData.WardA1, "active", ["transfer"], cityWide: true);
        await app.ScalarAsync("INSERT INTO identity.officer_role (officer_id, role_code, valid_from) VALUES (@id, 'system_admin', current_date - 1)", ("id", adminToo));

        var result = await Client.ListCityWideOfficersByRoleAsync(new ListCityWideOfficersByRoleRequest { RoleCode = role }, cancellationToken: Ct);
        var ids = result.Officers.Select(o => o.OfficerId).ToList();
        Assert.Contains(city.ToString("D"), ids);
        Assert.DoesNotContain(lockedCity.ToString("D"), ids);
        Assert.DoesNotContain(ward.ToString("D"), ids);
        Assert.DoesNotContain(adminToo.ToString("D"), ids);

        foreach (var bad in new[] { "", "system_admin", "khong_co" })
        {
            var ex = await Assert.ThrowsAsync<RpcException>(async () => await Client.ListCityWideOfficersByRoleAsync(
                new ListCityWideOfficersByRoleRequest { RoleCode = bad }, cancellationToken: Ct));
            Assert.Equal(StatusCode.InvalidArgument, ex.StatusCode);
        }

        var nobody = await Client.ListCityWideOfficersByRoleAsync(new ListCityWideOfficersByRoleRequest { RoleCode = "receiving_officer" }, cancellationToken: Ct);
        Assert.DoesNotContain(nobody.Officers, o => o.OfficerId == city.ToString("D"));
    }

    private async Task<Guid> SeedOfficerAsync(string suffix, string role, string ward, string status, string[] caseTypes, bool cityWide = false)
    {
        var id = Guid.CreateVersion7();
        var username = "gl-" + suffix + "-" + Guid.NewGuid().ToString("N")[..6];
        await app.ScalarAsync(
            """
            SET search_path TO identity, common, public;
            INSERT INTO officer (id, username, full_name, email, unit_name, registry_branch_id, external_id, account_valid_to, account_status)
            VALUES (@id, @u, 'Cán bộ giả lập ' || @u, @u || '@vpdk.test', 'Đơn vị giả lập', @branch, 'kc-' || @u, current_date + 180, @status::identity.account_status);
            INSERT INTO officer_role (officer_id, role_code, valid_from) VALUES (@id, @role, current_date - 1);
            INSERT INTO officer_data_scope (officer_id, scope_kind, admin_unit_code, valid_from) VALUES (@id, 'admin_unit', @ward, current_date - 1);
            INSERT INTO officer_assigned_case_type (officer_id, case_type) SELECT @id, t::common.case_type FROM unnest(@types) AS t;
            """,
            ("id", id), ("u", username), ("branch", TestData.BranchA), ("status", status), ("role", role), ("ward", ward), ("types", caseTypes));
        if (cityWide)
        {
            await app.ScalarAsync(
                "INSERT INTO identity.officer_data_scope (officer_id, scope_kind, valid_from) VALUES (@id, 'city', current_date - 1)", ("id", id));
        }

        return id;
    }

    private async Task<Guid> SeedCitizenAsync()
    {
        var id = Guid.CreateVersion7();
        await app.ScalarAsync(
            """
            INSERT INTO identity.citizen (id, vneid_subject_id, full_name, national_id_enc, national_id_hash, national_id_masked)
            VALUES (@id, @s, 'Công dân giả lập', '\x00'::bytea, @h, '0920•••••000')
            """,
            ("id", id), ("s", "vneid-" + Guid.NewGuid().ToString("N")), ("h", Guid.NewGuid().ToByteArray()));
        return id;
    }
}
