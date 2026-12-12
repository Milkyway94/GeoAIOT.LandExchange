using System.Diagnostics.CodeAnalysis;
using Gddd.DataScope;
using Gddd.Document.Application;
using Gddd.Document.Application.Commands;
using Gddd.Document.Application.Queries;
using Gddd.Document.Infrastructure.Grpc;
using Gddd.Document.Infrastructure.Persistence;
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

    /// <summary>identity-service (AccessService).</summary>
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

        services.AddScoped<UploadCaseDocumentHandler>();
        services.AddScoped<LinkSupplementDocumentsHandler>();
        services.AddScoped<DocumentQueries>();

        // Outbox: bản ghi kiểm toán và sự kiện phát qua bộ phát của Gddd.Outbox (không có cờ tắt).
        services.AddGdddOutbox<DocumentDbContext>(o => configuration.GetSection(OutboxOptions.SectionName).Bind(o));

        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.SectionName));
        services.AddHttpClient<IObjectStorage, S3ObjectStorage>();

        var signatureSection = configuration.GetSection(SignatureOptions.SectionName);
        services.Configure<SignatureOptions>(signatureSection);
        var timeout = signatureSection.Get<SignatureOptions>()?.HttpTimeout ?? TimeSpan.FromSeconds(10);
        services.AddHttpClient<OcspClient>(h => h.Timeout = timeout);
        services.AddHttpClient<CrlClient>(h => h.Timeout = timeout);
        services.AddHttpClient<IRemoteSigner, RemoteSigningClient>(h => h.Timeout = timeout);
        services.AddScoped<RevocationChecker>();
        services.AddScoped<IPdfSignatureVerifier, PadesVerifier>();
        services.AddScoped<PadesSigner>();

        var grpc = configuration.GetSection(GrpcEndpointsOptions.SectionName).Get<GrpcEndpointsOptions>() ?? new GrpcEndpointsOptions();
        // CẦN CHỐT: CC-106 (T0.5-INTERNAL-AUTH) — xác thực lời gọi gRPC nội bộ (mTLS hay token tài khoản dịch vụ).
        services.AddGrpcClient<Gddd.Transaction.V1.CaseAccessService.CaseAccessServiceClient>(o =>
            o.Address = grpc.TransactionService ?? throw new InvalidOperationException("Thiếu Gddd:Grpc:TransactionService."));
        services.AddGrpcClient<Gddd.Identity.V1.AccessService.AccessServiceClient>(o =>
            o.Address = grpc.IdentityService ?? throw new InvalidOperationException("Thiếu Gddd:Grpc:IdentityService."));
        services.AddScoped<ICaseAccessDirectory, GrpcCaseAccessDirectory>();
        services.AddScoped<IOfficerAccessProvider, GrpcOfficerAccessProvider>();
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
