using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Gddd.Outbox;
using Gddd.Testing;
using Grpc.Net.Client;
using Identity.Api;
using Identity.Api.Security;
using Identity.Application;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Identity.Integration.Tests;

/// <summary>Dữ liệu giả lập. Không phải cán bộ, chi nhánh hay mã phường, xã thật của TP Cần Thơ.</summary>
internal static class TestData
{
    public const string WardA1 = "99001";
    public const string WardA2 = "99002";
    public const string WardB1 = "99101";
    public const string Pepper = "muoi-chi-dung-cho-kiem-thu-0001";
    public const string PiiKey = "khoa-chi-dung-cho-kiem-thu-0001";
    public const string IpHashKey = "muoi-ip-chi-dung-cho-kiem-thu-01";
    public const string RedirectUri = "https://cong-cong-dan.test/dang-nhap/xong";

    public static readonly Guid BranchA = Guid.Parse("0193b7c2-0000-7000-8000-0000000000b1");
    public static readonly Guid BranchB = Guid.Parse("0193b7c2-0000-7000-8000-0000000000b2");

    public static readonly OfficerSeed Admin = new(Guid.Parse("0193b7c2-0000-7000-8000-0000000000a1"), "quan-tri-gia-lap", "kc-admin", "system_admin", null, null);
    public static readonly OfficerSeed LeaderA = new(Guid.Parse("0193b7c2-0000-7000-8000-0000000000a2"), "lanh-dao-a", "kc-leader-a", "unit_leader", BranchA, "branch");
    public static readonly OfficerSeed VerifierA = new(Guid.Parse("0193b7c2-0000-7000-8000-0000000000a3"), "xac-thuc-a", "kc-verifier-a", "verification_officer", BranchA, WardA1);
    public static readonly OfficerSeed VerifierB = new(Guid.Parse("0193b7c2-0000-7000-8000-0000000000a4"), "xac-thuc-b", "kc-verifier-b", "verification_officer", BranchB, WardB1);
    public static readonly OfficerSeed LeaderA2 = new(Guid.Parse("0193b7c2-0000-7000-8000-0000000000a5"), "lanh-dao-a2", "kc-leader-a2", "unit_leader", BranchA, "branch");

    public static readonly OfficerSeed[] Officers = [Admin, LeaderA, VerifierA, VerifierB, LeaderA2];
}

/// <summary>Một cán bộ giả lập. <paramref name="Scope"/>: null (không phạm vi), "branch" hoặc mã phường, xã.</summary>
internal sealed record OfficerSeed(Guid Id, string Username, string ExternalId, string Role, Guid? Branch, string? Scope);

/// <summary>
/// identity-service chạy trong tiến trình kiểm thử (TestServer) trên PostgreSQL 16 + PostGIS thật (db/ nạp bằng
/// db/nap-thu.sh, kết nối bằng svc_identity, CSDL kiểm thử của Testcontainers, cổng ngẫu nhiên). Keycloak là JWKS
/// giả và client giả; Kafka thay bằng bộ phát sự kiện giả của outbox.
/// </summary>
public sealed class IdentityAppFixture : IAsyncLifetime
{
    private WebApplication? _app;

    public PostgresDatabase Database { get; } = new();

    public HttpClient Client { get; private set; } = null!;

    public GrpcChannel Channel { get; private set; } = null!;

    internal FakeKeycloakAdmin KeycloakAdmin { get; } = new();

    internal FakeKeycloakTokens KeycloakTokens { get; } = new();

    internal FakeEventPublisher Events { get; } = new();

    internal FakeCitizenSessions CitizenSessions { get; } = new();

    /// <summary>SettingService giả của transaction-service (chưa hiện thực RPC này, task T2.C5).</summary>
    internal FakeSettingSource Settings { get; } = new();

    /// <summary>CaseAccessService.HasOpenCases giả (task T4.2).</summary>
    internal FakeOpenCases OpenCases { get; } = new();

    /// <summary>CaseAccessService.GetCaseAccessContext giả (QT-PR14, task T4.9).</summary>
    internal FakeCaseReferences CaseReferences { get; } = new();

    internal FakeDelegationDocumentStore DelegationDocs { get; } = new();

    internal FakeDelegationParcels DelegationParcels { get; } = new();

