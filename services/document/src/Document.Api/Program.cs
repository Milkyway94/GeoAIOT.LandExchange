using System.Diagnostics.CodeAnalysis;
using Gddd.Document.Api.Auth;
using Gddd.Document.Api.Contracts;
using Gddd.Document.Api.Endpoints;
using Gddd.Document.Api.Grpc;
using Gddd.Document.Infrastructure;
using Gddd.Errors;
using Gddd.Observability;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Gddd.Document.Api;

/// <summary>Điểm vào của document-service.</summary>
public static class Program
{
    /// <summary>Tên service trong OpenTelemetry và nhật ký.</summary>
    public const string ServiceName = "document-service";

    // Phần bao của thông điệp gRPC ngoài nội dung tệp (các trường chuỗi, mã định danh).
    private const int GrpcEnvelopeBytes = 64 * 1024;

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
            k.Limits.MaxRequestBodySize = DocumentEndpoints.MaxUploadRequestBytes;
        });

        var services = builder.Services;
        // Trước bộ xử lý chung: SIGNER_CERTIFICATE_NOT_REGISTERED chưa có trong Gddd.Errors (xem SignerCertificateErrorHandler).
        services.AddExceptionHandler<SignerCertificateErrorHandler>();
        services.AddGdddErrors();
        services.ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, DocumentJsonContext.Default));
        services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = DocumentEndpoints.MaxUploadRequestBytes);
        services.AddDocumentService(configuration);

        var authSection = configuration.GetSection(AuthOptions.SectionName);
        services.Configure<AuthOptions>(authSection);
        var auth = authSection.Get<AuthOptions>() ?? new AuthOptions();
        services.AddAuthentication()
            .AddJwtBearer(AuthOptions.OfficerScheme, o => ConfigureRealm(o, auth.Officer))
            .AddJwtBearer(AuthOptions.CitizenScheme, o => ConfigureRealm(o, auth.Citizen));
        services.AddAuthorization();

        // Giới hạn thông điệp gRPC theo tệp lớn nhất nhận qua SignDocument, StoreRestrictionScan (CC-163) cộng phần bao.
        var limits = configuration.GetSection(Gddd.Document.Application.InternalFileLimits.SectionName).Get<Gddd.Document.Application.InternalFileLimits>() ?? new Gddd.Document.Application.InternalFileLimits();
        services.AddGrpc(o =>
        {
            o.Interceptors.Add<InternalCallInterceptor>();
            o.MaxReceiveMessageSize = (int)Math.Min(int.MaxValue, Math.Max(limits.RestrictionScanMaxBytes, limits.DecisionPdfMaxBytes) + GrpcEnvelopeBytes);
        });
        overrideServices?.Invoke(services);

        var app = builder.Build();
        app.UseGdddRequestId();
        app.UseExceptionHandler();

        app.MapGet("/healthz", () => Results.Json(new HealthDto("ok"), DocumentJsonContext.Default.HealthDto));
        app.MapGet("/readyz", async (IServiceScopeFactory scopes, CancellationToken ct) =>
            await SystemScopes.IsReadyAsync(scopes, ct)
                ? Results.Json(new HealthDto("ready"), DocumentJsonContext.Default.HealthDto)
                : Results.Json(new HealthDto("not_ready"), DocumentJsonContext.Default.HealthDto, statusCode: StatusCodes.Status503ServiceUnavailable));
        app.MapDocumentEndpoints();
        app.MapSigningEndpoints();
        app.MapGrpcService<DocumentGrpcService>();
        return app;
    }

    private static void ConfigureRealm(JwtBearerOptions o, RealmOptions realm)
    {
        o.Authority = realm.Authority;
        o.Audience = realm.Audience;
        o.MapInboundClaims = false;
        o.RequireHttpsMetadata = realm.Authority?.StartsWith("https://", StringComparison.Ordinal) ?? true;
        o.TokenValidationParameters.ValidateIssuer = true;
        o.TokenValidationParameters.ValidateAudience = true;
        o.TokenValidationParameters.ValidateLifetime = true;
    }
}
