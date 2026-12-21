using System.Diagnostics.CodeAnalysis;
using Gddd.Errors;
using Gddd.Observability;
using Gddd.Pricing.Api.Endpoints;
using Gddd.Pricing.Api.Grpc;
using Gddd.Pricing.Api.Security;
using Gddd.Pricing.Application.Commands;
using Gddd.Pricing.Application.Queries;
using Gddd.Pricing.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Gddd.Pricing.Api;

/// <summary>Điểm vào của pricing-service.</summary>
public static class Program
{
    /// <summary>Tên service trong OpenTelemetry và nhật ký.</summary>
    public const string ServiceName = "pricing-service";

    /// <summary>Chạy service.</summary>
    public static async Task Main(string[] args)
    {
        var app = Build(args);
        await app.RunAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Dựng ứng dụng. Kiểm thử tích hợp gọi trực tiếp: <paramref name="configure"/> chạy trước khi đăng ký
    /// dịch vụ (cấu hình, máy chủ thử), <paramref name="overrideServices"/> chạy sau (thay client gRPC giả lập).
    /// </summary>
    [RequiresUnreferencedCode("EF Core 10 chưa tương thích hoàn toàn với trimming.")]
    [RequiresDynamicCode("EF Core 10 chưa tương thích hoàn toàn với NativeAOT.")]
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
        {
            // REST qua gateway dùng HTTP/1.1; gRPC nội bộ dùng HTTP/2 không TLS trong cụm (TLS ở lưới dịch vụ).
            k.ListenAnyIP(configuration.GetValue("Gddd:Http:RestPort", 8080), o => o.Protocols = HttpProtocols.Http1);
            k.ListenAnyIP(configuration.GetValue("Gddd:Http:GrpcPort", 8081), o => o.Protocols = HttpProtocols.Http2);
        });

        var services = builder.Services;
        services.AddGdddErrors();
        services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, Contracts.PricingJsonContext.Default));
        services.AddPricingInfrastructure(configuration);

        var pricing = new PricingOptions();
        configuration.GetSection(PricingOptions.SectionName).Bind(pricing);
        services.AddSingleton(pricing);
        services.AddScoped<ParcelPriceEvaluator>();
        services.AddScoped<GetParcelReferencePriceHandler>();
        services.AddScoped<ParcelLandPriceHandler>();
        services.AddScoped<CompareLandPricesHandler>();
        services.AddScoped<LandPriceLookupHandler>();
        services.AddScoped<ListZonesHandler>();
        services.AddScoped<IssuePricePeriodHandler>();
        services.AddScoped<ExportLandPricesHandler>();
        services.AddScoped<UpdateKCoefficientHandler>();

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

        services.AddGrpc(o => o.Interceptors.Add<GdddGrpcExceptionInterceptor>());
        overrideServices?.Invoke(services);

        var app = builder.Build();
        app.UseGdddRequestId();
        app.UseExceptionHandler();
        MapHealthEndpoints(app);
        app.MapPricingEndpoints();
        app.MapGrpcService<PricingGrpcService>();
        return app;
    }

    /// <summary>
    /// /healthz (tiến trình sống) và /readyz (kết nối được PostgreSQL) như các service .NET khác; ẩn danh, không
    /// qua gateway (chỉ kubelet gọi), không trả dữ liệu nghiệp vụ.
    /// </summary>
    private static void MapHealthEndpoints(WebApplication app)
    {
        app.MapGet("/healthz", () => Results.Json(new Contracts.HealthStatusDto("ok"), Contracts.PricingJsonContext.Default.HealthStatusDto))
            .AllowAnonymous();
        app.MapGet("/readyz", async (IServiceScopeFactory scopes, CancellationToken ct) =>
        {
            var scope = scopes.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                var db = scope.ServiceProvider.GetRequiredService<PricingDbContext>();
                return await db.Database.CanConnectAsync(ct).ConfigureAwait(false)
                    ? Results.Json(new Contracts.HealthStatusDto("ready"), Contracts.PricingJsonContext.Default.HealthStatusDto)
                    : Results.Json(
                        new Contracts.HealthStatusDto("not_ready"),
                        Contracts.PricingJsonContext.Default.HealthStatusDto,
                        statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        }).AllowAnonymous();
    }
}
