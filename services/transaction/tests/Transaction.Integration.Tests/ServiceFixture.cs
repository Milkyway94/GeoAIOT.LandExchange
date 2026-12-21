using System.Net.Http.Headers;
using System.Security.Claims;
using Gddd.Outbox;
using Gddd.Testing;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Transaction.Api.Auth;
using Transaction.Application;
using Transaction.Infrastructure.Integration;
using Ig = Gddd.Integrationgateway.V1;

[assembly: AssemblyFixture(typeof(Transaction.Integration.Tests.ServiceFixture))]

namespace Transaction.Integration.Tests;

/// <summary>
/// PostgreSQL 16 + PostGIS thật (postgis/postgis:16-3.4, nạp db/ bằng db/nap-thu.sh); service chạy bằng
/// svc_transaction (lớp 2 có hiệu lực). land-parcel, pricing, document, blockchain, identity là bản giả trong tiến
/// trình; Kafka thay bằng bộ thu sự kiện giả. Container dùng cổng ngẫu nhiên và xoá khi xong.
/// </summary>
public sealed class ServiceFixture : IAsyncLifetime
{
    public const string Audience = "transaction-service";

    private readonly SymmetricSecurityKey _signingKey = new(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

    public PostgresDatabase Database { get; } = new();

    public FakeOfficerAccess Officers { get; } = new();

    public FakeParcels Parcels { get; } = new();

    public FakeCitizens Citizens { get; } = new();

    public FakeParcelHold ParcelHold { get; } = new();

    public FakeDelegations Delegations { get; } = new();

    public FakeDocuments Documents { get; } = new();

    public FakeOfficerDirectory Directory { get; } = new();

    public FakeEventPublisher Events { get; } = new();

    public FakeAnchors Anchors { get; } = new();

    public FakeSignatures Signatures { get; } = new();

    public FakePrices Prices { get; } = new();

    public FakeLedgerStatus Ledger { get; } = new();

    /// <summary>Payment:DefaultReturnUrl của kiểm thử (QT-F28).</summary>
    public const string DefaultReturnUrl = "https://dichvucong.gia-lap.invalid/ho-so/mac-dinh";

    /// <summary>Thời hạn đơn nộp trực tuyến chỉ dùng cho kiểm thử (DỮ LIỆU GIẢ LẬP; CẦN CHỐT: T3.2-ORDER-EXPIRY chưa có số thật).</summary>
    public const string OnlineOrderLifetime = "1.00:00:00";

    /// <summary>integration-gateway giả (máy chủ gRPC trong tiến trình): thanh toán, Kho bạc, công chứng, thuế.</summary>
    public FakeIntegrationGateway Treasury { get; } = new();

    /// <summary>Tài khoản Kho bạc giả lập (DỮ LIỆU GIẢ LẬP, không phải số tài khoản thật; CC-15 chưa chốt).</summary>
    public const string RevenueAccount = "GL-7111-0000-0001";

    public const string HoldingAccount = "GL-3761-0000-4417";

    /// <summary>Tên Kho bạc thụ hưởng giả lập (Finance:TreasuryName, DỮ LIỆU GIẢ LẬP, không phải đơn vị thật).</summary>
    public const string TreasuryName = "Kho bạc Nhà nước Giả Lập";

    /// <summary>Muối băm số định danh chỉ dùng cho kiểm thử.</summary>
    public const string NationalIdPepper = "pepper-chi-dung-cho-kiem-thu";

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public string ServiceConnectionString { get; private set; } = string.Empty;

    public async ValueTask InitializeAsync()
    {
        await Database.InitializeAsync();
        await Treasury.StartAsync();
        await ExecuteAsync(Seed.Sql);
        // Mức phí đăng ký biến động, phí đăng ký thế chấp giả lập (CC-51 chưa có nghị quyết thật); phí thẩm định để null như
        // bản V008 (BR-090: mức null thì không sinh khoản, ghi lịch sử nội bộ).
        await ExecuteAsync(
            """
            UPDATE "transaction".system_setting
            SET value = '{"resolution_no": "NQ-GIA-LAP", "issued_date": null, "change_registration_fee_vnd": 350000, "appraisal_fee_vnd": null, "mortgage_registration_fee_vnd": 90000}'
            WHERE key = 'fee_schedule_hdnd'
            """);
        // Ngưỡng duyệt hai cấp DỮ LIỆU GIẢ LẬP cho kiểm thử: transaction V015 khởi tạo JSON null (chưa đặt, NB-04),
        // bản triển khai đặt giá trị qua Cài đặt; bộ kiểm thử đặt sẵn để luồng duyệt thường chạy được.
        await ExecuteAsync(
            """
            UPDATE "transaction".system_setting
            SET value = '10000000000'::jsonb
            WHERE key = 'two_level_approval_vnd'
            """);
        ServiceConnectionString = await Database.ConnectionStringForRoleAsync("svc_transaction");
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(ConfigureHost);
        _ = Factory.Server;
    }

    private void ConfigureHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Transaction", ServiceConnectionString);
        builder.UseSetting("Gddd:Outbox:BootstrapServers", "kafka.invalid:9092");
        builder.UseSetting("Gddd:Outbox:PollInterval", "00:00:00.200");
        builder.UseSetting("Consumers:Enabled", "false");
        builder.UseSetting("Gddd:Pii:NationalIdPepper", NationalIdPepper);
        builder.UseSetting("Observability:UseOtlpExporter", "false");
        builder.UseSetting("Finance:RevenueAccount", RevenueAccount);
        builder.UseSetting("Finance:HoldingAccount", HoldingAccount);
        builder.UseSetting("Finance:TreasuryName", TreasuryName);
        builder.UseSetting("Finance:OnlineOrderLifetime", OnlineOrderLifetime);
        // QT-F28 (task T4.16): tiền tố return_url, DỮ LIỆU GIẢ LẬP.
        builder.UseSetting("Payment:AllowedReturnUrlPrefixes:0", "https://dichvucong.gia-lap.invalid/");
        builder.UseSetting("Payment:AllowedReturnUrlPrefixes:1", "ung-dung-gia-lap://ho-so/");
        builder.UseSetting("Payment:DefaultReturnUrl", DefaultReturnUrl);
        foreach (var name in new[] { "LandParcel", "Pricing", "Document", "Blockchain", "Identity", "IntegrationGateway" })
        {
            builder.UseSetting("Services:" + name, "http://" + name.ToLowerInvariant() + ".invalid");
        }

        builder.ConfigureServices(services =>
        {
            services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider, ErrorFileLoggerProvider>();
            services.RemoveAll<IEventPublisher>();
            services.AddSingleton<IEventPublisher>(Events);
            services.RemoveAll<IOfficerAccessProvider>();
            services.AddSingleton<IOfficerAccessProvider>(Officers);
            services.RemoveAll<ICitizenDirectory>();
            services.AddSingleton<ICitizenDirectory>(Citizens);
            services.RemoveAll<IParcelCaseHold>();
            services.AddSingleton<IParcelCaseHold>(ParcelHold);
            services.RemoveAll<IOfficerScopeChecker>();
            services.AddSingleton<IOfficerScopeChecker>(Officers);
            services.RemoveAll<IParcelDirectory>();
            services.AddSingleton<IParcelDirectory>(Parcels);
            services.RemoveAll<IReferencePriceSource>();
            services.AddSingleton<IReferencePriceSource>(Prices);
            services.RemoveAll<IDelegationDirectory>();
            services.AddSingleton<IDelegationDirectory>(Delegations);
            services.RemoveAll<IDocumentDirectory>();
            services.AddSingleton<IDocumentDirectory>(Documents);
            services.RemoveAll<IOfficerDirectory>();
            services.AddSingleton<IOfficerDirectory>(Directory);
            services.RemoveAll<IAnchorStatusSource>();
            services.AddSingleton<IAnchorStatusSource>(Anchors);
            services.RemoveAll<ILedgerStatusSource>();
            services.AddSingleton<ILedgerStatusSource>(Ledger);
            services.RemoveAll<ISignatureVerifier>();
            services.AddSingleton<ISignatureVerifier>(Signatures);
            // Bốn client gRPC thật của integration-gateway trỏ vào máy chủ giả trong tiến trình.
            services.RemoveAll<Ig.PaymentGatewayService.PaymentGatewayServiceClient>();
            services.AddSingleton(_ => new Ig.PaymentGatewayService.PaymentGatewayServiceClient(Treasury.Channel));
            services.RemoveAll<Ig.TreasuryService.TreasuryServiceClient>();
            services.AddSingleton(_ => new Ig.TreasuryService.TreasuryServiceClient(Treasury.Channel));
            services.RemoveAll<Ig.NotaryService.NotaryServiceClient>();
            services.AddSingleton(_ => new Ig.NotaryService.NotaryServiceClient(Treasury.Channel));
            services.RemoveAll<Ig.TaxService.TaxServiceClient>();
            services.AddSingleton(_ => new Ig.TaxService.TaxServiceClient(Treasury.Channel));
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
    /// Token giả của realm: cán bộ mang sub = external_id và sid; công dân mang vneid_subject_id. Kèm claim mã nội bộ
    /// (officer_id, citizen_id), service chỉ đối chiếu khi cấu hình Auth:*:IdClaim.
    /// </summary>
    public string Token(string scheme, Guid id, string? audience = Audience, string? sid = "default", Guid? idClaimValue = null)
    {
        var officer = scheme == AuthOptions.OfficerScheme;
        var claims = new List<Claim>
        {
            new("sub", officer ? FakeOfficerAccess.ExternalId(id) : "kc-" + id.ToString("N")),
            new(officer ? "officer_id" : "citizen_id", (idClaimValue ?? id).ToString("D")),
        };
        if (!officer)
        {
            claims.Add(new Claim("vneid_subject_id", FakeCitizens.Subject(id)));
        }

        if (sid is not null)
        {
            claims.Add(new Claim("sid", sid == "default" ? "sid-" + id.ToString("N") : sid));
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "test-" + scheme,
            Audience = audience,
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddMinutes(10),
            SigningCredentials = new SigningCredentials(_signingKey, SecurityAlgorithms.HmacSha256),
        });
    }

    public HttpClient WithToken(string token)
    {
        var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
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

    /// <summary>
    /// Thêm một thửa đất giả lập (shared.land_parcel) và đăng ký vào land-parcel-service giả. Có <paramref name="termEndDate"/>
    /// thì thửa có thời hạn sử dụng đất (fixed_term) đến ngày đó; không có thì lâu dài.
    /// </summary>
    public async Task<FakeParcels.Entry> NewParcelAsync(string unit, Guid owner, string mapSheet = "12", DateOnly? termEndDate = null, string? ownerNationalId = null)
    {
        var entry = Parcels.Add(unit, owner, mapSheet, termEndDate, ownerNationalId);
        await ExecuteAsync(
            """
            INSERT INTO shared.land_parcel (id, parcel_code, map_sheet_no, parcel_no, admin_unit_code, address_text,
                address_resolution_status, land_type_code, area_m2, ownership_form, use_origin, term_type, term_end_date, trade_status,
                sync_status, synced_at, is_digitized)
            VALUES (@id, @code, @sheet, @no, @unit, 'Đường Giả Lập', 'confirmed', 'ODT', 100.00, 'sole', 'Giả lập',
                CAST(@term AS common.land_use_term_type), CAST(NULLIF(@end, '') AS date), 'tradable', 'matched', now(), true)
            """,
            ("id", entry.Info.Id), ("code", entry.Info.ParcelCode), ("sheet", mapSheet), ("no", entry.Info.ParcelNo), ("unit", unit),
            ("term", termEndDate is null ? "indefinite" : "fixed_term"),
            ("end", termEndDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty));
        return entry;
    }

    public async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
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

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Đọc bằng siêu người dùng để kiểm kết quả (không qua service).</summary>
    public async Task<T?> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(Database.ConnectionString);
        await connection.OpenAsync();
#pragma warning disable CA2100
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

        await Treasury.DisposeAsync();
        await Database.DisposeAsync();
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
