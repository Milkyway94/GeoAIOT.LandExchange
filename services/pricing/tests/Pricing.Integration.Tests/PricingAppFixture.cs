using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Nodes;
using Gddd.Identity.V1;
using Gddd.Landparcel.V1;
using Gddd.Pricing.Api;
using Gddd.Testing;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Testcontainers.Kafka;

namespace Gddd.Pricing.Integration.Tests;

/// <summary>Dữ liệu giả lập dùng chung. Không phải mã, giá hay thửa thật của TP Cần Thơ.</summary>
internal static class TestData
{
    public const string Ward = "99001";
    public const string Issuer = "gddd-test-issuer";
    public const string Audience = "pricing-service-test";
    public const string OfficerIdClaim = "officer_id";
    public const string RevokedSidPrefix = "revoked-";
    public const string LegacyProvince = "99";
    public const string LegacyProvinceName = "Tỉnh giả lập cũ";
    public const string AuditTopic = "gddd.domain.audit";

    public static readonly Guid AdminOfficer = Guid.Parse("0193b7c2-0000-7000-8000-0000000000a1");
    public static readonly Guid ClerkOfficer = Guid.Parse("0193b7c2-0000-7000-8000-0000000000a2");
    public static readonly Guid LockedAdmin = Guid.Parse("0193b7c2-0000-7000-8000-0000000000a3");

    /// <summary>Thửa có khai báo vùng Z-01, vị trí 1 (CC-104).</summary>
    public static readonly Guid DeclaredParcel = Guid.Parse("0193b7c2-0000-7000-8000-00000000b001");

    /// <summary>Thửa không có khai báo vùng.</summary>
    public static readonly Guid UndeclaredParcel = Guid.Parse("0193b7c2-0000-7000-8000-00000000b002");

    /// <summary>Thửa loại đất không có hệ số K.</summary>
    public static readonly Guid NoKParcel = Guid.Parse("0193b7c2-0000-7000-8000-00000000b003");

    public const string Key2026 = "kiem-thu-ky-2026";
    public const string Key2027 = "kiem-thu-ky-2027";

    public static JsonObject Period(string name, string validFrom, long price, decimal k) => new()
    {
        ["period_name"] = name,
        ["valid_from"] = validFrom,
        ["legal_basis"] = "Văn bản giả lập dùng cho kiểm thử",
        ["zones"] = new JsonArray(
            new JsonObject { ["zone_code"] = "Z-01", ["name"] = "Vùng giả lập 01", ["admin_unit_code"] = Ward, ["street_name"] = "Đường giả lập" }),
        ["prices"] = new JsonArray(
            new JsonObject { ["zone_code"] = "Z-01", ["land_type_code"] = "ODT", ["position_code"] = "position_1", ["price_per_m2"] = price },
            new JsonObject { ["zone_code"] = "Z-01", ["land_type_code"] = "ODT", ["position_code"] = "position_2", ["price_per_m2"] = price / 2 },
            new JsonObject { ["zone_code"] = "Z-01", ["land_type_code"] = "CLN", ["position_code"] = "position_1", ["price_per_m2"] = price / 10 }),
        ["k_coefficients"] = new JsonArray(new JsonObject { ["land_type_code"] = "ODT", ["coefficient"] = k }),
    };
}

/// <summary>
/// Ứng dụng pricing-service chạy trong tiến trình kiểm thử (TestServer) trên PostgreSQL 16 + PostGIS thật
/// (db/ nạp bằng db/nap-thu.sh, kết nối bằng svc_pricing) và Kafka thật cho outbox. land-parcel-service và
/// identity-service là client gRPC giả lập. Nạp sẵn hai kỳ bảng giá giả lập 2026 và 2027 qua REST.
/// </summary>
public sealed class PricingAppFixture : IAsyncLifetime
{
    private static readonly SymmetricSecurityKey SigningKey = new(Encoding.UTF8.GetBytes(Convert.ToHexString(Guid.NewGuid().ToByteArray()) + "khoa-ky-chi-dung-cho-kiem-thu"));

    private readonly KafkaContainer _kafka = new KafkaBuilder("apache/kafka:3.7.2").Build();
    private static readonly TimeSpan TopicReadyTimeout = TimeSpan.FromSeconds(60);

    private WebApplication? _app;

    public PostgresDatabase Database { get; } = new();

    public string KafkaBootstrap => _kafka.GetBootstrapAddress();

    public HttpClient Client { get; private set; } = null!;

    public GrpcChannel Channel { get; private set; } = null!;

    public IServiceProvider Services => _app!.Services;

    public HttpResponseMessage? Issue2026 { get; private set; }

    public HttpResponseMessage? Issue2027 { get; private set; }

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(Database.InitializeAsync().AsTask(), _kafka.StartAsync());
        await CreateTopicsAsync();
        var connection = await Database.ConnectionStringForRoleAsync("svc_pricing");

        var parcels = new FakeLandParcelClient();
        parcels.Add(Parcel(TestData.DeclaredParcel, "ODT", "100.00"));
        parcels.Add(Parcel(TestData.UndeclaredParcel, "ODT", "100.00"));
        parcels.Add(Parcel(TestData.NoKParcel, "CLN", "100.00"));

