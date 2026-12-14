using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Nodes;

namespace Identity.Integration.Tests;

/// <summary>
/// security.session_revoked v1 qua outbox (docs/04 mục 2.3, 4.2), kiểm aud của token, thân yêu cầu theo
/// contracts/openapi mới (T2.C2), vai trò gán rồi bỏ cùng ngày (identity V003), bản phát lại không có mật khẩu tạm.
/// </summary>
[Collection(IdentityAppGroup.Name)]
public sealed class SessionRevokedAndBodyContractTests(IdentityAppFixture app)
{
    private static string AdminToken => IdentityAppFixture.OfficerToken(TestData.Admin.ExternalId);

    [Fact]
    public async Task RevokeAny_PublishesSessionRevokedMatchingSchema()
    {
        var sid = await OpenSessionAsync(TestData.VerifierB.ExternalId);
        var reason = "Thiết bị nghi bị chiếm quyền (giả lập)";
        using (var revoke = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{TestData.VerifierB.Id}/sessions/{sid}/revoke", AdminToken,
            new JsonObject { ["reason"] = reason }))
        {
            Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        }

        var e = await AssertSessionRevokedAsync(sid);
        Assert.Equal(TestData.VerifierB.Id.ToString("D"), e["payload"]!["officer_id"]!.GetValue<string>());
        Assert.False(e["payload"]!["revoked_by_self"]!.GetValue<bool>());
        Assert.Equal(reason, e["payload"]!["reason"]!.GetValue<string>());
        Assert.Equal(TestData.Admin.Id.ToString("D"), e["payload"]!["revoked_by"]!.GetValue<string>());
        Assert.Equal(sid, e["aggregate_id"]!.GetValue<string>());
        // revoked_until không sớm hơn hết hạn phiên (token cuối cùng của phiên).
        var expires = (DateTime)(await app.ScalarAsync("SELECT expires_at FROM identity.officer_session WHERE sid = @sid", ("sid", sid)))!;
        Assert.True(DateTimeOffset.Parse(e["payload"]!["revoked_until"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture) >= new DateTimeOffset(expires, TimeSpan.Zero));
    }

    [Fact]
    public async Task LockAndRoleChange_PublishSessionRevokedForEveryOpenSession()
    {
        var (id, externalId) = await CreateOfficerAsync("thu-hoi");
        var first = await OpenSessionAsync(externalId);
        var second = await OpenSessionAsync(externalId);

        var version = (int)(await app.ScalarAsync("SELECT version FROM identity.officer WHERE id = @id", ("id", id)))!;
        using (var patched = await app.SendAsync(HttpMethod.Patch, $"/api/v1/admin/users/{id}", AdminToken,
            new JsonObject { ["roles"] = new JsonArray("receiving_officer"), ["reason"] = "Đổi nhiệm vụ (giả lập)" },
            r => r.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"")))
        {
            Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        }

        foreach (var sid in new[] { first, second })
        {
            var e = await AssertSessionRevokedAsync(sid);
            Assert.Equal("Đổi nhiệm vụ (giả lập)", e["payload"]!["reason"]!.GetValue<string>());
        }

