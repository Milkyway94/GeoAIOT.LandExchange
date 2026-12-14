using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Identity.Integration.Tests;

/// <summary>
/// Đăng nhập VNeID qua realm công dân và hồ sơ công dân (docs/04 mục 2.1, 2.2). Số định danh, họ tên là dữ liệu
/// giả lập.
/// </summary>
[Collection(IdentityAppGroup.Name)]
public sealed class CitizenApiTests(IdentityAppFixture app)
{
    [Fact]
    public async Task AuthorizeUrl_RejectsUnknownRedirect()
    {
        using var bad = await app.SendAsync(HttpMethod.Get, "/api/v1/auth/vneid/authorize-url?redirect_uri=https%3A%2F%2Fla.test%2Fcb", null);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        using var ok = await app.SendAsync(HttpMethod.Get, "/api/v1/auth/vneid/authorize-url?redirect_uri=" + Uri.EscapeDataString(TestData.RedirectUri), null);
        var text = await ok.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        OpenApiContract.AssertResponse("/auth/vneid/authorize-url", "get", 200, text);
        Assert.Contains("kc_idp_hint=vneid", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Callback_CreatesCitizenFromVneidClaims_ThenOnboardingAndConsents()
    {
        var nationalId = "0920" + RandomNumberGenerator.GetInt32(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var subject = "vneid-" + Guid.NewGuid().ToString("N");
        var (login, citizen) = await LoginAsync(subject, nationalId, "level_2");
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var text = await login.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        OpenApiContract.AssertResponse("/auth/vneid/callback", "post", 200, text);
        var data = JsonNode.Parse(text)!["data"]!;
        Assert.True(data["requires_onboarding"]!.GetValue<bool>());
        Assert.Equal(nationalId[..4] + "•••••" + nationalId[^3..], data["citizen"]!["national_id_masked"]!.GetValue<string>());
        Assert.Equal("••/••/1985", data["citizen"]!["date_of_birth_masked"]!.GetValue<string>());
        // Realm citizens không có claim mã phường, xã thường trú (CẦN CHỐT: T2.2c-RESIDENCE-CLAIM): không tự suy.
        Assert.Null(data["citizen"]!["residence_admin_unit"]);
        Assert.DoesNotContain(nationalId, text, StringComparison.Ordinal);

        // Băm sha256(số định danh || pepper), cùng công thức với integration-gateway.
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(nationalId + TestData.Pepper));
        Assert.Equal(expectedHash, (byte[])(await app.ScalarAsync("SELECT national_id_hash FROM identity.citizen WHERE vneid_subject_id = @s", ("s", subject)))!);
        Assert.Equal(nationalId, await app.ScalarAsync(
            "SELECT pgp_sym_decrypt(national_id_enc, @k) FROM identity.citizen WHERE vneid_subject_id = @s", ("k", TestData.PiiKey), ("s", subject)));

        // Hoàn thiện hồ sơ: thiếu đồng ý case_processing bị từ chối.
        var onboarding = new JsonObject
        {
            ["phone"] = "0939123321",
            ["email"] = "cong.dan@example.test",
            ["notification_channels"] = new JsonArray("in_app", "email"),
            ["notification_topics"] = new JsonArray("case_state"),
            ["consents"] = new JsonArray(new JsonObject { ["purpose"] = "analytics", ["granted"] = true, ["policy_version"] = "2026.1" }),
            ["accepted_terms_version"] = "2026.1",
        };
        using (var missingConsent = await app.SendAsync(HttpMethod.Post, "/api/v1/me/onboarding", citizen, onboarding.DeepClone().AsObject()))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missingConsent.StatusCode);
        }

        onboarding["consents"]!.AsArray().Add(new JsonObject { ["purpose"] = "case_processing", ["granted"] = true, ["policy_version"] = "2026.1" });
        using var onboarded = await app.SendAsync(HttpMethod.Post, "/api/v1/me/onboarding", citizen, onboarding);
        var onboardedText = await onboarded.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, onboarded.StatusCode);
        OpenApiContract.AssertResponse("/me/onboarding", "post", 200, onboardedText);
        var me = JsonNode.Parse(onboardedText)!["data"]!;
        Assert.Contains(me["notification_topics"]!.AsArray(), t => t!.GetValue<string>() == "supplement");
        Assert.Equal("0939•••321", me["phone_masked"]!.GetValue<string>());
        Assert.Equal("co•••@example.test", me["email_masked"]!.GetValue<string>());

