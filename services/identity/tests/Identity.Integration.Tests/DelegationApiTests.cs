using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Gddd.Identity.V1;
using Identity.Application;
using Identity.Domain;
using Grpc.Net.Client;

namespace Identity.Integration.Tests;

/// <summary>Uỷ quyền công dân: tạo kèm văn bản công chứng, cán bộ xác nhận, danh sách, thu hồi và CheckDelegation.</summary>
[Collection(IdentityAppGroup.Name)]
public sealed class DelegationApiTests(IdentityAppFixture app)
{
    [Fact]
    public async Task Create_verify_check_and_revoke_delegation()
    {
        app.DelegationDocs.SignatureStatus = "valid";
        var principalNationalId = "0920" + Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var agentNationalId = "0920" + Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var principalSubject = "vneid-" + Guid.NewGuid().ToString("N");
        var agentSubject = "vneid-" + Guid.NewGuid().ToString("N");
        var (_, principalToken) = await CitizenApiTests.LoginAsync(app, principalSubject, principalNationalId, "level_2");
        var (_, agentToken) = await CitizenApiTests.LoginAsync(app, agentSubject, agentNationalId, "level_2");
        var principalId = (Guid)(await app.ScalarAsync("SELECT id FROM identity.citizen WHERE vneid_subject_id = @s", ("s", principalSubject)))!;
        var agentId = (Guid)(await app.ScalarAsync("SELECT id FROM identity.citizen WHERE vneid_subject_id = @s", ("s", agentSubject)))!;
        await app.ScalarAsync(
            "UPDATE identity.citizen SET onboarding_completed_at = now(), account_status = 'active' WHERE id = @id", ("id", agentId));

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(agentNationalId), "agent_national_id");
        form.Add(new StringContent("Vợ/chồng"), "relationship");
        form.Add(new StringContent("submit_case"), "scope_actions");
        form.Add(new StringContent("upload_document"), "scope_actions");
        form.Add(new StringContent("2026-12-01"), "valid_from");
        form.Add(new StringContent("2027-12-01"), "valid_to");
        var deed = new ByteArrayContent("%PDF-1.4\nvan ban uy quyen gia lap\n"u8.ToArray());
        deed.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(deed, "deed_file", "uy-quyen.pdf");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/me/delegations") { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", principalToken);
        using var created = await app.Client.SendAsync(request, TestContext.Current.CancellationToken);
        var createdText = await created.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(created.StatusCode == HttpStatusCode.Created, createdText);
        OpenApiContract.AssertResponse("/me/delegations", "post", 201, createdText);
        Assert.DoesNotContain(agentNationalId, createdText, StringComparison.Ordinal);
        var data = JsonNode.Parse(createdText)!["data"]!;
        var delegationId = Guid.Parse(data["id"]!.GetValue<string>());
        Assert.Equal("pending_verification", data["status"]!.GetValue<string>());
        Assert.Equal("granted", data["direction"]!.GetValue<string>());
        Assert.Equal("valid", data["deed_signature_status"]!.GetValue<string>());
        Assert.Equal("Nguyễn Văn Giả Lập", data["counterpart_name"]!.GetValue<string>());
        Assert.Equal(2, data["scope_actions"]!.AsArray().Count);
        Assert.Contains("submit_case", data["scope_actions"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.True(app.DelegationDocs.Stored.ContainsKey(delegationId));

        // Agent thấy ở chiều received; chưa được cán bộ xác nhận thì CheckDelegation từ chối.
        using (var agentList = await app.SendAsync(HttpMethod.Get, "/api/v1/me/delegations", agentToken))
        {
            var listText = await agentList.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, agentList.StatusCode);
            var row = JsonNode.Parse(listText)!["data"]!.AsArray().Single(x => x!["id"]!.GetValue<string>() == delegationId.ToString("D"))!;
            Assert.Equal("received", row["direction"]!.GetValue<string>());
        }

        var access = new AccessService.AccessServiceClient(app.Channel);
        var before = await access.CheckDelegationAsync(new CheckDelegationRequest
        {
            PrincipalCitizenId = principalId.ToString("D"),
            AgentCitizenId = agentId.ToString("D"),
            Action = "submit_case",
        }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(before.Allowed);

        // Chỉ cán bộ có delegation.verify (verification_officer / unit_leader) xác nhận được.
        using (var forbidden = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/delegations/{delegationId:D}/verify", IdentityAppFixture.OfficerToken(TestData.Admin.ExternalId)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        using (var verified = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/delegations/{delegationId:D}/verify", IdentityAppFixture.OfficerToken(TestData.VerifierA.ExternalId)))
        {
            var text = await verified.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.True(verified.StatusCode == HttpStatusCode.OK, text);
            OpenApiContract.AssertResponse("/admin/delegations/{id}/verify", "post", 200, text);
            var body = JsonNode.Parse(text)!["data"]!;
            Assert.Equal("active", body["status"]!.GetValue<string>());
            Assert.Equal(TestData.VerifierA.Id, (Guid)(await app.ScalarAsync("SELECT verified_by FROM identity.delegation WHERE id = @id", ("id", delegationId)))!);
            Assert.NotNull(body["verified_at"]);
        }

        var after = await access.CheckDelegationAsync(new CheckDelegationRequest
        {
            PrincipalCitizenId = principalId.ToString("D"),
            AgentCitizenId = agentId.ToString("D"),
            Action = "submit_case",
        }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(after.Allowed);
        Assert.Equal(delegationId.ToString("D"), after.DelegationId);
        var details = await access.GetDelegationAsync(new GetDelegationRequest { DelegationId = delegationId.ToString("D") }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(principalId.ToString("D"), details.PrincipalCitizenId);
        Assert.Equal("Nguyễn Văn Giả Lập", details.PrincipalFullName);
        Assert.Equal(2, details.ScopeActions.Count);

        // Người được uỷ quyền không thu hồi được (404, không lộ).
        using (var deniedRevoke = await app.SendAsync(HttpMethod.Delete, $"/api/v1/me/delegations/{delegationId:D}", agentToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, deniedRevoke.StatusCode);
        }

        using (var revoked = await app.SendAsync(HttpMethod.Delete, $"/api/v1/me/delegations/{delegationId:D}", principalToken))
        {
            var text = await revoked.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.True(revoked.StatusCode == HttpStatusCode.OK, text);
            Assert.Equal("revoked", JsonNode.Parse(text)!["data"]!["status"]!.GetValue<string>());
        }

        var afterRevoke = await access.CheckDelegationAsync(new CheckDelegationRequest
        {
            PrincipalCitizenId = principalId.ToString("D"),
            AgentCitizenId = agentId.ToString("D"),
            Action = "upload_document",
        }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(afterRevoke.Allowed);
    }

    [Fact]
    public async Task Create_validates_fields_and_stores_invalid_signature_as_pending()
    {
        var principalNationalId = "0920" + Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var agentNationalId = "0920" + Random.Shared.Next(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var principalSubject = "vneid-" + Guid.NewGuid().ToString("N");
        var agentSubject = "vneid-" + Guid.NewGuid().ToString("N");
        var (_, principalToken) = await CitizenApiTests.LoginAsync(app, principalSubject, principalNationalId, "level_2");
        await CitizenApiTests.LoginAsync(app, agentSubject, agentNationalId, "level_2");
        var agentId = (Guid)(await app.ScalarAsync("SELECT id FROM identity.citizen WHERE vneid_subject_id = @s", ("s", agentSubject)))!;
        await app.ScalarAsync(
            "UPDATE identity.citizen SET onboarding_completed_at = now(), account_status = 'active' WHERE id = @id", ("id", agentId));
        app.DelegationDocs.SignatureStatus = "invalid";

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(agentNationalId), "agent_national_id");
        form.Add(new StringContent("sign_contract"), "scope_actions");
        form.Add(new StringContent("2026-12-01"), "valid_from");
        form.Add(new StringContent("2026-11-01"), "valid_to");
        var deed = new ByteArrayContent("%PDF-1.4\n"u8.ToArray());
        deed.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(deed, "deed_file", "uy-quyen.pdf");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/me/delegations") { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", principalToken);
        using var bad = await app.Client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        using var form2 = new MultipartFormDataContent();
        form2.Add(new StringContent(agentNationalId), "agent_national_id");
        form2.Add(new StringContent("upload_document"), "scope_actions");
        form2.Add(new StringContent("2026-12-01"), "valid_from");
        form2.Add(new StringContent("2027-01-01"), "valid_to");
        var deed2 = new ByteArrayContent("%PDF-1.4\n"u8.ToArray());
        deed2.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form2.Add(deed2, "deed_file", "uy-quyen.pdf");
        using var request2 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/me/delegations") { Content = form2 };
        request2.Headers.Authorization = new AuthenticationHeaderValue("Bearer", principalToken);
        using var created = await app.Client.SendAsync(request2, TestContext.Current.CancellationToken);
        var text = await created.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(created.StatusCode == HttpStatusCode.Created, text);
        var data = JsonNode.Parse(text)!["data"]!;
        Assert.Equal("pending_verification", data["status"]!.GetValue<string>());
        Assert.Equal("invalid", data["deed_signature_status"]!.GetValue<string>());
        app.DelegationDocs.SignatureStatus = "valid";
    }
}
