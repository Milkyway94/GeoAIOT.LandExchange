using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Identity.Application;
using Microsoft.Extensions.Options;

namespace Identity.Infrastructure;

/// <summary>Cấu hình Keycloak (mục <c>Gddd:Keycloak</c>). Bí mật client lấy từ biến môi trường, không ghi trong kho.</summary>
public sealed class KeycloakOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Gddd:Keycloak";

    /// <summary>Địa chỉ nội bộ của Keycloak (điểm token, API quản trị), ví dụ http://keycloak:8080.</summary>
    public Uri? BaseUrl { get; set; }

    /// <summary>Địa chỉ Keycloak mà trình duyệt thấy (điểm uỷ quyền). Trống thì dùng <see cref="BaseUrl"/>.</summary>
    public Uri? PublicBaseUrl { get; set; }

    /// <summary>Realm công dân (docs/06 mục 5.2: citizens).</summary>
    public string CitizenRealm { get; set; } = "citizens";

    /// <summary>Realm cán bộ (docs/06 mục 5.2: officers).</summary>
    public string OfficerRealm { get; set; } = "officers";

    /// <summary>Client của cổng công dân ở realm citizens. CẦN CHỐT: T2.1-OIDC-CITIZEN.</summary>
    public string CitizenClientId { get; set; } = string.Empty;

    /// <summary>Bí mật client cổng công dân (biến môi trường).</summary>
    public string? CitizenClientSecret { get; set; }

    /// <summary>Client cổng quản trị ở realm officers (dùng khi làm mới token cán bộ). CẦN CHỐT: T2.1-OIDC-OFFICER.</summary>
    public string OfficerClientId { get; set; } = string.Empty;

    /// <summary>Bí mật client cổng quản trị.</summary>
    public string? OfficerClientSecret { get; set; }

    /// <summary>Bí danh IdP VNeID trong realm citizens (kc_idp_hint).</summary>
    public string VneidIdpAlias { get; set; } = "vneid";

    /// <summary>Client tài khoản dịch vụ của identity-service có quyền quản trị realm officers (KC-04).</summary>
    public string AdminClientId { get; set; } = string.Empty;

    /// <summary>Bí mật client quản trị.</summary>
    public string? AdminClientSecret { get; set; }

    /// <summary>
    /// Client tài khoản dịch vụ của identity-service ở realm công dân, chỉ cần quyền view-users, để đọc phiên công dân
    /// (GET /me/sessions, task T2.C3). Realm citizens trong infra/keycloak chưa có client này: trống thì đường dẫn trả
    /// 502 INTEGRATION_UNAVAILABLE.
    /// </summary>
    public string CitizenAdminClientId { get; set; } = string.Empty;

    /// <summary>Bí mật client đọc phiên realm công dân (biến môi trường).</summary>
    public string? CitizenAdminClientSecret { get; set; }

    /// <summary>
    /// Số giờ hiệu lực của mật khẩu tạm báo cho quản trị (PasswordResetResult.one_time_password_expires_at).
    /// CẦN CHỐT: T2.2-OTP-EXPIRY — tài liệu không nêu thời hạn; Keycloak không tự hết hạn mật khẩu tạm. Không cấu hình thì phản hồi bỏ trường one_time_password_expires_at.
    /// </summary>
    public int? TemporaryPasswordValidHours { get; set; }
}

/// <summary>Điểm token OIDC của hai realm.</summary>
public sealed class KeycloakTokenClient(HttpClient http, IOptions<KeycloakOptions> options) : IKeycloakTokens
{
    private KeycloakOptions O => options.Value;

