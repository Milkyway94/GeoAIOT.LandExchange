using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Gddd.Document.V1;
using Gddd.Identity.V1;
using Gddd.Reporting.Api;
using Gddd.Testing;
using Gddd.Transaction.V1;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.Kafka;

namespace Gddd.Reporting.Integration.Tests;

/// <summary>Cán bộ và mã giả lập của kiểm thử tích hợp (không phải cán bộ, phường xã thật).</summary>
internal static class TestData
{
    public const string Issuer = "gddd-test-issuer";
    public const string Audience = "reporting-service-test";
    public const string WardA = "GL001";
    public const string WardB = "GL002";
    public const string LegacyProvince = "GL-CU-1";

    public static readonly Guid StatsCity = Guid.Parse("0193b7c2-0000-7000-8000-0000000000d1");
    public static readonly Guid StatsWard = Guid.Parse("0193b7c2-0000-7000-8000-0000000000d2");
    public static readonly Guid Leader = Guid.Parse("0193b7c2-0000-7000-8000-0000000000d3");
    public static readonly Guid Admin = Guid.Parse("0193b7c2-0000-7000-8000-0000000000d4");
    public static readonly Guid NoPermission = Guid.Parse("0193b7c2-0000-7000-8000-0000000000d5");
    public static readonly Guid Locked = Guid.Parse("0193b7c2-0000-7000-8000-0000000000d6");
    public static readonly Guid DataQuality = Guid.Parse("0193b7c2-0000-7000-8000-0000000000d7");
    public static readonly Guid Branch = Guid.Parse("00000000-0000-4000-8000-0000000b0001");
}

/// <summary>
/// reporting-service chạy trong tiến trình kiểm thử (TestServer) trên PostgreSQL 16 + PostGIS thật (db/ nạp bằng
/// db/nap-thu.sh, kết nối bằng svc_reporting), Kafka thật (outbox và Data Lake), ClickHouse 24.8 thật (bảng báo cáo dựng
/// từ infra/etl/dbt/mart-columns.txt, nạp DỮ LIỆU GIẢ LẬP) và MinIO thật (tệp kết xuất, Data Lake). identity-service,
/// transaction-service, document-service là client gRPC giả lập.
/// </summary>
public sealed class ReportingAppFixture : IAsyncLifetime
{
    public const string ClickHouseImage = "clickhouse/clickhouse-server:24.8-alpine";
    public const string MinioImage = "cgr.dev/chainguard/minio@sha256:8f5871e8b468f4495c6c25abd7823e8b41dd8e74eb3c6befc0447a22bcb24ad5";

    private static readonly SymmetricSecurityKey SigningKey = new(Encoding.UTF8.GetBytes(Convert.ToHexString(Guid.NewGuid().ToByteArray()) + "khoa-ky-chi-dung-cho-kiem-thu"));
    private static readonly string ClickHousePassword = "ch-" + Convert.ToHexString(Guid.NewGuid().ToByteArray());
    private static readonly string MinioPassword = "minio-" + Convert.ToHexString(Guid.NewGuid().ToByteArray());

    private readonly KafkaContainer _kafka = new KafkaBuilder("apache/kafka:3.7.2").Build();

