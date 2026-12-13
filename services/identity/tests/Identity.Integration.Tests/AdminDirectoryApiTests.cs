using System.Net;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Identity.Application;

namespace Identity.Integration.Tests;

/// <summary>
/// Thay đổi hợp đồng của task T2.C3 ở identity-service: đợt rà soát quyền, bộ lọc và số tổng hợp của danh sách người
/// dùng, Idempotency-Key bắt buộc khi tạo tài khoản, email và unit_name không nhận null, khoá có If-Match, phiên của
/// công dân. Dữ liệu giả lập.
/// </summary>
[Collection(IdentityAppGroup.Name)]
public sealed class AdminDirectoryApiTests(IdentityAppFixture app)
{
    private static string AdminToken => IdentityAppFixture.OfficerToken(TestData.Admin.ExternalId);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AccessReviews_OpenListConflictAndCounts()
    {
        var due = DateTime.UtcNow.AddDays(30).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        using (var past = await app.SendAsync(HttpMethod.Post, "/api/v1/admin/access-reviews", AdminToken,
            new JsonObject { ["scope_kind"] = "city", ["due_date"] = "2020-01-01" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, past.StatusCode);
        }

        using (var noBranch = await app.SendAsync(HttpMethod.Post, "/api/v1/admin/access-reviews", AdminToken,
            new JsonObject { ["scope_kind"] = "branch", ["due_date"] = due }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, noBranch.StatusCode);
        }

        // Đợt chi nhánh A: VerifierA được rà soát hôm nay nên tính vào reviewed_count.
        // Ngày theo giờ Việt Nam (ngày mở đợt tính theo Asia/Ho_Chi_Minh), không theo múi giờ của CSDL.
        await app.ScalarAsync(
            "UPDATE identity.officer SET last_access_review_at = (now() AT TIME ZONE 'Asia/Ho_Chi_Minh')::date WHERE id = @id", ("id", TestData.VerifierA.Id));
        using var opened = await app.SendAsync(HttpMethod.Post, "/api/v1/admin/access-reviews", AdminToken,
            new JsonObject { ["scope_kind"] = "branch", ["registry_branch_id"] = TestData.BranchA.ToString("D"), ["due_date"] = due, ["note"] = "Rà soát giả lập" });
        var openedText = await opened.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.Created, opened.StatusCode);
        OpenApiContract.AssertResponse("/admin/access-reviews", "post", 201, openedText);
        var data = JsonNode.Parse(openedText)!["data"]!;
        Assert.Equal("open", data["status"]!.GetValue<string>());
        Assert.Equal("GL-A", data["registry_branch"]!["branch_code"]!.GetValue<string>());
        Assert.Equal(TestData.Admin.Id.ToString("D"), data["opened_by"]!["id"]!.GetValue<string>());
        Assert.True(data["account_count"]!.GetValue<int>() >= 3);
        Assert.True(data["reviewed_count"]!.GetValue<int>() >= 1);
        Assert.True(data["reviewed_count"]!.GetValue<int>() <= data["account_count"]!.GetValue<int>());

        using (var duplicate = await app.SendAsync(HttpMethod.Post, "/api/v1/admin/access-reviews", AdminToken,
            new JsonObject { ["scope_kind"] = "branch", ["registry_branch_id"] = TestData.BranchA.ToString("D"), ["due_date"] = due }))
        {
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            OpenApiContract.AssertError(await duplicate.Content.ReadAsStringAsync(Ct), "CONFLICT_DUPLICATE");
        }

        using var list = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/access-reviews?status=open", AdminToken);
        var listText = await list.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        OpenApiContract.AssertResponse("/admin/access-reviews", "get", 200, listText);
        Assert.Contains(JsonNode.Parse(listText)!["data"]!.AsArray(), r => r!["id"]!.GetValue<string>() == data["id"]!.GetValue<string>());

        using (var badStatus = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/access-reviews?status=dang_mo", AdminToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, badStatus.StatusCode);
        }

        // Lãnh đạo đơn vị không có user.review.open.
        using var leader = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/access-reviews", IdentityAppFixture.OfficerToken(TestData.LeaderA.ExternalId));
        Assert.Equal(HttpStatusCode.Forbidden, leader.StatusCode);

        await app.WaitForEventAsync("audit.entry_recorded", e => e["payload"]?["action_code"]?.GetValue<string>() == "user.review.open"
            && e["payload"]?["target_id"]?.GetValue<string>() == data["id"]!.GetValue<string>());
    }

