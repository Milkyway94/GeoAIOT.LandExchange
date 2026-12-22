using System.Net.Http.Headers;
using System.Security.Claims;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Gddd.Identity.V1;
using Gddd.Testing;
using LandParcel.Api.Auth;
using LandParcel.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Testcontainers.Kafka;

[assembly: AssemblyFixture(typeof(LandParcel.IntegrationTests.ServiceFixture))]

namespace LandParcel.IntegrationTests;

/// <summary>
/// Hạ tầng thật cho cả bộ kiểm thử: PostgreSQL 16 + PostGIS (nạp db/ bằng db/nap-thu.sh), Kafka,
/// Elasticsearch 8. Service chạy bằng tài khoản svc_land_parcel (lớp 2 có hiệu lực). Mọi container do
/// Testcontainers tạo với cổng ngẫu nhiên và xoá khi xong.
/// </summary>
public sealed class ServiceFixture : IAsyncLifetime
{
    public const string ElasticsearchImage = "docker.elastic.co/elasticsearch/elasticsearch:8.17.4";
    public const string Audience = "land-parcel-service";
    public const string IndexName = "gddd-public-land-parcel-test";

    private readonly KafkaContainer _kafka = new KafkaBuilder("apache/kafka:3.7.2").Build();

    private readonly IContainer _elasticsearch = new ContainerBuilder(ElasticsearchImage)
        .WithEnvironment("discovery.type", "single-node")
        .WithEnvironment("xpack.security.enabled", "false")
        .WithEnvironment("ES_JAVA_OPTS", "-Xms512m -Xmx512m")
        .WithPortBinding(9200, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(9200).ForPath("/_cluster/health")))
        .Build();

    private readonly SymmetricSecurityKey _signingKey = new(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

    public PostgresDatabase Database { get; } = new();

    public FakeOfficerAccess Officers { get; } = new();

    public FakeIlisLandUsers LandUsers { get; } = new();

    public FakeScanStore Scans { get; } = new();

    public FakeCitizens Citizens { get; } = new();

    /// <summary>document-service và integration-gateway giả lập qua gRPC thật (TestServer).</summary>
    public FakeGrpcServers Grpc { get; private set; } = null!;

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public string KafkaBootstrap => _kafka.GetBootstrapAddress();

    public Uri ElasticsearchUrl => new($"http://{_elasticsearch.Hostname}:{_elasticsearch.GetMappedPublicPort(9200)}/");

    public string ServiceConnectionString { get; private set; } = string.Empty;

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(Database.InitializeAsync().AsTask(), _kafka.StartAsync(), _elasticsearch.StartAsync());
        Grpc = await FakeGrpcServers.StartAsync();
        await using (var connection = new NpgsqlConnection(Database.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(Seed.Sql, connection);
            await command.ExecuteNonQueryAsync();
        }

        ServiceConnectionString = await Database.ConnectionStringForRoleAsync("svc_land_parcel");
        using (var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = KafkaBootstrap }).Build())
        {
            await admin.CreateTopicsAsync(
                new[] { "gddd.domain.sync", "gddd.domain.parcel", "gddd.domain.audit", "gddd.domain.ilis", "gddd.domain.restriction" }.Select(t => new TopicSpecification { Name = t, NumPartitions = 1, ReplicationFactor = 1 }));
        }

        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(ConfigureHost);
        _ = Factory.Server; // khởi động host (bộ tiêu thụ, relay outbox, dựng chỉ mục)
    }

    private void ConfigureHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:LandParcel", ServiceConnectionString);
        builder.UseSetting("Gddd:Outbox:BootstrapServers", KafkaBootstrap);
        builder.UseSetting("Gddd:Outbox:PollInterval", "00:00:00.200");
        builder.UseSetting("Consumers:GroupId", "land-parcel-service-test");
        builder.UseSetting("Consumers:RetryDelay", "00:00:01");
        builder.UseSetting("Elasticsearch:Url", ElasticsearchUrl.AbsoluteUri);
        builder.UseSetting("Elasticsearch:PublicParcelIndex", IndexName);
        builder.UseSetting("Identity:GrpcAddress", "http://identity.invalid");
        builder.UseSetting("IntegrationGateway:GrpcAddress", "http://integration-gateway.invalid");
        builder.UseSetting("IntegrationGateway:AvailabilityCacheDuration", "00:00:00"); // mỗi yêu cầu hỏi gateway giả lập
        builder.UseSetting("Document:GrpcAddress", "http://document-service.invalid");
        builder.UseSetting("Observability:UseOtlpExporter", "false");
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider, ErrorFileLoggerProvider>();
            services.RemoveAll<IOfficerAccessProvider>();
            services.AddSingleton<IOfficerAccessProvider>(Officers);
            services.RemoveAll<ICitizenResolver>();
            services.AddSingleton<ICitizenResolver>(Citizens);
            services.RemoveAll<LandParcel.Application.ICitizenDirectory>();
            services.AddSingleton<LandParcel.Application.ICitizenDirectory>(Citizens);
            // Client gRPC thật tới máy chủ giả lập: kiểm cả thông điệp gửi đi và cách đổi mã lỗi gRPC.
            services.RemoveAll<Gddd.Document.V1.DocumentService.DocumentServiceClient>();
            services.AddSingleton(new Gddd.Document.V1.DocumentService.DocumentServiceClient(Grpc.Channel));
            services.RemoveAll<Gddd.Integrationgateway.V1.IlisService.IlisServiceClient>();
            services.AddSingleton(new Gddd.Integrationgateway.V1.IlisService.IlisServiceClient(Grpc.Channel));
            services.RemoveAll<LandParcel.Application.IIlisLandUserSource>();
            services.AddSingleton<LandParcel.Application.IIlisLandUserSource>(LandUsers);
            services.RemoveAll<LandParcel.Application.IRestrictionScanStore>();
            services.AddSingleton<LandParcel.Application.IRestrictionScanStore>(Scans);
            foreach (var scheme in new[] { AuthOptions.OfficerScheme, AuthOptions.CitizenScheme })
            {
                services.PostConfigure<JwtBearerOptions>(scheme, o =>
                {
                    o.Authority = null;
                    o.Configuration = new OpenIdConnectConfiguration();
                    o.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidIssuer = "test-" + scheme,
                        ValidAudience = Audience,
                        IssuerSigningKey = _signingKey,
                    };
                });
            }
        });
    }

    /// <summary>
    /// Token thử cho realm <paramref name="scheme"/>: cán bộ mang sub = officer.external_id (giả lập) và sid; công
    /// dân mang vneid_subject_id. Không mang mã nội bộ: service tra qua identity-service (giả lập).
    /// </summary>
    public string Token(string scheme, Guid id, string sid = "sid-active")
    {
        Claim[] claims = scheme == AuthOptions.OfficerScheme
            ? [new Claim("sub", FakeOfficerAccess.ExternalId(id)), new Claim("sid", sid)]
            : [new Claim("sub", "keycloak-" + id.ToString("N")), new Claim("vneid_subject_id", FakeCitizens.Subject(id))];
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "test-" + scheme,
            Audience = Audience,
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddMinutes(10),
            SigningCredentials = new SigningCredentials(_signingKey, SecurityAlgorithms.HmacSha256),
        });
    }

    public HttpClient Client(string? scheme = null, Guid? id = null)
    {
        var client = Factory.CreateClient();
        if (scheme is not null && id is { } value)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(scheme, value));
        }

        return client;
    }

    public HttpClient Officer(Guid officerId) => Client(AuthOptions.OfficerScheme, officerId);

    public HttpClient Citizen(Guid citizenId) => Client(AuthOptions.CitizenScheme, citizenId);

    /// <summary>Đọc bằng siêu người dùng để kiểm kết quả (không qua service).</summary>
    public async Task<T?> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(Database.ConnectionString);
        await connection.OpenAsync();