    /// <inheritdoc />
    public Uri BuildCitizenAuthorizeUrl(Uri redirectUri, string state, string codeChallenge)
    {
        ArgumentNullException.ThrowIfNull(redirectUri);
        var baseUrl = O.PublicBaseUrl ?? O.BaseUrl ?? throw new InvalidOperationException("Thiếu Gddd:Keycloak:BaseUrl.");
        var query = string.Join('&', new[]
        {
            ("client_id", O.CitizenClientId),
            ("response_type", "code"),
            ("scope", "openid"),
            ("redirect_uri", redirectUri.AbsoluteUri),
            ("state", state),
            ("code_challenge", codeChallenge),
            ("code_challenge_method", "S256"),
            ("kc_idp_hint", O.VneidIdpAlias),
        }.Select(p => p.Item1 + "=" + Uri.EscapeDataString(p.Item2)));
        return new Uri(baseUrl, $"realms/{O.CitizenRealm}/protocol/openid-connect/auth?{query}");
    }

    /// <inheritdoc />
    public Task<TokenSet> ExchangeCitizenCodeAsync(string code, string codeVerifier, Uri redirectUri, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(redirectUri);
        return PostAsync(O.CitizenRealm, Form(
            ("grant_type", "authorization_code"),
            ("code", code),
            ("code_verifier", codeVerifier),
            ("redirect_uri", redirectUri.AbsoluteUri),
            ("client_id", O.CitizenClientId),
            ("client_secret", O.CitizenClientSecret)), cancellationToken);
    }

    /// <inheritdoc />
    public Task<TokenSet> RefreshAsync(Realm realm, string refreshToken, CancellationToken cancellationToken)
    {
        var (name, client, secret) = realm == Realm.Citizens
            ? (O.CitizenRealm, O.CitizenClientId, O.CitizenClientSecret)
            : (O.OfficerRealm, O.OfficerClientId, O.OfficerClientSecret);
        return PostAsync(name, Form(("grant_type", "refresh_token"), ("refresh_token", refreshToken), ("client_id", client), ("client_secret", secret)), cancellationToken);
    }

    /// <inheritdoc />
    public async Task LogoutAsync(Realm realm, string refreshToken, CancellationToken cancellationToken)
    {
        var (name, client, secret) = realm == Realm.Citizens
            ? (O.CitizenRealm, O.CitizenClientId, O.CitizenClientSecret)
            : (O.OfficerRealm, O.OfficerClientId, O.OfficerClientSecret);
        var baseUrl = O.BaseUrl ?? throw new InvalidOperationException("Thiếu Gddd:Keycloak:BaseUrl.");
        using var form = Form(("refresh_token", refreshToken), ("client_id", client), ("client_secret", secret));
        using var response = await http.PostAsync(new Uri(baseUrl, $"realms/{name}/protocol/openid-connect/logout"), form, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
        {
            throw new TokenRejectedException("Keycloak từ chối refresh_token khi đăng xuất.");
        }

        response.EnsureSuccessStatusCode();
    }

    private async Task<TokenSet> PostAsync(string realm, FormUrlEncodedContent form, CancellationToken cancellationToken)
    {
        using (form)
        {
            var baseUrl = O.BaseUrl ?? throw new InvalidOperationException("Thiếu Gddd:Keycloak:BaseUrl.");
            using var response = await http.PostAsync(new Uri(baseUrl, $"realms/{realm}/protocol/openid-connect/token"), form, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
            {
                throw new TokenRejectedException("Keycloak từ chối mã hoặc token.");
            }

            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken).ConfigureAwait(false)
                ?? throw new TokenRejectedException("Phản hồi điểm token rỗng.");
            return new TokenSet(
                body["access_token"]?.GetValue<string>() ?? throw new TokenRejectedException("Thiếu access_token."),
                body["refresh_token"]?.GetValue<string>() ?? throw new TokenRejectedException("Thiếu refresh_token."),
                body["expires_in"]?.GetValue<int>() ?? 0,
                body["id_token"]?.GetValue<string>());
        }
    }

    private static FormUrlEncodedContent Form(params (string Key, string? Value)[] pairs) =>
        new(pairs.Where(p => p.Value is not null).Select(p => new KeyValuePair<string, string>(p.Key, p.Value!)));
}

/// <summary>
/// API quản trị Keycloak của realm cán bộ, xác thực bằng client credentials của tài khoản dịch vụ identity-service
/// (KC-04). Không service nào khác gọi API này.
/// </summary>
public sealed class KeycloakAdminClient(HttpClient http, IOptions<KeycloakOptions> options, TimeProvider time) : IKeycloakAdmin
{
    /// <summary>Bốn realm role do sàn quản lý (bảng identity.role, D-01). Vai trò khác trong realm không bị đụng tới.</summary>
    public static readonly IReadOnlySet<string> ManagedRoles = new HashSet<string>(StringComparer.Ordinal)
    {
        "receiving_officer", "verification_officer", "unit_leader", "system_admin",
    };