        var third = await OpenSessionAsync(externalId);
        var lockVersion = (int)(await app.ScalarAsync("SELECT version FROM identity.officer WHERE id = @id", ("id", id)))!;
        using (var locked = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{id}/lock", AdminToken, new JsonObject { ["reason"] = "Tạm khoá (giả lập)" },
            r => r.Headers.TryAddWithoutValidation("If-Match", $"\"{lockVersion}\"")))
        {
            Assert.Equal(HttpStatusCode.OK, locked.StatusCode);
        }

        var lockedEvent = await AssertSessionRevokedAsync(third);
        Assert.False(lockedEvent["payload"]!["revoked_by_self"]!.GetValue<bool>());
        Assert.Equal("Tạm khoá (giả lập)", lockedEvent["payload"]!["reason"]!.GetValue<string>());
        // revoked_by (task T2.C3): officer.id của người khoá.
        Assert.Equal(TestData.Admin.Id.ToString("D"), lockedEvent["payload"]!["revoked_by"]!.GetValue<string>());
    }

    [Fact]
    public async Task OfficerLogout_EndsCurrentSession_AndPublishesSelfRevocation()
    {
        var sid = "sid-" + Guid.NewGuid().ToString("N");
        var token = IdentityAppFixture.OfficerToken(TestData.LeaderA2.ExternalId, sid);
        using (var me = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", token))
        {
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        }

        using (var bad = await app.SendAsync(HttpMethod.Post, "/api/v1/auth/logout", token, new JsonObject { ["sid"] = sid }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            OpenApiContract.AssertError(await bad.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "VALIDATION_FAILED");
        }

        using var logout = await app.SendAsync(HttpMethod.Post, "/api/v1/auth/logout", token, new JsonObject { ["refresh_token"] = "rt-can-bo-gia-lap" });
        var text = await logout.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, logout.StatusCode);
        OpenApiContract.AssertResponse("/auth/logout", "post", 201, text);
        Assert.Equal("logout", await app.ScalarAsync("SELECT end_reason::text FROM identity.officer_session WHERE sid = @sid", ("sid", sid)));
        Assert.Contains("logout:Officers:rt-can-bo-gia-lap", app.KeycloakTokens.Calls);

        var e = await AssertSessionRevokedAsync(sid);
        Assert.True(e["payload"]!["revoked_by_self"]!.GetValue<bool>());
        Assert.Null(e["payload"]!["reason"]);
        Assert.Null(e["payload"]!["revoked_by"]);

        using var after = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", token);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    [Fact]
    public async Task CitizenLogout_WithEmptyBody_IsAccepted()
    {
        var (login, token) = await CitizenApiTests.LoginAsync(app, "vneid-" + Guid.NewGuid().ToString("N"), "092088800003", "level_2");
        using (login)
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        using var logout = await app.SendAsync(HttpMethod.Post, "/api/v1/auth/logout", token);
        Assert.Equal(HttpStatusCode.Created, logout.StatusCode);
        await app.WaitForEventAsync("audit.entry_recorded", e => e["payload"]?["action_code"]?.GetValue<string>() == "session.logout"
            && e["payload"]?["target_type"]?.GetValue<string>() == "citizen");
    }

    [Fact]
    public async Task Tokens_WithWrongAudience_AreRejected()
    {
        var officer = FakeRealms.Instance.Mint("officers",
            [new Claim("sub", TestData.VerifierA.ExternalId), new Claim("sid", "sid-" + Guid.NewGuid().ToString("N"))], audience: FakeRealms.CitizenAudience);
        using var admin = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", officer);
        Assert.Equal(HttpStatusCode.Unauthorized, admin.StatusCode);
        OpenApiContract.AssertError(await admin.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "AUTH_TOKEN_INVALID");

        var otherClient = FakeRealms.Instance.Mint("citizens", [new Claim("vneid_subject_id", "vneid-aud")], audience: "account");
        using var me = await app.SendAsync(HttpMethod.Get, "/api/v1/me", otherClient);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task RequestBodies_FollowOpenApiSchemas()
    {
        var ct = TestContext.Current.CancellationToken;
        using (var lockExtra = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{TestData.LeaderA2.Id}/lock", AdminToken,
            new JsonObject { ["reason"] = "Thử (giả lập)", ["note"] = "không có trong ReasonRequest" }, r => r.Headers.TryAddWithoutValidation("If-Match", "\"1\"")))
        {
            var text = await lockExtra.Content.ReadAsStringAsync(ct);
            Assert.Equal(HttpStatusCode.BadRequest, lockExtra.StatusCode);
            Assert.Contains("unknown_field", text, StringComparison.Ordinal);
        }

        var noRoles = NewOfficer("thieu-vai-tro");
        noRoles.Remove("roles");
        using (var create = await app.SendAsync(HttpMethod.Post, "/api/v1/admin/users", AdminToken, noRoles, r => r.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"))))
        {
            var text = await create.Content.ReadAsStringAsync(ct);
            Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
            Assert.Contains("\"roles\"", text, StringComparison.Ordinal);
        }

        using (var patchOnlyReason = await app.SendAsync(HttpMethod.Patch, $"/api/v1/admin/users/{TestData.LeaderA2.Id}", AdminToken,
            new JsonObject { ["reason"] = "Không đổi gì" }, r => r.Headers.TryAddWithoutValidation("If-Match", "\"1\"")))
        {
            Assert.Equal(HttpStatusCode.BadRequest, patchOnlyReason.StatusCode);
        }

        var (login, citizen) = await CitizenApiTests.LoginAsync(app, "vneid-" + Guid.NewGuid().ToString("N"), "092088800005", "level_2");
        login.Dispose();
        using (var empty = await app.SendAsync(HttpMethod.Patch, "/api/v1/me/contact", citizen, new JsonObject()))
        {
            Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        }

        using (var noChannel = await app.SendAsync(HttpMethod.Patch, "/api/v1/me/contact", citizen, new JsonObject { ["notification_channels"] = new JsonArray() }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, noChannel.StatusCode);
        }

        using (var consentExtra = await app.SendAsync(HttpMethod.Post, "/api/v1/me/consents", citizen,
            new JsonObject { ["purpose"] = "analytics", ["policy_version"] = "2026.1", ["granted"] = true }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, consentExtra.StatusCode);
        }

        using var consent = await app.SendAsync(HttpMethod.Post, "/api/v1/me/consents", citizen,
            new JsonObject { ["purpose"] = "analytics", ["policy_version"] = "2026.1" });
        Assert.Equal(HttpStatusCode.Created, consent.StatusCode);
        OpenApiContract.AssertResponse("/me/consents", "post", 201, await consent.Content.ReadAsStringAsync(ct));
    }

    [Fact]
    public async Task RoleAssignedAndRemovedSameDay_KeepsValidFrom()
    {
        var (id, _) = await CreateOfficerAsync("cung-ngay");
        var version = (int)(await app.ScalarAsync("SELECT version FROM identity.officer WHERE id = @id", ("id", id)))!;
        using (var patched = await app.SendAsync(HttpMethod.Patch, $"/api/v1/admin/users/{id}", AdminToken,
            new JsonObject { ["roles"] = new JsonArray("receiving_officer"), ["reason"] = "Gán nhầm vai trò (giả lập)" },
            r => r.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"")))
        {
            Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        }

        // identity V003: valid_to = valid_from = hôm nay theo giờ Việt Nam, không lùi valid_from.
        Assert.True((bool)(await app.ScalarAsync("""
            SELECT valid_from = (now() AT TIME ZONE 'Asia/Ho_Chi_Minh')::date AND valid_to = valid_from FROM identity.officer_role
            WHERE officer_id = @id AND role_code = 'verification_officer'
            """, ("id", id)))!);
        var grpc = new Gddd.Identity.V1.AccessService.AccessServiceClient(app.Channel);
        var context = await grpc.GetOfficerAccessContextAsync(new Gddd.Identity.V1.GetOfficerAccessContextRequest { OfficerId = id.ToString("D") },
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(["receiving_officer"], context.Roles.Select(r => r.RoleCode));
    }

    [Fact]
    public async Task CreateReplay_HasNoOneTimePassword_AndAuditHasSourceService()
    {
        var ct = TestContext.Current.CancellationToken;
        var body = NewOfficer("phat-lai");
        var key = Guid.NewGuid().ToString("D");
        using var first = await app.SendAsync(HttpMethod.Post, "/api/v1/admin/users", AdminToken, body.DeepClone().AsObject(), r => r.Headers.Add("Idempotency-Key", key));
        var firstText = await first.Content.ReadAsStringAsync(ct);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var password = JsonNode.Parse(firstText)!["data"]!["one_time_password"]!.GetValue<string>();

        using var replay = await app.SendAsync(HttpMethod.Post, "/api/v1/admin/users", AdminToken, body.DeepClone().AsObject(), r => r.Headers.Add("Idempotency-Key", key));
        var replayText = await replay.Content.ReadAsStringAsync(ct);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.True(replay.Headers.Contains("Idempotent-Replay"));
        OpenApiContract.AssertResponse("/admin/users", "post", 201, replayText);
        Assert.True(JsonNode.Parse(firstText)!["data"]!["one_time_password_redelivered"]!.GetValue<bool>());
        var data = JsonNode.Parse(replayText)!["data"]!;
        Assert.Null(data["one_time_password"]);
        Assert.False(data["one_time_password_redelivered"]!.GetValue<bool>());
        Assert.DoesNotContain(password, replayText, StringComparison.Ordinal);
        Assert.Single(app.KeycloakAdmin.Calls, c => c == "create:" + body["username"]!.GetValue<string>());

        var audit = await app.WaitForEventAsync("audit.entry_recorded", e => e["payload"]?["action_code"]?.GetValue<string>() == "user.create"
            && e["payload"]?["target_id"]?.GetValue<string>() == data["id"]!.GetValue<string>());
        Assert.Equal("identity-service", audit["payload"]!["source_service"]!.GetValue<string>());
        var result = EventSchemas.Evaluate("schemas/audit.entry_recorded.v1.schema.json", Encoding.UTF8.GetBytes(audit.ToJsonString()));
        Assert.True(result.IsValid, EventSchemas.Describe(result));
    }

    [Fact]
    public async Task ResetPasswordReplay_MarksPasswordNotRedelivered()
    {
        var (id, _) = await CreateOfficerAsync("dat-lai");
        var key = Guid.NewGuid().ToString("D");
        var body = new JsonObject { ["reason"] = "Quên mật khẩu (giả lập)" };
        using (var first = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{id}/reset-password", AdminToken, body.DeepClone().AsObject(),
            r => r.Headers.Add("Idempotency-Key", key)))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }

        using var replay = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{id}/reset-password", AdminToken, body.DeepClone().AsObject(),
            r => r.Headers.Add("Idempotency-Key", key));
        var data = JsonNode.Parse(await replay.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!["data"]!;
        Assert.Null(data["one_time_password"]);
        Assert.False(data["one_time_password_redelivered"]!.GetValue<bool>());
    }

    private async Task<string> OpenSessionAsync(string externalId)
    {
        var sid = "sid-" + Guid.NewGuid().ToString("N");
        using var me = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", IdentityAppFixture.OfficerToken(externalId, sid));
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        return sid;
    }

    private async Task<JsonObject> AssertSessionRevokedAsync(string sid)
    {
        var e = await app.WaitForEventAsync("security.session_revoked", x => x["payload"]?["sid"]?.GetValue<string>() == sid);
        var result = EventSchemas.Evaluate("schemas/security.session_revoked.v1.schema.json", Encoding.UTF8.GetBytes(e.ToJsonString()));
        Assert.True(result.IsValid, EventSchemas.Describe(result));
        Assert.Single(app.Events.Envelopes("security.session_revoked"), x => x["payload"]?["sid"]?.GetValue<string>() == sid);
        return e;
    }

    private async Task<(Guid Id, string ExternalId)> CreateOfficerAsync(string suffix)
    {
        using var created = await app.SendAsync(HttpMethod.Post, "/api/v1/admin/users", AdminToken, NewOfficer(suffix), r => r.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D")));
        var text = await created.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(created.StatusCode == HttpStatusCode.Created, text);
        var id = Guid.Parse(JsonNode.Parse(text)!["data"]!["id"]!.GetValue<string>());
        var externalId = (string)(await app.ScalarAsync("SELECT external_id FROM identity.officer WHERE id = @id", ("id", id)))!;
        return (id, externalId);
    }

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
