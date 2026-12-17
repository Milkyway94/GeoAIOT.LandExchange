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
    public DbSet<CaseMortgageDetail> MortgageDetails => Set<CaseMortgageDetail>();

    /// <inheritdoc />
    public DbSet<CaseLeaseDetail> LeaseDetails => Set<CaseLeaseDetail>();

    /// <inheritdoc />
    public DbSet<CaseInheritanceDetail> InheritanceDetails => Set<CaseInheritanceDetail>();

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

    /// <summary>transaction.payment_order.</summary>
    public DbSet<PaymentOrder> PaymentOrders => Set<PaymentOrder>();

    /// <summary>transaction.fee_item.</summary>
    public DbSet<FeeItem> FeeItems => Set<FeeItem>();

    /// <summary>transaction.payment_transaction.</summary>
    public DbSet<PaymentTransaction> PaymentTransactions => Set<PaymentTransaction>();

    /// <summary>transaction.escrow_deposit.</summary>
    public DbSet<EscrowDeposit> EscrowDeposits => Set<EscrowDeposit>();

    /// <summary>transaction.escrow_movement.</summary>
    public DbSet<EscrowMovement> EscrowMovements => Set<EscrowMovement>();

    /// <summary>transaction.treasury_reconciliation.</summary>
    public DbSet<TreasuryReconciliation> Reconciliations => Set<TreasuryReconciliation>();

    /// <inheritdoc />
    public DbSet<Complaint> Complaints => Set<Complaint>();

    /// <inheritdoc />
    public DbSet<ComplaintResponse> ComplaintResponses => Set<ComplaintResponse>();

    /// <inheritdoc />
    public DbSet<SystemSettingHistory> SettingHistory => Set<SystemSettingHistory>();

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
    public async Task<long> NextBusinessCodeAsync(string codeKind, int codeYear, CancellationToken cancellationToken)
    {
        var values = await Database.SqlQuery<long>($"""
            INSERT INTO "transaction".business_code_sequence (code_kind, code_year)
            VALUES ({codeKind}, {codeYear})
            ON CONFLICT (code_kind, code_year)
            DO UPDATE SET last_value = business_code_sequence.last_value + 1
            RETURNING last_value AS "Value"
            """).ToListAsync(cancellationToken);
        return values[0];
    }

    /// <inheritdoc />
    public async Task LockCasesAsync(IEnumerable<Guid> caseIds, CancellationToken cancellationToken)
    {
        RequireTransaction();
        foreach (var id in caseIds.Distinct().Order())
        {
            await Database.ExecuteSqlAsync($"SELECT 1 FROM shared.transaction_case WHERE id = {id} FOR UPDATE", cancellationToken);
        }
    }

    /// <inheritdoc />
    public async Task LockSettingAsync(string key, CancellationToken cancellationToken)
    {
        RequireTransaction();
        await Database.ExecuteSqlAsync($"SELECT 1 FROM \"transaction\".system_setting WHERE key = {key} FOR UPDATE", cancellationToken);
    }

    /// <inheritdoc />
    public async Task LockComplaintAsync(Guid complaintId, CancellationToken cancellationToken)
    {
        RequireTransaction();
        await Database.ExecuteSqlAsync($"SELECT 1 FROM \"transaction\".complaint WHERE id = {complaintId} FOR UPDATE", cancellationToken);
    }

    // Thứ tự khoá cố định (hồ sơ, khiếu nại, khoá cấu hình; trong mỗi loại theo giá trị tăng dần) để hai lệnh không chờ nhau vòng.
    private async Task LockHistoryParentsAsync(HistoryParents parents, CancellationToken cancellationToken)
    {
        await LockCasesAsync(parents.CaseIds, cancellationToken);
        foreach (var id in parents.ComplaintIds.Order())
        {
            await LockComplaintAsync(id, cancellationToken);
        }

        foreach (var key in parents.SettingKeys.Order(StringComparer.Ordinal))
        {
            await LockSettingAsync(key, cancellationToken);
        }
    }

    private void RequireTransaction()
    {
        if (Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Khoá dòng cha (SELECT ... FOR UPDATE) phải chạy trong giao dịch tường minh.");
        }
    }

    // Cột seq (transaction V014): GENERATED ALWAYS AS IDENTITY, ứng dụng không gửi giá trị khi INSERT, không sửa khi UPDATE.
    private static void WriteSequence(Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder<long> property)
    {
        property.HasColumnName("seq").UseIdentityAlwaysColumn();
        property.Metadata.SetBeforeSaveBehavior(Microsoft.EntityFrameworkCore.Metadata.PropertySaveBehavior.Ignore);
        property.Metadata.SetAfterSaveBehavior(Microsoft.EntityFrameworkCore.Metadata.PropertySaveBehavior.Ignore);
    }

    /// <inheritdoc />
    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            var parents = HistoryParents.From(ChangeTracker);
            if (parents.IsEmpty)
            {
                await SaveChangesAsync(cancellationToken);
                return;
            }

            // docs/03 mục 2.8 quy tắc 2: seq cấp lúc INSERT, nên khoá dòng cha trước khi ghi dòng lịch sử để thứ tự seq trong
            // một khoá nhóm trùng thứ tự commit. Khoá và INSERT cùng một giao dịch.
            await using var transaction = Database.CurrentTransaction is null ? await Database.BeginTransactionAsync(cancellationToken) : null;
            await LockHistoryParentsAsync(parents, cancellationToken);
            await SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion, innerException: ex);
        }
        catch (DbUpdateException ex) when (DatabaseConstraintErrors.TryTranslate(ex, out var translated))
        {
            // Ba nhánh transaction V007 theo docs/04 mục 1.5 (task T2.C13) nằm ở libs: trg_csh_reject_reason_active (mẫu
            // lý do bị ngừng dùng giữa lúc service kiểm QT-AC10a và lúc ghi) là 422 CASE_REJECT_REASON_REQUIRED issue
            // inactive, cùng dạng kiểm ở tầng ứng dụng; chk_csh_reject_to_rejected, chk_csh_return_to_returned,
            // chk_csh_returned_not_reject là lỗi lập trình nên 500 INTERNAL_ERROR kèm tên ràng buộc.
            throw translated;
        }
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

        modelBuilder.Entity<CaseMortgageDetail>(b =>
        {
            // Khoá ngoại khai cho EF để thứ tự ghi đúng: hồ sơ, bên tham gia trước bảng chi tiết.
            b.HasOne<TransactionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
            b.HasOne<CaseParty>().WithMany().HasForeignKey(e => e.MortgageePartyId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("case_mortgage_detail", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            Money(b.Property(e => e.SecuredAmountVnd));
            b.Property(e => e.Version).IsConcurrencyToken();
            ScopeAsCaseContent(b);
        });

        modelBuilder.Entity<CaseLeaseDetail>(b =>
        {
            b.HasOne<TransactionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
            b.HasOne<CaseParty>().WithMany().HasForeignKey(e => e.LesseePartyId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("case_lease_detail", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            Money(b.Property(e => e.RentAmountVnd));
            b.Property(e => e.Version).IsConcurrencyToken();
            ScopeAsCaseContent(b);
        });

        modelBuilder.Entity<CaseInheritanceDetail>(b =>
        {
            b.HasOne<TransactionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
            b.HasOne<CaseParty>().WithMany().HasForeignKey(e => e.DecedentPartyId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("case_inheritance_detail", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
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
            WriteSequence(b.Property(e => e.Seq));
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
            WriteSequence(b.Property(e => e.Seq));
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
            b.Property(e => e.MinValue).HasColumnType("numeric");
            b.Property(e => e.MaxValue).HasColumnType("numeric");
            b.Property(e => e.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<SystemSettingHistory>(b =>
        {
            b.ToTable("system_setting_history", Schema);
            WriteSequence(b.Property(e => e.Seq));
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.OldValue).HasColumnType("jsonb");
            b.Property(e => e.NewValue).HasColumnType("jsonb");
        });

        modelBuilder.Entity<Complaint>(b =>
        {
            // Khoá ngoại khai cho EF để thứ tự ghi đúng (chính sách hàng EXISTS theo hồ sơ).
            b.HasOne<TransactionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("complaint", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.Version).IsConcurrencyToken();
            ScopeAsCaseContent(b);
        });

        modelBuilder.Entity<ComplaintResponse>(b =>
        {
            b.HasOne<Complaint>().WithMany().HasForeignKey(e => e.ComplaintId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("complaint_response", Schema);
            WriteSequence(b.Property(e => e.Seq));
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.Version).IsConcurrencyToken();
            ScopeAsCaseContent(b);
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

        ConfigureFinance(modelBuilder);
        modelBuilder.ConfigureOutbox(Schema);
        ApplySnakeCaseColumns(modelBuilder);
    }

    // Nhóm tài chính (db/transaction V001 mục 8): nội dung hồ sơ, chính sách hàng EXISTS theo hồ sơ cha. Khoá ngoại khai
    // cho EF để thứ tự ghi đúng (hồ sơ, đơn nộp, giao dịch nộp, đối soát, biến động cọc).
    private void ConfigureFinance(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PaymentOrder>(b =>
        {
            b.HasOne<TransactionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("payment_order", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            Money(b.Property(e => e.TotalAmountVnd));
            b.Property(e => e.Version).IsConcurrencyToken();
            ScopeAsCaseContent(b);
        });

        modelBuilder.Entity<FeeItem>(b =>
        {
            b.HasOne<TransactionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
            b.HasOne<PaymentOrder>().WithMany().HasForeignKey(e => e.PaymentOrderId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("fee_item", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            Money(b.Property(e => e.AmountVnd));
            b.Property(e => e.Version).IsConcurrencyToken();
            ScopeAsCaseContent(b);
        });

        modelBuilder.Entity<PaymentTransaction>(b =>
        {
            b.HasOne<PaymentOrder>().WithMany().HasForeignKey(e => e.PaymentOrderId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("payment_transaction", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            Money(b.Property(e => e.AmountVnd));
            b.Property(e => e.RawCallback).HasColumnType("jsonb");
            b.Property(e => e.Version).IsConcurrencyToken();
            ScopeAsCaseContent(b);
        });

        modelBuilder.Entity<EscrowDeposit>(b =>
        {
            b.HasOne<TransactionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("escrow_deposit", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            Money(b.Property(e => e.AmountVnd));
            b.Property(e => e.Version).IsConcurrencyToken();
            ScopeAsCaseContent(b);
        });

        modelBuilder.Entity<TreasuryReconciliation>(b =>
        {
            b.HasOne<TransactionCase>().WithMany().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.NoAction);
            b.HasOne<PaymentTransaction>().WithMany().HasForeignKey(e => e.PaymentTransactionId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("treasury_reconciliation", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            Money(b.Property(e => e.TreasuryAmountVnd));
            Money(b.Property(e => e.PlatformAmountVnd));
            Money(b.Property(e => e.DifferenceVnd));
            b.Property(e => e.Version).IsConcurrencyToken();
            ScopeAsCaseContent(b);
        });

        modelBuilder.Entity<EscrowMovement>(b =>
        {
            b.HasOne<EscrowDeposit>().WithMany().HasForeignKey(e => e.EscrowDepositId).OnDelete(DeleteBehavior.NoAction);
            b.HasOne<TreasuryReconciliation>().WithMany().HasForeignKey(e => e.ReconciliationId).OnDelete(DeleteBehavior.NoAction);
            b.ToTable("escrow_movement", Schema);
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            Money(b.Property(e => e.AmountVnd));
            ScopeAsCaseContent(b);
        });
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