    private readonly IContainer _clickHouse = new ContainerBuilder(ClickHouseImage)
        .WithEnvironment("CLICKHOUSE_USER", "t41")
        .WithEnvironment("CLICKHOUSE_PASSWORD", ClickHousePassword)
        .WithEnvironment("CLICKHOUSE_DEFAULT_ACCESS_MANAGEMENT", "1")
        .WithPortBinding(8123, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8123).ForPath("/ping")))
        .Build();

    private readonly IContainer _minio = new ContainerBuilder(MinioImage)
        .WithCommand("server", "/data")
        .WithEnvironment("MINIO_ROOT_USER", "t41minio")
        .WithEnvironment("MINIO_ROOT_PASSWORD", MinioPassword)
        .WithPortBinding(9000, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(9000).ForPath("/minio/health/live")))
        .Build();

    private WebApplication? _app;

    public PostgresDatabase Database { get; } = new();

    public FakeAccessClient Access { get; } = new();

    public FakeSettingClient Settings { get; } = new();

    public FakeDocumentClient Documents { get; } = new();

    public FakeCaseExportClient CaseExports { get; } = new();

    public string KafkaBootstrap => _kafka.GetBootstrapAddress();

    public Uri ClickHouseEndpoint => new($"http://{_clickHouse.Hostname}:{_clickHouse.GetMappedPublicPort(8123)}");

    public Uri MinioEndpoint => new($"http://{_minio.Hostname}:{_minio.GetMappedPublicPort(9000)}");

    public ClickHouseSeed ClickHouse { get; private set; } = null!;

    public HttpClient Client { get; private set; } = null!;

    public IServiceProvider Services => _app!.Services;

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(Database.InitializeAsync().AsTask(), _kafka.StartAsync(), _clickHouse.StartAsync(), _minio.StartAsync());
        var connection = await Database.ConnectionStringForRoleAsync("svc_reporting");
        ClickHouse = new ClickHouseSeed(ClickHouseEndpoint, "t41", ClickHousePassword);
        await ClickHouse.CreateMartsAsync();
        await ClickHouse.SeedAsync();

        AddOfficers();
        _app = Program.Build(
            [],
            builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Reporting"] = connection,
                    ["Gddd:Observability:UseOtlpExporter"] = "false",
                    ["Gddd:Outbox:BootstrapServers"] = KafkaBootstrap,
                    ["Gddd:Outbox:ClientId"] = "reporting-service-test",
                    ["Gddd:Outbox:PollInterval"] = "00:00:00.200",
                    ["Gddd:Grpc:IdentityService"] = "http://identity.invalid",
                    ["Gddd:Grpc:TransactionService"] = "http://transaction.invalid",
                    ["Gddd:Grpc:DocumentService"] = "http://document.invalid",
                    ["Gddd:Auth:Audience"] = TestData.Audience,
                    ["Gddd:LegacyProvinceNames:" + TestData.LegacyProvince] = "Tỉnh giả lập cũ",
                    ["ClickHouse:Endpoint"] = ClickHouseEndpoint.ToString(),
                    ["ClickHouse:User"] = "t41",
                    ["ClickHouse:Password"] = ClickHousePassword,
                    ["Storage:Endpoint"] = MinioEndpoint.ToString(),
                    ["Storage:AccessKey"] = "t41minio",
                    ["Storage:SecretKey"] = MinioPassword,
                    ["Reporting:Lake:FlushInterval"] = "00:00:01",
                    ["Reporting:Lake:RetryDelay"] = "00:00:01",
                    ["Reporting:Jobs:ExportInterval"] = "00:00:01",
                });
            },
            services =>
            {
                services.AddSingleton<ILoggerProvider, CapturedLog>();
                services.AddSingleton<AccessService.AccessServiceClient>(Access);
                services.AddSingleton<SettingService.SettingServiceClient>(Settings);
                services.AddSingleton<DocumentService.DocumentServiceClient>(Documents);
                services.AddSingleton<CaseExportService.CaseExportServiceClient>(CaseExports);
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
                {
                    o.Authority = null;
                    o.TokenValidationParameters.ValidIssuer = TestData.Issuer;
                    o.TokenValidationParameters.ValidAudience = TestData.Audience;
                    o.TokenValidationParameters.IssuerSigningKey = SigningKey;
                });
            });
        await _app.StartAsync();
        Client = _app.GetTestServer().CreateClient();
    }

    private void AddOfficers()
    {
        string[] read = ["report.read"];
        Add(new FakeOfficer(TestData.StatsCity, "statistics_officer", true, [], false,
            [.. read, "export.small", "export.large", "case.list", "periodic_report.read", "periodic_report.prepare", "periodic_report.schedule.update",
             "data_quality.read", "data_quality.threshold.update"]));
        Add(new FakeOfficer(TestData.StatsWard, "statistics_officer", false, [TestData.WardA], false, [.. read, "export.small", "case.list"]));
        Add(new FakeOfficer(TestData.Leader, "unit_leader", true, [], true,
            [.. read, "export.approve", "periodic_report.read", "periodic_report.finalize"]));
        // Luật 9: system_admin có thể được gán report.read nhưng không có địa bàn, nên không thấy số liệu hồ sơ nào.
        Add(new FakeOfficer(TestData.Admin, "system_admin", false, [], false, [.. read]));
        Add(new FakeOfficer(TestData.NoPermission, "receiving_officer", false, [TestData.WardA], true, ["case.read"]));
        Add(new FakeOfficer(TestData.Locked, "locked", true, [], false, [.. read]));
        Add(new FakeOfficer(TestData.DataQuality, "verification_officer", true, [], false, [.. read, "data_quality.read", "data_quality.resolve", "export.small"]));
    }

    private void Add(FakeOfficer officer) => Access.Officers[officer.Id] = officer;

    public static AuthenticationHeaderValue Bearer(Guid officerId, string sid = "phien-gia-lap", string audience = TestData.Audience)
    {
        var handler = new JsonWebTokenHandler();
        var token = handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = TestData.Issuer,
            Audience = audience,
            Expires = DateTime.UtcNow.AddMinutes(10),
            Subject = new ClaimsIdentity([new Claim("sub", "kc-" + officerId.ToString("N")), new Claim("sid", sid)]),
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256),
        });
        return new AuthenticationHeaderValue("Bearer", token);
    }

    public Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, Guid? officer, HttpContent? content = null, Action<HttpRequestMessage>? configure = null)
    {
        var request = new HttpRequestMessage(method, path) { Content = content };
        if (officer is { } id)
        {
            request.Headers.Authorization = Bearer(id);
        }

        configure?.Invoke(request);
        return Client.SendAsync(request);
    }

    /// <summary>Liệt kê đối tượng trong bucket data-lake bằng mc của ảnh MinIO.</summary>
    public async Task<string> ListLakeAsync(string prefix)
    {
        var result = await _minio.ExecAsync(
        [
            "sh", "-c",
            "mc alias set t41 http://127.0.0.1:9000 \"$MINIO_ROOT_USER\" \"$MINIO_ROOT_PASSWORD\" >/dev/null && mc ls -r t41/data-lake/" + prefix,
        ]);
        return result.Stdout;
    }

    public async ValueTask DisposeAsync()
    {
        Client?.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        ClickHouse?.Dispose();
        await ContainerCleanup.DisposeQuietlyAsync(_kafka, "kafka");
        await ContainerCleanup.DisposeQuietlyAsync(_clickHouse, "clickhouse");
        await ContainerCleanup.DisposeQuietlyAsync(_minio, "minio");
        await Database.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class ReportingAppGroup : ICollectionFixture<ReportingAppFixture>
{
    public const string Name = "reporting-app";
}