        using var getMe = await app.SendAsync(HttpMethod.Get, "/api/v1/me", citizen);
        OpenApiContract.AssertResponse("/me", "get", 200, await getMe.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        using var consents = await app.SendAsync(HttpMethod.Get, "/api/v1/me/consents", citizen);
        var consentsText = await consents.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        OpenApiContract.AssertResponse("/me/consents", "get", 200, consentsText);
        Assert.Equal(2, JsonNode.Parse(consentsText)!["data"]!.AsArray().Count);

        using (var mandatory = await app.SendAsync(HttpMethod.Delete, "/api/v1/me/consents/case_processing", citizen))
        {
            Assert.Equal(HttpStatusCode.Forbidden, mandatory.StatusCode);
        }

        using var withdrawn = await app.SendAsync(HttpMethod.Delete, "/api/v1/me/consents/analytics", citizen);
        var withdrawnText = await withdrawn.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, withdrawn.StatusCode);
        OpenApiContract.AssertResponse("/me/consents/{purpose}", "delete", 200, withdrawnText);
        Assert.Equal("withdrawn", JsonNode.Parse(withdrawnText)!["data"]!["status"]!.GetValue<string>());

        await app.WaitForEventAsync("audit.entry_recorded", e => e["payload"]?["action_code"]?.GetValue<string>() == "citizen.onboarding"
            && e["payload"]?["target_label"]?.GetValue<string>() == me["national_id_masked"]!.GetValue<string>());
    }

    [Fact]
    public async Task Callback_RejectsIdentityLevel1()
    {
        var (login, _) = await LoginAsync("vneid-" + Guid.NewGuid().ToString("N"), "092099999901", "level_1");
        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        OpenApiContract.AssertError(await login.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "AUTH_IDENTITY_LEVEL_INSUFFICIENT");
    }

    [Fact]
    public async Task Callback_UnknownState_IsRejected()
    {
        using var response = await app.SendAsync(HttpMethod.Post, "/api/v1/auth/vneid/callback", null,
            new JsonObject { ["code"] = "x", ["state"] = "khong-co", ["code_verifier"] = "y" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_WithOfficerToken_IsRejected()
    {
        using var response = await app.SendAsync(HttpMethod.Get, "/api/v1/me", IdentityAppFixture.OfficerToken(TestData.VerifierA.ExternalId));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private Task<(HttpResponseMessage Login, string CitizenToken)> LoginAsync(string subject, string nationalId, string level) =>
        LoginAsync(app, subject, nationalId, level);

    /// <summary>Đăng nhập VNeID giả lập qua hai bước authorize-url và callback.</summary>
    internal static async Task<(HttpResponseMessage Login, string CitizenToken)> LoginAsync(IdentityAppFixture app, string subject, string nationalId, string level)
    {
        using var authorize = await app.SendAsync(HttpMethod.Get, "/api/v1/auth/vneid/authorize-url?redirect_uri=" + Uri.EscapeDataString(TestData.RedirectUri), null);
        var started = JsonNode.Parse(await authorize.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!["data"]!;
        Claim[] claims =
        [
            new("sub", "kc-" + subject),
            new("vneid_subject_id", subject),
            new("vneid_level", level),
            new("identity_provider", "vneid"),
            new("full_name", "Nguyễn Văn Giả Lập"),
            new("personal_id", nationalId),
            new("birthdate", "1985-03-14"),
            new("permanent_address", "Địa chỉ giả lập"),
        ];
        var code = "code-" + Guid.NewGuid().ToString("N");
        app.KeycloakTokens.Codes[code] = claims;
        // Trình duyệt không cầm code_verifier: callback chỉ gửi code và state.
        var login = await app.SendAsync(HttpMethod.Post, "/api/v1/auth/vneid/callback", null, new JsonObject
        {
            ["code"] = code,
            ["state"] = started["state"]!.GetValue<string>(),
        });
        var exchange = app.KeycloakTokens.Calls.Single(c => c.StartsWith("exchange:" + code + ":", StringComparison.Ordinal));
        Assert.Equal(started["code_challenge"]!.GetValue<string>(), Identity.Application.CitizenService.Challenge(exchange[("exchange:" + code + ":").Length..]));
        return (login, FakeRealms.Instance.Mint("citizens", FakeKeycloakTokens.AccessClaims(claims)));
    }
}
