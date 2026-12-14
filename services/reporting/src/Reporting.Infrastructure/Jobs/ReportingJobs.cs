using Gddd.DataScope;
using Gddd.Reporting.Application.Commands;
using Gddd.Reporting.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gddd.Reporting.Infrastructure.Jobs;

/// <summary>Cấu hình tác vụ nền (mục <c>Reporting:Jobs</c>).</summary>
public sealed class JobOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Reporting:Jobs";

    /// <summary>Bật tác vụ nền.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Chu kỳ sinh tệp kết xuất đã duyệt.</summary>
    public TimeSpan ExportInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Số yêu cầu tối đa mỗi lượt.</summary>
    public int ExportBatchSize { get; set; } = 10;

    /// <summary>Chu kỳ mở kỳ báo cáo và đánh dấu quá hạn.</summary>
    public TimeSpan PeriodicInterval { get; set; } = TimeSpan.FromMinutes(30);
}

/// <summary>Khung chung: chạy theo chu kỳ trong một scope DI riêng, ngữ cảnh phạm vi là tiến trình nền có tên.</summary>
public abstract partial class PeriodicJob(IServiceScopeFactory scopes, TimeProvider time, ILogger logger) : BackgroundService
{
    /// <summary>Tên tiến trình (ghi vào ngữ cảnh phạm vi và nhật ký).</summary>
    protected abstract string ProcessName { get; }

    /// <summary>Chu kỳ.</summary>
    protected abstract TimeSpan Interval { get; }

    /// <summary>Có chạy không.</summary>
    protected abstract bool Enabled { get; }

    /// <summary>Một lượt.</summary>
    protected abstract Task RunOnceAsync(IServiceProvider services, CancellationToken cancellationToken);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Enabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.ForServiceAccount(ProcessName));
                await RunOnceAsync(scope.ServiceProvider, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                LogFailed(logger, ex, ProcessName);
            }

            try
            {
                await Task.Delay(Interval, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Tác vụ nền {Process} lỗi; chạy lại ở chu kỳ sau")]
    private static partial void LogFailed(ILogger logger, Exception exception, string process);
}

/// <summary>Sinh tệp cho yêu cầu kết xuất đã được phê duyệt (QT-RP3).</summary>
public sealed class ExportGenerationJob(IServiceScopeFactory scopes, IOptions<JobOptions> options, TimeProvider time, ILogger<ExportGenerationJob> logger)
    : PeriodicJob(scopes, time, logger)
{
    /// <inheritdoc />
    protected override string ProcessName => "export-generator";

    /// <inheritdoc />
    protected override TimeSpan Interval => options.Value.ExportInterval;

    /// <inheritdoc />
    protected override bool Enabled => options.Value.Enabled;

    /// <inheritdoc />
    protected override Task RunOnceAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        services.GetRequiredService<ExportCommands>().GeneratePendingAsync(options.Value.ExportBatchSize, cancellationToken);
}

/// <summary>Mở kỳ báo cáo định kỳ và đánh dấu quá hạn (QT-PP7; không tự chốt kỳ).</summary>
public sealed class PeriodicReportJob(IServiceScopeFactory scopes, IOptions<JobOptions> options, TimeProvider time, ILogger<PeriodicReportJob> logger)
    : PeriodicJob(scopes, time, logger)
{
    /// <inheritdoc />
    protected override string ProcessName => "periodic-report-scheduler";

    /// <inheritdoc />
    protected override TimeSpan Interval => options.Value.PeriodicInterval;

    /// <inheritdoc />
    protected override bool Enabled => options.Value.Enabled;

    /// <inheritdoc />
    protected override Task RunOnceAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        services.GetRequiredService<PeriodicReportCommands>().RunScheduleAsync(cancellationToken);
}

/// <summary>
/// Tạo bucket tệp kết xuất khi khởi động (minio-init của Compose chỉ tạo bucket của service khác). Kho tệp chưa sẵn
/// sàng thì thử lại; /readyz báo 503 đến khi bucket có.
/// </summary>
public sealed partial class StorageBootstrap(ExportBucket exports, TimeProvider time, ILogger<StorageBootstrap> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await exports.Bucket.EnsureAsync(stoppingToken);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogNotReady(logger, ex);
            }

            await Task.Delay(RetryDelay, time, stoppingToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Chưa tạo được bucket tệp kết xuất; thử lại sau")]
    private static partial void LogNotReady(ILogger logger, Exception exception);
}
