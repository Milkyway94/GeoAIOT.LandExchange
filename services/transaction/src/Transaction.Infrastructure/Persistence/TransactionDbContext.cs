using System.Text.Json;
using Gddd.DataScope;
using Gddd.Errors;
using Gddd.Outbox;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Transaction.Application;
using Transaction.Domain;

namespace Transaction.Infrastructure.Persistence;

/// <summary>
/// DbContext của transaction-service, ánh xạ đúng bảng trong db/shared và db/transaction (không sinh migration).
/// Kế thừa <see cref="ScopedDbContext"/>: bộ lọc phạm vi lớp 1 khai bắt buộc, biến phiên lớp 2 đặt đầu mỗi giao dịch.
/// </summary>
public sealed class TransactionDbContext(DbContextOptions<TransactionDbContext> options, IDataScopeAccessor scopeAccessor)
    : ScopedDbContext(options, scopeAccessor), ITransactionDb
{
    /// <summary>Schema của service.</summary>
    public const string Schema = "transaction";

    /// <summary>Vùng dùng chung với land-parcel-service (ADR-001).</summary>
    public const string SharedSchema = "shared";

    /// <inheritdoc />
    public DbSet<TransactionCase> Cases => Set<TransactionCase>();

    /// <inheritdoc />
    public DbSet<CaseParty> Parties => Set<CaseParty>();

    /// <inheritdoc />
    public DbSet<SupplementRequest> Supplements => Set<SupplementRequest>();

    /// <inheritdoc />
    public DbSet<CaseStateHistory> History => Set<CaseStateHistory>();

    /// <inheritdoc />
    public DbSet<CaseAssignment> Assignments => Set<CaseAssignment>();

    /// <inheritdoc />
    public DbSet<VerificationCheck> Verifications => Set<VerificationCheck>();

    /// <inheritdoc />
    public DbSet<SupplementaryCheck> SupplementaryChecks => Set<SupplementaryCheck>();

    /// <inheritdoc />
    public DbSet<CaseRiskFlag> RiskFlags => Set<CaseRiskFlag>();

    /// <inheritdoc />
    public DbSet<Listing> Listings => Set<Listing>();

    /// <inheritdoc />
    public DbSet<RejectReason> RejectReasons => Set<RejectReason>();

    /// <inheritdoc />
    public DbSet<TransactionTypeCompatibility> Compatibility => Set<TransactionTypeCompatibility>();

    /// <inheritdoc />
    public DbSet<SystemSetting> Settings => Set<SystemSetting>();

    /// <inheritdoc />
    public DbSet<LandParcelRow> Parcels => Set<LandParcelRow>();

    /// <inheritdoc />
    public DbSet<PublicListingRow> PublicListings => Set<PublicListingRow>();

    /// <inheritdoc />
    public DbSet<PublicLandParcelRow> PublicParcels => Set<PublicLandParcelRow>();

    /// <inheritdoc />
    public DbContext Context => this;

    /// <inheritdoc />
    public async Task<int> NextCaseSequenceAsync(string adminUnitCode, string mapSheetNo, CancellationToken cancellationToken)
    {
        // Bảng chuỗi riêng, cập nhật trong cùng giao dịch với INSERT hồ sơ (chương 03 mục 6.10): rollback thì không nhảy số.
        var values = await Database.SqlQuery<int>($"""
            INSERT INTO "transaction".case_code_sequence (admin_unit_code, map_sheet_no, next_value)
            VALUES ({adminUnitCode}, {mapSheetNo}, 2)
            ON CONFLICT (admin_unit_code, map_sheet_no)
            DO UPDATE SET next_value = case_code_sequence.next_value + 1, updated_at = now()
            RETURNING next_value - 1 AS "Value"
            """).ToListAsync(cancellationToken);
        return values[0];
    }

    /// <inheritdoc />
    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion, innerException: ex);
        }
        catch (DbUpdateException ex) when (IsInactiveRejectReason(ex))
        {
            // QT-AC10a: lần chặn cuối của CSDL (trg_csh_reject_reason_active, transaction V007) khi mẫu lý do bị ngừng dùng
            // giữa lúc service kiểm và lúc ghi. Cùng mã với lần kiểm ở tầng ứng dụng, không để thành 400 hay 500.
            throw Errors.RejectReason(Errors.RejectReasonInactive, ex);
        }
        catch (DbUpdateException ex) when (DatabaseConstraintErrors.TryTranslate(ex, out var translated))
        {
            // chk_csh_reject_to_rejected, chk_csh_return_to_returned, chk_csh_returned_not_reject (23514) đi đường chung của
            // libs: 400 VALIDATION_FAILED kèm tên ràng buộc (docs/04 mục 1.5).
            throw translated;
        }
    }

    /// <summary>Đoạn nguyên văn RAISE EXCEPTION của guard_reject_reason_active (db/transaction V007).</summary>
    internal const string InactiveRejectReasonMessage = "khong con hieu luc hoac thuoc nhom tra lai";

    /// <summary>Lỗi do trigger trg_csh_reject_reason_active (ERRCODE check_violation; đọc cả P0001, 23000 nếu đổi ERRCODE).</summary>
    internal static bool IsInactiveRejectReason(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException { SqlState: PostgresErrorCodes.CheckViolation or PostgresErrorCodes.RaiseException or PostgresErrorCodes.IntegrityConstraintViolation } pg
                && pg.ConstraintName is null
                && pg.MessageText.Contains(InactiveRejectReasonMessage, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        // Mốc giờ tính theo giờ Việt Nam (hạn xử lý, hạn khiếu nại) có offset +07:00; Npgsql chỉ ghi timestamptz offset 0.
        // Cùng một thời điểm, chỉ đổi cách biểu diễn trước khi ghi.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcDateTimeOffsetConverter>();
    }

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TransactionCase>(b =>
        {
            b.ToTable("transaction_case", SharedSchema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            Money(b.Property(e => e.DeclaredPriceVnd));
            Money(b.Property(e => e.DeclaredPricePerM2));
            Money(b.Property(e => e.ReferencePriceVnd));
            b.Property(e => e.PriceDeviationPct).HasPrecision(7, 2);
            b.Property(e => e.PartialAreaM2).HasPrecision(14, 2);
            b.Property(e => e.Version).IsConcurrencyToken();
            ScopeByAdminUnit(b);
        });

        modelBuilder.Entity<CaseParty>(b =>
        {
            // Khoá ngoại khai cho EF để thứ tự ghi đúng: hồ sơ trước bảng con (chính sách hàng EXISTS theo hồ sơ).
            b.HasOne<TransactionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("case_party", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.SharePct).HasPrecision(7, 4);
            b.Property(e => e.ShareAreaM2).HasPrecision(14, 2);
            b.Property(e => e.Version).IsConcurrencyToken();
            ScopeAsCaseContent(b);
        });

        modelBuilder.Entity<SupplementRequest>(b =>
        {
            // Khoá ngoại khai cho EF để thứ tự ghi đúng: hồ sơ trước bảng con (chính sách hàng EXISTS theo hồ sơ).
            b.HasOne<TransactionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("supplement_request", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.Version).IsConcurrencyToken();
            ScopeAsCaseContent(b);
        });

        modelBuilder.Entity<CaseStateHistory>(b =>
        {
            // Khoá ngoại khai cho EF để thứ tự ghi đúng: hồ sơ trước bảng con (chính sách hàng EXISTS theo hồ sơ).
            b.HasOne<TransactionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("case_state_history", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.ChangedFields).HasColumnType("jsonb");
            ScopeAsCaseContent(b);
        });

        modelBuilder.Entity<CaseAssignment>(b =>
        {
            // Khoá ngoại khai cho EF để thứ tự ghi đúng: hồ sơ trước bảng con (chính sách hàng EXISTS theo hồ sơ).
            b.HasOne<TransactionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("case_assignment", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.Version).IsConcurrencyToken();
            ScopeAsCaseContent(b);
        });

        modelBuilder.Entity<VerificationCheck>(b =>
        {
            // Khoá ngoại khai cho EF để thứ tự ghi đúng: hồ sơ trước bảng con (chính sách hàng EXISTS theo hồ sơ).
            b.HasOne<TransactionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("verification_check", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.Version).IsConcurrencyToken();
            ScopeAsCaseContent(b);
        });

        modelBuilder.Entity<SupplementaryCheck>(b =>
        {
            // Khoá ngoại khai cho EF để thứ tự ghi đúng: hồ sơ trước bảng con (chính sách hàng EXISTS theo hồ sơ).
            b.HasOne<TransactionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("supplementary_check", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.Version).IsConcurrencyToken();
            ScopeAsCaseContent(b);
        });

        modelBuilder.Entity<CaseRiskFlag>(b =>
        {
            // Khoá ngoại khai cho EF để thứ tự ghi đúng: hồ sơ trước bảng con (chính sách hàng EXISTS theo hồ sơ).
            b.HasOne<TransactionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("case_risk_flag", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.DetectedValue).HasColumnType("jsonb");
            b.Property(e => e.ThresholdValue).HasColumnType("jsonb");
            b.Property(e => e.Version).IsConcurrencyToken();
            ScopeAsCaseContent(b);
        });

        modelBuilder.Entity<Listing>(b =>
        {
            // Khoá ngoại khai cho EF để thứ tự ghi đúng: hồ sơ trước bảng con (chính sách hàng EXISTS theo hồ sơ).
            b.HasOne<TransactionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("listing", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.AreaM2).HasPrecision(14, 2);
            Money(b.Property(e => e.PriceVnd));
            Money(b.Property(e => e.PricePerM2));
            b.Property(e => e.Version).IsConcurrencyToken();
            ScopeByAdminUnit(b);
        });

        modelBuilder.Entity<RejectReason>(b =>
        {
            b.ToTable("reject_reason", Schema);
            b.HasKey(e => e.Code);
        });

        modelBuilder.Entity<TransactionTypeCompatibility>(b =>
        {
            b.ToTable("transaction_type_compatibility", SharedSchema);
            b.HasKey(e => new { e.TypeA, e.TypeB });
        });

        modelBuilder.Entity<SystemSetting>(b =>
        {
            b.ToTable("system_setting", Schema);
            b.HasKey(e => e.Key);
            b.Property(e => e.Value).HasColumnType("jsonb");
        });

        modelBuilder.Entity<LandParcelRow>(b =>
        {
            b.ToTable("land_parcel", SharedSchema, t => t.ExcludeFromMigrations());
            b.HasKey(e => e.Id);
            b.Property(e => e.AreaM2).HasPrecision(14, 2);
            b.Property(e => e.PlanningAffectedAreaM2).HasPrecision(14, 2);
            ScopeByAdminUnit(b);
        });

        modelBuilder.Entity<PublicListingRow>(b =>
        {
            b.ToView("public_listing", Schema);
            b.HasNoKey();
            b.Property(e => e.AreaM2).HasPrecision(14, 2);
            Money(b.Property(e => e.PriceVnd));
            Money(b.Property(e => e.PricePerM2));
        });

        modelBuilder.Entity<PublicLandParcelRow>(b =>
        {
            b.ToView("public_land_parcel", SharedSchema);
            b.HasNoKey();
            b.Property(e => e.AreaM2).HasPrecision(14, 2);
        });

        modelBuilder.ConfigureOutbox(Schema);
        ApplySnakeCaseColumns(modelBuilder);
    }

    private static void Money(Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder property) => property.HasPrecision(18, 0);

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

/// <summary>Ghi DateTimeOffset dưới dạng UTC (offset 0), đọc ra UTC.</summary>
public sealed class UtcDateTimeOffsetConverter() : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTimeOffset, DateTimeOffset>(
    v => v.ToUniversalTime(),
    v => v.ToUniversalTime());