    public IServiceProvider Services => _app!.Services;

    public async ValueTask InitializeAsync()
    {
        await Database.InitializeAsync();
        await SeedAsync();
        var connection = await Database.ConnectionStringForRoleAsync("svc_identity");

        _app = Program.Build(
            [],
            builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Identity"] = connection,
                    ["Gddd:Observability:UseOtlpExporter"] = "false",
                    ["Gddd:Outbox:BootstrapServers"] = "kafka.invalid:9092",
                    ["Gddd:Outbox:ClientId"] = "identity-service-test",
                    ["Gddd:Outbox:PollInterval"] = "00:00:00.200",
                    ["Gddd:Grpc:LandParcelService"] = "http://land-parcel.invalid",
                    ["Gddd:Grpc:TransactionService"] = "http://transaction.invalid",
                    ["Gddd:Grpc:DocumentService"] = "http://document.invalid",
                    ["Gddd:SettingEvents:Enabled"] = "false",
                    // Kiểm thử gọi PrivacyDeadlineWorker.RunOnceAsync trực tiếp thay vì chờ chu kỳ.
                    ["Gddd:PrivacyDeadline:Enabled"] = "false",
                    ["Gddd:Auth:Officers:Authority"] = FakeRealms.Issuer("officers"),
                    ["Gddd:Auth:Officers:RequireHttpsMetadata"] = "false",
                    ["Gddd:Auth:Officers:Audience"] = FakeRealms.OfficerAudience,
                    ["Gddd:Auth:Citizens:Audience"] = FakeRealms.CitizenAudience,
                    ["Gddd:Auth:CitizenIdTokenAudience"] = FakeRealms.CitizenClientId,
                    ["Gddd:Auth:Citizens:Authority"] = FakeRealms.Issuer("citizens"),
                    ["Gddd:Auth:Citizens:RequireHttpsMetadata"] = "false",
                    ["Gddd:CitizenLogin:AllowedRedirectUris:0"] = TestData.RedirectUri,
                    ["GDDD_NATIONAL_ID_PEPPER"] = TestData.Pepper,
                    ["GDDD_PII_ENCRYPTION_KEY"] = TestData.PiiKey,
                    ["GDDD_IP_HASH_KEY"] = TestData.IpHashKey,
                });
            },
            services =>
            {
                foreach (var scheme in new[] { IdentityAuthOptions.OfficerScheme, IdentityAuthOptions.CitizenScheme })
                {
                    services.Configure<JwtBearerOptions>(scheme, o => o.BackchannelHttpHandler = FakeRealms.Instance);
                }

                services.AddSingleton<IKeycloakAdmin>(KeycloakAdmin);
                services.AddSingleton<IKeycloakTokens>(KeycloakTokens);
                services.AddSingleton<ICitizenSessions>(CitizenSessions);
                services.AddSingleton<ISettingSource>(Settings);
                services.AddSingleton<IOpenCaseLookup>(OpenCases);
                services.AddSingleton<ICaseReferenceLookup>(CaseReferences);
                services.AddSingleton<IEventPublisher>(Events);
                services.AddSingleton<IAdminUnitDirectory, FakeAdminUnits>();
                services.AddSingleton<IDelegationDocumentStore>(DelegationDocs);
                services.AddSingleton<IParcelDirectory>(DelegationParcels);
                services.AddSingleton<IStartupFilter, TestClientIpFilter>();
                services.AddSingleton<Identity.Api.Grpc.IGrpcCallerResolver, HeaderCallerResolver>();
            });
        await _app.StartAsync();
        var server = _app.GetTestServer();
        Client = server.CreateClient();
        Channel = GrpcChannel.ForAddress(server.BaseAddress, new GrpcChannelOptions { HttpHandler = server.CreateHandler() });
    }

    /// <summary>Token realm cán bộ của một cán bộ giả lập, mỗi lần gọi một sid mới trừ khi truyền sid.</summary>
    public static string OfficerToken(string externalId, string? sid = null) => FakeRealms.Instance.Mint("officers",
    [
        new Claim("sub", externalId),
        new Claim("sid", sid ?? "sid-" + Guid.NewGuid().ToString("N")),
        new Claim("auth_time", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture), ClaimValueTypes.Integer64),
        new Claim("preferred_username", externalId),
    ]);

    public Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? token, JsonObject? body = null, Action<HttpRequestMessage>? configure = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        configure?.Invoke(request);
        return Client.SendAsync(request);
    }

    /// <summary>Chạy SQL bằng siêu người dùng (dựng dữ liệu giả lập, đọc kiểm).</summary>
    public async Task<object?> ScalarAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(Database.ConnectionString);
        await connection.OpenAsync();
