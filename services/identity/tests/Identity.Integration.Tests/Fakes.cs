using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Gddd.Outbox;
using Identity.Application;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Identity.Integration.Tests;

/// <summary>
/// Hai realm Keycloak giả: mỗi realm một khoá RSA, phục vụ discovery và JWKS qua BackchannelHttpHandler của
/// JwtBearer (JWKS giả trong kiểm thử, không gọi Keycloak thật).
/// </summary>
internal sealed class FakeRealms : HttpMessageHandler
{
    public const string Base = "http://keycloak.test/realms/";

    /// <summary>aud của access_token realm cán bộ (infra/keycloak/realms/officers-realm.json).</summary>
    public const string OfficerAudience = "gddd-admin-api";

    /// <summary>aud của access_token realm công dân (infra/keycloak/realms/citizens-realm.json).</summary>
    public const string CitizenAudience = "gddd-public-api";

    /// <summary>Client đổi mã của realm công dân, aud của id_token.</summary>
    public const string CitizenClientId = "citizen-portal";

    public static readonly FakeRealms Instance = new();

    private readonly Dictionary<string, RsaSecurityKey> _keys = new(StringComparer.Ordinal)
    {
        ["officers"] = NewKey("officers-test-key"),
        ["citizens"] = NewKey("citizens-test-key"),
    };

    public static string Issuer(string realm) => Base + realm;

    public string Mint(string realm, IEnumerable<Claim> claims, TimeSpan? lifetime = null, string? audience = null)
    {
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer(realm),
            Audience = audience ?? (realm == "officers" ? OfficerAudience : CitizenAudience),
            Expires = DateTime.UtcNow.Add(lifetime ?? TimeSpan.FromMinutes(10)),
            NotBefore = DateTime.UtcNow.AddMinutes(-1),
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = new SigningCredentials(_keys[realm], SecurityAlgorithms.RsaSha256),
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    /// <summary>Token ký bằng khoá không thuộc realm nào.</summary>
    public static string MintForeign(string realm, IEnumerable<Claim> claims) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = Issuer(realm),
        Audience = realm == "officers" ? OfficerAudience : CitizenAudience,
        Expires = DateTime.UtcNow.AddMinutes(10),
        Subject = new ClaimsIdentity(claims),
        SigningCredentials = new SigningCredentials(NewKey("foreign"), SecurityAlgorithms.RsaSha256),
    });

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsoluteUri;
        foreach (var (realm, key) in _keys)
        {
            var issuer = Issuer(realm);
            if (path == issuer + "/.well-known/openid-configuration")
            {
                return Json(new JsonObject { ["issuer"] = issuer, ["jwks_uri"] = issuer + "/protocol/openid-connect/certs" });
            }

            if (path == issuer + "/protocol/openid-connect/certs")
            {
                var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(key);
                return Json(new JsonObject
                {
                    ["keys"] = new JsonArray(new JsonObject { ["kid"] = jwk.Kid, ["kty"] = jwk.Kty, ["use"] = "sig", ["alg"] = "RS256", ["n"] = jwk.N, ["e"] = jwk.E }),
                });
            }
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private static Task<HttpResponseMessage> Json(JsonObject body) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") });

    private static RsaSecurityKey NewKey(string kid) => new(RSA.Create(2048)) { KeyId = kid + "-" + Guid.NewGuid().ToString("N")[..8] };
}

/// <summary>API quản trị Keycloak giả: ghi lại lời gọi.</summary>
internal sealed class FakeKeycloakAdmin : IKeycloakAdmin
{
    public ConcurrentQueue<string> Calls { get; } = new();

    public Task<KeycloakUserCreated> CreateUserAsync(string username, string email, string fullName, CancellationToken cancellationToken)
    {
        Calls.Enqueue("create:" + username);
        return Task.FromResult(new KeycloakUserCreated("kc-" + Guid.NewGuid().ToString("N"), "Tam-" + Guid.NewGuid().ToString("N")[..12], null));
    }

    public Task SetEnabledAsync(string externalId, bool enabled, CancellationToken cancellationToken)
    {
        Calls.Enqueue($"enabled:{externalId}:{enabled}");
        return Task.CompletedTask;
    }

    public Task SetRealmRolesAsync(string externalId, IReadOnlyCollection<string> roleCodes, CancellationToken cancellationToken)
    {
        Calls.Enqueue($"roles:{externalId}:{string.Join(',', roleCodes.Order(StringComparer.Ordinal))}");
        return Task.CompletedTask;
    }

    public Task<(string Password, DateTimeOffset? ExpiresAt)> ResetPasswordAsync(string externalId, CancellationToken cancellationToken)
    {
        Calls.Enqueue("reset-password:" + externalId);
        return Task.FromResult<(string, DateTimeOffset?)>(("Tam-" + Guid.NewGuid().ToString("N")[..12], null));
    }

    public Task<int> RemoveSecondFactorsAsync(string externalId, CancellationToken cancellationToken)
    {
        Calls.Enqueue("remove-2fa:" + externalId);
        return Task.FromResult(1);
    }

