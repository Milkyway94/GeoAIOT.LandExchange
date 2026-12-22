using Gddd.DataScope;
using Gddd.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;
using Transaction.Application;
using Transaction.Domain;
using Transaction.Infrastructure.Integration;
using Transaction.Infrastructure.Messaging;
using Transaction.Infrastructure.Persistence;

namespace Transaction.Infrastructure;

/// <summary>Đăng ký tầng ứng dụng và hạ tầng của transaction-service.</summary>
public static class DependencyInjection
{
    /// <summary>Tên chuỗi kết nối (tài khoản svc_transaction; mật khẩu từ kho bí mật, không trong tệp cấu hình).</summary>
    public const string ConnectionStringName = "Transaction";

    /// <summary>Đăng ký mọi thành phần.</summary>
    public static IServiceCollection AddTransactionService(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<DataScopeAccessor>();
        services.AddScoped<IDataScopeAccessor>(sp => sp.GetRequiredService<DataScopeAccessor>());
        services.AddScoped<ActorContext>();

        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Thiếu ConnectionStrings:{ConnectionStringName}.");
        services.AddDbContext<TransactionDbContext>(o => o.UseNpgsql(connectionString, ConfigureNpgsql));
        services.AddScoped<ITransactionDb>(sp => sp.GetRequiredService<TransactionDbContext>());

        services.Configure<CaseOptions>(configuration.GetSection(CaseOptions.SectionName));
        services.AddScoped<CaseStore>();
        services.AddScoped<CaseWorkflow>();
        services.AddScoped<Article55Service>();
        services.AddScoped<RiskFlagEvaluator>();
        services.AddScoped<CitizenCaseCommands>();
        services.AddScoped<CaseDetailCommands>();
        services.AddScoped<OfficerCaseCommands>();
        services.AddScoped<SystemCaseCommands>();
        services.AddScoped<CaseQueries>();
        services.AddScoped<WorkloadQueries>();
        services.AddScoped<CaseListExportService>();
        services.AddScoped<CatalogQueries>();
        services.AddScoped<PublicQueries>();
        services.AddScoped<SignatureGate>();
        services.Configure<FinanceOptions>(configuration.GetSection(FinanceOptions.SectionName));
        services.Configure<PaymentReturnOptions>(configuration.GetSection(PaymentReturnOptions.SectionName));
        // V3 L1 (task T3.14): cảnh báo thiếu tài khoản Kho bạc, thời hạn đơn trực tuyến ngay lúc khởi động.
        services.AddHostedService<FinanceConfigurationCheck>();
        services.AddHostedService<CaseSettingsCheck>();
        services.AddScoped<FinanceRecorder>();
        services.AddScoped<FinanceQueries>();
        services.AddScoped<PaymentCommands>();
        services.AddScoped<EscrowCommands>();
        services.AddScoped<ReconciliationService>();
        services.AddScoped<CaseStepCommands>();
        services.AddScoped<PartyLinker>();
        services.AddScoped<IntegrationResultCommands>();
        services.AddScoped<ISystemScope, SystemScope>();
        services.AddScoped<SettingCommands>();
        services.AddScoped<ComplaintCommands>();
        services.TryAddSingleton<INationalIdHasher, NationalIdHasher>();

        // Outbox: mọi sự kiện và bản ghi kiểm toán phát qua Gddd.Outbox; không có cờ tắt ghi mốc.
        services.AddGdddOutbox<TransactionDbContext>(o => configuration.GetSection(OutboxOptions.SectionName).Bind(o));

        services.Configure<ServiceEndpointsOptions>(configuration.GetSection(ServiceEndpointsOptions.SectionName));
        var endpoints = configuration.GetSection(ServiceEndpointsOptions.SectionName).Get<ServiceEndpointsOptions>() ?? new ServiceEndpointsOptions();
        services.AddGrpcClient<Gddd.Landparcel.V1.LandParcelService.LandParcelServiceClient>(o => o.Address = Require(endpoints.LandParcel, "LandParcel"));
        services.AddGrpcClient<Gddd.Pricing.V1.PricingService.PricingServiceClient>(o => o.Address = Require(endpoints.Pricing, "Pricing"));
        services.AddGrpcClient<Gddd.Document.V1.DocumentService.DocumentServiceClient>(o => o.Address = Require(endpoints.Document, "Document"));
        services.AddGrpcClient<Gddd.Blockchain.V1.AnchorService.AnchorServiceClient>(o => o.Address = Require(endpoints.Blockchain, "Blockchain"));
        services.AddGrpcClient<Gddd.Identity.V1.AccessService.AccessServiceClient>(o => o.Address = Require(endpoints.Identity, "Identity"));
        var gateway = Require(endpoints.IntegrationGateway, "IntegrationGateway");
        services.AddGrpcClient<Gddd.Integrationgateway.V1.PaymentGatewayService.PaymentGatewayServiceClient>(o => o.Address = gateway);
        services.AddGrpcClient<Gddd.Integrationgateway.V1.TreasuryService.TreasuryServiceClient>(o => o.Address = gateway);
        services.AddGrpcClient<Gddd.Integrationgateway.V1.NotaryService.NotaryServiceClient>(o => o.Address = gateway);
        services.AddGrpcClient<Gddd.Integrationgateway.V1.TaxService.TaxServiceClient>(o => o.Address = gateway);
        services.TryAddScoped<IParcelDirectory, GrpcParcelDirectory>();
        services.TryAddScoped<IReferencePriceSource, GrpcReferencePriceSource>();
        services.TryAddScoped<IDocumentDirectory, GrpcDocumentDirectory>();
        services.TryAddScoped<IAnchorStatusSource, GrpcAnchorStatusSource>();
        services.TryAddScoped<IOfficerScopeChecker, GrpcOfficerScopeChecker>();
        services.TryAddScoped<IOfficerAccessProvider, GrpcOfficerAccessProvider>();
        services.TryAddScoped<ICitizenDirectory, GrpcCitizenDirectory>();
        services.TryAddScoped<IDelegationDirectory, GrpcDelegationDirectory>();
        services.TryAddScoped<IParcelCaseHold, GrpcParcelCaseHold>();
        // Trạng thái lớp sổ cái qua AnchorService.GetLedgerStatus (QT-AL8): không đọc được thì không cutover (QT-S2a).
        services.TryAddScoped<ILedgerStatusSource, GrpcLedgerStatusSource>();
        services.TryAddScoped<IOfficerDirectory, GrpcOfficerDirectory>();
        // Kiểm chữ ký số (QT-SIG1): không có hiện thực nào bỏ qua bước kiểm.
        services.TryAddScoped<ISignatureVerifier, GrpcSignatureVerifier>();
        // Cổng thanh toán, Kho bạc, Thuế, công chứng: qua integration-gateway (gRPC, task T3.C1).
        services.TryAddScoped<IPaymentGateway, GrpcPaymentGateway>();
        services.TryAddScoped<ITreasuryStatementSource, GrpcTreasurySource>();
        services.TryAddScoped<ITreasuryMismatchRegistry, GrpcTreasuryMismatchRegistry>();
        services.TryAddScoped<INotaryGateway, GrpcNotaryGateway>();
        services.TryAddScoped<ITaxGateway, GrpcTaxGateway>();

        services.Configure<ConsumerOptions>(configuration.GetSection(ConsumerOptions.SectionName));
        // CẦN CHỐT: T2.6-IDEMPOTENCY-STORE — Redis khi chạy nhiều bản; hiện là bộ nhớ trong tiến trình.
        services.AddDistributedMemoryCache();
        services.AddSingleton<ProcessedEvents>();
        services.AddSingleton<RestrictionEventProcessor>();
        services.AddHostedService<RestrictionEventsConsumer>();
        services.AddHostedService<ParcelLockedConsumer>();
        services.AddSingleton<CaseHoldEventProcessor>();
        services.AddHostedService<CaseHoldConsumer>();
        services.AddSingleton<ParcelTradeStatusProcessor>();
        services.AddHostedService<ParcelTradeStatusConsumer>();
        services.AddSingleton<SessionRevocationList>();
        services.AddSingleton<SessionRevokedProcessor>();
        services.AddHostedService<SessionRevokedConsumer>();
        // Kết quả liên thông (task T3.C1) và gửi hồ sơ công chứng, thuế theo trạng thái hồ sơ.
        services.AddSingleton<IntegrationEventProcessor>();
        services.AddHostedService<PaymentResultConsumer>();
        services.AddHostedService<TreasuryEntryConsumer>();
        services.AddHostedService<NotaryResultConsumer>();
        services.AddHostedService<TaxNoticeConsumer>();
        services.AddHostedService<CaseIntegrationConsumer>();
        services.AddHostedService<CaseTimersService>();
        services.AddHostedService<TreasuryReconcileScheduler>();
        // Gửi lại SetParcelCaseHold một lần cho hồ sơ đang mở sau khi triển khai (task T4.5, QT-P7).
        services.Configure<ParcelHoldResyncOptions>(configuration.GetSection(ParcelHoldResyncOptions.SectionName));
        services.AddHostedService<ParcelHoldResyncService>();

        // Phân vùng tháng của listing_view: khi khởi động và mỗi ngày (docs/10 mục 10.6).
        services.Configure<PartitionOptions>(configuration.GetSection(PartitionOptions.SectionName));
        services.AddSingleton<ListingViewPartitionService>();
        services.AddHostedService(sp => sp.GetRequiredService<ListingViewPartitionService>());
        return services;
    }