#pragma warning disable CA2100 // câu lệnh cố định trong kiểm thử, giá trị đi qua tham số
        await using var command = new NpgsqlCommand(sql, connection);
#pragma warning restore CA2100
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        var result = await command.ExecuteScalarAsync();
        return result is null or DBNull ? default : (T)result;
    }

    public async ValueTask DisposeAsync()
    {
        if (Factory is not null)
        {
            await Factory.DisposeAsync();
        }

        if (Grpc is not null)
        {
            await Grpc.DisposeAsync();
        }

        await Task.WhenAll(Database.DisposeAsync().AsTask(), _kafka.DisposeAsync().AsTask(), _elasticsearch.DisposeAsync().AsTask());
    }
}

/// <summary>Giả lập identity-service AccessService: ngữ cảnh truy cập của cán bộ thử (dữ liệu giả lập).</summary>
public sealed class FakeOfficerAccess : IOfficerAccessProvider
{
    public static readonly Guid OfficerTa = Guid.Parse("0195f000-0000-7000-8000-0000000000a1");
    public static readonly Guid OfficerNk = Guid.Parse("0195f000-0000-7000-8000-0000000000a2");
    public static readonly Guid OfficerCity = Guid.Parse("0195f000-0000-7000-8000-0000000000a3");
    public static readonly Guid OfficerNoPermission = Guid.Parse("0195f000-0000-7000-8000-0000000000a4");
    public static readonly Guid OfficerLocked = Guid.Parse("0195f000-0000-7000-8000-0000000000a5");
    public static readonly Guid OfficerReceivingTa = Guid.Parse("0195f000-0000-7000-8000-0000000000a6");