    [Fact]
    public async Task ListUsers_FiltersAndSummaryCounts()
    {
        using var filtered = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/users?role_code=verification_officer&account_status=active,locked&page_size=100", AdminToken);
        var text = await filtered.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, filtered.StatusCode);
        OpenApiContract.AssertResponse("/admin/users", "get", 200, text);
        var body = JsonNode.Parse(text)!;
        Assert.All(body["data"]!.AsArray(), u => Assert.Contains("verification_officer", u!["roles"]!.AsArray().Select(r => r!.GetValue<string>())));
        var counts = body["meta"]!["status_counts"]!.AsObject();
        Assert.Equal(["active", "locked", "suspended", "revoked"], counts.Select(c => c.Key));
        Assert.True(counts["active"]!.GetValue<int>() >= 2);

        using var byName = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/users?q=XAC-THUC-B", AdminToken);
        var byNameData = JsonNode.Parse(await byName.Content.ReadAsStringAsync(Ct))!["data"]!.AsArray();
        Assert.Equal(TestData.VerifierB.Id.ToString("D"), Assert.Single(byNameData)!["id"]!.GetValue<string>());

        using var branchB = await app.SendAsync(HttpMethod.Get, $"/api/v1/admin/users?registry_branch_id={TestData.BranchB}&page_size=100", AdminToken);
        Assert.All(JsonNode.Parse(await branchB.Content.ReadAsStringAsync(Ct))!["data"]!.AsArray(),
            u => Assert.Equal(TestData.BranchB.ToString("D"), u!["registry_branch_id"]!.GetValue<string>()));

        // VerifierB chưa bao giờ được rà soát quyền: quá chu kỳ (AC-034).
        await app.ScalarAsync("UPDATE identity.officer SET last_access_review_at = NULL WHERE id = @id", ("id", TestData.VerifierB.Id));
        using var overdue = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/users?access_review_overdue=true&page_size=100", AdminToken);
        var overdueBody = JsonNode.Parse(await overdue.Content.ReadAsStringAsync(Ct))!;
        Assert.Contains(overdueBody["data"]!.AsArray(), u => u!["id"]!.GetValue<string>() == TestData.VerifierB.Id.ToString("D"));
        Assert.True(overdueBody["meta"]!["access_review_overdue_count"]!.GetValue<int>() >= 1);

        // Phạm vi vẫn áp ở tầng truy vấn khi có bộ lọc: lãnh đạo chi nhánh A lọc chi nhánh B không thấy ai.
        using var leader = await app.SendAsync(HttpMethod.Get, $"/api/v1/admin/users?registry_branch_id={TestData.BranchB}",
            IdentityAppFixture.OfficerToken(TestData.LeaderA.ExternalId));
        var leaderBody = JsonNode.Parse(await leader.Content.ReadAsStringAsync(Ct))!;
        Assert.Empty(leaderBody["data"]!.AsArray());
        Assert.Equal(0, leaderBody["meta"]!["status_counts"]!["active"]!.GetValue<int>());

