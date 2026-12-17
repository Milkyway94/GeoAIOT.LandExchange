using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Transaction.Application;

namespace Transaction.Infrastructure;

/// <summary>
/// Kiểm khoá system_setting của bản triển khai lúc khởi động (task T4.31, NB-04, docs/10 mục 10.8.5): ngưỡng duyệt hai cấp
/// two_level_approval_vnd không có mặc định trong mã. Thiếu hoặc sai dạng thì ghi cảnh báo, service vẫn chạy, duyệt hồ sơ
/// trả 503 INTEGRATION_NOT_CONNECTED. Chạy một lần ở nền để không chặn khởi động khi cơ sở dữ liệu chưa sẵn sàng.
/// </summary>
public sealed partial class CaseSettingsCheck(IServiceScopeFactory scopeFactory, ILogger<CaseSettingsCheck> logger) : BackgroundService
{
    private const string ProcessName = "transaction-settings-check";

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = SystemScopes.Create(scopeFactory, ProcessName);
            var db = scope.ServiceProvider.GetRequiredService<ITransactionDb>();
            var raw = await db.Settings.AsNoTracking().Where(s => s.Key == CaseSettings.TwoLevelApprovalKey)
                .Select(s => s.Value).FirstOrDefaultAsync(stoppingToken);
            if (CaseSettings.ParseTwoLevelApprovalVnd(raw) is null)
            {
                LogMissing(logger, CaseSettings.TwoLevelApprovalKey);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Dừng service trước khi kiểm xong.
        }
        catch (Exception ex) when (ex is DbUpdateException or InvalidOperationException or Npgsql.NpgsqlException or TimeoutException)
        {
            LogUnreadable(logger, ex, CaseSettings.TwoLevelApprovalKey);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Thiếu cấu hình system_setting {Setting} (số nguyên dương, đồng) — duyệt hồ sơ trả 503 INTEGRATION_NOT_CONNECTED đến khi đặt giá trị")]
    private static partial void LogMissing(ILogger logger, string setting);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Không đọc được system_setting {Setting} lúc khởi động để kiểm cấu hình")]
    private static partial void LogUnreadable(ILogger logger, Exception exception, string setting);
}
