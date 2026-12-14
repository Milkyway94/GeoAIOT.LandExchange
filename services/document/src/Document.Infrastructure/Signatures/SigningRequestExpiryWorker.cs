using Gddd.Document.Application.Signing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gddd.Document.Infrastructure.Signatures;

/// <summary>
/// Tiến trình nền (docs/04 QT-SR5): định kỳ kết thúc các yêu cầu ký <c>pending</c> đã quá <c>expires_at</c> mà client
/// không hỏi lại — hỏi nhà cung cấp một lần (đã ký trước hạn thì nhận), còn lại đánh dấu <c>expired</c>
/// (<c>expired_unconfirmed</c>) và báo huỷ cho nhà cung cấp. Chạy dưới phiên <c>system</c> (p_sr_update). Nhịp:
/// <c>Signatures:SigningRequestSweepInterval</c>; thời hạn: <c>Signatures:SigningRequestTtl</c> (CẦN CHỐT: CC-194).
/// </summary>
public sealed partial class SigningRequestExpiryWorker(
    IServiceScopeFactory scopes,
    IOptions<SigningRequestOptions> options,
    TimeProvider time,
    ILogger<SigningRequestExpiryWorker> logger) : BackgroundService
{
    /// <summary>Tên tiến trình trong nhật ký và ngữ cảnh phiên.</summary>
    public const string ProcessName = "signing-request-expiry";

    /// <summary>Số yêu cầu xử lý mỗi lượt.</summary>
    public const int BatchSize = 100;

    /// <summary>Chạy một lượt; trả số yêu cầu đã kết thúc.</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = SystemScopes.Create(scopes, ProcessName);
        var commands = scope.ServiceProvider.GetRequiredService<SigningRequestCommands>();
        return await commands.SweepOverdueAsync(BatchSize, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.SigningRequestSweepInterval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                var done = await RunOnceAsync(stoppingToken).ConfigureAwait(false);
                if (done > 0)
                {
                    LogSwept(logger, done);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex);
            }
        }
    }

    [LoggerMessage(EventId = 5420, Level = LogLevel.Information, Message = "Đã kết thúc {Count} yêu cầu ký quá hạn.")]
    private static partial void LogSwept(ILogger logger, int count);

    [LoggerMessage(EventId = 5421, Level = LogLevel.Error, Message = "Lượt kết thúc yêu cầu ký quá hạn bị lỗi.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
