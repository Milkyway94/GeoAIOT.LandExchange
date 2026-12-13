using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Identity.Integration.Tests;

/// <summary>Vòng đời tài khoản cán bộ: tạo, sửa vai trò, khoá, mở, đặt lại (docs/04 mục 2.3, docs/06 mục 5).</summary>
[Collection(IdentityAppGroup.Name)]
public sealed class AccountLifecycleApiTests(IdentityAppFixture app)
{
    private static string AdminToken => IdentityAppFixture.OfficerToken(TestData.Admin.ExternalId);

    [Fact]
    public async Task Create_RejectsSystemAdminWithBusinessRole()
    {
        var body = NewOfficer("xung-dot");
        body["roles"] = new JsonArray("system_admin", "unit_leader");
        using var response = await app.SendAsync(HttpMethod.Post, "/api/v1/admin/users", AdminToken, body, r => r.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D")));
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        OpenApiContract.AssertError(text, "VALIDATION_FAILED");
        Assert.Contains("system_admin_with_business_role", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lifecycle_CreateUpdateLockUnlock_WritesAuditAndRevokesSessions()
    {
        // Tạo.
        using var created = await app.SendAsync(HttpMethod.Post, "/api/v1/admin/users", AdminToken, NewOfficer("vong-doi"), r => r.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D")));
        var createdText = await created.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        OpenApiContract.AssertResponse("/admin/users", "post", 201, createdText);
        var data = JsonNode.Parse(createdText)!["data"]!;
        var id = Guid.Parse(data["id"]!.GetValue<string>());
        Assert.False(string.IsNullOrEmpty(data["one_time_password"]!.GetValue<string>()));
        var externalId = (string)(await app.ScalarAsync("SELECT external_id FROM identity.officer WHERE id = @id", ("id", id)))!;
        Assert.Equal(5L, await app.ScalarAsync("SELECT count(*) FROM identity.officer_assigned_case_type WHERE officer_id = @id", ("id", id)));
        Assert.Contains($"roles:{externalId}:verification_officer", app.KeycloakAdmin.Calls);
        var createAudit = await app.WaitForEventAsync("audit.entry_recorded", e => e["payload"]?["action_code"]?.GetValue<string>() == "user.create"
            && e["payload"]?["target_id"]?.GetValue<string>() == id.ToString("D"));
        Assert.DoesNotContain(data["one_time_password"]!.GetValue<string>(), createAudit.ToJsonString(), StringComparison.Ordinal);
        var result = EventSchemas.Evaluate("schemas/audit.entry_recorded.v1.schema.json", Encoding.UTF8.GetBytes(createAudit.ToJsonString()));
        Assert.True(result.IsValid, EventSchemas.Describe(result));

        // Cán bộ mới đăng nhập được.
        var sid = "sid-" + Guid.NewGuid().ToString("N");
        var officerToken = IdentityAppFixture.OfficerToken(externalId, sid);
        using (var me = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", officerToken))
        {
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        }

        // Sửa vai trò: thiếu If-Match, sai phiên bản, đúng phiên bản.
        var patch = new JsonObject { ["roles"] = new JsonArray("receiving_officer"), ["reason"] = "Điều chuyển nhiệm vụ giả lập" };
        using (var missing = await app.SendAsync(HttpMethod.Patch, $"/api/v1/admin/users/{id}", AdminToken, patch.DeepClone().AsObject()))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        }

        using (var stale = await app.SendAsync(HttpMethod.Patch, $"/api/v1/admin/users/{id}", AdminToken, patch.DeepClone().AsObject(), r => r.Headers.TryAddWithoutValidation("If-Match", "\"99\"")))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            OpenApiContract.AssertError(await stale.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "CONFLICT_STALE_VERSION");
        }

        using (var updated = await app.SendAsync(HttpMethod.Patch, $"/api/v1/admin/users/{id}", AdminToken, patch.DeepClone().AsObject(), r => r.Headers.TryAddWithoutValidation("If-Match", "\"1\"")))
        {
            var text = await updated.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
            OpenApiContract.AssertResponse("/admin/users/{id}", "patch", 200, text);
            Assert.Equal(["receiving_officer"], JsonNode.Parse(text)!["data"]!["roles"]!.AsArray().Select(r => r!.GetValue<string>()));
        }

        Assert.Equal("permission_changed", await app.ScalarAsync("SELECT end_reason::text FROM identity.officer_session WHERE sid = @sid", ("sid", sid)));
        using (var revoked = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", officerToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        }

        Assert.Equal(1L, await app.ScalarAsync(
            "SELECT count(*) FROM identity.officer_role WHERE officer_id = @id AND role_code = 'verification_officer' AND valid_to IS NOT NULL", ("id", id)));

        // Khoá: lý do bắt buộc; sau khi khoá token mới cũng bị từ chối.
        using (var noReason = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{id}/lock", AdminToken, new JsonObject(), IfMatch(2)))
        {
            Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        }

        using (var locked = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{id}/lock", AdminToken, new JsonObject { ["reason"] = "Nghỉ phép dài ngày (giả lập)" }, IfMatch(2)))
        {
            Assert.Equal(HttpStatusCode.OK, locked.StatusCode);
            OpenApiContract.AssertResponse("/admin/users/{id}/lock", "post", 200, await locked.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        Assert.Contains($"enabled:{externalId}:False", app.KeycloakAdmin.Calls);
        using (var blocked = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", IdentityAppFixture.OfficerToken(externalId)))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, blocked.StatusCode);
        }

        using (var unlocked = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{id}/unlock", AdminToken, new JsonObject { ["reason"] = "Đi làm lại (giả lập)" }, IfMatch(3)))
        {
            Assert.Equal(HttpStatusCode.OK, unlocked.StatusCode);
        }

        using (var again = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", IdentityAppFixture.OfficerToken(externalId)))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        await app.WaitForEventAsync("audit.entry_recorded", e => e["payload"]?["action_code"]?.GetValue<string>() == "user.lock"
            && e["payload"]?["target_id"]?.GetValue<string>() == id.ToString("D"));
    }

    [Fact]
    public async Task ResetPassword_RequiresIdempotencyKey_AndReplayHasNoPassword()
    {
        var path = $"/api/v1/admin/users/{TestData.VerifierB.Id}/reset-password";
        var body = new JsonObject { ["reason"] = "Cán bộ báo quên mật khẩu (giả lập)" };
        using (var missing = await app.SendAsync(HttpMethod.Post, path, AdminToken, body.DeepClone().AsObject()))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
            OpenApiContract.AssertError(await missing.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "IDEMPOTENCY_KEY_REQUIRED");
        }

        var key = Guid.NewGuid().ToString("D");
        using var first = await app.SendAsync(HttpMethod.Post, path, AdminToken, body.DeepClone().AsObject(), r => r.Headers.Add("Idempotency-Key", key));
        var text = await first.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        OpenApiContract.AssertResponse("/admin/users/{id}/reset-password", "post", 200, text);
        var password = JsonNode.Parse(text)!["data"]!["one_time_password"]!.GetValue<string>();
        Assert.False(string.IsNullOrEmpty(password));

        using var replay = await app.SendAsync(HttpMethod.Post, path, AdminToken, body.DeepClone().AsObject(), r => r.Headers.Add("Idempotency-Key", key));
        var replayText = await replay.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.True(replay.Headers.Contains("Idempotent-Replay"));
        Assert.DoesNotContain(password, replayText, StringComparison.Ordinal);
        Assert.Single(app.KeycloakAdmin.Calls, c => c == "reset-password:" + TestData.VerifierB.ExternalId);

        using var reused = await app.SendAsync(HttpMethod.Post, path, AdminToken, new JsonObject { ["reason"] = "Lý do khác" }, r => r.Headers.Add("Idempotency-Key", key));
        Assert.Equal(HttpStatusCode.Conflict, reused.StatusCode);
        OpenApiContract.AssertError(await reused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "IDEMPOTENCY_KEY_REUSED");
    }

    [Fact]
    public async Task SecondFactorReset_NeedsLeaderOfTargetOtherThanActor()
    {
        var path = $"/api/v1/admin/users/{TestData.VerifierA.Id}/second-factor/reset";
        using (var self = await app.SendAsync(HttpMethod.Post, path, AdminToken,
            new JsonObject { ["reason"] = "Mất điện thoại (giả lập)", ["approved_by_officer_id"] = TestData.Admin.Id.ToString("D") },
            r => r.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"))))
        {
            Assert.Equal(HttpStatusCode.BadRequest, self.StatusCode);
        }

        using (var wrongLeader = await app.SendAsync(HttpMethod.Post, path, AdminToken,
            new JsonObject { ["reason"] = "Mất điện thoại (giả lập)", ["approved_by_officer_id"] = TestData.VerifierB.Id.ToString("D") },
            r => r.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"))))
        {
            Assert.Equal(HttpStatusCode.BadRequest, wrongLeader.StatusCode);
        }

        await app.ScalarAsync("""
            INSERT INTO identity.officer_second_factor (officer_id, method, status, credential_ref, enrolled_at)
            VALUES (@id, 'totp', 'active', 'kc-credential-gia-lap', now())
            """, ("id", TestData.VerifierA.Id));
        using var ok = await app.SendAsync(HttpMethod.Post, path, AdminToken,
            new JsonObject { ["reason"] = "Mất điện thoại (giả lập)", ["approved_by_officer_id"] = TestData.LeaderA.Id.ToString("D") },
            r =>
            {
                r.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
                r.Headers.Add("X-Test-Client-Ip", "10.80.12.40");
            });
        var text = await ok.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        OpenApiContract.AssertResponse("/admin/users/{id}/second-factor/reset", "post", 200, text);
        Assert.Equal(TestData.LeaderA.Id, await app.ScalarAsync(
            "SELECT leader_confirmed_by FROM identity.officer_second_factor WHERE officer_id = @id AND status = 'revoked'", ("id", TestData.VerifierA.Id)));
        Assert.Contains("remove-2fa:" + TestData.VerifierA.ExternalId, app.KeycloakAdmin.Calls);

        var alert = await app.WaitForEventAsync("security.alert_raised", e => e["payload"]?["alert_code"]?.GetValue<string>() == "second_factor_reset");
        var result = EventSchemas.Evaluate("schemas/security.alert_raised.v2.schema.json", Encoding.UTF8.GetBytes(alert.ToJsonString()));
        Assert.True(result.IsValid, EventSchemas.Describe(result));
        Assert.Equal(2, alert["event_version"]!.GetValue<int>());
        // Cán bộ bị đặt lại chỉ có một phường, xã trong phạm vi: admin_unit_code là mã đó (task T2.C5).
        Assert.Equal(TestData.WardA1, alert["payload"]!["admin_unit_code"]!.GetValue<string>());
        // client_ip_hash = HMAC-SHA256(muối, IP) hex; IP dạng rõ không có trong sự kiện (QT-VC6, QT-E3).
        var expected = Convert.ToHexStringLower(System.Security.Cryptography.HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(TestData.IpHashKey), Encoding.UTF8.GetBytes("10.80.12.40")));
        Assert.Equal(expected, alert["payload"]!["client_ip_hash"]!.GetValue<string>());
        Assert.DoesNotContain("10.80.12.40", alert.ToJsonString(), StringComparison.Ordinal);
        // aggregate_id là bản ghi kiểm toán user.second_factor_reset đi kèm.
        var audit = await app.WaitForEventAsync("audit.entry_recorded", e => e["aggregate_id"]?.GetValue<string>() == alert["aggregate_id"]!.GetValue<string>());
        Assert.Equal("user.second_factor_reset", audit["payload"]!["action_code"]!.GetValue<string>());
    }

    [Fact]
    public async Task AssignedCaseTypes_LeaderInScopeOnly()
    {
        var body = new JsonObject { ["assigned_case_types"] = new JsonArray("transfer", "gift"), ["change_note"] = "Phân công giả lập" };
        using (var admin = await app.SendAsync(HttpMethod.Put, $"/api/v1/admin/users/{TestData.LeaderA2.Id}/assigned-case-types", AdminToken, body.DeepClone().AsObject(),
            r => r.Headers.TryAddWithoutValidation("If-Match", "\"1\"")))
        {
            Assert.Equal(HttpStatusCode.Forbidden, admin.StatusCode);
        }

        var leader = IdentityAppFixture.OfficerToken(TestData.LeaderA.ExternalId);

        // Version hiện hành của VerifierB: lớp khác (rà soát quyền) có thể đã tăng version trước, kiểm phạm vi không phụ
        // thuộc thứ tự chạy test (task T2.5f).
        var outsideVersion = (int)(await app.ScalarAsync("SELECT version FROM identity.officer WHERE id = @id", ("id", TestData.VerifierB.Id)))!;
        using (var outside = await app.SendAsync(HttpMethod.Put, $"/api/v1/admin/users/{TestData.VerifierB.Id}/assigned-case-types", leader, body.DeepClone().AsObject(),
            r => r.Headers.TryAddWithoutValidation("If-Match", $"\"{outsideVersion}\"")))
        {
            Assert.Equal(HttpStatusCode.Forbidden, outside.StatusCode);
            OpenApiContract.AssertError(await outside.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "DATA_SCOPE_DENIED");
        }

        var version = (int)(await app.ScalarAsync("SELECT version FROM identity.officer WHERE id = @id", ("id", TestData.LeaderA2.Id)))!;
        using var ok = await app.SendAsync(HttpMethod.Put, $"/api/v1/admin/users/{TestData.LeaderA2.Id}/assigned-case-types", leader, body.DeepClone().AsObject(),
            r => r.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\""));
        var text = await ok.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        OpenApiContract.AssertResponse("/admin/users/{id}/assigned-case-types", "put", 200, text);
        Assert.Equal(2L, await app.ScalarAsync("SELECT count(*) FROM identity.officer_assigned_case_type WHERE officer_id = @id", ("id", TestData.LeaderA2.Id)));
    }

    [Fact]
    public async Task Catalogs_RolesAndBranches()
    {
        using var roles = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/roles", AdminToken);
        var text = await roles.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, roles.StatusCode);
        OpenApiContract.AssertResponse("/admin/roles", "get", 200, text);
        Assert.Equal(4, JsonNode.Parse(text)!["meta"]!["total_items"]!.GetValue<int>());

        using var branches = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/registry-branches", IdentityAppFixture.OfficerToken(TestData.VerifierA.ExternalId));
        var branchText = await branches.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, branches.StatusCode);
        OpenApiContract.AssertResponse("/admin/registry-branches", "get", 200, branchText);
    }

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
