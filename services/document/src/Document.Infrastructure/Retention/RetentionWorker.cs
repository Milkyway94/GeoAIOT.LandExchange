using Gddd.Document.Application;
using Gddd.Document.Application.Retention;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gddd.Document.Infrastructure.Retention;

/// <summary>
/// Tiến trình nền của nhóm thời hạn lưu trữ, phiên <c>system</c>. Mỗi lượt: (1) lập mục đến hạn cho giấy tờ theo ánh
/// xạ cấu hình (chỉ đề nghị, không xoá, QT-RT1); (2) xoá tệp của mục lãnh đạo đã xác nhận mà lần xoá ngay sau xác
/// nhận chưa xong. Không có nhánh nào tiêu huỷ mục chưa có người xác nhận.
/// </summary>
public sealed partial class RetentionWorker(
    IServiceScopeFactory scopes,
    IOptions<RetentionOptions> options,
    TimeProvider time,
    ILogger<RetentionWorker> logger) : BackgroundService
{
    /// <summary>Chạy một lượt; trả (số mục lập mới, số mục đã tiêu huỷ).</summary>
    public async Task<(int Registered, int Destroyed)> RunOnceAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        int registered;
        await using (var scope = SystemScopes.Create(scopes, RetentionWorkerNames.Registrar))
        {
            registered = await scope.ServiceProvider.GetRequiredService<RetentionCommands>()
                .RegisterCaseDocumentsAsync(settings, cancellationToken).ConfigureAwait(false);
        }

        await using (var scope = SystemScopes.Create(scopes, RetentionWorkerNames.Registrar))
        {
            var destroyed = await scope.ServiceProvider.GetRequiredService<RetentionCommands>()
                .ExecuteConfirmedAsync(scope.ServiceProvider.GetRequiredService<IObjectStorage>(), settings.BatchSize, cancellationToken)
                .ConfigureAwait(false);
            return (registered, destroyed);
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.SweepInterval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                var (registered, destroyed) = await RunOnceAsync(stoppingToken).ConfigureAwait(false);
                if (registered + destroyed > 0)
                {
                    LogRun(logger, registered, destroyed);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex);
            }
        }
    }

    [LoggerMessage(EventId = 5430, Level = LogLevel.Information, Message = "Thời hạn lưu trữ: lập {Registered} mục, tiêu huỷ {Destroyed} mục đã xác nhận.")]
    private static partial void LogRun(ILogger logger, int registered, int destroyed);

    [LoggerMessage(EventId = 5431, Level = LogLevel.Error, Message = "Lượt xử lý thời hạn lưu trữ bị lỗi.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
