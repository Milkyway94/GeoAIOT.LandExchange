using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Gddd.Identity.V1;

namespace Identity.Integration.Tests;

/// <summary>
/// Task T3.9: POST /admin/auth/logout theo docs/04 QT-SS10 (task T3.C0, đề xuất) và gRPC OfficerRole.role_name theo
/// QT-AA1 (task T3.C2, đề xuất).
/// </summary>
[Collection(IdentityAppGroup.Name)]
public sealed class OfficerLogoutAndRoleNameTests(IdentityAppFixture app)
{
    private const string LogoutPath = "/api/v1/admin/auth/logout";

    [Fact]
    public async Task AdminLogout_WithRefreshToken_Returns204_RevokesSession_AndAudits()
    {
        var ct = TestContext.Current.CancellationToken;
        var (sid, token) = await OpenSessionAsync(TestData.VerifierA.ExternalId);

        using (var logout = await app.SendAsync(HttpMethod.Post, LogoutPath, token, new JsonObject { ["refresh_token"] = "rt-dang-xuat-" + sid }))
        {
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
            Assert.Empty(await logout.Content.ReadAsStringAsync(ct));
        }

        Assert.Equal("logout", await app.ScalarAsync("SELECT end_reason::text FROM identity.officer_session WHERE sid = @sid", ("sid", sid)));
        Assert.Contains("logout:Officers:rt-dang-xuat-" + sid, app.KeycloakTokens.Calls);

        var revoked = await app.WaitForEventAsync("security.session_revoked", e => e["payload"]?["sid"]?.GetValue<string>() == sid);
        var schema = EventSchemas.Evaluate("schemas/security.session_revoked.v1.schema.json", Encoding.UTF8.GetBytes(revoked.ToJsonString()));
        Assert.True(schema.IsValid, EventSchemas.Describe(schema));
        Assert.True(revoked["payload"]!["revoked_by_self"]!.GetValue<bool>());
        Assert.Null(revoked["payload"]!["revoked_by"]);

        var audit = await app.WaitForEventAsync("audit.entry_recorded", e => e["payload"]?["action_code"]?.GetValue<string>() == "session.logout"
            && e["payload"]?["target_id"]?.GetValue<string>() == TestData.VerifierA.Id.ToString("D")
            && e["payload"]?["details"]?["sid"]?.GetValue<string>() == sid);
        Assert.Equal("auth", audit["payload"]!["category"]!.GetValue<string>());

        // Phiên đã thu hồi: gọi lại hay gọi đường khác đều 401 dạng OfficerUnauthorized.
        using var again = await app.SendAsync(HttpMethod.Post, LogoutPath, token);
        var text = await again.Content.ReadAsStringAsync(ct);
        Assert.Equal(HttpStatusCode.Unauthorized, again.StatusCode);
        OpenApiContract.AssertResponse("/admin/auth/logout", "post", 401, text);
        using var me = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", token);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task AdminLogout_WithoutBody_EndsKeycloakSessionBySid()
    {
        var (sid, token) = await OpenSessionAsync(TestData.LeaderA.ExternalId);

        using var logout = await app.SendAsync(HttpMethod.Post, LogoutPath, token);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal("logout", await app.ScalarAsync("SELECT end_reason::text FROM identity.officer_session WHERE sid = @sid", ("sid", sid)));
        Assert.Contains("delete-session:" + sid, app.KeycloakAdmin.Calls);
        Assert.DoesNotContain(app.KeycloakTokens.Calls, c => c.EndsWith(":" + sid, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AdminLogout_OnlyEndsCallersSession_OtherSessionsStayOpen()
    {
        var (other, _) = await OpenSessionAsync(TestData.VerifierB.ExternalId);
        var (sid, token) = await OpenSessionAsync(TestData.VerifierB.ExternalId);

        using var logout = await app.SendAsync(HttpMethod.Post, LogoutPath, token);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal("logout", await app.ScalarAsync("SELECT end_reason::text FROM identity.officer_session WHERE sid = @sid", ("sid", sid)));
        Assert.True((bool)(await app.ScalarAsync("SELECT ended_at IS NULL FROM identity.officer_session WHERE sid = @sid", ("sid", other)))!);
    }

    [Fact]
    public async Task AdminLogout_UnknownBodyField_Returns400_AndKeepsSession()
    {
        var (sid, token) = await OpenSessionAsync(TestData.LeaderA2.ExternalId);

        using var bad = await app.SendAsync(HttpMethod.Post, LogoutPath, token, new JsonObject { ["sid"] = sid });

        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        OpenApiContract.AssertError(await bad.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "VALIDATION_FAILED");
        Assert.True((bool)(await app.ScalarAsync("SELECT ended_at IS NULL FROM identity.officer_session WHERE sid = @sid", ("sid", sid)))!);
    }

    [Fact]
    public async Task AdminLogout_WithoutToken_Returns401()
    {
        using var anonymous = await app.SendAsync(HttpMethod.Post, LogoutPath, null);
        var text = await anonymous.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        OpenApiContract.AssertResponse("/admin/auth/logout", "post", 401, text);
        OpenApiContract.AssertError(text, "AUTH_REQUIRED");
    }

    [Fact]
    public async Task AccessContext_CarriesRoleNameFromRoleCatalog()
    {
        var grpc = new AccessService.AccessServiceClient(app.Channel);
        foreach (var seed in new[] { TestData.VerifierA, TestData.LeaderA, TestData.Admin })
        {
            var context = await grpc.GetOfficerAccessContextAsync(new GetOfficerAccessContextRequest { OfficerId = seed.Id.ToString("D") },
                cancellationToken: TestContext.Current.CancellationToken);
            var role = Assert.Single(context.Roles);
            var expected = (string)(await app.ScalarAsync("SELECT name FROM identity.role WHERE code = @code", ("code", role.RoleCode)))!;
            Assert.False(string.IsNullOrWhiteSpace(expected));
            Assert.Equal(expected, role.RoleName);
        }
    }

    [Fact]
    public async Task AccessContext_RoleNameIsVietnameseDisplayName()
    {
        var grpc = new AccessService.AccessServiceClient(app.Channel);
        var context = await grpc.GetOfficerAccessContextAsync(new GetOfficerAccessContextRequest { OfficerId = TestData.VerifierA.Id.ToString("D") },
            cancellationToken: TestContext.Current.CancellationToken);

        // identity.role.name của verification_officer (db/identity/migrations/V001__init.sql).
        Assert.Equal("Cán bộ xác thực", Assert.Single(context.Roles).RoleName);
    }

    private async Task<(string Sid, string Token)> OpenSessionAsync(string externalId)
    {
        var sid = "sid-" + Guid.NewGuid().ToString("N");
        var token = IdentityAppFixture.OfficerToken(externalId, sid);
        using var me = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", token);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        return (sid, token);
    }
}
