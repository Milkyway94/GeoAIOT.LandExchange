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
using Gddd.Document.Infrastructure.Signatures;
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
    public static readonly Guid SecondAdmin = Guid.Parse("0193b7c2-0000-7000-8000-0000000000d5");

    // T4.3: lãnh đạo đơn vị cùng phường thử, lãnh đạo phường khác, quản trị có quyền nhóm lưu trữ và biểu mẫu.
    public const string OtherWard = "99002";
    public const string RetentionTestPolicy = "kiem_thu_ban_ve";
    public static readonly Guid Leader = Guid.Parse("0193b7c2-0000-7000-8000-0000000000d6");
    public static readonly Guid FarLeader = Guid.Parse("0193b7c2-0000-7000-8000-0000000000d7");
    public static readonly Guid ContentAdmin = Guid.Parse("0193b7c2-0000-7000-8000-0000000000d8");
}

/// <summary>
/// document-service chạy trong tiến trình kiểm thử (TestServer) trên PostgreSQL 16 + PostGIS thật (db/ nạp
/// bằng db/nap-thu.sh, kết nối bằng svc_document), MinIO thật, giả lập CA infra/mocks/ca và giả lập TSA
/// infra/mocks/tsa (cả hai dựng từ Dockerfile, chạy thật qua HTTP; T2.5c bỏ TSA dựng trong tiến trình).
/// transaction-service, identity-service là client gRPC giả lập; Kafka thay bằng bộ phát trong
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

    /// <summary>Hồ sơ khoá của giả lập CA dùng ký phiếu quyết định, như appsettings.json (CẦN CHỐT: CC-150).</summary>
    public const string DecisionKeyId = "registry-office-org";

    public Uri TsaUrl => new($"http://{_tsa.Hostname}:{_tsa.GetMappedPublicPort(8080)}/");

    public PostgresDatabase Database { get; } = new();

    /// <summary>
    /// Chuỗi kết nối svc_document mà ứng dụng đang dùng. Test cần kết nối bằng svc_document dùng chuỗi này, không gọi lại
    /// ConnectionStringForRoleAsync: hàm đó đặt mật khẩu mới, làm kết nối mới của ứng dụng bị từ chối (28P01).
    /// </summary>
    public string SvcDocumentConnectionString { get; private set; } = string.Empty;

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

    /// <summary>Chứng thư ký của giả lập infra/mocks/tsa (GET /tsa.pem).</summary>
    public string MockTsaCertificatePem { get; private set; } = string.Empty;

    /// <summary>Gốc của giả lập CA (GET /ca/v1/certs/root.pem).</summary>
    public string CaRootPem { get; private set; } = string.Empty;

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_caImage.CreateAsync(), _tsaImage.CreateAsync());
        await Task.WhenAll(Database.InitializeAsync().AsTask(), _minio.StartAsync(), _ca.StartAsync(), _tsa.StartAsync());
        var connection = await Database.ConnectionStringForRoleAsync("svc_document");
        SvcDocumentConnectionString = connection;
        CaRootPem = await Raw.GetStringAsync(new Uri(CaBaseUrl, "ca/v1/certs/root.pem"));
        TsaRootPem = await Raw.GetStringAsync(new Uri(TsaUrl, "ca.pem"));
        MockTsaCertificatePem = await Raw.GetStringAsync(new Uri(TsaUrl, "tsa.pem"));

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
                    // Như trust-init của infra/compose: gốc CA giả lập và gốc TSA giả lập; chứng thư ký TSA ghim riêng.
                    ["Signatures:TrustAnchorsPem"] = CaRootPem + "\n" + TsaRootPem,
                    ["Signatures:RemoteSigningUrl"] = CaBaseUrl.ToString(),
                    ["Signatures:TsaUrl"] = new Uri(TsaUrl, "tsa").ToString(),
                    ["Signatures:TsaCertificatesPem"] = MockTsaCertificatePem,
                    ["Signatures:DecisionSigningKeyId"] = DecisionKeyId,
                    // Lượt quét hết hạn chạy tay trong kiểm thử (SigningRequestExpiryWorker.RunOnceAsync).
                    ["Signatures:SigningRequestSweepInterval"] = "01:00:00",
                    // T4.3: ánh xạ giả lập loại giấy tờ sang dòng danh mục thử (CẦN CHỐT: T4.3-RETENTION-MAPPING).
                    ["Retention:CaseDocumentPolicies:partial_area_sketch"] = TestData.RetentionTestPolicy,
                    ["Retention:SweepInterval"] = "01:00:00",
                    ["Documents:RestrictionScanMaxBytes"] = ScanLimitBytes.ToString(CultureInfo.InvariantCulture),
                });
            },
            services =>
            {
                services.AddSingleton<CaseAccessService.CaseAccessServiceClient>(Cases);
                services.AddSingleton<AccessService.AccessServiceClient>(new FakeAccessClient());
                services.RemoveAll<IEventPublisher>();
                services.AddSingleton<IEventPublisher>(Events);
                services.AddHttpClient<SignRequestClient>().AddHttpMessageHandler(() => new FakeSignRequestHandler(SignRequests));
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
        await SeedVerifierBindingsAsync();
        var server = _app.GetTestServer();
        Client = server.CreateClient();
        Channel = GrpcChannel.ForAddress(server.BaseAddress, new GrpcChannelOptions { HttpHandler = server.CreateHandler() });
    }

    /// <summary>Kịch bản yêu cầu ký từ xa (giả lập CA chưa có /ca/v1/sign-requests).</summary>
    public SignRequestScript SignRequests { get; } = new();

    /// <summary>Hồ sơ khoá của giả lập CA gắn sẵn cho <see cref="TestData.Verifier"/> (QT-SIG6, như quản trị đã khai).</summary>
    public static readonly string[] VerifierKeys = ["officer-valid", "officer-revoked", "officer-expired"];

    /// <summary>Chứng thư của một hồ sơ khoá ở giả lập CA (GET /ca/v1/keys/{key_id}).</summary>
    public async Task<System.Security.Cryptography.X509Certificates.X509Certificate2> CaCertificateAsync(string keyId)
    {
        var body = System.Text.Json.Nodes.JsonNode.Parse(await Raw.GetStringAsync(new Uri(CaBaseUrl, "ca/v1/keys/" + keyId)))!;
        return System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPem(body["certificate_pem"]!.GetValue<string>());
    }

    /// <summary>Chứng thư của một tài khoản ký ở giả lập CA (GET /ca/v1/signers/{signer_ref}, T2.20).</summary>
    public async Task<System.Security.Cryptography.X509Certificates.X509Certificate2> CaCertificateBySignerAsync(string signerRef)
    {
        var body = System.Text.Json.Nodes.JsonNode.Parse(await Raw.GetStringAsync(new Uri(CaBaseUrl, "ca/v1/signers/" + signerRef)))!;
        return System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPem(body["certificate_pem"]!.GetValue<string>());
    }

    /// <summary>Ghi thẳng một dòng gắn active (siêu người dùng), tổ chức cấp ghi đúng chuỗi <paramref name="issuer"/>.</summary>
    public async Task<Guid> SeedBindingAsync(Guid officer, string signerRef, System.Security.Cryptography.X509Certificates.X509Certificate2 cert, string issuer)
    {
        await using var connection = new Npgsql.NpgsqlConnection(Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new Npgsql.NpgsqlCommand(
            """
            INSERT INTO document.signer_certificate_binding
              (officer_id, provider_code, provider_signer_ref, certificate_serial, certificate_issuer, certificate_subject,
               certificate_valid_from, certificate_valid_to, declared_by, declare_reason)
            VALUES (@officer, 'ca_mock', @ref, @serial, @issuer, @subject, @from, @to, @admin, 'Khai sẵn cho kiểm thử (giả lập)')
            RETURNING id
            """,
            connection);
        command.Parameters.AddWithValue("officer", officer);
        command.Parameters.AddWithValue("ref", signerRef);
        command.Parameters.AddWithValue("serial", CertificateNames.Serial(cert));
        command.Parameters.AddWithValue("issuer", issuer);
        command.Parameters.AddWithValue("subject", CertificateNames.Subject(cert));
        command.Parameters.AddWithValue("from", new DateTimeOffset(cert.NotBefore.ToUniversalTime()));
        command.Parameters.AddWithValue("to", new DateTimeOffset(cert.NotAfter.ToUniversalTime()));
        command.Parameters.AddWithValue("admin", TestData.SystemAdmin);
        return (Guid)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>Thu hồi một dòng gắn ghi sẵn (dọn sau kiểm thử).</summary>
    public async Task RevokeSeededBindingAsync(Guid id)
    {
        await using var connection = new Npgsql.NpgsqlConnection(Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new Npgsql.NpgsqlCommand(
            "UPDATE document.signer_certificate_binding SET status = 'revoked', revoked_by = @a, revoked_at = now(), revoke_reason = 'Dọn kiểm thử', version = version + 1 WHERE id = @id AND status = 'active'",
            connection);
        command.Parameters.AddWithValue("a", TestData.SecondAdmin);
        command.Parameters.AddWithValue("id", id);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Gắn chứng thư của <see cref="VerifierKeys"/> cho cán bộ thẩm định như quản trị hệ thống đã khai (thay cách gắn
    /// tạm Signatures:SignerBindings đã bỏ ở T2.5g). Ghi thẳng bằng siêu người dùng để mọi lớp kiểm thử dùng chung.
    /// </summary>
    private async Task SeedVerifierBindingsAsync()
    {
        await using var connection = new Npgsql.NpgsqlConnection(Database.ConnectionString);
        await connection.OpenAsync();
        foreach (var key in VerifierKeys)
        {
            using var cert = await CaCertificateAsync(key);
            await using var command = new Npgsql.NpgsqlCommand(
                """
                INSERT INTO document.signer_certificate_binding
                  (officer_id, provider_code, provider_signer_ref, certificate_serial, certificate_issuer, certificate_subject,
                   certificate_valid_from, certificate_valid_to, declared_by, declare_reason)
                VALUES (@officer, 'ca_mock', @ref, @serial, @issuer, @subject, @from, @to, @admin, 'Khai sẵn cho kiểm thử (giả lập)')
                """,
                connection);
            command.Parameters.AddWithValue("officer", TestData.Verifier);
            command.Parameters.AddWithValue("ref", key);
            command.Parameters.AddWithValue("serial", CertificateNames.Serial(cert));
            command.Parameters.AddWithValue("issuer", CertificateNames.Issuer(cert));
            command.Parameters.AddWithValue("subject", CertificateNames.Subject(cert));
            command.Parameters.AddWithValue("from", new DateTimeOffset(cert.NotBefore.ToUniversalTime()));
            command.Parameters.AddWithValue("to", new DateTimeOffset(cert.NotAfter.ToUniversalTime()));
            command.Parameters.AddWithValue("admin", TestData.SystemAdmin);
            await command.ExecuteNonQueryAsync();
            SignRequests.Accounts[key] = key;
        }
    }

    /// <summary>Đổi kịch bản của giả lập CA (normal, ocsp_down, revocation_down, signing_down).</summary>
    public async Task SetCaScenarioAsync(string scenario)
    {
        using var content = new StringContent($$"""{"scenario":"{{scenario}}"}""", System.Text.Encoding.UTF8, "application/json");
        using var response = await Raw.PutAsync(new Uri(CaBaseUrl, "ca/v1/scenario"), content);
        response.EnsureSuccessStatusCode();
    }

    /// <summary>Đổi kịch bản của giả lập TSA (normal, unavailable, wrong_nonce, untrusted_signer...).</summary>
    public async Task SetTsaScenarioAsync(string scenario)
    {
        using var content = new StringContent($$"""{"scenario":"{{scenario}}"}""", System.Text.Encoding.UTF8, "application/json");
        using var response = await Raw.PutAsync(new Uri(TsaUrl, "mock/scenario"), content);
        response.EnsureSuccessStatusCode();
    }

    /// <summary>Số dấu thời gian giả lập TSA đã cấp (GET /mock/scenarios).</summary>
    public async Task<long> TsaIssuedAsync()
    {
        var body = System.Text.Json.Nodes.JsonNode.Parse(await Raw.GetStringAsync(new Uri(TsaUrl, "mock/scenarios")))!;
        return body["issued"]!.GetValue<long>();
    }

    /// <summary>Ký từ xa ở giả lập CA (POST /ca/v1/signatures); trả signature_id và số sê-ri chứng thư.</summary>
    public async Task<(string SignatureId, string CertificateSerial)> SignAtCaAsync(string keyId, byte[] digest)
    {
        var payload = new System.Text.Json.Nodes.JsonObject
        {
            ["key_id"] = keyId,
            ["hash_algorithm"] = "SHA-256",
            ["hash"] = Convert.ToBase64String(digest),
        };
        using var content = new StringContent(payload.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
        using var response = await Raw.PostAsync(new Uri(CaBaseUrl, "ca/v1/signatures"), content);
        response.EnsureSuccessStatusCode();
        var body = System.Text.Json.Nodes.JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        return (body["signature_id"]!.GetValue<string>(), body["serial_number"]!.GetValue<string>());
    }

    /// <summary>
    /// Ký ở giả lập CA bằng chứng thư công dân của <paramref name="nationalId"/> (UID <c>CCCD:...</c>, không khai cho cán
    /// bộ nào). Giả lập sinh khoá khi nhận lời mời ký đầu tiên cho số định danh, nên gửi một lời mời trước. Dữ liệu giả lập.
    /// </summary>
    public async Task<(string SignatureId, string CertificateSerial)> SignAsCitizenAtCaAsync(string nationalId, byte[] digest)
    {
        var invite = new System.Text.Json.Nodes.JsonObject
        {
            ["signer_ref"] = nationalId,
            ["hash_algorithm"] = "SHA-256",
            ["hash"] = Convert.ToBase64String(digest),
            ["display_text"] = "Sinh tài khoản ký công dân giả lập",
            ["expires_in_seconds"] = 60,
        };
        using (var content = new StringContent(invite.ToJsonString(), System.Text.Encoding.UTF8, "application/json"))
        using (var response = await Raw.PostAsync(new Uri(CaBaseUrl, "ca/v1/sign-requests"), content))
        {
            response.EnsureSuccessStatusCode();
        }

        return await SignAtCaAsync(SignRequestScript.CitizenKeyPrefix + nationalId, digest);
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

        await ContainerCleanup.DisposeQuietlyAsync(_ca, "ca-mock");
        await ContainerCleanup.DisposeQuietlyAsync(_tsa, "tsa-mock");
        await _tsaImage.DeleteAsync();
        await _tsaImage.DisposeAsync();
        await ContainerCleanup.DisposeQuietlyAsync(_minio, "minio");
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
