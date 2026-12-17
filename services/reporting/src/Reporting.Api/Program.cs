using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Observability;
using Gddd.Reporting.Api.Endpoints;
using Gddd.Reporting.Api.Security;
using Gddd.Reporting.Infrastructure;
using Gddd.Reporting.Infrastructure.ClickHouse;
using Gddd.Reporting.Infrastructure.Persistence;
using Gddd.Reporting.Infrastructure.Storage;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Gddd.Reporting.Api;

/// <summary>Điểm vào của reporting-service.</summary>
public static class Program
{
    /// <summary>Tên service trong OpenTelemetry và nhật ký.</summary>
    public const string ServiceName = "reporting-service";

    /// <summary>Chạy service.</summary>
    public static async Task Main(string[] args)
    {
        var app = Build(args);
        await app.RunAsync();
    }

    /// <summary>
    /// Dựng ứng dụng. Kiểm thử tích hợp gọi trực tiếp: <paramref name="configure"/> chạy trước khi đăng ký dịch vụ,
    /// <paramref name="overrideServices"/> chạy sau (thay client gRPC giả lập).
    /// </summary>
    public static WebApplication Build(
        string[] args,
        Action<WebApplicationBuilder>? configure = null,
        Action<IServiceCollection>? overrideServices = null)
    {
        var builder = WebApplication.CreateSlimBuilder(args);
        configure?.Invoke(builder);
        var configuration = builder.Configuration;

        builder.AddGdddObservability(ServiceName, o => o.UseOtlpExporter = configuration.GetValue("Gddd:Observability:UseOtlpExporter", true));
        builder.WebHost.ConfigureKestrel(k =>
            k.ListenAnyIP(configuration.GetValue("Gddd:Http:RestPort", 8080), o => o.Protocols = HttpProtocols.Http1));

        var services = builder.Services;
        services.AddGdddErrors();
        services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, ReportingJsonContext.Default));
        services.AddReportingService(configuration);

        var authSection = configuration.GetSection(OfficerAuthOptions.SectionName);
        services.Configure<OfficerAuthOptions>(authSection);
        var auth = new OfficerAuthOptions();
        authSection.Bind(auth);

        // Kiểm aud bắt buộc (docs/04 mục 2.3, KC-01).
        if (string.IsNullOrWhiteSpace(auth.Audience))
        {
            throw new InvalidOperationException("Thiếu Gddd:Auth:Audience: service phải kiểm aud của token.");
        }

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
        {
            o.Authority = auth.Authority;
            o.Audience = auth.Audience;
            o.TokenValidationParameters.ValidAudience = auth.Audience;
            o.RequireHttpsMetadata = auth.RequireHttpsMetadata;
            o.MapInboundClaims = false;
            o.TokenValidationParameters.ValidateIssuer = true;
            o.TokenValidationParameters.ValidateAudience = true;
            o.TokenValidationParameters.ValidateLifetime = true;
        });
        services.AddAuthorization();
        overrideServices?.Invoke(services);

        var app = builder.Build();
        app.UseGdddRequestId();
        app.UseExceptionHandler();
        MapHealthEndpoints(app);
        app.MapReportingEndpoints();
        return app;
    }

    /// <summary>/healthz (tiến trình sống) và /readyz (PostgreSQL, ClickHouse, bucket tệp kết xuất); ẩn danh, không trả dữ liệu nghiệp vụ.</summary>
    private static void MapHealthEndpoints(WebApplication app)
    {
        app.MapGet("/healthz", () => Results.Json(new JsonObject { ["status"] = "ok" }, ReportingJsonContext.Default.JsonObject)).AllowAnonymous();
        app.MapGet("/readyz", async (IServiceScopeFactory scopes, CancellationToken ct) =>
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
            var clickHouse = scope.ServiceProvider.GetRequiredService<ClickHouseClient>();
            var exports = scope.ServiceProvider.GetRequiredService<ExportBucket>();
            var ready = await db.Database.CanConnectAsync(ct) && await clickHouse.IsReadyAsync(ct) && await exports.Bucket.IsReadyAsync(ct);
            return Results.Json(
                new JsonObject { ["status"] = ready ? "ready" : "not_ready" },
                ReportingJsonContext.Default.JsonObject,
                statusCode: ready ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
        }).AllowAnonymous();
    }
}
