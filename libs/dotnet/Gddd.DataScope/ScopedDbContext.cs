using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Gddd.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Gddd.DataScope;

/// <summary>
/// DbContext gốc cho service có bảng dữ liệu địa bàn hoặc nội dung hồ sơ. Lớp này áp hai bộ lọc ở
/// tầng truy vấn, không thể quên khai báo vì <see cref="OnModelCreating"/> bị khoá:
/// <list type="number">
/// <item>Thực thể <see cref="IAdminUnitScoped"/>: chỉ thấy bản ghi có admin_unit_code thuộc phạm vi
/// của ngữ cảnh (docs/06 mục 3.2 lớp 1, ràng buộc 10). Ngoài phạm vi thì như không tồn tại, nên
/// tầng API trả 404 (docs/06 mục 7.1 chặng 3).</item>
/// <item>Thực thể <see cref="ICaseContent"/>: ngữ cảnh không có quyền xem nội dung hồ sơ (quản trị hệ
/// thống) không thấy bản ghi nào (ràng buộc 9, AC-010).</item>
/// </list>
/// Ghi (<c>SaveChanges</c>) cũng bị chặn ngoài phạm vi. Ngữ cảnh rỗng (<see cref="DataScopeContext.None"/>)
/// không thấy và không ghi được gì.
/// </summary>
public abstract class ScopedDbContext : DbContext
{
    /// <summary>Tên bộ lọc truy vấn có tên (EF Core 10) của building block.</summary>
    public const string FilterName = "gddd_data_scope";

    private const string EfAotMessage =
        "EF Core 10 chưa tương thích hoàn toàn với trimming và NativeAOT; dùng mô hình và truy vấn biên dịch sẵn (https://aka.ms/efcore-docs-trimming).";

    private readonly IDataScopeAccessor _scopeAccessor;

    /// <summary>
    /// Tạo DbContext với bộ giữ ngữ cảnh phạm vi của yêu cầu. Hàm dựng của EF Core 10 mang
    /// RequiresUnreferencedCode và RequiresDynamicCode (EF Core chưa tương thích hoàn toàn với
    /// NativeAOT); building block chuyển tiếp hai thuộc tính đó thay vì che cảnh báo. Service chạy
    /// NativeAOT phải dùng mô hình biên dịch sẵn và truy vấn biên dịch sẵn của EF Core.
    /// </summary>
    [RequiresUnreferencedCode(EfAotMessage)]
    [RequiresDynamicCode(EfAotMessage)]
    protected ScopedDbContext(DbContextOptions options, IDataScopeAccessor scopeAccessor)
        : base(options)
    {
        ArgumentNullException.ThrowIfNull(scopeAccessor);
        _scopeAccessor = scopeAccessor;
    }

    /// <summary>Ngữ cảnh phạm vi hiện hành.</summary>
    public DataScopeContext DataScope => _scopeAccessor.Current;

    // Các thuộc tính dưới đây được bộ lọc truy vấn tham chiếu; EF Core đọc lại theo từng lần truy vấn
    // trên đúng thực thể DbContext đang dùng, nên mô hình lưu đệm không giữ ngữ cảnh của yêu cầu cũ.
    internal bool ScopeHasContext => _scopeAccessor.Current.Kind != DataScopeKind.None;

    internal bool ScopeIsCityWide => _scopeAccessor.Current.IsCityWide;

    internal string[] ScopeAdminUnitCodes => [.. _scopeAccessor.Current.AdminUnitCodes];

    internal bool ScopeCanViewCaseContent => _scopeAccessor.Current.Kind != DataScopeKind.None
        && _scopeAccessor.Current.CanViewCaseContent;

    /// <summary>Khai báo mô hình của service. Bộ lọc phạm vi áp sau bước này.</summary>
    protected abstract void ConfigureModel(ModelBuilder modelBuilder);