#pragma warning disable CA2100 // SQL cố định trong kiểm thử, tham số truyền riêng.
        await using var command = new NpgsqlCommand(sql, connection);
#pragma warning restore CA2100
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return await command.ExecuteScalarAsync();
    }

    /// <summary>Chờ outbox phát sự kiện thoả điều kiện.</summary>
    internal async Task<JsonObject> WaitForEventAsync(string eventName, Func<JsonObject, bool> match)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            var found = Events.Envelopes(eventName).FirstOrDefault(match);
            if (found is not null)
            {
                return found;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException("Không thấy sự kiện " + eventName);
    }

    public async ValueTask DisposeAsync()
    {
        Client?.Dispose();
        Channel?.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        await Database.DisposeAsync();
    }

    private async Task SeedAsync()
    {
        await ScalarAsync("""
            SET search_path TO identity, common, public;
            INSERT INTO registry_branch (id, branch_code, name, region_no) VALUES
              ('0193b7c2-0000-7000-8000-0000000000b1', 'GL-A', 'Chi nhánh giả lập A', 1),
              ('0193b7c2-0000-7000-8000-0000000000b2', 'GL-B', 'Chi nhánh giả lập B', 2);
            INSERT INTO registry_branch_coverage (branch_id, admin_unit_code, valid_from) VALUES
              ('0193b7c2-0000-7000-8000-0000000000b1', '99001', current_date - 365),
              ('0193b7c2-0000-7000-8000-0000000000b1', '99002', current_date - 365),
              ('0193b7c2-0000-7000-8000-0000000000b2', '99101', current_date - 365);
            """);
        foreach (var o in TestData.Officers)
        {
            await ScalarAsync(
                """
                SET search_path TO identity, common, public;
                INSERT INTO officer (id, username, full_name, email, unit_name, registry_branch_id, external_id, account_valid_to)
                VALUES (@id, @username, 'Cán bộ giả lập', @username || '@vpdk.test', 'Đơn vị giả lập', @branch, @external, current_date + 180);
                INSERT INTO officer_role (officer_id, role_code, valid_from) VALUES (@id, @role, current_date - 30);
                INSERT INTO officer_assigned_case_type (officer_id, case_type)
                SELECT @id, t FROM unnest(enum_range(NULL::common.case_type)) AS t;
                """,
                ("id", o.Id), ("username", o.Username), ("branch", (object?)o.Branch ?? DBNull.Value), ("external", o.ExternalId), ("role", o.Role));
            if (o.Scope is not null)
            {
                var isBranch = o.Scope == "branch";
                await ScalarAsync(
                    """
                    INSERT INTO identity.officer_data_scope (officer_id, scope_kind, admin_unit_code, registry_branch_id, valid_from)
                    VALUES (@id, @kind, @unit, @branch, current_date - 30);
                    """,
                    ("id", o.Id), ("kind", isBranch ? "branch" : "admin_unit"), ("unit", isBranch ? DBNull.Value : (object)o.Scope),
                    ("branch", isBranch ? (object)o.Branch!.Value : DBNull.Value));
            }
        }
    }

    /// <summary>TestServer không có địa chỉ kết nối; lấy từ header X-Test-Client-Ip (chỉ trong kiểm thử).</summary>
    private sealed class TestClientIpFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((HttpContext context, RequestDelegate nextDelegate) =>
            {
                var header = context.Request.Headers["X-Test-Client-Ip"].ToString();
                context.Connection.RemoteIpAddress = IPAddress.TryParse(header, out var ip) ? ip : IPAddress.Parse("10.80.12.34");
                return nextDelegate(context);
            });
            next(app);
        };
    }
}

[CollectionDefinition(Name)]
public sealed class IdentityAppGroup : ICollectionFixture<IdentityAppFixture>
{
    public const string Name = "identity-app";
}
