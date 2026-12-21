using System.Diagnostics.CodeAnalysis;
using Gddd.DataScope;
using Gddd.Document.Application;
using Gddd.Document.Application.Commands;
using Gddd.Document.Application.Queries;
using Gddd.Document.Application.Retention;
using Gddd.Document.Application.Signing;
using Gddd.Document.Application.Templates;
using Gddd.Document.Infrastructure.Grpc;
using Gddd.Document.Infrastructure.Persistence;
using Gddd.Document.Infrastructure.Retention;
using Gddd.Document.Infrastructure.Signatures;
using Gddd.Document.Infrastructure.Storage;
using Gddd.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Gddd.Document.Infrastructure;

/// <summary>Địa chỉ các service gRPC mà document-service gọi (mục <c>Gddd:Grpc</c>).</summary>
public sealed class GrpcEndpointsOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Gddd:Grpc";

    /// <summary>transaction-service (CaseAccessService).</summary>
    public Uri? TransactionService { get; set; }

    /// <summary>identity-service (AccessService: ngữ cảnh cán bộ theo sub, công dân theo vneid_subject_id).</summary>
    public Uri? IdentityService { get; set; }
}

/// <summary>Đăng ký tầng ứng dụng và hạ tầng của document-service.</summary>
public static class DependencyInjection
{
    /// <summary>Tên chuỗi kết nối (tài khoản svc_document; mật khẩu từ kho bí mật, không trong tệp cấu hình).</summary>
    public const string ConnectionStringName = "Document";

    /// <summary>Đăng ký mọi thành phần.</summary>
    [RequiresUnreferencedCode("EF Core 10 chưa tương thích hoàn toàn với trimming (DocumentDbContext).")]
    [RequiresDynamicCode("EF Core 10 chưa tương thích hoàn toàn với NativeAOT (DocumentDbContext).")]
    public static IServiceCollection AddDocumentService(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<DataScopeAccessor>();
        services.AddScoped<IDataScopeAccessor>(sp => sp.GetRequiredService<DataScopeAccessor>());
        services.AddScoped<ActorContext>();

        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Thiếu ConnectionStrings:{ConnectionStringName}.");
        services.AddDbContext<DocumentDbContext>(o => o.UseNpgsql(connectionString, DocumentDbContext.ConfigureNpgsql));
        services.AddScoped<IDocumentStore, DocumentStore>();
        services.AddScoped<ISignatureVerificationLog, SignatureVerificationLog>();

        services.AddScoped<UploadCaseDocumentHandler>();
        services.AddScoped<LinkSupplementDocumentsHandler>();
        services.AddScoped<WithdrawCaseDocumentHandler>();
        services.AddScoped<SignDecisionDocumentHandler>();
        services.AddScoped<StoreRestrictionScanHandler>();
        services.AddScoped<StoreDelegationDeedHandler>();
        services.AddScoped<VerifyOfficerSignatureHandler>();
        services.AddScoped<GetDownloadUrlHandler>();
        services.AddScoped<DocumentQueries>();

        // Thời hạn lưu trữ, cờ giữ lại và biểu mẫu (task T4.3, T4.13). Loại giấy tờ áp dòng danh mục nào là
        // document_type.retention_policy_code (QT-RT5a); số tháng là dữ liệu nhập qua API (CẦN CHỐT: QT-RT6).
        services.Configure<RetentionOptions>(configuration.GetSection(RetentionOptions.SectionName));
        services.AddScoped<IRetentionStore, RetentionStore>();
        services.AddScoped<RetentionCommands>();
        services.AddScoped<DocumentTypeCommands>();
        services.AddScoped<LegalHoldCommands>();
        services.AddSingleton<RetentionWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<RetentionWorker>());
        services.AddScoped<ITemplateStore, TemplateStore>();
        services.AddScoped<TemplateCommands>();
        // CẦN CHỐT: T2.7-SCAN-STORAGE (CC-163) — giới hạn kích thước tệp nhận qua gRPC.
        services.AddSingleton(configuration.GetSection(InternalFileLimits.SectionName).Get<InternalFileLimits>() ?? new InternalFileLimits());

