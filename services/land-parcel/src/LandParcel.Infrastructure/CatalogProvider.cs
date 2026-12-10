using LandParcel.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LandParcel.Infrastructure;

/// <summary>
/// Ảnh chụp danh mục (đơn vị hành chính, ánh xạ, loại đất) đọc bằng tài khoản dịch vụ trong phạm vi DI
/// riêng, giữ trong bộ nhớ một thời gian ngắn. Danh mục không có phạm vi địa bàn, không chứa dữ liệu cá nhân.
/// </summary>
public sealed class CatalogProvider(IServiceScopeFactory scopeFactory, TimeProvider timeProvider) : ICatalogProvider, IDisposable
{
    /// <summary>Thời gian giữ ảnh chụp. Tham số kỹ thuật, đề xuất của service.</summary>
    public static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(60);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private CatalogSnapshot? _snapshot;
    private DateTimeOffset _loadedAt;

    /// <inheritdoc />
    public async Task<CatalogSnapshot> GetAsync(CancellationToken cancellationToken)
    {
        var current = _snapshot;
        if (current is not null && timeProvider.GetUtcNow() - _loadedAt < CacheDuration)
        {
            return current;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_snapshot is { } fresh && timeProvider.GetUtcNow() - _loadedAt < CacheDuration)
            {
                return fresh;
            }

            await using var scope = SystemScopes.Create(scopeFactory, "admin-unit-catalog");
            var db = scope.ServiceProvider.GetRequiredService<ILandParcelDb>();
            var units = await db.AdminUnits.AsNoTracking().ToListAsync(cancellationToken);
            var mappings = await db.AdminUnitMappings.AsNoTracking().ToListAsync(cancellationToken);
            var types = await db.LandTypes.AsNoTracking().ToListAsync(cancellationToken);
            _snapshot = new CatalogSnapshot(units, mappings, types);
            _loadedAt = timeProvider.GetUtcNow();
            return _snapshot;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public void Invalidate() => _snapshot = null;

    /// <inheritdoc />
    public void Dispose() => _lock.Dispose();
}