    /// <summary>Ánh xạ enum Postgres đúng schema của db/.</summary>
    public static void ConfigureNpgsql(NpgsqlDbContextOptionsBuilder o)
    {
        ArgumentNullException.ThrowIfNull(o);
        o.MapEnum<CaseType>("case_type", "common");
        o.MapEnum<CaseState>("case_state", "common");
        o.MapEnum<CasePartyRole>("case_party_role", "common");
        o.MapEnum<PartyKind>("party_kind", "common");
        o.MapEnum<VerificationConditionCode>("verification_condition_code", "common");
        o.MapEnum<LandUseTermType>("land_use_term_type", "common");
        o.MapEnum<ParcelTradeStatus>("parcel_trade_status", "shared");
        o.MapEnum<ParcelSyncStatus>("parcel_sync_status", "shared");
        o.MapEnum<VerificationResult>("verification_result", "transaction");
        o.MapEnum<VerificationDataSource>("verification_data_source", "transaction");
        o.MapEnum<SupplementStatus>("supplement_status", "transaction");
        o.MapEnum<SupplementaryCheckCode>("supplementary_check_code", "transaction");
        o.MapEnum<RiskFlagCode>("risk_flag_code", "transaction");
        o.MapEnum<RiskFlagStatus>("risk_flag_status", "transaction");
        o.MapEnum<ListingStatus>("listing_status", "transaction");
        o.MapEnum<FeeType>("fee_type", "transaction");
        o.MapEnum<FeePayerRole>("fee_payer_role", "transaction");
        o.MapEnum<FeeStatus>("fee_status", "transaction");
        o.MapEnum<PaymentMethod>("payment_method", "transaction");
        o.MapEnum<PaymentOrderStatus>("payment_order_status", "transaction");
        o.MapEnum<PaymentTxnStatus>("payment_txn_status", "transaction");
        o.MapEnum<EscrowStatus>("escrow_status", "transaction");
        o.MapEnum<EscrowMovementType>("escrow_movement_type", "transaction");
        o.MapEnum<ReconciliationStatus>("reconciliation_status", "transaction");
        o.MapEnum<InheritanceBasis>("inheritance_basis", "transaction");
        o.MapEnum<LeaseRentCycle>("lease_rent_cycle", "transaction");
        o.MapEnum<ComplaintType>("complaint_type", "transaction");
        o.MapEnum<ComplaintStatus>("complaint_status", "transaction");
    }

    private static Uri Require(Uri? value, string name) =>
        value ?? throw new InvalidOperationException($"Thiếu {ServiceEndpointsOptions.SectionName}:{name}.");
}