        // Outbox: bản ghi kiểm toán và sự kiện phát qua bộ phát của Gddd.Outbox (không có cờ tắt).
        services.AddGdddOutbox<DocumentDbContext>(o => configuration.GetSection(OutboxOptions.SectionName).Bind(o));

        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.SectionName));
        services.AddHttpClient<IObjectStorage, S3ObjectStorage>();

        var signatureSection = configuration.GetSection(SignatureOptions.SectionName);
        services.Configure<SignatureOptions>(signatureSection);
        var signatureOptions = signatureSection.Get<SignatureOptions>() ?? new SignatureOptions();
        // QT-SIG6 bước c (T2.C12): giá trị lạ của Signatures:CitizenCertificateIdentity thì không khởi động. CẦN CHỐT: CC-189.
        SignatureOptions.ParseCitizenCertificateIdentity(signatureOptions.CitizenCertificateIdentity);
        var timeout = signatureOptions.HttpTimeout;
        services.AddHttpClient<OcspClient>(h => h.Timeout = timeout);
        services.AddHttpClient<CrlClient>(h => h.Timeout = timeout);
        services.AddHttpClient<RemoteSigningClient>(h => h.Timeout = timeout);
        services.AddTransient<IRemoteSigner>(sp => sp.GetRequiredService<RemoteSigningClient>());
        services.AddTransient<IRemoteSignatureRegistry>(sp => sp.GetRequiredService<RemoteSigningClient>());
        services.AddHttpClient<ITimestampAuthority, TimestampAuthorityClient>(h => h.Timeout = timeout);
        services.AddScoped<RevocationChecker>();
        services.AddScoped<PadesVerifier>();
        services.AddScoped<IPdfSignatureVerifier>(sp => sp.GetRequiredService<PadesVerifier>());
        services.AddScoped<PadesSigner>();
        services.AddScoped<IDecisionDocumentSigner, DecisionDocumentSigner>();
        services.AddScoped<IOfficerSignatureVerifier, OfficerSignatureVerifier>();

        // Ký từ xa và gắn chứng thư (T2.5g theo hợp đồng T2.C11, docs/04 mục 3.6a, QT-SIG6). Đề xuất của tài liệu;
        // CẦN CHỐT: CC-169, CC-176, CC-189, CC-194.
        var signingOptions = signatureSection.Get<SigningRequestOptions>() ?? new SigningRequestOptions();
        signingOptions.Validate();
        services.Configure<SigningRequestOptions>(signatureSection);
        services.AddHttpClient<SignRequestClient>(h => h.Timeout = timeout);
        services.AddTransient<IRemoteSigningProvider>(sp => sp.GetRequiredService<SignRequestClient>());
        services.AddScoped<ISigningStore, SigningStore>();
        services.AddScoped<SignerBindingResolver>();
        services.AddSingleton<IOfficerCertificateRegistry, SystemOfficerCertificateRegistry>();
        services.AddScoped<ISignatureInspector, RemoteSignatureInspector>();
        services.AddScoped<ISignerCertificateSource, ProviderCertificateSource>();
        services.AddScoped<SigningRequestCommands>();
        services.AddScoped<SignerBindingCommands>();
        services.AddHostedService<SigningRequestExpiryWorker>();

        var grpc = configuration.GetSection(GrpcEndpointsOptions.SectionName).Get<GrpcEndpointsOptions>() ?? new GrpcEndpointsOptions();
        // CẦN CHỐT: CC-106 (T0.5-INTERNAL-AUTH) — xác thực lời gọi gRPC nội bộ (mTLS hay token tài khoản dịch vụ).
        services.AddGrpcClient<Gddd.Transaction.V1.CaseAccessService.CaseAccessServiceClient>(o =>
            o.Address = grpc.TransactionService ?? throw new InvalidOperationException("Thiếu Gddd:Grpc:TransactionService."));
        services.AddGrpcClient<Gddd.Identity.V1.AccessService.AccessServiceClient>(o =>
            o.Address = grpc.IdentityService ?? throw new InvalidOperationException("Thiếu Gddd:Grpc:IdentityService."));
        services.AddScoped<ICaseAccessDirectory, GrpcCaseAccessDirectory>();
        services.AddScoped<IOfficerAccessProvider, GrpcOfficerAccessProvider>();
        services.AddScoped<ICitizenDirectory, GrpcCitizenDirectory>();
        services.AddScoped<IDelegationChecker, GrpcDelegationChecker>();
        services.AddScoped<ICitizenSignerDirectory, GrpcCitizenSignerDirectory>();
        services.AddScoped<IOfficerDirectory, GrpcOfficerDirectory>();
        // Khoá chống lặp Idempotency-Key (docs/04 mục 1.6). CẦN CHỐT: T2.6-IDEMPOTENCY-STORE — Redis khi chạy nhiều bản.
        services.AddDistributedMemoryCache();
        return services;
    }
}

/// <summary>Dựng phạm vi DI cho tiến trình nền: người gọi là system, phạm vi dữ liệu là tài khoản dịch vụ.</summary>
public static class SystemScopes
{
    /// <summary>Phạm vi DI mới với ngữ cảnh tiến trình nền <paramref name="processName"/> (docs/06 mục 1.3).</summary>
    public static AsyncServiceScope Create(IServiceScopeFactory factory, string processName)
    {
        ArgumentNullException.ThrowIfNull(factory);
        var scope = factory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.ForServiceAccount(processName));
        scope.ServiceProvider.GetRequiredService<ActorContext>().SetSystem(processName);
        return scope;
    }

    /// <summary>Kiểm sẵn sàng: CSDL và kho đối tượng.</summary>
    public static async Task<bool> IsReadyAsync(IServiceScopeFactory factory, CancellationToken cancellationToken)
    {
        await using var scope = Create(factory, "readiness");
        var db = scope.ServiceProvider.GetRequiredService<DocumentDbContext>();
        if (!await db.Database.CanConnectAsync(cancellationToken))
        {
            return false;
        }

        return await scope.ServiceProvider.GetRequiredService<IObjectStorage>().IsReadyAsync(cancellationToken);
    }
}
