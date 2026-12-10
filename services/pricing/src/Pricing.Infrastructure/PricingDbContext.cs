using System.Diagnostics.CodeAnalysis;
using Gddd.Outbox;
using Gddd.Pricing.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gddd.Pricing.Infrastructure;

/// <summary>
/// DbContext của pricing-service, ánh xạ đúng tên bảng, cột của db/pricing/migrations/V001__init.sql.
/// Không sinh migration (migration là của contract-owner).
/// <para>
/// Không kế thừa <c>Gddd.DataScope.ScopedDbContext</c>: không bảng nào của schema pricing có dữ liệu địa bàn
/// thuộc phạm vi cán bộ hay nội dung hồ sơ — bảng giá, vùng giá, hệ số K là dữ liệu công khai theo kỳ, và
/// db/pricing/migrations/V002__access.sql ghi rõ không có chính sách hàng. Quyền ghi kiểm ở mã quyền
/// <c>config.land_price</c> (docs/06 mục 2.5), không theo địa bàn.
/// </para>
/// </summary>
public sealed class PricingDbContext : DbContext
{
    private const string EfAotMessage =
        "EF Core 10 chưa tương thích hoàn toàn với trimming và NativeAOT (https://aka.ms/efcore-docs-trimming).";

    /// <summary>
    /// Hàm dựng của EF Core 10 mang RequiresUnreferencedCode và RequiresDynamicCode; chuyển tiếp hai thuộc
    /// tính như Gddd.DataScope.ScopedDbContext, không che cảnh báo.
    /// </summary>
    [RequiresUnreferencedCode(EfAotMessage)]
    [RequiresDynamicCode(EfAotMessage)]
    public PricingDbContext(DbContextOptions<PricingDbContext> options)
        : base(options)
    {
    }

    /// <summary>Schema của service.</summary>
    public const string Schema = "pricing";

    /// <summary>Tên enum Postgres của vị trí.</summary>
    public const string PositionEnumName = "land_price_position";

    /// <summary>land_price_zone.</summary>
    public DbSet<LandPriceZone> Zones => Set<LandPriceZone>();

    /// <summary>land_price_table.</summary>
    public DbSet<LandPriceTableRow> PriceRows => Set<LandPriceTableRow>();

    /// <summary>k_coefficient.</summary>
    public DbSet<KCoefficient> KCoefficients => Set<KCoefficient>();

    /// <summary>Đăng ký enum Postgres cho Npgsql (gọi trong <c>UseNpgsql</c>).</summary>
    public static void MapEnums(Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder npgsql)
    {
        ArgumentNullException.ThrowIfNull(npgsql);
        npgsql.MapEnum<LandPricePosition>(PositionEnumName, Schema, PositionNameTranslator.Instance);
    }

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<LandPriceZone>(b =>
        {
            b.ToTable("land_price_zone");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(e => e.ZoneCode).HasColumnName("zone_code");
            b.Property(e => e.Name).HasColumnName("name");
            b.Property(e => e.AdminUnitCode).HasColumnName("admin_unit_code");
            b.Property(e => e.StreetName).HasColumnName("street_name");
            b.Property(e => e.SegmentDesc).HasColumnName("segment_desc");
            b.Property(e => e.PricePeriodId).HasColumnName("price_period_id");
            b.Property(e => e.IsActive).HasColumnName("is_active");
            b.Property(e => e.Version).HasColumnName("version").IsConcurrencyToken();
        });

        modelBuilder.Entity<LandPriceTableRow>(b =>
        {
            b.ToTable("land_price_table");
            b.HasKey(e => e.Id);
            b.Ignore(e => e.Price);
            b.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(e => e.PeriodId).HasColumnName("period_id");
            b.Property(e => e.PeriodName).HasColumnName("period_name");
            b.Property(e => e.ZoneId).HasColumnName("zone_id");
            // land_price_table.zone_id REFERENCES land_price_zone(id): khai báo để EF chèn vùng trước dòng giá.
            b.HasOne<LandPriceZone>().WithMany().HasForeignKey(e => e.ZoneId).OnDelete(DeleteBehavior.Restrict);
            b.Property(e => e.LandTypeCode).HasColumnName("land_type_code");
            b.Property(e => e.Position).HasColumnName("position_code").HasColumnType(Schema + "." + PositionEnumName);
            b.Property(e => e.PositionDesc).HasColumnName("position_desc");
            // numeric(18,0) đọc ghi bằng decimal, đổi sang số nguyên đồng; không qua số thực.
            b.Property(e => e.PricePerM2).HasColumnName("price_per_m2").HasColumnType("numeric(18,0)")
                .HasConversion(v => (decimal)v, v => decimal.ToInt64(v));
            b.Property(e => e.ValidFrom).HasColumnName("valid_from");
            b.Property(e => e.ValidTo).HasColumnName("valid_to");
            b.Property(e => e.LegalBasis).HasColumnName("legal_basis");
            b.Property(e => e.Version).HasColumnName("version").IsConcurrencyToken();
        });

        modelBuilder.Entity<KCoefficient>(b =>
        {
            b.ToTable("k_coefficient");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
            b.Property(e => e.LandTypeCode).HasColumnName("land_type_code");
            b.Property(e => e.AdminUnitCode).HasColumnName("admin_unit_code");
            b.Property(e => e.Coefficient).HasColumnName("coefficient").HasColumnType("numeric(6,4)");
            b.Property(e => e.ValidFrom).HasColumnName("valid_from");
            b.Property(e => e.ValidTo).HasColumnName("valid_to");
            b.Property(e => e.LegalBasis).HasColumnName("legal_basis");
            b.Property(e => e.Version).HasColumnName("version").IsConcurrencyToken();
        });

        modelBuilder.ConfigureOutbox(Schema);
    }

    /// <summary>Tên giá trị enum Postgres: Position1 ↔ position_1.</summary>
    private sealed class PositionNameTranslator : INpgsqlNameTranslator
    {
        public static PositionNameTranslator Instance { get; } = new();

        public string TranslateTypeName(string clrName) => PositionEnumName;

        public string TranslateMemberName(string clrName) =>
            LandPricePositions.ToText(Enum.Parse<LandPricePosition>(clrName));
    }
}