    private static readonly string[] SecondFactorTypes = ["otp", "webauthn", "webauthn-passwordless"];

    private KeycloakOptions O => options.Value;

    /// <inheritdoc />
    public async Task<KeycloakUserCreated> CreateUserAsync(string username, string email, string fullName, CancellationToken cancellationToken)
    {
        var password = TemporaryPassword();
        var body = new JsonObject
        {
            ["username"] = username,
            ["email"] = email,
            ["firstName"] = fullName,
            ["enabled"] = true,
            ["emailVerified"] = true,
            // AC-065, AC-030: đổi mật khẩu tạm và đăng ký yếu tố thứ hai ở lần đăng nhập đầu.
            ["requiredActions"] = new JsonArray("UPDATE_PASSWORD", "CONFIGURE_TOTP"),
            ["credentials"] = new JsonArray(new JsonObject { ["type"] = "password", ["value"] = password, ["temporary"] = true }),
        };
        using var response = await SendAsync(HttpMethod.Post, "users", body, cancellationToken).ConfigureAwait(false);
        var location = response.Headers.Location ?? throw new InvalidOperationException("Keycloak không trả Location của người dùng mới.");
        var id = location.Segments[^1].Trim('/');
        return new KeycloakUserCreated(id, password, Expiry());
    }

