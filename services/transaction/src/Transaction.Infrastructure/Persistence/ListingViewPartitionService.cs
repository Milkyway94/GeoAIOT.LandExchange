using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Transaction.Application;

namespace Transaction.Infrastructure.Persistence;

/// <summary>
/// Lịch tạo phân vùng tháng của transaction.listing_view (docs/10 mục 10.6 "Phân vùng theo tháng", đề xuất của tài
/// liệu ở T2.C2): chạy khi khởi động rồi mỗi ngày một lần, tạo trước <see cref="MonthsAhead"/> tháng.
/// </summary>
public sealed class PartitionOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Partitions";

    /// <summary>Số tháng tạo trước (docs/10: ba tháng).</summary>
    public int MonthsAhead { get; set; } = 3;

    /// <summary>Chu kỳ chạy (docs/10: mỗi ngày một lần).</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromDays(1);

    /// <summary>Chờ trước khi thử lại khi lần chạy lỗi (ví dụ CSDL chưa sẵn sàng lúc khởi động).</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>Gọi transaction.ensure_listing_view_partitions (SECURITY DEFINER, svc_transaction có EXECUTE).</summary>
public sealed partial class ListingViewPartitionService(
    IServiceScopeFactory scopeFactory,
    IOptions<PartitionOptions> options,
    ILogger<ListingViewPartitionService> logger) : BackgroundService
{
    /// <summary>Tên tiến trình nền.</summary>
    public const string ProcessName = "listing-view-partitions";

    /// <summary>Chạy hàm một lần; trả số phân vùng đã tạo (0 khi đã đủ).</summary>
    public async Task<int> EnsureAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await EnsureOnceAsync(cancellationToken);
        }
        catch (Npgsql.PostgresException ex) when (ex.SqlState == Npgsql.PostgresErrorCodes.DuplicateTable)
        {
            // Hai lần gọi chạy đồng thời (tiến trình nền lúc khởi động và lời gọi khác) cùng tạo một phân vùng: hàm
            // trong db/ kiểm rồi mới tạo nên lần thua gặp 42P07. Phân vùng đã có; chạy lại một lần để tính phần còn thiếu.
            return await EnsureOnceAsync(cancellationToken);
        }
    }

    private async Task<int> EnsureOnceAsync(CancellationToken cancellationToken)
    {
        var months = Math.Max(1, options.Value.MonthsAhead);
        await using var scope = SystemScopes.Create(scopeFactory, ProcessName);
        var db = scope.ServiceProvider.GetRequiredService<ITransactionDb>();
        var created = await db.Context.Database
            .SqlQuery<int>($"SELECT \"transaction\".ensure_listing_view_partitions({months}) AS \"Value\"")
            .SingleAsync(cancellationToken);
        LogEnsured(logger, created, months);
        return created;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan wait;
            try
            {
                await EnsureAsync(stoppingToken);
                wait = options.Value.Interval;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex);
                wait = options.Value.RetryDelay;
            }

            await Task.Delay(wait, stoppingToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "listing_view: đã tạo {Created} phân vùng tháng (tạo trước {Months} tháng)")]
    private static partial void LogEnsured(ILogger logger, int created, int months);

    [LoggerMessage(Level = LogLevel.Error, Message = "Tạo phân vùng tháng của listing_view lỗi; thử lại sau")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