    public Task LogoutUserAsync(string externalId, CancellationToken cancellationToken)
    {
        Calls.Enqueue("logout:" + externalId);
        return Task.CompletedTask;
    }

    public Task DeleteSessionAsync(string sid, CancellationToken cancellationToken)
    {
        Calls.Enqueue("delete-session:" + sid);
        return Task.CompletedTask;
    }
}

/// <summary>Điểm token realm công dân giả: mã "code-&lt;khoá&gt;" đổi được token mang định danh đã đăng ký.</summary>
internal sealed class FakeKeycloakTokens : IKeycloakTokens
{
    public ConcurrentDictionary<string, Claim[]> Codes { get; } = new(StringComparer.Ordinal);

    public ConcurrentQueue<string> Calls { get; } = new();

    public Uri BuildCitizenAuthorizeUrl(Uri redirectUri, string state, string codeChallenge) =>
        new($"{FakeRealms.Issuer("citizens")}/protocol/openid-connect/auth?state={state}&code_challenge={codeChallenge}&kc_idp_hint=vneid");

    public Task<TokenSet> ExchangeCitizenCodeAsync(string code, string codeVerifier, Uri redirectUri, CancellationToken cancellationToken)
    {
        Calls.Enqueue("exchange:" + code + ":" + codeVerifier);
        if (!Codes.TryRemove(code, out var claims))
        {
            throw new TokenRejectedException("Mã không hợp lệ.");
        }

        // Như client citizen-portal của realm citizens: access_token chỉ mang định danh và mức; claim nhân thân ở id_token.
        var access = FakeRealms.Instance.Mint("citizens", AccessClaims(claims));
        var id = FakeRealms.Instance.Mint("citizens", claims, audience: FakeRealms.CitizenClientId);
        var refresh = FakeRealms.Instance.Mint("citizens", [new Claim("typ", "Refresh")], TimeSpan.FromHours(1));
        return Task.FromResult(new TokenSet(access, refresh, 600, id));
    }

    /// <summary>Claim có trong access_token realm công dân (access.token.claim = true).</summary>
    public static Claim[] AccessClaims(IEnumerable<Claim> claims) =>
        [.. claims.Where(c => c.Type is "sub" or "sid" or "vneid_subject_id" or "vneid_level" or "identity_provider")];

    public Task<TokenSet> RefreshAsync(Realm realm, string refreshToken, CancellationToken cancellationToken)
    {
        Calls.Enqueue("refresh:" + realm);
        return Task.FromResult(new TokenSet("access-moi", "refresh-moi", 600, null));
    }

    public Task LogoutAsync(Realm realm, string refreshToken, CancellationToken cancellationToken)
    {
        Calls.Enqueue("logout:" + realm + ":" + refreshToken);
        return Task.CompletedTask;
    }
}

/// <summary>Bộ phát sự kiện giả của outbox: giữ lại sự kiện đã phát thay cho Kafka.</summary>
internal sealed class FakeEventPublisher : IEventPublisher
{
    public ConcurrentQueue<OutboundEvent> Published { get; } = new();

    public Task PublishAsync(OutboundEvent outboundEvent, CancellationToken cancellationToken)
    {
        Published.Enqueue(outboundEvent);
        return Task.CompletedTask;
    }

    public IEnumerable<JsonObject> Envelopes(string eventName) =>
        Published.Select(e => JsonNode.Parse(e.Value.Span)!.AsObject()).Where(e => e["event_name"]?.GetValue<string>() == eventName);
}

/// <summary>Danh mục phường, xã giả lập (thay land-parcel-service).</summary>
internal sealed class FakeAdminUnits : IAdminUnitDirectory
{
    public Task<string?> FindNameAsync(string adminUnitCode, CancellationToken cancellationToken) =>
        Task.FromResult<string?>(adminUnitCode == TestData.WardA1 ? "Phường giả lập A1" : null);
}

/// <summary>Phiên realm công dân giả (thay API quản trị Keycloak): theo id người dùng Keycloak (claim sub).</summary>
internal sealed class FakeCitizenSessions : ICitizenSessions
{
    public ConcurrentDictionary<string, IReadOnlyList<CitizenSessionInfo>> Sessions { get; } = new(StringComparer.Ordinal);

    /// <summary>Người dùng có id trong tập này: giả lập Keycloak không phản hồi.</summary>
    public ConcurrentDictionary<string, bool> Unavailable { get; } = new(StringComparer.Ordinal);

    public Task<IReadOnlyList<CitizenSessionInfo>> ListAsync(string keycloakUserId, CancellationToken cancellationToken) =>
        Unavailable.ContainsKey(keycloakUserId)
            ? throw new Gddd.Errors.GdddException(Gddd.Errors.ErrorCodes.IntegrationUnavailable)
            : Task.FromResult(Sessions.TryGetValue(keycloakUserId, out var list) ? list : []);
}

