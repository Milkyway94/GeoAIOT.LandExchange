using Gddd.Landparcel.V1;
using Gddd.Outbox;
using Gddd.Transaction.V1;
using Identity.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Identity.Infrastructure;

/// <summary>Địa chỉ các service gRPC mà identity-service gọi (mục <c>Gddd:Grpc</c>).</summary>
public sealed class GrpcEndpointsOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Gddd:Grpc";

    /// <summary>Địa chỉ land-parcel-service (tên phường, xã).</summary>
    public Uri? LandParcelService { get; set; }

    /// <summary>Địa chỉ transaction-service (SettingService.GetSettings, task T2.C5).</summary>
    public Uri? TransactionService { get; set; }

    /// <summary>Địa chỉ document-service (StoreDelegationDeed, lưu/kiểm văn bản uỷ quyền công chứng).</summary>
    public Uri? DocumentService { get; set; }
}

/// <summary>Đăng ký hạ tầng của identity-service.</summary>
public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>Tên chuỗi kết nối (tài khoản svc_identity; mật khẩu từ biến môi trường, không ghi trong kho mã).</summary>
    public const string ConnectionStringName = "Identity";

    /// <summary>Đăng ký DbContext, kho, outbox (Kafka), mã hoá dữ liệu cá nhân, client Keycloak, client gRPC.</summary>
    public static IServiceCollection AddIdentityInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException($"Thiếu ConnectionStrings:{ConnectionStringName}.");
        }

        services.AddDbContext<IdentityDbContext>(o => o.UseNpgsql(connectionString, IdentityDbContext.MapEnums));
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IIdentityStore, IdentityStore>();
        services.AddScoped<IDirectoryQueries, DirectoryQueries>();
        services.AddScoped<IPrivacyRequestStore, PrivacyRequestStore>();
        services.AddSingleton(PiiSecrets.From(configuration));
        services.AddScoped<IPiiProtector, PgCryptoPiiProtector>();
        services.AddSingleton<IClientIpHasher, HmacClientIpHasher>();

        var outbox = configuration.GetSection(OutboxOptions.SectionName);
        services.AddGdddOutbox<IdentityDbContext>(o => outbox.Bind(o));

        services.Configure<KeycloakOptions>(configuration.GetSection(KeycloakOptions.SectionName));
        services.AddHttpClient<IKeycloakTokens, KeycloakTokenClient>();
        services.AddHttpClient<IKeycloakAdmin, KeycloakAdminClient>();
        services.AddHttpClient<ICitizenSessions, KeycloakCitizenSessions>();

        // CẦN CHỐT: T2.2-AUTH-STATE-STORE — thay bằng Redis khi chạy nhiều bản (bảng 13.3).
        services.AddDistributedMemoryCache();
        services.AddSingleton<IAuthStateStore, DistributedAuthStateStore>();

        var grpc = new GrpcEndpointsOptions();
        configuration.GetSection(GrpcEndpointsOptions.SectionName).Bind(grpc);
        // CẦN CHỐT: CC-106 (T0.5-INTERNAL-AUTH) — xác thực lời gọi gRPC nội bộ.
        services.AddGrpcClient<LandParcelService.LandParcelServiceClient>(o =>
            o.Address = grpc.LandParcelService ?? throw new InvalidOperationException("Thiếu Gddd:Grpc:LandParcelService."));
        services.AddScoped<IAdminUnitDirectory, GrpcAdminUnitDirectory>();
        services.AddScoped<IParcelDirectory, GrpcParcelDirectory>();
        services.AddGrpcClient<Gddd.Document.V1.DocumentService.DocumentServiceClient>(o =>
            o.Address = grpc.DocumentService ?? throw new InvalidOperationException("Thiếu Gddd:Grpc:DocumentService."));
        services.AddScoped<IDelegationDocumentStore, GrpcDelegationDocumentStore>();

        // Cấu hình hệ thống (access_review_months) qua SettingService của transaction-service, có đệm và làm mới khi
        // nhận setting.changed (task T2.C5, đề xuất).
        services.AddGrpcClient<SettingService.SettingServiceClient>(o =>
            o.Address = grpc.TransactionService ?? throw new InvalidOperationException("Thiếu Gddd:Grpc:TransactionService."));
        services.AddSingleton<ISettingSource, GrpcSettingSource>();

        // Rút đồng ý case_processing khi không còn hồ sơ chưa kết thúc (task T4.2): CaseAccessService.HasOpenCases.
        services.AddGrpcClient<CaseAccessService.CaseAccessServiceClient>(o =>
            o.Address = grpc.TransactionService ?? throw new InvalidOperationException("Thiếu Gddd:Grpc:TransactionService."));
        services.AddSingleton<IOpenCaseLookup, GrpcOpenCaseLookup>();
        // Hồ sơ liên quan của yêu cầu chủ thể dữ liệu (QT-PR14, task T4.C0): CaseAccessService.GetCaseAccessContext.
        services.AddSingleton<ICaseReferenceLookup, GrpcCaseReferenceLookup>();

        // Nhắc hạn và đánh dấu quá hạn yêu cầu của chủ thể dữ liệu (QT-PR5, QT-PR6). Không đổi due_at.
        services.Configure<PrivacyDeadlineOptions>(configuration.GetSection(PrivacyDeadlineOptions.SectionName));
        services.AddSingleton<PrivacyDeadlineWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<PrivacyDeadlineWorker>());
        var cacheOptions = new SettingCacheOptions();
        configuration.GetSection(SettingCacheOptions.SectionName).Bind(cacheOptions);
        services.AddSingleton(cacheOptions);
        services.AddSingleton<CachedSystemSettings>();
        services.AddSingleton<ISystemSettings>(sp => sp.GetRequiredService<CachedSystemSettings>());
        services.Configure<SettingEventsOptions>(configuration.GetSection(SettingEventsOptions.SectionName));
        services.AddHostedService<SettingChangedConsumer>();
        return services;
    }
}