    /// <inheritdoc />
    public async Task SetEnabledAsync(string externalId, bool enabled, CancellationToken cancellationToken)
    {
        using var _ = await SendAsync(HttpMethod.Put, $"users/{Escape(externalId)}", new JsonObject { ["enabled"] = enabled }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task SetRealmRolesAsync(string externalId, IReadOnlyCollection<string> roleCodes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roleCodes);
        var path = $"users/{Escape(externalId)}/role-mappings/realm";
        var current = await GetArrayAsync(path, cancellationToken).ConfigureAwait(false);
        var remove = new JsonArray([.. current.OfType<JsonObject>()
            .Where(r => ManagedRoles.Contains(r["name"]?.GetValue<string>() ?? string.Empty) && !roleCodes.Contains(r["name"]!.GetValue<string>()))
            .Select(r => (JsonNode?)r.DeepClone())]);
        if (remove.Count > 0)
        {
            using var _ = await SendAsync(HttpMethod.Delete, path, remove, cancellationToken).ConfigureAwait(false);
        }

        var have = current.OfType<JsonObject>().Select(r => r["name"]?.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        var add = new JsonArray();
        foreach (var role in roleCodes.Where(r => ManagedRoles.Contains(r) && !have.Contains(r)))
        {
            using var roleResponse = await SendAsync(HttpMethod.Get, $"roles/{Escape(role)}", null, cancellationToken).ConfigureAwait(false);
            add.Add(await roleResponse.Content.ReadFromJsonAsync<JsonObject>(cancellationToken).ConfigureAwait(false));
        }

        if (add.Count > 0)
        {
            using var _ = await SendAsync(HttpMethod.Post, path, add, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<(string Password, DateTimeOffset? ExpiresAt)> ResetPasswordAsync(string externalId, CancellationToken cancellationToken)
    {
        var password = TemporaryPassword();
        using var _ = await SendAsync(HttpMethod.Put, $"users/{Escape(externalId)}/reset-password",
            new JsonObject { ["type"] = "password", ["value"] = password, ["temporary"] = true }, cancellationToken).ConfigureAwait(false);
        return (password, Expiry());
    }

    /// <inheritdoc />
    public async Task<int> RemoveSecondFactorsAsync(string externalId, CancellationToken cancellationToken)
    {
        var user = Escape(externalId);
        var credentials = await GetArrayAsync($"users/{user}/credentials", cancellationToken).ConfigureAwait(false);
        var removed = 0;
        foreach (var credential in credentials.OfType<JsonObject>().Where(c => SecondFactorTypes.Contains(c["type"]?.GetValue<string>())))
        {
            using var _ = await SendAsync(HttpMethod.Delete, $"users/{user}/credentials/{Escape(credential["id"]!.GetValue<string>())}", null, cancellationToken)
                .ConfigureAwait(false);
            removed++;
        }

        using var __ = await SendAsync(HttpMethod.Put, $"users/{user}", new JsonObject { ["requiredActions"] = new JsonArray("CONFIGURE_TOTP") }, cancellationToken)
            .ConfigureAwait(false);
        return removed;
    }

    /// <inheritdoc />
    public async Task LogoutUserAsync(string externalId, CancellationToken cancellationToken)
    {
        using var _ = await SendAsync(HttpMethod.Post, $"users/{Escape(externalId)}/logout", null, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task DeleteSessionAsync(string sid, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Delete, $"sessions/{Escape(sid)}", null, cancellationToken, allowNotFound: true).ConfigureAwait(false);
    }

    /// <summary>Mật khẩu tạm 20 ký tự từ bộ sinh số ngẫu nhiên an toàn, đủ chữ hoa, chữ thường, số, ký hiệu.</summary>
    internal static string TemporaryPassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnopqrstuvwxyz";
        const string digits = "23456789";
        const string symbols = "!@#$%^&*-_=+";
        const string all = upper + lower + digits + symbols;
        var chars = new char[20];
        chars[0] = upper[RandomNumberGenerator.GetInt32(upper.Length)];
        chars[1] = lower[RandomNumberGenerator.GetInt32(lower.Length)];
        chars[2] = digits[RandomNumberGenerator.GetInt32(digits.Length)];
        chars[3] = symbols[RandomNumberGenerator.GetInt32(symbols.Length)];
        for (var i = 4; i < chars.Length; i++)
        {
            chars[i] = all[RandomNumberGenerator.GetInt32(all.Length)];
        }

        RandomNumberGenerator.Shuffle(chars.AsSpan());
        return new string(chars);
    }

    private DateTimeOffset? Expiry() => O.TemporaryPasswordValidHours is int hours and > 0 ? time.GetUtcNow().AddHours(hours) : null;

    private static string Escape(string value) => Uri.EscapeDataString(value);

    private async Task<JsonArray> GetArrayAsync(string path, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, path, null, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<JsonArray>(cancellationToken).ConfigureAwait(false) ?? [];
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, JsonNode? body, CancellationToken cancellationToken, bool allowNotFound = false)
    {
        var baseUrl = O.BaseUrl ?? throw new InvalidOperationException("Thiếu Gddd:Keycloak:BaseUrl.");
        var token = await AdminTokenAsync(baseUrl, cancellationToken).ConfigureAwait(false);
        using var request = new HttpRequestMessage(method, new Uri(baseUrl, $"admin/realms/{O.OfficerRealm}/{path}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
        }

        var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode && !(allowNotFound && response.StatusCode == HttpStatusCode.NotFound))
        {
            var status = response.StatusCode;
            response.Dispose();
            throw new HttpRequestException($"API quản trị Keycloak trả {(int)status} cho {method} {path.Split('/')[0]}.", null, status);
        }

        return response;
    }

    private async Task<string> AdminTokenAsync(Uri baseUrl, CancellationToken cancellationToken)
    {
        using var form = new FormUrlEncodedContent(
        [
            new("grant_type", "client_credentials"),
            new("client_id", O.AdminClientId),
            new("client_secret", O.AdminClientSecret ?? string.Empty),
        ]);
        using var response = await http.PostAsync(new Uri(baseUrl, $"realms/{O.OfficerRealm}/protocol/openid-connect/token"), form, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return doc.RootElement.GetProperty("access_token").GetString() ?? throw new InvalidOperationException("Keycloak không trả access_token quản trị.");
    }
}
