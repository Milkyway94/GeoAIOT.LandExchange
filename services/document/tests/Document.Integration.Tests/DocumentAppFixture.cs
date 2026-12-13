using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Claims;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Images;
using Gddd.Document.Api;
using Gddd.Document.Api.Auth;
using Gddd.Document.Infrastructure.Storage;
using Gddd.Identity.V1;
using Gddd.Outbox;
using Gddd.Testing;
using Gddd.Transaction.V1;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Gddd.Document.Integration.Tests;

/// <summary>Dữ liệu giả lập dùng chung. Không phải mã, hồ sơ hay người thật.</summary>
internal static class TestData
{
    public const string Ward = "99001";
    public const string Audience = "document-service-test";
    public const string OfficerIssuer = "officers-test";
    public const string CitizenIssuer = "citizens-test";

    public static readonly Guid SystemAdmin = Guid.Parse("0193b7c2-0000-7000-8000-0000000000d1");
    public static readonly Guid Verifier = Guid.Parse("0193b7c2-0000-7000-8000-0000000000d2");
    public static readonly Guid Receiver = Guid.Parse("0193b7c2-0000-7000-8000-0000000000d3");
    public static readonly Guid LockedOfficer = Guid.Parse("0193b7c2-0000-7000-8000-0000000000d4");
}

/// <summary>
/// document-service chạy trong tiến trình kiểm thử (TestServer) trên PostgreSQL 16 + PostGIS thật (db/ nạp
/// bằng db/nap-thu.sh, kết nối bằng svc_document), MinIO thật và giả lập CA infra/mocks/ca (dựng từ
/// Dockerfile). transaction-service, identity-service là client gRPC giả lập; Kafka thay bằng bộ phát trong
/// bộ nhớ (relay outbox thật vẫn chạy). Mọi container dùng cổng ngẫu nhiên và bị xoá khi xong.
/// </summary>
public sealed class DocumentAppFixture : IAsyncLifetime
{
    public const string MinioImage = "cgr.dev/chainguard/minio@sha256:8f5871e8b468f4495c6c25abd7823e8b41dd8e74eb3c6befc0447a22bcb24ad5";
    private const string MinioUser = "kiemthu";
    private static readonly string MinioPassword = Convert.ToHexString(Guid.NewGuid().ToByteArray());

    private readonly SymmetricSecurityKey _signingKey = new(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
    private readonly int _caPort = FreePort();
    private readonly IFutureDockerImage _caImage;
    private readonly IContainer _ca;
    private readonly IFutureDockerImage _tsaImage;
    private readonly IContainer _tsa;
    private readonly IContainer _minio = new ContainerBuilder(MinioImage)
        .WithCommand("server", "/data")
        .WithEnvironment("MINIO_ROOT_USER", MinioUser)
        .WithEnvironment("MINIO_ROOT_PASSWORD", MinioPassword)
        .WithPortBinding(9000, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(9000).ForPath("/minio/health/ready")))
        .Build();

    private WebApplication? _app;