    private static readonly string[] ReadPermissions = ["parcel.read", "admin_unit_mapping.read"];

    // docs/06 và db/identity: restriction.create, restriction.release, parcel.sync.trigger của verification_officer, unit_leader.
    private static readonly string[] VerifierPermissions = [.. ReadPermissions, "restriction.create", "restriction.release", "parcel.sync.trigger"];

    private readonly Dictionary<Guid, GetOfficerAccessContextResponse> _officers = new()
    {
        [OfficerTa] = Build(OfficerTa, "verification_officer", VerifierPermissions, false, ["92TA"]),
        [OfficerNk] = Build(OfficerNk, "verification_officer", VerifierPermissions, false, ["92NK"]),
        [OfficerReceivingTa] = Build(OfficerReceivingTa, "receiving_officer", ["parcel.read"], false, ["92TA"]),
        [OfficerCity] = Build(OfficerCity, "unit_leader",
            [.. VerifierPermissions, "parcel.admin_unit.resolve", "admin_unit_mapping.update", "admin_unit_mapping.import"], true, []),
        [OfficerNoPermission] = Build(OfficerNoPermission, "receiving_officer", [], false, ["92TA"]),
        [OfficerLocked] = Build(OfficerLocked, "verification_officer", ReadPermissions, false, ["92TA"], AccountStatus.Locked),
    };

    /// <summary>Phiên đã thu hồi (giả lập).</summary>
    public const string RevokedSid = "sid-revoked";

    public static string ExternalId(Guid officerId) => "external-" + officerId.ToString("N");

    public Task<GetOfficerAccessContextResponse> GetAsync(Guid officerId, CancellationToken cancellationToken) =>
        _officers.TryGetValue(officerId, out var value)
            ? Task.FromResult(value)
            : throw new Gddd.Errors.GdddException(Gddd.Errors.ErrorCodes.AuthRequired);

    public async Task<OfficerAccessLookup> GetByExternalIdAsync(string externalId, string? sid, CancellationToken cancellationToken)
    {
        var id = externalId.StartsWith("external-", StringComparison.Ordinal) && Guid.TryParseExact(externalId["external-".Length..], "N", out var g)
            ? g
            : throw new Gddd.Errors.GdddException(Gddd.Errors.ErrorCodes.AuthRequired);
        var access = await GetAsync(id, cancellationToken);
        return new OfficerAccessLookup(access, sid is null ? null : sid != RevokedSid);
    }

