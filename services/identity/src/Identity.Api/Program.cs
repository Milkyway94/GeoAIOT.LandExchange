using System.Globalization;
using Gddd.Errors;
using Gddd.Observability;
using Identity.Api.Endpoints;
using Identity.Api.Grpc;
using Identity.Api.Security;
using Identity.Application;
using Identity.Domain;
using Identity.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Identity.Api;

/// <summary>Điểm vào của identity-service.</summary>
public static class Program
{
    /// <summary>Tên service trong OpenTelemetry và nhật ký.</summary>
    public const string ServiceName = "identity-service";

    /// <summary>Tiền tố đường dẫn (docs/04 mục 1.1; gateway giữ nguyên tiền tố).</summary>
    public const string Prefix = "/api/v1";

    /// <summary>Chạy service.</summary>
    public static async Task Main(string[] args)
    {
        var app = Build(args);
        await app.RunAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Dựng ứng dụng. Kiểm thử tích hợp: <paramref name="configure"/> chạy trước khi đăng ký dịch vụ (cấu hình,
    /// máy chủ thử), <paramref name="overrideServices"/> chạy sau (thay Keycloak, Kafka bằng bản giả).
    /// </summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null, Action<IServiceCollection>? overrideServices = null)
    {
        var builder = WebApplication.CreateSlimBuilder(args);
        configure?.Invoke(builder);
        var configuration = builder.Configuration;

        builder.AddGdddObservability(ServiceName, o => o.UseOtlpExporter = configuration.GetValue("Gddd:Observability:UseOtlpExporter", true));
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.ListenAnyIP(configuration.GetValue("Gddd:Http:RestPort", 8080), o => o.Protocols = HttpProtocols.Http1);
            k.ListenAnyIP(configuration.GetValue("Gddd:Http:GrpcPort", 8081), o => o.Protocols = HttpProtocols.Http2);
        });

        var services = builder.Services;
        services.AddGdddErrors();
        services.AddIdentityInfrastructure(configuration);
        services.AddSingleton(ReadSessionPolicy(configuration));
        services.AddSingleton(new AccountPolicy());
        services.AddSingleton(ReadLoginPolicy(configuration));
        services.AddScoped<KeycloakSync>();
        services.AddScoped<OfficerAccessService>();
        services.AddScoped<SecurityEventWriter>();
        services.AddScoped<OfficerSessionService>();
        services.AddScoped<SessionManagementService>();
        services.AddScoped<OfficerAccountService>();
        services.AddScoped<CitizenService>();
        services.AddScoped<AccessDirectoryService>();
        services.AddScoped<AccessReviewService>();
        services.AddScoped<SubjectScopeValidator>();
        services.AddScoped<PrivacyRequestViewFactory>();
        services.AddScoped<PrivacyRequestIntakeService>();
        services.AddScoped<PrivacyRequestHandlingService>();
        services.AddScoped<DelegationService>();
        services.AddScoped<PrivacyDeadlineMonitor>();
        services.AddScoped<ICitizenTokenReader, JwtCitizenTokenReader>();
        services.AddSingleton<IdempotencyGuard>();
        services.AddSingleton<IGrpcCallerResolver, ClientCertificateCallerResolver>();

        var authSection = configuration.GetSection(IdentityAuthOptions.SectionName);
        services.Configure<IdentityAuthOptions>(authSection);
        var auth = new IdentityAuthOptions();
        authSection.Bind(auth);
        services.AddAuthentication()
            .AddJwtBearer(IdentityAuthOptions.OfficerScheme, o => ConfigureRealm(o, auth.Officers))
            .AddJwtBearer(IdentityAuthOptions.CitizenScheme, o => ConfigureRealm(o, auth.Citizens));
        services.AddAuthorization();

        services.AddGrpc(o => o.Interceptors.Add<GdddGrpcExceptionInterceptor>());
        overrideServices?.Invoke(services);

        var app = builder.Build();
        app.UseGdddRequestId();
        app.UseExceptionHandler();

        app.MapGet("/healthz", () => Results.Text("{\"status\":\"ok\"}", "application/json"));
        app.MapGet("/readyz", async (IdentityDbContext db, CancellationToken ct) =>
            await db.Database.CanConnectAsync(ct).ConfigureAwait(false)
                ? Results.Text("{\"status\":\"ready\"}", "application/json")
                : Results.Text("{\"status\":\"not_ready\"}", "application/json", statusCode: StatusCodes.Status503ServiceUnavailable));

        var api = app.MapGroup(Prefix);
        api.MapCitizenEndpoints();
        api.MapAdminEndpoints();
        api.MapPrivacyEndpoints();
        api.MapDelegationEndpoints();
        app.MapGrpcService<AccessGrpcService>();
        return app;
    }

    private static void ConfigureRealm(JwtBearerOptions o, RealmAuthOptions realm)
    {
        if (string.IsNullOrWhiteSpace(realm.Audience))
        {
            // docs/04 mục 2.3: mọi service nhận token phải kiểm aud, không chỉ iss và chữ ký.
            throw new InvalidOperationException("Thiếu Gddd:Auth:<realm>:Audience (gddd-admin-api, gddd-public-api).");
        }

        o.Authority = realm.Authority;
        o.Audience = realm.Audience;
        o.RequireHttpsMetadata = realm.RequireHttpsMetadata;
        o.MapInboundClaims = false;
        o.TokenValidationParameters.ValidateIssuer = true;
        o.TokenValidationParameters.ValidateAudience = true;
        o.TokenValidationParameters.ValidAudience = realm.Audience;
        o.TokenValidationParameters.ValidateLifetime = true;
        o.TokenValidationParameters.NameClaimType = "preferred_username";
    }

    private static SessionPolicy ReadSessionPolicy(ConfigurationManager configuration)
    {
        var section = configuration.GetSection("Gddd:Session");
        return new SessionPolicy
        {
            IdleMinutes = section.GetValue("IdleMinutes", 30),
            AbsoluteHours = section.GetValue("AbsoluteHours", 8),
            AccessTokenMinutes = section.GetValue("AccessTokenMinutes", 30),
            // CẦN CHỐT: T2.2-OFFICE-HOURS.
            OfficeStart = ParseTime(section["OfficeStart"]),
            OfficeEnd = ParseTime(section["OfficeEnd"]),
        };
    }

    private static CitizenLoginPolicy ReadLoginPolicy(ConfigurationManager configuration)
    {
        // CẦN CHỐT: T2.2-REDIRECT-URIS.
        var uris = configuration.GetSection("Gddd:CitizenLogin:AllowedRedirectUris").GetChildren()
            .Select(c => Uri.TryCreate(c.Value, UriKind.Absolute, out var u) ? u : null)
            .OfType<Uri>()
            .ToList();
        return new CitizenLoginPolicy { AllowedRedirectUris = uris };
    }

    private static TimeOnly? ParseTime(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : TimeOnly.ParseExact(value, "HH:mm", CultureInfo.InvariantCulture);
}