/// <summary>
/// SettingService.GetSettings giả: transaction-service chưa hiện thực RPC này. Mặc định access_review_months = 6 theo
/// giá trị mặc định ở docs/03 (dữ liệu giả lập). <see cref="Failing"/> = true thì mô phỏng không gọi được.
/// </summary>
internal sealed class FakeSettingSource : ISettingSource
{
    private readonly ConcurrentDictionary<string, string> _values = new(StringComparer.Ordinal)
    {
        [SettingKeys.AccessReviewMonths] = "6",
        // Giá trị sau transaction V010 (T4.C0): giá trị V001 cộng privacy_request_decision.
        [SettingKeys.AnchorImmediate] = """["case_approval","case_rejection","legal_data_change","privacy_request_decision"]""",
    };

    public bool Failing { get; set; }

    public int Calls { get; private set; }

    public void Set(string key, string? valueJson)
    {
        if (valueJson is null)
        {
            _values.TryRemove(key, out _);
        }
        else
        {
            _values[key] = valueJson;
        }
    }

    public Task<IReadOnlyList<SettingValue>> GetAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken)
    {
        Calls++;
        if (Failing)
        {
            throw new Grpc.Core.RpcException(new Grpc.Core.Status(Grpc.Core.StatusCode.Unavailable, "transaction-service giả không phản hồi"));
        }

        IReadOnlyList<SettingValue> result = [.. keys.Where(_values.ContainsKey).Select(k => new SettingValue(k, _values[k], 1))];
        return Task.FromResult(result);
    }
}

/// <summary>
/// CaseAccessService.HasOpenCases giả của transaction-service. Mặc định mọi công dân còn hồ sơ đang xử lý (giữ hành vi
/// chặn rút đồng ý case_processing của các kiểm thử cũ); <see cref="NoOpenCases"/> và <see cref="Unavailable"/> đặt riêng
/// từng công dân.
/// </summary>
internal sealed class FakeOpenCases : IOpenCaseLookup
{
    public ConcurrentDictionary<Guid, bool> NoOpenCases { get; } = new();

    public ConcurrentDictionary<Guid, bool> Unavailable { get; } = new();

    public Task<bool> HasOpenCasesAsync(Guid citizenId, CancellationToken cancellationToken)
    {
        if (Unavailable.ContainsKey(citizenId))
        {
            throw new Gddd.Errors.GdddException(Gddd.Errors.ErrorCodes.IntegrationUnavailable);
        }

        return Task.FromResult(!NoOpenCases.ContainsKey(citizenId));
    }
}

/// <summary>
/// CaseAccessService.GetCaseAccessContext giả của transaction-service (QT-PR14). Hồ sơ không có trong <see cref="Cases"/>
/// thì như NOT_FOUND; hồ sơ trong <see cref="Unavailable"/> thì như không gọi được.
/// </summary>
internal sealed class FakeCaseReferences : ICaseReferenceLookup
{
    public ConcurrentDictionary<Guid, CaseReference> Cases { get; } = new();

    public ConcurrentDictionary<Guid, bool> Unavailable { get; } = new();

    public Task<CaseReference?> FindAsync(Guid caseId, CancellationToken cancellationToken)
    {
        if (Unavailable.ContainsKey(caseId))
        {
            throw new Gddd.Errors.GdddException(Gddd.Errors.ErrorCodes.IntegrationUnavailable);
        }

        return Task.FromResult(Cases.TryGetValue(caseId, out var found) ? found : null);
    }
}

/// <summary>Lưu văn bản uỷ quyền giả (thay document-service StoreDelegationDeed).</summary>
internal sealed class FakeDelegationDocumentStore : IDelegationDocumentStore
{
    public ConcurrentDictionary<Guid, StoredDelegationDeed> Stored { get; } = new();

    public ConcurrentQueue<Guid> Calls { get; } = new();

    public string SignatureStatus { get; set; } = "valid";

    public Task<StoredDelegationDeed> StoreAsync(
        Guid delegationId, Guid principalCitizenId, byte[] content, string? mimeType, string? fileName, string idempotencyKey,
        CancellationToken cancellationToken)
    {
        Calls.Enqueue(delegationId);
        var stored = new StoredDelegationDeed(
            "delegation-deeds/" + delegationId.ToString("D") + "/" + idempotencyKey[..32] + ".pdf",
            SHA256.HashData(content),
            SignatureStatus);
        Stored[delegationId] = stored;
        return Task.FromResult(stored);
    }
}

/// <summary>Tra thửa và chủ sử dụng giả (thay land-parcel-service).</summary>
internal sealed class FakeDelegationParcels : IParcelDirectory
{
    public ConcurrentDictionary<string, ParcelOwnership> Parcels { get; } = new(StringComparer.Ordinal);

    public Task<ParcelOwnership?> FindByCodeAsync(string parcelCode, CancellationToken cancellationToken) =>
        Task.FromResult(Parcels.TryGetValue(parcelCode, out var parcel) ? parcel : null);
}
