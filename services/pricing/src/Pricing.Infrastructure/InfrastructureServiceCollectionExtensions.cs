using System.Diagnostics.CodeAnalysis;
using Gddd.Identity.V1;
using Gddd.Landparcel.V1;
using Gddd.Outbox;
using Gddd.Pricing.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Gddd.Pricing.Infrastructure;

/// <summary>Địa chỉ các service gRPC mà pricing-service gọi (mục <c>Gddd:Grpc</c>).</summary>
public sealed class GrpcEndpointsOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Gddd:Grpc";

    /// <summary>Địa chỉ land-parcel-service.</summary>
    public Uri? LandParcelService { get; set; }

    /// <summary>Địa chỉ identity-service.</summary>
    public Uri? IdentityService { get; set; }
}

/// <summary>Đăng ký hạ tầng của pricing-service.</summary>
public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>Tên chuỗi kết nối (tài khoản svc_pricing, mật khẩu từ kho bí mật, không ghi trong kho mã).</summary>
    public const string ConnectionStringName = "Pricing";

    /// <summary>
    /// Đăng ký DbContext, kho đọc, bộ ghi, outbox (Kafka), client gRPC và bộ xác định vùng giá theo khai báo.
    /// </summary>
    [RequiresUnreferencedCode("EF Core 10 chưa tương thích hoàn toàn với trimming (PricingDbContext).")]
    [RequiresDynamicCode("EF Core 10 chưa tương thích hoàn toàn với NativeAOT (PricingDbContext).")]
    public static IServiceCollection AddPricingInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Thiếu ConnectionStrings:{ConnectionStringName}.");

        services.AddDbContext<PricingDbContext>(o => o.UseNpgsql(connectionString, PricingDbContext.MapEnums));
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IPricingReadStore, PricingReadStore>();
        services.AddScoped<IPricePeriodWriter, PricePeriodWriter>();
        services.AddScoped<IKCoefficientWriter, KCoefficientWriter>();
        services.Configure<LegacyProvinceNameOptions>(o =>
        {
            foreach (var item in configuration.GetSection(LegacyProvinceNameOptions.SectionName).GetChildren())
            {
                if (!string.IsNullOrWhiteSpace(item.Value))
                {
                    o.Names[item.Key] = item.Value;
                }
            }
        });
        services.AddScoped<ILandParcelDirectory, LandParcelGrpcDirectory>();
        services.AddScoped<IOfficerAccessProvider, IdentityAccessProvider>();

        // CẦN CHỐT: CC-104 — thay hiện thực khi quy tắc xác định vùng giá và vị trí được chốt.
        services.Configure<ParcelZoneDeclarationOptions>(configuration.GetSection(ParcelZoneDeclarationOptions.SectionName));
        services.AddSingleton<IParcelPriceZoneResolver, DeclaredParcelPriceZoneResolver>();

        var outbox = configuration.GetSection(OutboxOptions.SectionName);
        services.AddGdddOutbox<PricingDbContext>(o => outbox.Bind(o));

        var grpc = new GrpcEndpointsOptions();
        configuration.GetSection(GrpcEndpointsOptions.SectionName).Bind(grpc);
        // CẦN CHỐT: CC-106 (T0.5-INTERNAL-AUTH) — xác thực lời gọi gRPC nội bộ (mTLS hay token tài khoản dịch vụ).
        services.AddGrpcClient<LandParcelService.LandParcelServiceClient>(o =>
            o.Address = grpc.LandParcelService ?? throw new InvalidOperationException("Thiếu Gddd:Grpc:LandParcelService."));
        services.AddGrpcClient<AccessService.AccessServiceClient>(o =>
            o.Address = grpc.IdentityService ?? throw new InvalidOperationException("Thiếu Gddd:Grpc:IdentityService."));
        return services;
    }
}
