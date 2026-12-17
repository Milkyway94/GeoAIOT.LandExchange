using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Transaction.Application;

namespace Transaction.Infrastructure.Messaging;

/// <summary>Cấu hình lượt gửi lại SetParcelCaseHold khi khởi động (task T4.5).</summary>
public sealed class ParcelHoldResyncOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Transaction:ParcelHoldResync";

    /// <summary>Chạy lượt gửi lại khi khởi động. Lệnh idempotent nên chạy lại ở mỗi lần khởi động là vô hại.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Số hồ sơ mỗi trang.</summary>
    public int BatchSize { get; set; } = 200;

    /// <summary>Số lượt tối đa khi còn hồ sơ gọi lỗi.</summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>Chờ giữa hai lượt.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Gửi lại SetParcelCaseHold (case_code, case_ended = false) cho mọi hồ sơ đang giữ thửa, một lần sau khi khởi động (task
/// T4.5, hợp đồng T4.C0): bản chiếu land_parcel.parcel_open_case mới có nên hồ sơ mở trước khi triển khai chưa có dòng. Còn
/// hồ sơ gọi lỗi (land-parcel-service chưa sẵn sàng) thì chạy lại sau <see cref="ParcelHoldResyncOptions.RetryDelay"/>, tối
/// đa <see cref="ParcelHoldResyncOptions.MaxAttempts"/> lượt. Tắt cùng bộ tiêu thụ (Consumers:Enabled) khi kiểm thử.
/// </summary>
public sealed partial class ParcelHoldResyncService(
    IServiceScopeFactory scopeFactory,
    IOptions<ParcelHoldResyncOptions> options,
    IOptions<ConsumerOptions> consumers,
    ILogger<ParcelHoldResyncService> logger) : BackgroundService
{
    /// <summary>Tên tiến trình nền.</summary>
    public const string ProcessName = "parcel-hold-resync";

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!consumers.Value.Enabled || !o.Enabled)
        {
            return;
        }

        for (var attempt = 1; attempt <= Math.Max(1, o.MaxAttempts); attempt++)
        {
            try
            {
                await using var scope = SystemScopes.Create(scopeFactory, ProcessName);
                var result = await scope.ServiceProvider.GetRequiredService<SystemCaseCommands>().ResendOpenCaseHoldsAsync(o.BatchSize, stoppingToken);
                LogResult(logger, attempt, result.Sent, result.Failed);
                if (result.Failed == 0)
                {
                    return;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex, attempt);
            }

            await Task.Delay(o.RetryDelay, stoppingToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Gửi lại SetParcelCaseHold lượt {Attempt}: {Sent} hồ sơ thành công, {Failed} hồ sơ lỗi")]
    private static partial void LogResult(ILogger logger, int attempt, int sent, int failed);

    [LoggerMessage(Level = LogLevel.Error, Message = "Gửi lại SetParcelCaseHold lượt {Attempt} lỗi; chạy lại sau")]
    private static partial void LogFailed(ILogger logger, Exception exception, int attempt);
}