        _app = Program.Build(
            [],
            builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Pricing"] = connection,
                    ["Gddd:Observability:UseOtlpExporter"] = "false",
                    ["Gddd:Outbox:BootstrapServers"] = KafkaBootstrap,
                    ["Gddd:Outbox:ClientId"] = "pricing-service-test",
                    ["Gddd:Outbox:PollInterval"] = "00:00:00.200",
                    ["Gddd:Grpc:LandParcelService"] = "http://land-parcel.invalid",
                    ["Gddd:Grpc:IdentityService"] = "http://identity.invalid",
                    ["Gddd:Auth:Audience"] = TestData.Audience,
                    ["Gddd:Auth:OfficerIdClaim"] = TestData.OfficerIdClaim,
                    ["Gddd:LegacyProvinceNames:" + TestData.LegacyProvince] = TestData.LegacyProvinceName,
                    ["Pricing:ZoneDeclarations:Items:0:ParcelId"] = TestData.DeclaredParcel.ToString("D"),
                    ["Pricing:ZoneDeclarations:Items:0:ZoneCode"] = "Z-01",
                    ["Pricing:ZoneDeclarations:Items:0:PositionCode"] = "position_1",
                    ["Pricing:ZoneDeclarations:Items:1:ParcelId"] = TestData.NoKParcel.ToString("D"),
                    ["Pricing:ZoneDeclarations:Items:1:ZoneCode"] = "Z-01",
                    ["Pricing:ZoneDeclarations:Items:1:PositionCode"] = "position_1",
                });
            },
            services =>
            {
                services.AddSingleton<ILoggerProvider, CapturedLog>();
                services.AddSingleton<LandParcelService.LandParcelServiceClient>(parcels);
                services.AddSingleton<AccessService.AccessServiceClient>(new FakeAccessClient());
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
                {
                    o.Authority = null;
                    o.TokenValidationParameters.ValidIssuer = TestData.Issuer;
                    o.TokenValidationParameters.ValidAudience = TestData.Audience;
                    o.TokenValidationParameters.IssuerSigningKey = SigningKey;
                });
            });
        await _app.StartAsync();
        var server = _app.GetTestServer();
        Client = server.CreateClient();
        Channel = GrpcChannel.ForAddress(server.BaseAddress, new GrpcChannelOptions { HttpHandler = server.CreateHandler() });

        Issue2026 = await IssueAsync(TestData.Period("Bảng giá giả lập 2026", "2026-01-01", 5_000_000, 1.2m), TestData.Key2026);
        Issue2027 = await IssueAsync(TestData.Period("Bảng giá giả lập 2027", "2027-01-01", 6_000_000, 1.5m), TestData.Key2027);
    }

    /// <summary>
    /// Tạo sẵn topic mà relay outbox của pricing ghi vào (V4 L3): phép thử đọc Kafka không phụ thuộc việc producer
    /// của relay kịp tự tạo topic. Đợi tới khi metadata của broker thấy topic và leader của mọi phân vùng.
    /// </summary>
    private async Task CreateTopicsAsync()
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = KafkaBootstrap }).Build();
        try
        {
            await admin.CreateTopicsAsync([new TopicSpecification { Name = TestData.AuditTopic, NumPartitions = 1, ReplicationFactor = 1 }]);
        }
        catch (CreateTopicsException e) when (e.Results.All(r => r.Error.Code is ErrorCode.NoError or ErrorCode.TopicAlreadyExists))
        {
            // topic đã có: đúng trạng thái cần
        }

        var deadline = DateTime.UtcNow + TopicReadyTimeout;
        while (true)
        {
            var metadata = admin.GetMetadata(TestData.AuditTopic, TimeSpan.FromSeconds(5));
            var topic = metadata.Topics.SingleOrDefault(t => t.Topic == TestData.AuditTopic);
            if (topic is { Error.Code: ErrorCode.NoError } && topic.Partitions.Count > 0 && topic.Partitions.All(p => p.Leader >= 0))
            {
                return;
            }

            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("Topic " + TestData.AuditTopic + " chưa sẵn sàng sau " + TopicReadyTimeout);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }
    }

    public Task<HttpResponseMessage> IssueAsync(JsonObject body, string? key, Guid? officer = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/admin/land-prices/periods") { Content = JsonContent.Create(body) };
        request.Headers.Authorization = Bearer(officer ?? TestData.AdminOfficer);
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return Client.SendAsync(request);
    }

    /// <summary>
    /// Token realm cán bộ giả lập: sub = "kc-" + officer.id (officer.external_id giả lập), sid tuỳ chọn, claim officer_id
    /// tuỳ chọn (CC-106: không bắt buộc).
    /// </summary>
    public static AuthenticationHeaderValue Bearer(Guid officerId, string? sid = "phien-gia-lap", Guid? officerIdClaim = null, bool includeOfficerIdClaim = false, string audience = TestData.Audience)
    {
        var claims = new List<Claim> { new("sub", "kc-" + officerId.ToString("N")) };
        if (sid is not null)
        {
            claims.Add(new Claim("sid", sid));
        }

        if (includeOfficerIdClaim)
        {
            claims.Add(new Claim(TestData.OfficerIdClaim, (officerIdClaim ?? officerId).ToString("D")));
        }

        var handler = new JsonWebTokenHandler();
        var token = handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = TestData.Issuer,
            Audience = audience,
            Expires = DateTime.UtcNow.AddMinutes(10),
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256),
        });
        return new AuthenticationHeaderValue("Bearer", token);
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

        Issue2026?.Dispose();
        Issue2027?.Dispose();
        await ContainerCleanup.DisposeQuietlyAsync(_kafka, "kafka");
        await Database.DisposeAsync();
    }

    private static Parcel Parcel(Guid id, string landType, string area) => new()
    {
        Id = id.ToString("D"),
        ParcelCode = "GL-" + id.ToString("N")[^4..],
        MapSheetNo = "1",
        ParcelNo = "1",
        AdminUnitCode = TestData.Ward,
        AddressResolutionStatus = "confirmed",
        LandTypeCode = landType,
        AreaM2 = area,
    };
}

[CollectionDefinition(Name)]
public sealed class PricingAppGroup : ICollectionFixture<PricingAppFixture>
{
    public const string Name = "pricing-app";
}
