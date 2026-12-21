using System.Text.Json;
using Gddd.DataScope;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Reporting.Application;
using Gddd.Reporting.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Gddd.Reporting.Infrastructure.Persistence;

/// <summary>
/// DbContext của reporting-service, ánh xạ đúng bảng, cột của db/reporting/migrations (không sinh migration).
/// Kế thừa <see cref="ScopedDbContext"/>: <c>periodic_report</c> lọc theo phường, xã ở tầng truy vấn (QT-PP5, ràng buộc
/// 10); kỳ không có admin_unit_code (cấp thành phố, cấp chi nhánh) chỉ ngữ cảnh toàn thành phố thấy. Ba bảng còn lại không
/// có dữ liệu địa bàn: yêu cầu kết xuất lọc theo người yêu cầu ở tầng ứng dụng, cấu hình đọc theo mã quyền.
/// </summary>
public sealed class ReportingDbContext(DbContextOptions<ReportingDbContext> options, IDataScopeAccessor scopeAccessor)
    : ScopedDbContext(options, scopeAccessor), IReportingRepository
{
    /// <summary>Schema của service.</summary>
    public const string Schema = "reporting";

    /// <summary>report_export_request.</summary>
    public DbSet<ExportRequest> Exports => Set<ExportRequest>();

    /// <summary>periodic_report.</summary>
    public DbSet<PeriodicReport> PeriodicReports => Set<PeriodicReport>();

    /// <summary>periodic_report_schedule.</summary>
    public DbSet<PeriodicReportSchedule> Schedules => Set<PeriodicReportSchedule>();

    /// <summary>data_quality_threshold.</summary>
    public DbSet<DataQualityThreshold> Thresholds => Set<DataQualityThreshold>();

    /// <summary>Ánh xạ enum Postgres đúng schema của db/ (tên giá trị là snake_case của tên C#).</summary>
    public static void ConfigureNpgsql(NpgsqlDbContextOptionsBuilder o)
    {
        ArgumentNullException.ThrowIfNull(o);
        o.MapEnum<ExportRequestStatus>("export_request_status", Schema);
        o.MapEnum<ReportFrequency>("report_frequency", Schema);
        o.MapEnum<PeriodicReportStatus>("periodic_report_status", Schema);
        o.MapEnum<DataQualityValueType>("data_quality_value_type", Schema);
        o.MapEnum<DataQualitySeverity>("data_quality_severity", Schema);
        o.MapEnum<SyncErrorCode>("sync_error_code", "common");
    }

    /// <inheritdoc />
    public Task<ExportRequest?> FindExportAsync(Guid id, CancellationToken cancellationToken) =>
        Exports.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<ExportRequest>> ListGeneratableExportsAsync(int limit, CancellationToken cancellationToken) =>
        await Exports
            .Where(e => e.Status == ExportRequestStatus.Approved)
            .OrderBy(e => e.CreatedAt)
            .Take(limit)
            .ToListAsync(cancellationToken);

    /// <inheritdoc />
    public void AddExport(ExportRequest request) => Exports.Add(request);

    /// <inheritdoc />
    public Task<PeriodicReport?> FindPeriodicReportAsync(Guid id, CancellationToken cancellationToken) =>
        PeriodicReports.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);

    /// <inheritdoc />
    public async Task<PageResult<PeriodicReport>> ListPeriodicReportsAsync(PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var total = await PeriodicReports.CountAsync(cancellationToken);
        var items = await PeriodicReports.OrderBy(e => e.DueAt).ThenBy(e => e.Id).Skip(page.Skip).Take(page.PageSize).ToListAsync(cancellationToken);
        return new PageResult<PeriodicReport>(items, total);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PeriodicReport>> ListPastDueOpenReportsAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        await PeriodicReports
            .Where(e => e.DueAt < now && e.AdjustsReportId == null
                && (e.Status == PeriodicReportStatus.NotStarted || e.Status == PeriodicReportStatus.Preparing))
            .ToListAsync(cancellationToken);

    /// <inheritdoc />
    public Task<PeriodicReport?> FindOpenAdjustmentAsync(Guid originalId, CancellationToken cancellationToken) =>
        PeriodicReports.FirstOrDefaultAsync(
            e => e.AdjustsReportId == originalId && e.Status != PeriodicReportStatus.Finalized && e.Status != PeriodicReportStatus.Adjusted,
            cancellationToken);

    /// <inheritdoc />
    public void Enqueue(string eventName, string aggregateId, EventActor actor, string? requestId, DateTimeOffset occurredAt, System.Text.Json.Nodes.JsonObject payload) =>
        OutboxWriter.Enqueue(this, eventName, aggregateId, actor, requestId, occurredAt, payload);

    /// <inheritdoc />
    public Task<bool> PeriodExistsAsync(string scheduleCode, string periodLabel, string? adminUnitCode, Guid? registryBranchId, CancellationToken cancellationToken) =>

        // uq_pr_period: kỳ gốc (không điều chỉnh) duy nhất theo lịch, nhãn kỳ và phạm vi. Bỏ bộ lọc phạm vi vì tác vụ nền
        // cần thấy mọi kỳ; chỉ trả có hay không.
        PeriodicReports.IgnoreQueryFilters().AnyAsync(
            e => e.ScheduleCode == scheduleCode && e.PeriodLabel == periodLabel && e.AdjustsReportId == null
                && e.AdminUnitCode == adminUnitCode && e.RegistryBranchId == registryBranchId,
            cancellationToken);

    /// <inheritdoc />
    public void AddPeriodicReport(PeriodicReport report) => PeriodicReports.Add(report);

    /// <inheritdoc />
    public Task<PeriodicReportSchedule?> FindScheduleAsync(string code, CancellationToken cancellationToken) =>
        Schedules.FirstOrDefaultAsync(e => e.Code == code, cancellationToken);

    /// <inheritdoc />
    public async Task<PageResult<PeriodicReportSchedule>> ListSchedulesAsync(PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var total = await Schedules.CountAsync(cancellationToken);
        var items = await Schedules.OrderBy(e => e.Code).Skip(page.Skip).Take(page.PageSize).ToListAsync(cancellationToken);
        return new PageResult<PeriodicReportSchedule>(items, total);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PeriodicReportSchedule>> ListActiveSchedulesAsync(CancellationToken cancellationToken) =>
        await Schedules.Where(e => e.IsActive).OrderBy(e => e.Code).ToListAsync(cancellationToken);

    /// <inheritdoc />
    public Task<DataQualityThreshold?> FindThresholdAsync(string code, CancellationToken cancellationToken) =>
        Thresholds.FirstOrDefaultAsync(e => e.Code == code, cancellationToken);

    /// <inheritdoc />
    public async Task<PageResult<DataQualityThreshold>> ListThresholdsAsync(PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var total = await Thresholds.CountAsync(cancellationToken);
        var items = await Thresholds.OrderBy(e => e.Code).Skip(page.Skip).Take(page.PageSize).ToListAsync(cancellationToken);
        return new PageResult<DataQualityThreshold>(items, total);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DataQualityThreshold>> ListAllThresholdsAsync(CancellationToken cancellationToken) =>
        await Thresholds.AsNoTracking().OrderBy(e => e.Code).ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public Guid RecordAudit(AuditEntry entry, EventActor actor, string? requestId, DateTimeOffset occurredAt) =>
        AuditRecorder.Record(this, entry, actor, requestId, occurredAt);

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
        catch (DbUpdateException ex) when (DatabaseConstraintErrors.TryTranslate(ex, out var translated))
        {
            throw translated;
        }
    }

    /// <inheritdoc />
    public void ExpectVersion(object entity, int expectedVersion)
    {
        var entry = Entry(entity);
        var property = entry.Property("Version");

        // Domain đã tăng Version khi đổi; so khoá lạc quan với giá trị client đã đọc (If-Match).
        if (property.OriginalValue is int original && original != expectedVersion)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion);
        }

        property.OriginalValue = expectedVersion;
    }

    /// <inheritdoc />
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        // Hạn nộp tính theo giờ Việt Nam có offset +07:00; Npgsql chỉ ghi timestamptz offset 0.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcDateTimeOffsetConverter>();
    }

    /// <inheritdoc />
    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<ExportRequest>(b =>
        {
            b.ToTable("report_export_request");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Property(e => e.Filters).HasColumnType("jsonb");
            b.Property(e => e.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<PeriodicReportSchedule>(b =>
        {
            b.ToTable("periodic_report_schedule");
            b.HasKey(e => e.Code);
            b.Property(e => e.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<PeriodicReport>(b =>
        {
            b.ToTable("periodic_report");
            b.HasKey(e => e.Id);
            b.Property(e => e.Id).ValueGeneratedNever();
            b.Ignore(e => e.ScopeAdminUnitCode);
            b.Ignore(e => e.IsClosed);
            b.Property(e => e.AdminUnitCode).IsRequired(false);
            b.Property(e => e.Figures).HasColumnType("jsonb");
            b.Property(e => e.SignatureInfo).HasColumnType("jsonb");
            b.Property(e => e.Version).IsConcurrencyToken();
            ScopeByAdminUnit(b);
        });

        modelBuilder.Entity<DataQualityThreshold>(b =>
        {
            b.ToTable("data_quality_threshold");
            b.HasKey(e => e.Code);
            b.Property(e => e.Value).HasPrecision(14, 4);
            b.Property(e => e.MinValue).HasPrecision(14, 4);
            b.Property(e => e.MaxValue).HasPrecision(14, 4);
            b.Property(e => e.Version).IsConcurrencyToken();
        });

        modelBuilder.ConfigureOutbox(Schema);
        ApplySnakeCaseColumns(modelBuilder);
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
                if (property.FindAnnotation(RelationalAnnotationNames.ColumnName) is null)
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
