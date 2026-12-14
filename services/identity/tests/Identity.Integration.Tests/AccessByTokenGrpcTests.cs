using System.Net;
using System.Text.Json.Nodes;
using Gddd.Identity.V1;
using Grpc.Core;

namespace Identity.Integration.Tests;

/// <summary>
/// Ba RPC thêm ở T2.C2 (contracts/proto/gddd/identity/v1/access_service.proto): tra cán bộ theo claim sub kèm trạng
/// thái phiên theo sid, tra công dân theo claim vneid_subject_id, kênh và địa chỉ nhận thông báo của công dân.
/// </summary>
[Collection(IdentityAppGroup.Name)]
public sealed class AccessByTokenGrpcTests(IdentityAppFixture app)
{
    private AccessService.AccessServiceClient Client => new(app.Channel);

    [Fact]
    public async Task GetOfficerAccessContextByExternalId_ReturnsContextAndSessionState()
    {
        var ct = TestContext.Current.CancellationToken;
        var sid = "sid-" + Guid.NewGuid().ToString("N");
        using (var open = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", IdentityAppFixture.OfficerToken(TestData.VerifierA.ExternalId, sid)))
        {
            Assert.Equal(HttpStatusCode.OK, open.StatusCode);
        }

        var withSid = await Client.GetOfficerAccessContextByExternalIdAsync(
            new GetOfficerAccessContextByExternalIdRequest { ExternalId = TestData.VerifierA.ExternalId, Sid = sid }, cancellationToken: ct);
        Assert.Equal(TestData.VerifierA.Id.ToString("D"), withSid.AccessContext.OfficerId);
        Assert.Equal(AccountStatus.Active, withSid.AccessContext.AccountStatus);
        Assert.Contains("case.read", withSid.AccessContext.PermissionCodes);
        Assert.Equal([TestData.WardA1], withSid.AccessContext.EffectiveAdminUnitCodes);
        Assert.True(withSid.HasSessionActive);
        Assert.True(withSid.SessionActive);

        // Không gửi sid thì không kiểm phiên.
        var noSid = await Client.GetOfficerAccessContextByExternalIdAsync(
            new GetOfficerAccessContextByExternalIdRequest { ExternalId = TestData.VerifierA.ExternalId }, cancellationToken: ct);
        Assert.False(noSid.HasSessionActive);

        // sid không có dòng, hoặc là phiên của cán bộ khác: false.
        var unknown = await Client.GetOfficerAccessContextByExternalIdAsync(
            new GetOfficerAccessContextByExternalIdRequest { ExternalId = TestData.VerifierA.ExternalId, Sid = "sid-khong-co" }, cancellationToken: ct);
        Assert.True(unknown.HasSessionActive);
        Assert.False(unknown.SessionActive);
        var otherOfficer = await Client.GetOfficerAccessContextByExternalIdAsync(
            new GetOfficerAccessContextByExternalIdRequest { ExternalId = TestData.VerifierB.ExternalId, Sid = sid }, cancellationToken: ct);
        Assert.False(otherOfficer.SessionActive);

        // Thu hồi phiên: lần hỏi sau trả false ngay (QT-SS7).
        var leader = IdentityAppFixture.OfficerToken(TestData.LeaderA.ExternalId);
        using (var revoke = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{TestData.VerifierA.Id}/sessions/{sid}/revoke", leader,
            new JsonObject { ["reason"] = "Kiểm thử thu hồi phiên (giả lập)" }))
        {
            Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        }

        var afterRevoke = await Client.GetOfficerAccessContextByExternalIdAsync(
            new GetOfficerAccessContextByExternalIdRequest { ExternalId = TestData.VerifierA.ExternalId, Sid = sid }, cancellationToken: ct);
        Assert.False(afterRevoke.SessionActive);
    }

    [Fact]
    public async Task GetOfficerAccessContextByExternalId_InvalidOrUnknown_MapsToGrpcStatus()
    {
        var ct = TestContext.Current.CancellationToken;
        var missing = await Assert.ThrowsAsync<RpcException>(async () => await Client.GetOfficerAccessContextByExternalIdAsync(
            new GetOfficerAccessContextByExternalIdRequest { ExternalId = "kc-khong-ton-tai" }, cancellationToken: ct));
        Assert.Equal(StatusCode.NotFound, missing.StatusCode);

        var empty = await Assert.ThrowsAsync<RpcException>(async () => await Client.GetOfficerAccessContextByExternalIdAsync(
            new GetOfficerAccessContextByExternalIdRequest { ExternalId = " " }, cancellationToken: ct));
        Assert.Equal(StatusCode.InvalidArgument, empty.StatusCode);
    }

