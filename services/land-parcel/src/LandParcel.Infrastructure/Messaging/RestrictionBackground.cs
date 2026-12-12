using LandParcel.Application.Commands;
using LandParcel.Infrastructure.Search;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LandParcel.Infrastructure.Messaging;

/// <summary>Cấu hình tác vụ rà hiệu lực văn bản ngăn chặn (mục <c>Restrictions</c>).</summary>
public sealed class RestrictionOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Restrictions";

    /// <summary>Bật tác vụ rà hiệu lực (tắt trong tiến trình dòng lệnh).</summary>
    public bool ExpiryJobEnabled { get; set; } = true;

    /// <summary>
    /// Chu kỳ rà. Đề xuất của service: 1 giờ (văn bản đổi trạng thái theo ngày, rà dày hơn để bù lần chạy
    /// lỗi); tài liệu không nêu.
    /// </summary>
    public TimeSpan ExpiryCheckInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Số ngày cảnh báo trước khi hết hiệu lực (BR-034: 30 ngày).</summary>
    public int ExpiringWarningDays { get; set; } = 30;

    /// <summary>Số văn bản tối đa mỗi giao dịch.</summary>
    public int BatchSize { get; set; } = 200;
}

/// <summary>
/// Rà hiệu lực văn bản theo chu kỳ (BR-033, BR-034): active sắp hết hiệu lực thành expiring, quá hạn
/// thành expired. Không bao giờ gỡ chặn hay mở lại thửa.
/// </summary>
public sealed partial class RestrictionExpiryJob(
    IServiceScopeFactory scopeFactory,
    IOptions<RestrictionOptions> options,
    ILogger<RestrictionExpiryJob> logger) : BackgroundService
{
    /// <summary>Tên tiến trình nền (service_account).</summary>
    public const string ProcessName = "restriction-expiry";

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.ExpiryJobEnabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(o.ExpiryCheckInterval);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Một lượt rà, theo lô tới khi hết văn bản cần đổi.</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        var o = options.Value;
        var total = 0;
        int changed;
        do
        {
            await using var scope = SystemScopes.Create(scopeFactory, ProcessName);
            changed = await scope.ServiceProvider.GetRequiredService<RestrictionCommands>()
                .RefreshExpiryAsync(o.ExpiringWarningDays, o.BatchSize, cancellationToken);
            total += changed;
        }
        while (changed > 0 && changed == o.BatchSize);

        return total;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Rà hiệu lực văn bản ngăn chặn lỗi; thử lại ở chu kỳ sau")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}

/// <summary>
/// Tiêu thụ gddd.domain.restriction (sự kiện của chính service) để ghi lại chỉ mục công khai của thửa vừa
/// đổi trade_status do ghi nhận hoặc gỡ văn bản ngăn chặn.
/// </summary>
public sealed class RestrictionIndexConsumer(
    PublicParcelIndexer indexer,
    IOptions<ConsumerOptions> options,
    IOptions<Gddd.Outbox.OutboxOptions> outboxOptions,
    ILogger<RestrictionIndexConsumer> logger) : KafkaEventConsumer(options, outboxOptions, logger)
{
    /// <inheritdoc />
    protected override string Topic => "gddd.domain.restriction";

    /// <inheritdoc />
    protected override string GroupSuffix => "restriction-index";

    /// <inheritdoc />
    protected override async Task HandleAsync(ReceivedEvent received, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(received);
        if (received.Payload.TryGetProperty("parcel_id", out var pid) && Guid.TryParse(pid.GetString(), out var parcelId))
        {
            await indexer.ReindexParcelAsync(parcelId, cancellationToken);
        }
    }
}
