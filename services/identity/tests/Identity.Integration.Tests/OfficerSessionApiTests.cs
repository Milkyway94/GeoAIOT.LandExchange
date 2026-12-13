using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Nodes;
using Gddd.Testing;
using Json.Schema;

namespace Identity.Integration.Tests;

/// <summary>Xác thực cán bộ, phiên, nhật ký đăng nhập, phạm vi dữ liệu ở tầng truy vấn (docs/04 mục 2.3, 2.9; docs/06).</summary>
[Collection(IdentityAppGroup.Name)]
public sealed class OfficerSessionApiTests(IdentityAppFixture app)
{
    [Fact]
    public async Task Catalog_Has90PermissionsAndSystemAdminHasNoCaseContentPermission()
    {
        Assert.Equal(90L, await app.ScalarAsync("SELECT count(*) FROM identity.permission"));
        Assert.Equal(190L, await app.ScalarAsync("SELECT count(*) FROM identity.role_permission"));
        Assert.Equal(0L, await app.ScalarAsync("""
            SELECT count(*) FROM identity.role_permission
            WHERE role_code = 'system_admin'
              AND (permission_code LIKE 'case.%' OR permission_code IN ('parcel.read', 'escrow.read', 'complaint.handle'))
            """));
    }

    [Fact]
    public async Task HealthAndReadiness_AreServed()
    {
        using var health = await app.Client.GetAsync(new Uri("/healthz", UriKind.Relative), TestContext.Current.CancellationToken);
        using var ready = await app.Client.GetAsync(new Uri("/readyz", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    [Fact]
    public async Task AdminMe_OpensSessionOnceAndWritesLoginAudit()
    {
        var sid = "sid-" + Guid.NewGuid().ToString("N");
        var token = IdentityAppFixture.OfficerToken(TestData.VerifierA.ExternalId, sid);
        using var first = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", token);
        var body = await first.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        OpenApiContract.AssertResponse("/admin/me", "get", 200, body);
        var data = JsonNode.Parse(body)!["data"]!;
        Assert.Equal(TestData.VerifierA.Id.ToString("D"), data["id"]!.GetValue<string>());
        Assert.True(data["can_view_case_content"]!.GetValue<bool>());
        Assert.Equal("admin_unit", data["scope_kind"]!.GetValue<string>());
        Assert.Equal(5, data["assigned_case_types"]!.AsArray().Count);

        using var second = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", token);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(1L, await app.ScalarAsync("SELECT count(*) FROM identity.officer_session WHERE sid = @sid", ("sid", sid)));
        Assert.Equal("10.80.12.•••", await app.ScalarAsync("SELECT client_ip_masked FROM identity.officer_session WHERE sid = @sid", ("sid", sid)));

        var login = await app.WaitForEventAsync("audit.entry_recorded", e =>
            e["payload"]?["action_code"]?.GetValue<string>() == "login.succeeded" && e["payload"]?["session_id"]?.GetValue<string>() == sid);
        var result = EventSchemas.Evaluate("schemas/audit.entry_recorded.v1.schema.json", Encoding.UTF8.GetBytes(login.ToJsonString()));
        Assert.True(result.IsValid, EventSchemas.Describe(result));
        Assert.Equal("auth", login["payload"]!["category"]!.GetValue<string>());
        Assert.Single(app.Events.Envelopes("audit.entry_recorded"), e => e["payload"]?["session_id"]?.GetValue<string>() == sid);
    }

    [Fact]
    public async Task SystemAdmin_CannotViewCaseContent()
    {
        using var response = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", IdentityAppFixture.OfficerToken(TestData.Admin.ExternalId));
        var data = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!["data"]!;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(data["can_view_case_content"]!.GetValue<bool>());
        Assert.DoesNotContain(data["permissions"]!.AsArray(), p => p!.GetValue<string>().StartsWith("case.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MissingForeignOrUnknownToken_IsRejected()
    {
        using var none = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", null);
        Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
        OpenApiContract.AssertError(await none.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "AUTH_REQUIRED");

        var foreign = FakeRealms.MintForeign("officers", [new Claim("sub", TestData.VerifierA.ExternalId), new Claim("sid", "sid-gia")]);
        using var bad = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", foreign);
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
        OpenApiContract.AssertError(await bad.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "AUTH_TOKEN_INVALID");

        // Token realm công dân không dùng được ở cổng quản trị.
        var citizen = FakeRealms.Instance.Mint("citizens", [new Claim("sub", TestData.VerifierA.ExternalId), new Claim("sid", "sid-cd")]);
        using var wrongRealm = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", citizen);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongRealm.StatusCode);

        using var unknown = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", IdentityAppFixture.OfficerToken("kc-khong-ton-tai"));
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        OpenApiContract.AssertError(await unknown.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "AUTH_TOKEN_INVALID");
    }

    [Fact]
    public async Task OfficerWithoutUserList_GetsPermissionDenied()
    {
        using var response = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/users", IdentityAppFixture.OfficerToken(TestData.VerifierA.ExternalId));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        OpenApiContract.AssertError(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "PERMISSION_DENIED");
    }

    [Fact]
    public async Task LeaderUserList_IsFilteredByScopeInQuery()
    {
        using var response = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/users?page_size=100", IdentityAppFixture.OfficerToken(TestData.LeaderA.ExternalId));
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        OpenApiContract.AssertResponse("/admin/users", "get", 200, body);
        var ids = JsonNode.Parse(body)!["data"]!.AsArray().Select(o => o!["id"]!.GetValue<string>()).ToList();
        Assert.Contains(TestData.VerifierA.Id.ToString("D"), ids);
        Assert.DoesNotContain(TestData.VerifierB.Id.ToString("D"), ids);
        Assert.DoesNotContain(TestData.Admin.Id.ToString("D"), ids);

        using var all = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/users?page_size=100", IdentityAppFixture.OfficerToken(TestData.Admin.ExternalId));
        var allIds = JsonNode.Parse(await all.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!["data"]!.AsArray().Select(o => o!["id"]!.GetValue<string>()).ToList();
        Assert.Contains(TestData.VerifierB.Id.ToString("D"), allIds);
    }

    [Fact]
    public async Task LeaderSessionsOfOfficerOutsideScope_IsDataScopeDenied()
    {
        var leader = IdentityAppFixture.OfficerToken(TestData.LeaderA.ExternalId);
        using var outside = await app.SendAsync(HttpMethod.Get, $"/api/v1/admin/users/{TestData.VerifierB.Id}/sessions", leader);
        Assert.Equal(HttpStatusCode.Forbidden, outside.StatusCode);
        OpenApiContract.AssertError(await outside.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "DATA_SCOPE_DENIED");

        using var inside = await app.SendAsync(HttpMethod.Get, $"/api/v1/admin/users/{TestData.VerifierA.Id}/sessions", leader);
        var body = await inside.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, inside.StatusCode);
        OpenApiContract.AssertResponse("/admin/users/{id}/sessions", "get", 200, body);
        Assert.DoesNotContain("10.80.12.34", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RevokeAnySession_RequiresReason_ThenTokenIsRejectedImmediately()
    {
        var sid = "sid-" + Guid.NewGuid().ToString("N");
        var target = IdentityAppFixture.OfficerToken(TestData.VerifierA.ExternalId, sid);
        using (var open = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", target))
        {
            Assert.Equal(HttpStatusCode.OK, open.StatusCode);
        }

        var leader = IdentityAppFixture.OfficerToken(TestData.LeaderA.ExternalId);
        var path = $"/api/v1/admin/users/{TestData.VerifierA.Id}/sessions/{sid}/revoke";
        using var noReason = await app.SendAsync(HttpMethod.Post, path, leader, new JsonObject { ["reason"] = "   " });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noReason.StatusCode);
        OpenApiContract.AssertError(await noReason.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "SESSION_REVOKE_REASON_REQUIRED");

        using var revoked = await app.SendAsync(HttpMethod.Post, path, leader, new JsonObject { ["reason"] = "Cán bộ báo mất máy tính, biên bản giả lập số 1." });
        var body = await revoked.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        OpenApiContract.AssertResponse("/admin/users/{id}/sessions/{sid}/revoke", "post", 200, body);
        Assert.Equal("revoked_by_other", await app.ScalarAsync("SELECT end_reason::text FROM identity.officer_session WHERE sid = @sid", ("sid", sid)));
        Assert.Contains("delete-session:" + sid, app.KeycloakAdmin.Calls);

        using var after = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", target);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);

        var audit = await app.WaitForEventAsync("audit.entry_recorded", e => e["payload"]?["action_code"]?.GetValue<string>() == "session.revoke_any");
        Assert.Equal("permission_change", audit["payload"]!["category"]!.GetValue<string>());
    }

    [Fact]
    public async Task OwnSessions_ListAndRevoke()
    {
        var sid = "sid-" + Guid.NewGuid().ToString("N");
        var token = IdentityAppFixture.OfficerToken(TestData.VerifierB.ExternalId, sid);
        using var list = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me/sessions", token);
        var body = await list.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        OpenApiContract.AssertResponse("/admin/me/sessions", "get", 200, body);
        Assert.Contains(JsonNode.Parse(body)!["data"]!.AsArray(), s => s!["sid"]!.GetValue<string>() == sid && s["is_current"]!.GetValue<bool>());

        var other = "sid-" + Guid.NewGuid().ToString("N");
        using (await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", IdentityAppFixture.OfficerToken(TestData.VerifierB.ExternalId, other)))
        {
        }

        using var revoke = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/me/sessions/{other}/revoke", token);
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        OpenApiContract.AssertResponse("/admin/me/sessions/{sid}/revoke", "post", 200, await revoke.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal("revoked_self", await app.ScalarAsync("SELECT end_reason::text FROM identity.officer_session WHERE sid = @sid", ("sid", other)));
    }

    [Fact]
    public async Task IpAllowlist_BlocksAddressOutsideRanges()
    {
        await app.ScalarAsync("""
            INSERT INTO identity.admin_ip_allowlist (cidr_range, label, requested_by_officer_id, approved_by_officer_id)
            VALUES ('10.80.0.0/16', 'Mạng giả lập', @a, @b)
            """, ("a", TestData.Admin.Id), ("b", TestData.LeaderA.Id));
        try
        {
            var sid = "sid-" + Guid.NewGuid().ToString("N");
            using var inside = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", IdentityAppFixture.OfficerToken(TestData.VerifierB.ExternalId, sid));
            Assert.Equal(HttpStatusCode.OK, inside.StatusCode);

            using var outside = await app.SendAsync(
                HttpMethod.Get, "/api/v1/admin/me", IdentityAppFixture.OfficerToken(TestData.VerifierB.ExternalId, sid), configure: r => r.Headers.Add("X-Test-Client-Ip", "203.0.113.9"));
            Assert.Equal(HttpStatusCode.Forbidden, outside.StatusCode);
            OpenApiContract.AssertError(await outside.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "IP_NOT_ALLOWED");

            // QT-A18: phiên đang mở bị khoá ngay; phát security.session_revoked và security.alert_raised v2 (IP chỉ ở dạng băm).
            Assert.Equal("ip_out_of_range", await app.ScalarAsync("SELECT end_reason::text FROM identity.officer_session WHERE sid = @sid", ("sid", sid)));
            var revoked = await app.WaitForEventAsync("security.session_revoked", e => e["payload"]?["sid"]?.GetValue<string>() == sid);
            var revokedResult = EventSchemas.Evaluate("schemas/security.session_revoked.v1.schema.json", Encoding.UTF8.GetBytes(revoked.ToJsonString()));
            Assert.True(revokedResult.IsValid, EventSchemas.Describe(revokedResult));
            var alert = await app.WaitForEventAsync("security.alert_raised", e => e["payload"]?["alert_code"]?.GetValue<string>() == "ip_out_of_range"
                && e["payload"]?["details"]?["sid"]?.GetValue<string>() == sid);
            var alertResult = EventSchemas.Evaluate("schemas/security.alert_raised.v2.schema.json", Encoding.UTF8.GetBytes(alert.ToJsonString()));
            Assert.True(alertResult.IsValid, EventSchemas.Describe(alertResult));
            Assert.Equal(TestData.WardB1, alert["payload"]!["admin_unit_code"]!.GetValue<string>());
            Assert.DoesNotContain("203.0.113.9", alert.ToJsonString(), StringComparison.Ordinal);
        }
        finally
        {
            await app.ScalarAsync("DELETE FROM identity.admin_ip_allowlist");
        }
    }
}

/// <summary>
/// Schema sự kiện trong contracts/events (nguồn chuẩn).
/// An toàn luồng: mỗi lần kiểm nạp bộ <see cref="JsonSchema"/> và registry riêng, không dùng chung đối tượng schema
/// giữa các test chạy song song. JsonSchema.Net 7 dựng và lưu trạng thái đánh giá (ràng buộc, URI gốc) ngay trên
/// đối tượng schema ở lần đánh giá đầu và khi đăng ký vào registry; hai luồng làm việc đó cùng lúc trên cùng đối tượng
/// thì $ref sang vỏ chung có lúc không ghi nhận thuộc tính đã đánh giá, unevaluatedProperties: false báo sai
/// "All values fail against the false schema" (ghi nhận G12, báo cáo V2 lần 2; cách sửa theo T2.7f).
/// </summary>
internal static class EventSchemas
{
    private static readonly string Root = Path.Combine(RepoPaths.Contracts, "events");

    // Chỉ giữ danh sách đường dẫn tệp (bất biến); đối tượng schema dựng mới cho từng lần kiểm.
    private static readonly Lazy<IReadOnlyList<string>> Files = new(() =>
        Directory.EnumerateFiles(Root, "*.schema.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray());

    private static Dictionary<string, JsonSchema> LoadFresh()
    {
        var result = new Dictionary<string, JsonSchema>(StringComparer.Ordinal);
        foreach (var file in Files.Value)
        {
            result[Path.GetRelativePath(Root, file).Replace('\\', '/')] = JsonSchema.FromFile(file);
        }

        return result;
    }

    public static EvaluationResults Evaluate(string relativePath, byte[] json)
    {
        var schemas = LoadFresh();
        Assert.True(schemas.ContainsKey(relativePath), "Không có schema cho " + relativePath);
        var options = new EvaluationOptions { RequireFormatValidation = true, OutputFormat = OutputFormat.List };
        foreach (var schema in schemas.Values)
        {
            options.SchemaRegistry.Register(schema);
        }

        return schemas[relativePath].Evaluate(JsonNode.Parse(json), options);
    }

    public static string Describe(EvaluationResults results) =>
        string.Join("; ", (results.Details ?? []).Where(d => d.Errors is { Count: > 0 })
            .SelectMany(d => d.Errors!.Select(e => d.InstanceLocation + ": " + e.Value)));
}
