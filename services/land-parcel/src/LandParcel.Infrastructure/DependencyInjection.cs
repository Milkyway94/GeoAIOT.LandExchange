using Gddd.DataScope;
using Gddd.Outbox;
using LandParcel.Application;
using LandParcel.Application.Commands;
using LandParcel.Application.Queries;
using LandParcel.Domain;
using LandParcel.Infrastructure.Identity;
using LandParcel.Infrastructure.Integration;
using LandParcel.Infrastructure.Messaging;
using LandParcel.Infrastructure.Persistence;
using LandParcel.Infrastructure.Search;
using LandParcel.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace LandParcel.Infrastructure;

/// <summary>Đăng ký tầng ứng dụng và hạ tầng.</summary>
public static class DependencyInjection
{
    /// <summary>Tên chuỗi kết nối (tài khoản svc_land_parcel; mật khẩu từ kho bí mật, không trong tệp cấu hình).</summary>
    public const string ConnectionStringName = "LandParcel";

    /// <summary>Đăng ký mọi thành phần của land-parcel-service.</summary>
    public static IServiceCollection AddLandParcel(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton(TimeProvider.System);

        services.AddScoped<DataScopeAccessor>();
        services.AddScoped<IDataScopeAccessor>(sp => sp.GetRequiredService<DataScopeAccessor>());
        services.AddScoped<ActorContext>();

        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Thiếu ConnectionStrings:{ConnectionStringName}.");
        // Bộ chặn SaveChanges phát parcel.trade_status_changed mỗi khi trade_status đổi (QT-R8).
        services.AddDbContext<LandParcelDbContext>(o => o.UseNpgsql(connectionString, ConfigureNpgsql)
            .AddInterceptors(TradeStatusChangedInterceptor.Instance));
        services.AddScoped<ILandParcelDb>(sp => sp.GetRequiredService<LandParcelDbContext>());

        services.Configure<SpatialOptions>(configuration.GetSection(SpatialOptions.SectionName));
        services.AddSingleton<CatalogProvider>();
        services.AddSingleton<ICatalogProvider>(sp => sp.GetRequiredService<CatalogProvider>());
        services.AddScoped<ParcelQueries>();
        services.AddScoped<AdminUnitQueries>();
        services.AddScoped<MapQueries>();
        services.Configure<MapOptions>(configuration.GetSection(MapOptions.SectionName));
        services.AddScoped<PublicQueries>();
        services.AddScoped<ParcelCommands>();
        services.AddScoped<SyncResolutionCommands>();
        services.AddScoped<AdminUnitCommands>();
        services.AddScoped<RestrictionCommands>();
        services.AddScoped<RestrictionQueries>();
        services.Configure<RestrictionOptions>(configuration.GetSection(RestrictionOptions.SectionName));
        services.AddSingleton<RestrictionExpiryJob>();
        services.AddHostedService(sp => sp.GetRequiredService<RestrictionExpiryJob>());
        services.Configure<RestrictionScanOptions>(configuration.GetSection(RestrictionScanOptions.SectionName));
        services.AddHttpClient<S3RestrictionScanStore>();
        services.Configure<DocumentOptions>(configuration.GetSection(DocumentOptions.SectionName));
        services.AddGrpcClient<Gddd.Document.V1.DocumentService.DocumentServiceClient>((sp, o) =>
        {
            o.Address = configuration.GetSection(DocumentOptions.SectionName).Get<DocumentOptions>()?.GrpcAddress
                ?? throw new InvalidOperationException($"Thiếu {DocumentOptions.SectionName}:GrpcAddress.");
        });
        services.AddScoped<IRestrictionScanStore, DocumentServiceScanStore>();
        services.AddScoped<ISignatureVerifier, GrpcSignatureVerifier>();
        services.AddScoped<ReconcileRequestCommands>();

        // Outbox: mọi sự kiện và bản ghi kiểm toán phát qua bộ phát của Gddd.Outbox (không tắt được).
        services.AddGdddOutbox<LandParcelDbContext>(o => configuration.GetSection(OutboxOptions.SectionName).Bind(o));

        services.Configure<ConsumerOptions>(configuration.GetSection(ConsumerOptions.SectionName));
        services.AddHostedService<SyncErrorConsumer>();
        services.AddScoped<IlisSnapshotCommands>();
        services.AddHostedService<IlisSnapshotConsumer>();
        services.Configure<IntegrationGatewayOptions>(configuration.GetSection(IntegrationGatewayOptions.SectionName));
        services.AddGrpcClient<Gddd.Integrationgateway.V1.IlisService.IlisServiceClient>((sp, o) =>
        {
            o.Address = configuration.GetSection(IntegrationGatewayOptions.SectionName).Get<IntegrationGatewayOptions>()?.GrpcAddress
                ?? throw new InvalidOperationException($"Thiếu {IntegrationGatewayOptions.SectionName}:GrpcAddress.");
        });
        services.AddScoped<IIlisLandUserSource, GrpcIlisLandUserSource>();
        services.AddScoped<IIlisSnapshotSource, GrpcIlisSnapshotSource>();
        services.AddScoped<ParcelResyncCommands>();
        services.AddScoped<IReconcileRequestSink, GrpcReconcileRequestSink>();
        services.AddSingleton<IlisAvailabilityCache>();
        services.AddScoped<IIlisAvailabilitySource, GrpcIlisAvailabilitySource>();

        services.Configure<ElasticsearchOptions>(configuration.GetSection(ElasticsearchOptions.SectionName));
        services.AddHttpClient<PublicParcelIndex>((sp, http) =>
        {
            var url = configuration.GetSection(ElasticsearchOptions.SectionName).Get<ElasticsearchOptions>()?.Url
                ?? throw new InvalidOperationException($"Thiếu {ElasticsearchOptions.SectionName}:Url.");
            http.BaseAddress = url.AbsoluteUri.EndsWith('/') ? url : new Uri(url.AbsoluteUri + "/");
        });
        services.AddTransient<IPublicParcelSearch>(sp => sp.GetRequiredService<PublicParcelIndex>());
        services.AddSingleton<PublicParcelIndexer>();
        services.AddHostedService<PublicIndexConsumer>();
        services.AddHostedService<RestrictionIndexConsumer>();

        services.Configure<IdentityOptions>(configuration.GetSection(IdentityOptions.SectionName));
        services.AddGrpcClient<Gddd.Identity.V1.AccessService.AccessServiceClient>((sp, o) =>
        {
            o.Address = configuration.GetSection(IdentityOptions.SectionName).Get<IdentityOptions>()?.GrpcAddress
                ?? throw new InvalidOperationException($"Thiếu {IdentityOptions.SectionName}:GrpcAddress.");
        });
        services.AddScoped<GrpcOfficerAccessProvider>();
        services.AddScoped<IOfficerAccessProvider>(sp => sp.GetRequiredService<GrpcOfficerAccessProvider>());
        services.AddScoped<ICitizenResolver>(sp => sp.GetRequiredService<GrpcOfficerAccessProvider>());
        services.AddScoped<ICitizenDirectory>(sp => sp.GetRequiredService<GrpcOfficerAccessProvider>());
        services.AddScoped<CitizenOwnerLinker>();
        return services;
    }

