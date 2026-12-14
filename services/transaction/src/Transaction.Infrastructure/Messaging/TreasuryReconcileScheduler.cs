using Gddd.Time;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Transaction.Application;

namespace Transaction.Infrastructure.Messaging;

/// <summary>
/// Đối soát Kho bạc tự động theo giờ Việt Nam (docs/01 mục 10.1: 06:00 và 18:00, cấu hình Finance:ReconcileTimes). Chạy
/// bằng tài khoản dịch vụ; lỗi (kể cả chưa nối integration-gateway) ghi nhật ký và chờ mốc sau, không đổi dữ liệu.
/// </summary>
public sealed partial class TreasuryReconcileScheduler(
    IServiceScopeFactory scopeFactory, TimeProvider time, IOptions<FinanceOptions> finance, IOptions<ConsumerOptions> consumers, ILogger<TreasuryReconcileScheduler> logger)
    : BackgroundService
{
    /// <summary>Mốc chạy kế tiếp sau <paramref name="now"/> theo danh sách giờ trong ngày (giờ Việt Nam).</summary>
    public static DateTimeOffset NextRun(DateTimeOffset now, IReadOnlyList<TimeOnly> times)
    {
        ArgumentNullException.ThrowIfNull(times);
        if (times.Count == 0)
        {
            throw new InvalidOperationException("Finance:ReconcileTimes rỗng.");
        }

        var local = VietnamTime.ToDisplay(now);
        for (var day = 0; day <= 1; day++)
        {
            var date = DateOnly.FromDateTime(local.DateTime).AddDays(day);
            foreach (var t in times.Order())
            {
                var at = new DateTimeOffset(date.ToDateTime(t), local.Offset);
                if (at > now)
                {
                    return at;
                }
            }
        }

        return now.AddDays(1);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!consumers.Value.Enabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var now = time.GetUtcNow();
            var delay = NextRun(now, finance.Value.ReconcileTimes) - now;
            await Task.Delay(delay < TimeSpan.Zero ? TimeSpan.Zero : delay, time, stoppingToken);
            try
            {
                await using var scope = SystemScopes.Create(scopeFactory, ReconciliationService.ProcessName);
                await scope.ServiceProvider.GetRequiredService<ReconciliationService>().RunAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Đối soát Kho bạc lỗi; chạy lại ở mốc sau")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
