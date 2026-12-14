using System.Text.Json;
using Gddd.DataScope;
using Gddd.Outbox;
using LandParcel.Application;
using LandParcel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LandParcel.Infrastructure.Persistence;

/// <summary>
/// DbContext của land-parcel-service, ánh xạ đúng bảng trong db/land_parcel và db/shared (không sinh
/// migration). Kế thừa <see cref="ScopedDbContext"/>: bộ lọc phạm vi lớp 1 khai bắt buộc, biến phiên lớp
/// 2 đặt đầu mỗi giao dịch. Nhà cung cấp (UseNpgsql) cấu hình qua options khi đăng ký, không ở đây.
/// </summary>
public sealed class LandParcelDbContext(
    DbContextOptions<LandParcelDbContext> options, IDataScopeAccessor scopeAccessor, ActorContext actor, TimeProvider clock)
    : ScopedDbContext(options, scopeAccessor), ILandParcelDb
{
    /// <summary>Người gọi của phạm vi (tác nhân của sự kiện do <see cref="TradeStatusChangedInterceptor"/> thêm).</summary>
    public ActorContext Actor => actor;

    /// <summary>Đồng hồ của service.</summary>
    public TimeProvider Clock => clock;

    /// <summary>Schema của service.</summary>
    public const string Schema = "land_parcel";

    /// <summary>Vùng dùng chung với transaction-service (ADR-001 hệ quả 2).</summary>
    public const string SharedSchema = "shared";

    /// <inheritdoc />
    public DbSet<Parcel> Parcels => Set<Parcel>();

    /// <inheritdoc />
    public DbSet<AdminUnit> AdminUnits => Set<AdminUnit>();

    /// <inheritdoc />
    public DbSet<AdminUnitMapping> AdminUnitMappings => Set<AdminUnitMapping>();

    /// <inheritdoc />
    public DbSet<LandType> LandTypes => Set<LandType>();

    /// <inheritdoc />
    public DbSet<Certificate> Certificates => Set<Certificate>();

    /// <inheritdoc />
    public DbSet<ParcelOwner> ParcelOwners => Set<ParcelOwner>();

    /// <inheritdoc />
    public DbSet<ParcelRestriction> Restrictions => Set<ParcelRestriction>();

    /// <inheritdoc />
    public DbSet<ParcelGeometry> Geometries => Set<ParcelGeometry>();

    /// <inheritdoc />
    public DbSet<PublicParcelRow> PublicParcels => Set<PublicParcelRow>();

    /// <inheritdoc />
    public DbSet<PublicParcelGeometryRow> PublicParcelGeometries => Set<PublicParcelGeometryRow>();

    /// <inheritdoc />
    public DbSet<SyncErrorQueueEntry> SyncErrors => Set<SyncErrorQueueEntry>();

    /// <inheritdoc />
    public DbSet<ParcelOpenCase> OpenCases => Set<ParcelOpenCase>();

    /// <inheritdoc />
    public DbContext Context => this;

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AdminUnit>(b =>
        {
            b.ToTable("admin_unit", Schema);
            b.HasKey(e => e.Code);
            b.Property(e => e.Centroid).HasColumnType("geometry(Point, 4326)");
            b.Property(e => e.Boundary).HasColumnType("geometry(MultiPolygon, 4326)");
            b.HasOne<AdminUnit>().WithMany().HasForeignKey(e => e.ParentCode);
            b.HasOne<AdminUnit>().WithMany().HasForeignKey(e => e.PreviousCode);
            Audited(b);
            b.Property(e => e.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<AdminUnitMapping>(b =>
        {
            b.ToTable("admin_unit_mapping", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.HasOne<AdminUnit>().WithMany().HasForeignKey(e => e.OldUnitCode);
            b.HasOne<AdminUnit>().WithMany().HasForeignKey(e => e.NewUnitCode);
            Audited(b);
        });

        modelBuilder.Entity<LandType>(b =>
        {
            b.ToTable("land_type", Schema);
            b.HasKey(e => e.Code);
        });

        modelBuilder.Entity<Parcel>(b =>
        {
            b.ToTable("land_parcel", SharedSchema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.AreaM2).HasColumnName("area_m2").HasPrecision(14, 2);
            b.Property(e => e.AreaM2Cadastral).HasColumnName("area_m2_cadastral").HasPrecision(14, 2);
            b.Property(e => e.PlanningAffectedAreaM2).HasColumnName("planning_affected_area_m2").HasPrecision(14, 2);
            b.Property(e => e.Version).IsConcurrencyToken();
            Audited(b);
            b.HasOne(e => e.Geometry).WithOne().HasForeignKey<ParcelGeometry>(g => g.ParcelId);
            b.HasMany(e => e.Certificates).WithOne().HasForeignKey(c => c.ParcelId);
            b.HasMany(e => e.Owners).WithOne().HasForeignKey(o => o.ParcelId);
            b.HasMany(e => e.Restrictions).WithOne(r => r.Parcel).HasForeignKey(r => r.ParcelId);
            ScopeByAdminUnit(b);
        });

        modelBuilder.Entity<ParcelGeometry>(b =>
        {
            b.ToTable("parcel_geometry", Schema);
            b.HasKey(e => e.ParcelId);
            b.Property(e => e.Geom).HasColumnType("geometry(MultiPolygon, 4326)");
            b.Property(e => e.Centroid).HasColumnType("geometry(Point, 4326)");
            b.Property(e => e.ComputedAreaM2).HasColumnName("computed_area_m2").HasPrecision(14, 2);
        });

        modelBuilder.Entity<Certificate>(b =>
        {
            b.ToTable("certificate", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.AreaM2).HasColumnName("area_m2").HasPrecision(14, 2);

            // Khoá tự tham chiếu replaced_by_id (V002): khai báo để EF chèn giấy mới trước giấy cũ trỏ tới nó khi
            // cả hai cùng đến trong một ảnh dữ liệu iLIS (T4.13, G-21).
            b.HasOne<Certificate>().WithMany().HasForeignKey(e => e.ReplacedById).OnDelete(DeleteBehavior.Restrict);
        });

        // V014 (task T4.C0): bản chiếu hồ sơ đang mở; chính sách hàng như certificate (lớp 2), không có cột địa bàn.
        modelBuilder.Entity<ParcelOpenCase>(b =>
        {
            b.ToTable("parcel_open_case", Schema);
            b.HasKey(e => new { e.ParcelId, e.CaseId });
        });

        modelBuilder.Entity<ParcelOwner>(b =>
        {
            b.ToTable("parcel_owner", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.ShareRatio).HasPrecision(6, 4);
            ScopeAsCaseContent(b);
        });

        modelBuilder.Entity<ParcelRestriction>(b =>
        {
            b.ToTable("parcel_restriction", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.AffectedAreaM2).HasColumnName("affected_area_m2").HasPrecision(14, 2);
            b.Property(e => e.CreatedAt).HasDefaultValueSql("now()").ValueGeneratedOnAdd();
            b.Property(e => e.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<SyncErrorQueueEntry>(b =>
        {
            b.ToTable("sync_error_queue", Schema);
            b.HasKey(e => e.Id);

            // Hai cột enum đọc dạng chuỗi (không MapEnum: tên giá trị sync_error_code có tiền tố e_); service chỉ
            // đọc bảng này và không lọc theo hai cột này trong SQL.
            b.Property(e => e.ErrorCode).HasColumnName("error_code");
            b.Property(e => e.Status).HasColumnName("status");
            b.Property(e => e.ExternalValue).HasColumnName("external_value").HasColumnType("jsonb");
            b.Property(e => e.AdminUnitCandidateCodes).HasColumnName("admin_unit_candidate_codes");
        });

        modelBuilder.Entity<PublicParcelRow>(b =>
        {
            b.ToView("public_land_parcel", SharedSchema);
            b.HasNoKey();
            b.Property(e => e.AreaM2).HasColumnName("area_m2").HasPrecision(14, 2);
        });

        modelBuilder.Entity<PublicParcelGeometryRow>(b =>
        {
            b.ToView("public_parcel_geometry", Schema);
            b.HasNoKey();
            b.Property(e => e.Geom).HasColumnType("geometry(MultiPolygon, 4326)");
            b.Property(e => e.Centroid).HasColumnType("geometry(Point, 4326)");
        });

        modelBuilder.ConfigureOutbox(Schema);
        ApplySnakeCaseColumns(modelBuilder);
    }

    private static void Audited<T>(EntityTypeBuilder<T> b)
        where T : class
    {
        b.Property<DateTimeOffset>("CreatedAt").HasDefaultValueSql("now()").ValueGeneratedOnAdd();
        b.Property<DateTimeOffset>("UpdatedAt").HasDefaultValueSql("now()").ValueGeneratedOnAdd();
    }

    // Tên cột trong db/ là snake_case của tên thuộc tính; cột đã đặt tên tường minh giữ nguyên.
    private static void ApplySnakeCaseColumns(ModelBuilder modelBuilder)
    {
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            if (entity.ClrType == typeof(OutboxMessage))
            {
                continue;
            }

            foreach (var property in entity.GetProperties())
            {
                if (property.FindAnnotation(Microsoft.EntityFrameworkCore.Metadata.RelationalAnnotationNames.ColumnName) is null)
                {
                    property.SetColumnName(JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name));
                }
            }
        }
    }
}