        foreach (var bad in new[] { "q=a", "account_status=dang_lam", "access_review_overdue=co", "registry_branch_id=abc" })
        {
            using var invalid = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/users?" + bad, AdminToken);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        // Danh sách có thư điện tử, điện thoại của cán bộ: mỗi lần đọc ghi kiểm toán user.list, không ghi chuỗi tìm kiếm.
        var audit = await app.WaitForEventAsync("audit.entry_recorded", e => e["payload"]?["action_code"]?.GetValue<string>() == "user.list"
            && e["payload"]?["details"]?["has_query"]?.GetValue<bool>() == true);
        Assert.DoesNotContain("XAC-THUC-B", audit.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal("data_access", audit["payload"]!["category"]!.GetValue<string>());
    }

    [Fact]
    public async Task CreateAndUpdateUser_RequireKeyEmailUnitName()
    {
        using (var noKey = await app.SendAsync(HttpMethod.Post, "/api/v1/admin/users", AdminToken, NewOfficer("thieu-khoa")))
        {
            Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
            OpenApiContract.AssertError(await noKey.Content.ReadAsStringAsync(Ct), "IDEMPOTENCY_KEY_REQUIRED");
        }

        foreach (var (field, value) in new (string, JsonNode?)[] { ("email", null), ("email", "khong-hop-le"), ("unit_name", null), ("unit_name", "") })
        {
            var body = NewOfficer("thieu-" + field);
            body[field] = value;
            using var bad = await app.SendAsync(HttpMethod.Post, "/api/v1/admin/users", AdminToken, body, Key());
            var text = await bad.Content.ReadAsStringAsync(Ct);
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            Assert.Contains($"\"{field}\"", text, StringComparison.Ordinal);
        }

        var version = (int)(await app.ScalarAsync("SELECT version FROM identity.officer WHERE id = @id", ("id", TestData.LeaderA2.Id)))!;
        foreach (var (field, value) in new (string, JsonNode?)[] { ("email", null), ("unit_name", null), ("unit_name", " ") })
        {
            var patch = new JsonObject { [field] = value, ["reason"] = "Thử xoá trường bắt buộc (giả lập)" };
            using var bad = await app.SendAsync(HttpMethod.Patch, $"/api/v1/admin/users/{TestData.LeaderA2.Id}", AdminToken, patch,
                r => r.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\""));
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        }
    }