    [Fact]
    public async Task ResolveCitizenBySubject_FindsCitizenCreatedByVneidLogin()
    {
        var ct = TestContext.Current.CancellationToken;
        var subject = "vneid-" + Guid.NewGuid().ToString("N");
        var (login, _) = await CitizenApiTests.LoginAsync(app, subject, "092088800001", "level_2");
        using (login)
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        var expectedId = (Guid)(await app.ScalarAsync("SELECT id FROM identity.citizen WHERE vneid_subject_id = @s", ("s", subject)))!;
        var resolved = await Client.ResolveCitizenBySubjectAsync(new ResolveCitizenBySubjectRequest { VneidSubjectId = subject }, cancellationToken: ct);
        Assert.Equal(expectedId.ToString("D"), resolved.CitizenId);
        Assert.Equal(AccountStatus.Active, resolved.AccountStatus);
        Assert.False(resolved.HasRepresentedOrganizationId);
        // T3.C3 (proto trường 5, 6): họ tên và số định danh đã che từ dữ liệu VNeID đã lưu; không có số rõ.
        Assert.True(resolved.HasFullName);
        Assert.Equal("Nguyễn Văn Giả Lập", resolved.FullName);
        Assert.True(resolved.HasNationalIdMasked);
        var storedMasked = (string)(await app.ScalarAsync("SELECT national_id_masked FROM identity.citizen WHERE vneid_subject_id = @s", ("s", subject)))!;
        Assert.Equal(storedMasked, resolved.NationalIdMasked);
        Assert.DoesNotContain("092088800001", resolved.NationalIdMasked, StringComparison.Ordinal);
        Assert.Equal(Identity.Domain.Masking.NationalId("092088800001"), resolved.NationalIdMasked);

        var unknown = await Assert.ThrowsAsync<RpcException>(async () =>
            await Client.ResolveCitizenBySubjectAsync(new ResolveCitizenBySubjectRequest { VneidSubjectId = "vneid-khong-co" }, cancellationToken: ct));
        Assert.Equal(StatusCode.NotFound, unknown.StatusCode);
        var empty = await Assert.ThrowsAsync<RpcException>(async () =>
            await Client.ResolveCitizenBySubjectAsync(new ResolveCitizenBySubjectRequest(), cancellationToken: ct));
        Assert.Equal(StatusCode.InvalidArgument, empty.StatusCode);
    }

    [Fact]
    public async Task GetCitizenContactPreferences_ReturnsDecryptedContactAndChannels()
    {
        var ct = TestContext.Current.CancellationToken;
        var subject = "vneid-" + Guid.NewGuid().ToString("N");
        var (login, token) = await CitizenApiTests.LoginAsync(app, subject, "092088800002", "level_2");
        using (login)
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        var contact = new JsonObject
        {
            ["phone"] = "0939000111",
            ["email"] = "Lien.He@Example.test",
            ["notification_channels"] = new JsonArray("sms", "in_app"),
            ["notification_topics"] = new JsonArray("case_state"),
        };
        using (var patched = await app.SendAsync(HttpMethod.Patch, "/api/v1/me/contact", token, contact))
        {
            var text = await patched.Content.ReadAsStringAsync(ct);
            Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
            OpenApiContract.AssertResponse("/me/contact", "patch", 200, text);
        }

        var citizenId = (Guid)(await app.ScalarAsync("SELECT id FROM identity.citizen WHERE vneid_subject_id = @s", ("s", subject)))!;
        var prefs = await Client.GetCitizenContactPreferencesAsync(new GetCitizenContactPreferencesRequest { CitizenId = citizenId.ToString("D") }, cancellationToken: ct);
        Assert.Equal(citizenId.ToString("D"), prefs.CitizenId);
        Assert.Equal(AccountStatus.Active, prefs.AccountStatus);
        Assert.Equal("0939000111", prefs.Phone);
        Assert.Equal("lien.he@example.test", prefs.Email);
        Assert.Equal(["sms", "in_app"], prefs.NotificationChannels);
        Assert.Contains("supplement", prefs.NotificationTopics);

        var badId = await Assert.ThrowsAsync<RpcException>(async () => await Client.GetCitizenContactPreferencesAsync(
            new GetCitizenContactPreferencesRequest { CitizenId = "khong-phai-uuid" }, cancellationToken: ct));
        Assert.Equal(StatusCode.InvalidArgument, badId.StatusCode);
        var missing = await Assert.ThrowsAsync<RpcException>(async () => await Client.GetCitizenContactPreferencesAsync(
            new GetCitizenContactPreferencesRequest { CitizenId = Guid.NewGuid().ToString("D") }, cancellationToken: ct));
        Assert.Equal(StatusCode.NotFound, missing.StatusCode);
    }
}
