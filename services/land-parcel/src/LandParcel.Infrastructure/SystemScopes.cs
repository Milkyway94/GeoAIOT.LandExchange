using Gddd.DataScope;
using LandParcel.Application;
using Microsoft.Extensions.DependencyInjection;

namespace LandParcel.Infrastructure;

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

    /// <summary>Phạm vi DI mới cho đọc công khai (DataScopeContext.Public, vai trò gddd_public_read).</summary>
    public static AsyncServiceScope CreatePublic(IServiceScopeFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        var scope = factory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.Public);
        scope.ServiceProvider.GetRequiredService<ActorContext>().SetPublic();
        return scope;
    }
}
