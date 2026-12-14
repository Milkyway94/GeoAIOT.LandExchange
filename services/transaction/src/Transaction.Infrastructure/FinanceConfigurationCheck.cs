using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Transaction.Application;

namespace Transaction.Infrastructure;

/// <summary>
/// Kiểm mục Finance lúc khởi động (task T3.14 — V3 L1). Thiếu số tài khoản Kho bạc hoặc thời hạn đơn nộp trực tuyến: ghi cảnh
/// báo rõ biến môi trường còn thiếu, service vẫn chạy và lệnh tương ứng trả 503 INTEGRATION_NOT_CONNECTED. Giá trị sai (thời
/// hạn ≤ 0): dừng khởi động.
/// </summary>
public sealed partial class FinanceConfigurationCheck(IOptions<FinanceOptions> finance, ILogger<FinanceConfigurationCheck> logger) : IHostedService
{
    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var item in finance.Value.MissingSettings())
        {
            LogMissing(logger, item);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Thiếu cấu hình tài chính {Setting}")]
    private static partial void LogMissing(ILogger logger, string setting);
}