    /// <summary>Ánh xạ enum Postgres (đúng schema của db/) và PostGIS.</summary>
    public static void ConfigureNpgsql(NpgsqlDbContextOptionsBuilder o)
    {
        ArgumentNullException.ThrowIfNull(o);
        o.UseNetTopologySuite();
        o.MapEnum<AdminUnitLevel>("admin_unit_level", "land_parcel");
        o.MapEnum<AdminUnitStatus>("admin_unit_status", "land_parcel");
        o.MapEnum<CertificateStatus>("certificate_status", "land_parcel");
        o.MapEnum<RestrictionType>("restriction_type", "land_parcel");
        o.MapEnum<RestrictionStatus>("restriction_status", "land_parcel");
        o.MapEnum<RestrictionSource>("restriction_source", "land_parcel");
        o.MapEnum<RestrictionImpact>("restriction_impact", "land_parcel");
        o.MapEnum<OwnershipForm>("ownership_form", "shared");
        o.MapEnum<ParcelSyncStatus>("parcel_sync_status", "shared");
        o.MapEnum<ParcelTradeStatus>("parcel_trade_status", "shared");
        o.MapEnum<LandUseTermType>("land_use_term_type", "common");
        o.MapEnum<PartyKind>("party_kind", "common");
        o.MapEnum<VerificationConditionCode>("verification_condition_code", "common");
    }
}
