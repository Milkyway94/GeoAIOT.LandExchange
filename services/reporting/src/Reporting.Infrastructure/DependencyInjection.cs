using Gddd.DataScope;
using Gddd.Identity.V1;
using Gddd.Outbox;
using Gddd.Reporting.Application;
using Gddd.Reporting.Application.Commands;
using Gddd.Reporting.Application.Queries;
using Gddd.Reporting.Infrastructure.ClickHouse;
using Gddd.Reporting.Infrastructure.Grpc;
using Gddd.Reporting.Infrastructure.Jobs;
using Gddd.Reporting.Infrastructure.Lake;
using Gddd.Reporting.Infrastructure.Persistence;
using Gddd.Reporting.Infrastructure.Storage;
using Gddd.Transaction.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Doc = Gddd.Document.V1;

namespace Gddd.Reporting.Infrastructure;

/// <summary>Đăng ký tầng ứng dụng và hạ tầng của reporting-service.</summary>
public static class DependencyInjection
{
    /// <summary>Tên chuỗi kết nối (tài khoản svc_reporting; mật khẩu từ kho bí mật, không trong tệp cấu hình).</summary>
    public const string ConnectionStringName = "Reporting";

    /// <summary>Đăng ký mọi thành phần.</summary>
    public static IServiceCollection AddReportingService(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<DataScopeAccessor>();
        services.AddScoped<IDataScopeAccessor>(sp => sp.GetRequiredService<DataScopeAccessor>());

        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Thiếu ConnectionStrings:{ConnectionStringName}.");
        services.AddDbContext<ReportingDbContext>(o => o.UseNpgsql(connectionString, ReportingDbContext.ConfigureNpgsql));
        services.AddScoped<IReportingRepository>(sp => sp.GetRequiredService<ReportingDbContext>());

        var definitions = new ReportDefinitionsOptions();
        configuration.GetSection(ReportDefinitionsOptions.SectionName).Bind(definitions);
        services.AddSingleton(definitions);
        var exports = new ExportOptions();
        configuration.GetSection(ExportOptions.SectionName).Bind(exports);
        services.AddSingleton(exports);
        var prices = new MarketPriceOptions();
        configuration.GetSection(MarketPriceOptions.SectionName).Bind(prices);
        services.AddSingleton(prices);
        services.AddSingleton(LegacyNames(configuration));

        services.Configure<ClickHouseOptions>(configuration.GetSection(ClickHouseOptions.SectionName));
        services.AddHttpClient<ClickHouseClient>();
        services.AddScoped<IReportStore, ClickHouseReportStore>();

        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.SectionName));
        services.AddHttpClient(StorageOptions.SectionName);
        services.AddSingleton(sp => new ExportBucket(Bucket(sp, o => o.ExportBucket)));
        services.AddSingleton(sp => new LakeBucket(Bucket(sp, o => o.LakeBucket)));
        services.AddSingleton<IExportFileStorage, S3ExportFileStorage>();

        services.AddScoped<AdminReportQueries>();
        services.AddScoped<PublicReportQueries>();
        services.AddScoped<ExportBuilder>();
        services.AddScoped<ExportCommands>();
        services.AddScoped<PeriodicReportCommands>();
        services.AddScoped<DataQualityCommands>();

        var outbox = configuration.GetSection(OutboxOptions.SectionName);
        services.AddGdddOutbox<ReportingDbContext>(o => outbox.Bind(o));

        services.Configure<GrpcEndpointsOptions>(configuration.GetSection(GrpcEndpointsOptions.SectionName));
        var grpc = new GrpcEndpointsOptions();
        configuration.GetSection(GrpcEndpointsOptions.SectionName).Bind(grpc);

        // CẦN CHỐT: CC-106 (T0.5-INTERNAL-AUTH) — xác thực lời gọi gRPC nội bộ (mTLS hay token tài khoản dịch vụ).
        services.AddGrpcClient<AccessService.AccessServiceClient>(o => o.Address = Require(grpc.IdentityService, nameof(grpc.IdentityService)));
        services.AddGrpcClient<SettingService.SettingServiceClient>(o => o.Address = Require(grpc.TransactionService, nameof(grpc.TransactionService)));
        services.AddGrpcClient<CaseExportService.CaseExportServiceClient>(o => o.Address = Require(grpc.TransactionService, nameof(grpc.TransactionService)));
        services.AddGrpcClient<Doc.DocumentService.DocumentServiceClient>(o => o.Address = Require(grpc.DocumentService, nameof(grpc.DocumentService)));
        services.AddScoped<IdentityAccessProvider>();
        services.AddScoped<IOfficerAccessProvider>(sp => sp.GetRequiredService<IdentityAccessProvider>());
        services.AddScoped<IOfficerScopeDirectory>(sp => sp.GetRequiredService<IdentityAccessProvider>());
        services.AddScoped<ISystemSettings, GrpcSystemSettings>();
        services.AddScoped<ISignatureVerifier, GrpcSignatureVerifier>();
        services.AddScoped<ICaseListExportSource, GrpcCaseListExportSource>();

        services.Configure<LakeOptions>(configuration.GetSection(LakeOptions.SectionName));
        services.AddHostedService<StorageBootstrap>();
        services.AddHostedService<CdcLakeWriter>();
        services.Configure<JobOptions>(configuration.GetSection(JobOptions.SectionName));
        services.AddHostedService<ExportGenerationJob>();
        services.AddHostedService<PeriodicReportJob>();
        return services;
    }

    private static LegacyProvinceNameOptions LegacyNames(IConfiguration configuration)
    {
        var names = new LegacyProvinceNameOptions();
        foreach (var item in configuration.GetSection(LegacyProvinceNameOptions.SectionName).GetChildren())
        {
            if (!string.IsNullOrWhiteSpace(item.Value))
            {
                names.Names[item.Key] = item.Value;
            }
        }

        return names;
    }

    private static S3Bucket Bucket(IServiceProvider sp, Func<StorageOptions, string> name)
    {
        var options = sp.GetRequiredService<IOptions<StorageOptions>>().Value;
        var http = sp.GetRequiredService<IHttpClientFactory>().CreateClient(StorageOptions.SectionName);
        return new S3Bucket(http, options, name(options), sp.GetRequiredService<TimeProvider>());
    }

    private static Uri Require(Uri? value, string name) =>
        value ?? throw new InvalidOperationException($"Thiếu {GrpcEndpointsOptions.SectionName}:{name}.");
}