    private static GetOfficerAccessContextResponse Build(
        Guid id, string role, string[] permissions, bool cityWide, string[] units, AccountStatus status = AccountStatus.Active)
    {
        var response = new GetOfficerAccessContextResponse
        {
            OfficerId = id.ToString("D"),
            AccountStatus = status,
            IsCityWide = cityWide,
            CanViewCaseContent = true,
        };
        if (status == AccountStatus.Active)
        {
            response.Roles.Add(new OfficerRole { RoleCode = role });
            response.PermissionCodes.AddRange(permissions);
            response.EffectiveAdminUnitCodes.AddRange(units);
        }

        return response;
    }
}

/// <summary>
/// Giả lập document-service StoreRestrictionScan (không gọi kho tệp): ghi lại khoá trả về và độ dài đã nhận.
/// </summary>
public sealed class FakeScanStore : LandParcel.Application.IRestrictionScanStore
{
    public System.Collections.Concurrent.ConcurrentDictionary<string, int> Stored { get; } = new(StringComparer.Ordinal);

    public Task<string> StoreAsync(Guid restrictionId, Guid parcelId, LandParcel.Application.ScanUpload file, Guid enteredByOfficerId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        var key = $"restriction-scans/{parcelId:D}/{restrictionId:D}/{file.Sha256Hex()}";
        Stored[key] = file.Content.Length;
        return Task.FromResult(key);
    }
}

/// <summary>
/// Giả lập identity-service ResolveCitizenBySubject và ResolveCitizenByNationalId theo băm (dữ liệu giả lập). Băm số
/// định danh của công dân chỉ trả khi kiểm thử đăng ký trong <see cref="NationalIdHashes"/> (docs/04 QT-P1a).
/// </summary>
public sealed class FakeCitizens : ICitizenResolver, LandParcel.Application.ICitizenDirectory
{
    public static string Subject(Guid citizenId) => "vneid-" + citizenId.ToString("N");

    /// <summary>citizen.id → national_id_hash trả ở ResolveCitizenBySubject.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<Guid, byte[]> NationalIdHashes { get; } = new();

    /// <summary>Băm (hex) không tra được vì identity-service giả lập "không gọi được".</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, bool> UnavailableHashes { get; } = new(StringComparer.Ordinal);

    public Task<CitizenIdentity> ResolveAsync(string vneidSubjectId, CancellationToken cancellationToken) =>
        vneidSubjectId.StartsWith("vneid-", StringComparison.Ordinal) && Guid.TryParseExact(vneidSubjectId["vneid-".Length..], "N", out var id)
            ? Task.FromResult(new CitizenIdentity(id, true, NationalIdHashes.GetValueOrDefault(id)))
            : throw new Gddd.Errors.GdddException(Gddd.Errors.ErrorCodes.AuthRequired);

    public Task<Guid?> FindCitizenIdByNationalIdHashAsync(byte[] nationalIdHash, CancellationToken cancellationToken)
    {
        if (UnavailableHashes.ContainsKey(Convert.ToHexString(nationalIdHash)))
        {
            throw new Gddd.Errors.GdddException(Gddd.Errors.ErrorCodes.IntegrationUnavailable);
        }

        var match = NationalIdHashes.FirstOrDefault(kv => kv.Value.AsSpan().SequenceEqual(nationalIdHash));
        return Task.FromResult(match.Value is null ? null : (Guid?)match.Key);
    }
}

/// <summary>Ghi lỗi phía service ra tệp server-errors.log cạnh tệp kiểm thử để chẩn đoán khi kiểm thử hỏng.</summary>
public sealed class ErrorFileLoggerProvider : Microsoft.Extensions.Logging.ILoggerProvider
{
    private static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "server-errors.log");
    private static readonly Lock Gate = new();

    public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => new FileLogger(categoryName);

    public void Dispose()
    {
    }

    private sealed class FileLogger(string category) : Microsoft.Extensions.Logging.ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => logLevel >= Microsoft.Extensions.Logging.LogLevel.Warning;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            lock (Gate)
            {
                File.AppendAllText(FilePath, $"{DateTime.UtcNow:O} {logLevel} {category}: {formatter(state, exception)}\n{exception}\n");
            }
        }
    }
}