    [Fact]
    public async Task LockUnlock_RequireIfMatch_AndReturnStatusResult()
    {
        using var created = await app.SendAsync(HttpMethod.Post, "/api/v1/admin/users", AdminToken, NewOfficer("khoa-if-match"), Key());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = JsonNode.Parse(await created.Content.ReadAsStringAsync(Ct))!["data"]!["id"]!.GetValue<string>();
        var reason = new JsonObject { ["reason"] = "Tạm khoá (giả lập)" };

        using (var missing = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{id}/lock", AdminToken, reason.DeepClone().AsObject()))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        }

        using (var stale = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{id}/lock", AdminToken, reason.DeepClone().AsObject(), IfMatch(7)))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            OpenApiContract.AssertError(await stale.Content.ReadAsStringAsync(Ct), "CONFLICT_STALE_VERSION");
        }

        using var locked = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{id}/lock", AdminToken, reason.DeepClone().AsObject(), IfMatch(1));
        var text = await locked.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, locked.StatusCode);
        OpenApiContract.AssertResponse("/admin/users/{id}/lock", "post", 200, text);
        var data = JsonNode.Parse(text)!["data"]!;
        Assert.Equal(id, data["officer_id"]!.GetValue<string>());
        Assert.Equal("locked", data["account_status"]!.GetValue<string>());
        Assert.Equal(2, data["version"]!.GetValue<int>());
        Assert.Equal("\"2\"", locked.Headers.ETag?.ToString());

        using var unlocked = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{id}/unlock", AdminToken,
            new JsonObject { ["reason"] = "Mở lại (giả lập)" }, IfMatch(2));
        var unlockedText = await unlocked.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, unlocked.StatusCode);
        OpenApiContract.AssertResponse("/admin/users/{id}/unlock", "post", 200, unlockedText);
        Assert.Equal(0, JsonNode.Parse(unlockedText)!["data"]!["sessions_revoked"]!.GetValue<int>());
    }

    [Fact]
    public async Task CatalogsCarryNewFields()
    {
        using var roles = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/roles", AdminToken);
        var data = JsonNode.Parse(await roles.Content.ReadAsStringAsync(Ct))!["data"]!.AsArray();
        var admin = Assert.Single(data, r => r!["code"]!.GetValue<string>() == "system_admin")!;
        Assert.True(admin["active_officer_count"]!.GetValue<int>() >= 1);
        Assert.False(admin["can_view_case_content"]!.GetValue<bool>());
        Assert.NotNull(admin["is_system"]);

        await app.ScalarAsync("UPDATE identity.registry_branch SET address = 'Địa chỉ giả lập B' WHERE id = @id", ("id", TestData.BranchB));
        using var branches = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/registry-branches", AdminToken);
        var branchText = await branches.Content.ReadAsStringAsync(Ct);
        OpenApiContract.AssertResponse("/admin/registry-branches", "get", 200, branchText);
        var b = Assert.Single(JsonNode.Parse(branchText)!["data"]!.AsArray(), x => x!["id"]!.GetValue<string>() == TestData.BranchB.ToString("D"))!;
        Assert.Equal("Địa chỉ giả lập B", b["address"]!.GetValue<string>());
    }

    [Fact]
    public async Task CitizenSessions_OwnSessionsOnly_MaskedIp_AndKeycloakDown()
    {
        var subject = "vneid-" + Guid.NewGuid().ToString("N");
        var (login, _) = await CitizenApiTests.LoginAsync(app, subject, "092088800777", "level_2");
        login.Dispose();
        var keycloakUser = "kc-" + subject;
        var now = DateTimeOffset.UtcNow;
        app.CitizenSessions.Sessions[keycloakUser] =
        [
            new CitizenSessionInfo("sid-cong-dan-1", null, "113.161.4.•••", now.AddHours(-2), now.AddMinutes(-5)),
            new CitizenSessionInfo("sid-cong-dan-2", null, null, now.AddDays(-1), null),
        ];
        var token = CitizenToken(keycloakUser, subject, "sid-cong-dan-1");

        using var response = await app.SendAsync(HttpMethod.Get, "/api/v1/me/sessions", token);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        OpenApiContract.AssertResponse("/me/sessions", "get", 200, text);
        var data = JsonNode.Parse(text)!["data"]!.AsArray();
        Assert.Equal(2, data.Count);
        Assert.True(data[0]!["is_current"]!.GetValue<bool>());
        Assert.False(data[1]!["is_current"]!.GetValue<bool>());

        using (var anonymous = await app.SendAsync(HttpMethod.Get, "/api/v1/me/sessions", null))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        app.CitizenSessions.Unavailable[keycloakUser] = true;
        using var down = await app.SendAsync(HttpMethod.Get, "/api/v1/me/sessions", token);
        Assert.Equal(HttpStatusCode.BadGateway, down.StatusCode);
        OpenApiContract.AssertError(await down.Content.ReadAsStringAsync(Ct), "INTEGRATION_UNAVAILABLE");
    }

    private static string CitizenToken(string keycloakUser, string subject, string sid) => FakeRealms.Instance.Mint("citizens",
    [
        new Claim("sub", keycloakUser),
        new Claim("sid", sid),
        new Claim("vneid_subject_id", subject),
        new Claim("vneid_level", "level_2"),
    ]);

    private static Action<HttpRequestMessage> Key() => r => r.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));

    private static Action<HttpRequestMessage> IfMatch(int version) => r => r.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");

    private static JsonObject NewOfficer(string suffix) => new()
    {
        ["username"] = "can-bo-" + suffix + "-" + Guid.NewGuid().ToString("N")[..6],
        ["full_name"] = "Cán bộ giả lập " + suffix,
        ["email"] = suffix + Guid.NewGuid().ToString("N")[..6] + "@vpdk.test",
        ["unit_name"] = "Đơn vị giả lập",
        ["registry_branch_id"] = TestData.BranchA.ToString("D"),
        ["roles"] = new JsonArray("verification_officer"),
        ["data_scopes"] = new JsonArray(new JsonObject { ["scope_kind"] = "admin_unit", ["admin_unit_code"] = TestData.WardA1 }),
        ["reason"] = "Tiếp nhận cán bộ mới (giả lập)",
    };
}
