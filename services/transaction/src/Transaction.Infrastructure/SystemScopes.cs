using System.Security.Cryptography;
using System.Text;
using Gddd.DataScope;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Transaction.Application;

namespace Transaction.Infrastructure;

/// <summary>Dựng phạm vi DI cho tiến trình nền: người gọi là system, phạm vi dữ liệu là tài khoản dịch vụ.</summary>
public static class SystemScopes
{
    /// <summary>Phạm vi DI mới với ngữ cảnh tiến trình nền <paramref name="processName"/> (docs/06 mục 1.3).</summary>
    public static AsyncServiceScope Create(IServiceScopeFactory factory, string processName, string? requestId = null)
    {
        ArgumentNullException.ThrowIfNull(factory);
        var scope = factory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.ForServiceAccount(processName));
        var actor = scope.ServiceProvider.GetRequiredService<ActorContext>();
        actor.SetSystem(processName);
        actor.RequestId = requestId;
        return scope;
    }
}

/// <summary>ISystemScope: mỗi lần chạy một phạm vi DI và một DbContext riêng (giao dịch riêng).</summary>
public sealed class SystemScope(IServiceScopeFactory factory, ActorContext caller) : ISystemScope
{
    /// <inheritdoc />
    public async Task<T> RunAsync<T>(string processName, Func<IServiceProvider, Task<T>> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        await using var scope = SystemScopes.Create(factory, processName, caller.RequestId);
        return await work(scope.ServiceProvider);
    }
}

/// <summary>
/// Băm số định danh: sha256(số định danh + muối), cùng công thức với identity-service, land-parcel-service và
/// integration-gateway. Muối đọc từ GDDD_NATIONAL_ID_PEPPER hoặc Gddd:Pii:NationalIdPepper. CẦN CHỐT: CC-123 — nguồn bí mật.
/// </summary>
public sealed class NationalIdHasher : INationalIdHasher
{
    /// <summary>Độ dài tối thiểu của muối.</summary>
    public const int MinLength = 16;

    private readonly string _pepper;

    /// <summary>Đọc muối; thiếu hoặc ngắn thì không khởi động.</summary>
    public NationalIdHasher(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var pepper = configuration["GDDD_NATIONAL_ID_PEPPER"] ?? configuration["Gddd:Pii:NationalIdPepper"];
        _pepper = pepper is { Length: >= MinLength } ? pepper : throw new InvalidOperationException($"Thiếu GDDD_NATIONAL_ID_PEPPER (tối thiểu {MinLength} ký tự).");
    }

    /// <inheritdoc />
    public byte[] Hash(string nationalId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nationalId);
        return SHA256.HashData(Encoding.UTF8.GetBytes(nationalId.Trim() + _pepper));
    }
}