    public DocumentAppFixture()
    {
        _caImage = new ImageFromDockerfileBuilder()
            .WithDockerfileDirectory(Path.Combine(RepoPaths.Root, "infra", "mocks", "ca"))
            .WithDockerfile("Dockerfile")
            .WithName("landexchange-ca-mock-test:" + Guid.NewGuid().ToString("N")[..12])
            .WithCleanUp(true)
            .Build();
        _ca = new ContainerBuilder(_caImage)
            .WithEnvironment("CA_MOCK_PUBLIC_URL", CaBaseUrl.ToString().TrimEnd('/'))
            .WithPortBinding(_caPort, 8080)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8080).ForPath("/healthz")))
            .Build();
        _tsaImage = new ImageFromDockerfileBuilder()
            .WithDockerfileDirectory(Path.Combine(RepoPaths.Root, "infra", "mocks", "tsa"))
            .WithDockerfile("Dockerfile")
            .WithName("landexchange-tsa-mock-test:" + Guid.NewGuid().ToString("N")[..12])
            .WithCleanUp(true)
            .Build();
        _tsa = new ContainerBuilder(_tsaImage)
            .WithPortBinding(8080, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8080).ForPath("/healthz")))
            .Build();
    }

    /// <summary>Giới hạn bản scan trong kiểm thử (nhỏ hơn mặc định để thử vượt giới hạn).</summary>
    public const long ScanLimitBytes = 256 * 1024;

    /// <summary>Hồ sơ khoá của giả lập CA dùng ký phiếu quyết định (CC-150, giả lập).</summary>
    public const string DecisionKeyId = "officer-valid";

    public Uri TsaUrl => new($"http://{_tsa.Hostname}:{_tsa.GetMappedPublicPort(8080)}/");

    public PostgresDatabase Database { get; } = new();

    public FakeCaseAccessClient Cases { get; } = new();

    public CapturingPublisher Events { get; } = new();

    /// <summary>
    /// Địa chỉ giả lập CA nhìn từ tiến trình kiểm thử. Cổng host chọn lúc chạy (không cố định) vì địa chỉ
    /// OCSP, CRL nằm trong chứng thư phải trùng địa chỉ gọi được.
    /// </summary>
    public Uri CaBaseUrl => new(string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{_caPort}/"));

    public Uri MinioUrl => new($"http://{_minio.Hostname}:{_minio.GetMappedPublicPort(9000)}/");

    public HttpClient Client { get; private set; } = null!;

    public HttpClient Raw { get; } = new();

    public GrpcChannel Channel { get; private set; } = null!;

    public IServiceProvider Services => _app!.Services;

    public string Bucket { get; } = "case-documents-test";

    public string TsaRootPem { get; private set; } = string.Empty;

    /// <summary>Chứng thư ký của giả lập infra/mocks/tsa.</summary>
    public string MockTsaCertificatePem { get; private set; } = string.Empty;

    internal LocalTsa Tsa { get; } = new();

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_caImage.CreateAsync(), _tsaImage.CreateAsync());
        await Task.WhenAll(Database.InitializeAsync().AsTask(), _minio.StartAsync(), _ca.StartAsync(), _tsa.StartAsync());
        var connection = await Database.ConnectionStringForRoleAsync("svc_document");
        var rootPem = await Raw.GetStringAsync(new Uri(CaBaseUrl, "ca/v1/certs/root.pem"));
        TsaRootPem = await Raw.GetStringAsync(new Uri(TsaUrl, "ca.pem"));
        MockTsaCertificatePem = await TsaSigningCertificatePemAsync();

        _app = Program.Build(
            [],
            builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Document"] = connection + ";Search Path=document,common,public",
                    ["Gddd:Observability:UseOtlpExporter"] = "false",
                    ["Gddd:Outbox:BootstrapServers"] = "kafka.invalid:9092",
                    ["Gddd:Outbox:ClientId"] = "document-service-test",
                    ["Gddd:Outbox:PollInterval"] = "00:00:00.200",
                    ["Gddd:Grpc:TransactionService"] = "http://transaction.invalid",
                    ["Gddd:Grpc:IdentityService"] = "http://identity.invalid",
                    ["Auth:Officer:Audience"] = TestData.Audience,
                    ["Auth:Citizen:Audience"] = TestData.Audience,
                    ["Storage:Endpoint"] = MinioUrl.ToString(),
                    ["Storage:Bucket"] = Bucket,
                    ["Storage:AccessKey"] = MinioUser,
                    ["Storage:SecretKey"] = MinioPassword,
                    ["Signatures:TrustAnchorsPem"] = rootPem + "\n" + Tsa.Root.ExportCertificatePem(),
                    ["Signatures:RemoteSigningUrl"] = CaBaseUrl.ToString(),
                    ["Signatures:TsaUrl"] = "http://tsa.kiem-thu.invalid/tsa",
                    ["Signatures:TsaCertificatesPem"] = Tsa.Certificate.ExportCertificatePem(),
                    ["Signatures:DecisionSigningKeyId"] = DecisionKeyId,
                    ["Documents:RestrictionScanMaxBytes"] = ScanLimitBytes.ToString(CultureInfo.InvariantCulture),
                });
            },
            services =>
            {
                services.AddSingleton<CaseAccessService.CaseAccessServiceClient>(Cases);
                services.AddSingleton<AccessService.AccessServiceClient>(new FakeAccessClient());
                // TSA trong tiến trình (chứng thư đúng RFC 3161 mục 2.3); giả lập infra/mocks/tsa thử riêng.
                services.AddHttpClient<Gddd.Document.Infrastructure.Signatures.ITimestampAuthority, Gddd.Document.Infrastructure.Signatures.TimestampAuthorityClient>()
                    .ConfigurePrimaryHttpMessageHandler(Tsa.CreateHandler);
                services.RemoveAll<IEventPublisher>();
                services.AddSingleton<IEventPublisher>(Events);
                foreach (var (scheme, issuer) in new[] { (AuthOptions.OfficerScheme, TestData.OfficerIssuer), (AuthOptions.CitizenScheme, TestData.CitizenIssuer) })
                {
                    services.PostConfigure<JwtBearerOptions>(scheme, o =>
                    {
                        o.Authority = null;
                        o.TokenValidationParameters.ValidIssuer = issuer;
                        o.TokenValidationParameters.ValidAudience = TestData.Audience;
                        o.TokenValidationParameters.IssuerSigningKey = _signingKey;
                    });
                }
            });

        await using (var scope = _app.Services.CreateAsyncScope())
        {
            var storage = new S3ObjectStorage(new HttpClient(), scope.ServiceProvider.GetRequiredService<IOptions<StorageOptions>>(), TimeProvider.System);
            await storage.EnsureBucketAsync(CancellationToken.None);
        }

        await _app.StartAsync();
        var server = _app.GetTestServer();
        Client = server.CreateClient();
        Channel = GrpcChannel.ForAddress(server.BaseAddress, new GrpcChannelOptions { HttpHandler = server.CreateHandler() });
    }

    /// <summary>
    /// Chứng thư ký của giả lập TSA: giả lập chỉ công bố gốc (/ca.pem), nên lấy chứng thư từ một dấu thời gian
    /// xin kèm certReq rồi đọc tập chứng thư của SignedData (không qua Rfc3161TimestampToken).
    /// </summary>
    private async Task<string> TsaSigningCertificatePemAsync()
    {
        var request = System.Security.Cryptography.Pkcs.Rfc3161TimestampRequest.CreateFromHash(
            System.Security.Cryptography.SHA256.HashData("lay chung thu tsa"u8), System.Security.Cryptography.HashAlgorithmName.SHA256, requestSignerCertificates: true);
        using var content = new ByteArrayContent(request.Encode());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/timestamp-query");
        using var response = await Raw.PostAsync(new Uri(TsaUrl, "tsa"), content);
        var body = await response.Content.ReadAsByteArrayAsync();
        var reader = new System.Formats.Asn1.AsnReader(body, System.Formats.Asn1.AsnEncodingRules.BER).ReadSequence();
        reader.ReadEncodedValue();
        var cms = new System.Security.Cryptography.Pkcs.SignedCms();
        cms.Decode(reader.ReadEncodedValue().Span);
        return string.Concat(cms.Certificates.Select(c => c.ExportCertificatePem() + "\n"));
    }

    /// <summary>Đổi kịch bản của giả lập CA (normal, ocsp_down, revocation_down, signing_down).</summary>
    public async Task SetCaScenarioAsync(string scenario)
    {
        using var content = new StringContent($$"""{"scenario":"{{scenario}}"}""", System.Text.Encoding.UTF8, "application/json");
        using var response = await Raw.PutAsync(new Uri(CaBaseUrl, "ca/v1/scenario"), content);
        response.EnsureSuccessStatusCode();
    }

    /// <summary>
    /// Token công dân: mang vneid_subject_id (FakeAccessClient tra ra citizen.id), không mang citizen.id
    /// (identity-service tra theo chủ thể, T2.C2).
    /// </summary>
    public AuthenticationHeaderValue Citizen(Guid citizenId, string? subject = null) =>
        Token(TestData.CitizenIssuer, [new Claim("sub", "kc-" + citizenId.ToString("N")), new Claim("vneid_subject_id", subject ?? FakeAccessClient.CitizenSubject(citizenId))]);

    /// <summary>Token cán bộ: sub là officer.external_id; sid là phiên (FakeAccessClient kiểm session_active).</summary>
    public AuthenticationHeaderValue Officer(Guid officerId, string sid = FakeAccessClient.ActiveSid) =>
        Token(TestData.OfficerIssuer, [new Claim("sub", FakeAccessClient.OfficerExternalId(officerId)), new Claim("sid", sid)]);

    private AuthenticationHeaderValue Token(string issuer, Claim[] claims)
    {
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = TestData.Audience,
            Expires = DateTime.UtcNow.AddMinutes(10),
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = new SigningCredentials(_signingKey, SecurityAlgorithms.HmacSha256),
        });
        return new AuthenticationHeaderValue("Bearer", token);
    }

    public async ValueTask DisposeAsync()
    {
        Client?.Dispose();
        Channel?.Dispose();
        Raw.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        await _ca.DisposeAsync();
        await _tsa.DisposeAsync();
        Tsa.Dispose();
        await _tsaImage.DeleteAsync();
        await _tsaImage.DisposeAsync();
        await _minio.DisposeAsync();
        await Database.DisposeAsync();
        await _caImage.DeleteAsync();
        await _caImage.DisposeAsync();
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}

[CollectionDefinition(Name)]
public sealed class DocumentAppGroup : ICollectionFixture<DocumentAppFixture>
{
    public const string Name = "document-app";
}