    /// <inheritdoc />
    protected sealed override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        ConfigureModel(modelBuilder);
        EnsureFiltersDeclared(modelBuilder);
    }

    /// <inheritdoc />
    public sealed override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnsureWritesInScope();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    /// <inheritdoc />
    public sealed override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnsureWritesInScope();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// Áp bộ lọc địa bàn cho một thực thể có dữ liệu địa bàn. Gọi trong <see cref="ConfigureModel"/>
    /// cho mọi thực thể <see cref="IAdminUnitScoped"/>; thực thể nào đồng thời là
    /// <see cref="ICaseContent"/> thì bộ lọc gồm luôn điều kiện xem nội dung hồ sơ.
    /// </summary>
    protected void ScopeByAdminUnit<TEntity>(EntityTypeBuilder<TEntity> builder)
        where TEntity : class, IAdminUnitScoped
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (typeof(ICaseContent).IsAssignableFrom(typeof(TEntity)))
        {
            builder.HasQueryFilter(FilterName, e =>
                ScopeCanViewCaseContent && (ScopeIsCityWide || ScopeAdminUnitCodes.Contains(e.AdminUnitCode)));
        }
        else
        {
            builder.HasQueryFilter(FilterName, e =>
                ScopeHasContext && (ScopeIsCityWide || ScopeAdminUnitCodes.Contains(e.AdminUnitCode)));
        }
    }

    /// <summary>
    /// Áp bộ lọc nội dung hồ sơ cho thực thể <see cref="ICaseContent"/> không mang mã địa bàn
    /// (ví dụ bảng con của hồ sơ). Gọi trong <see cref="ConfigureModel"/>.
    /// </summary>
    protected void ScopeAsCaseContent<TEntity>(EntityTypeBuilder<TEntity> builder)
        where TEntity : class, ICaseContent
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.HasQueryFilter(FilterName, e => ScopeCanViewCaseContent);
    }

    // Không dựng biểu thức bằng phản chiếu (không tương thích NativeAOT); thay vào đó kiểm khi dựng
    // mô hình: thực thể có phạm vi mà chưa gọi ScopeByAdminUnit hoặc ScopeAsCaseContent thì service
    // không khởi động được. Không có đường nào để một bảng có phạm vi chạy mà thiếu bộ lọc.
    private static void EnsureFiltersDeclared(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (entityType.BaseType is not null)
            {
                continue; // bộ lọc đặt ở gốc cây kế thừa
            }

            var clrType = entityType.ClrType;
            var needsFilter = typeof(IAdminUnitScoped).IsAssignableFrom(clrType) || typeof(ICaseContent).IsAssignableFrom(clrType);
            if (needsFilter && entityType.FindDeclaredQueryFilter(FilterName) is null)
            {
                throw new InvalidOperationException(
                    $"Thực thể {clrType.Name} có phạm vi dữ liệu nhưng chưa áp bộ lọc {FilterName}: gọi ScopeByAdminUnit hoặc ScopeAsCaseContent trong ConfigureModel.");
            }
        }
    }

    private void EnsureWritesInScope()
    {
        var scope = DataScope;
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            if (entry.Entity is ICaseContent && !ScopeCanViewCaseContent)
            {
                throw new GdddException(ErrorCodes.PermissionDenied);
            }

            if (entry.Entity is IAdminUnitScoped scoped)
            {
                var original = entry.State == EntityState.Added ? null : OriginalAdminUnitCode(entry);
                if (!scope.Covers(scoped.AdminUnitCode) || (original is not null && !scope.Covers(original)))
                {
                    throw new GdddException(ErrorCodes.DataScopeDenied);
                }
            }
        }
    }

    private static string? OriginalAdminUnitCode(EntityEntry entry)
    {
        var property = entry.Metadata.FindProperty(nameof(IAdminUnitScoped.AdminUnitCode));
        return property is null ? null : entry.OriginalValues[property] as string;
    }
}
