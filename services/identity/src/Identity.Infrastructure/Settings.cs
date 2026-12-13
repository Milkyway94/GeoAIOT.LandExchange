using System.Text.Json;
using Confluent.Kafka;
using Gddd.Outbox;
using Gddd.Transaction.V1;
using Grpc.Net.ClientFactory;
using Identity.Application;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Identity.Infrastructure;

/// <summary>
/// Nguồn system_setting qua gRPC SettingService của transaction-service (task T2.C5). Singleton: tạo client từ
/// <see cref="GrpcClientFactory"/> mỗi lần gọi để không giữ một HttpMessageHandler mãi.
/// </summary>
public sealed class GrpcSettingSource(GrpcClientFactory factory) : ISettingSource
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<SettingValue>> GetAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var client = factory.CreateClient<SettingService.SettingServiceClient>(nameof(SettingService.SettingServiceClient));
        var request = new GetSettingsRequest();
        request.Keys.AddRange(keys);
        var response = await client.GetSettingsAsync(request, cancellationToken: cancellationToken).ResponseAsync.ConfigureAwait(false);
        return response.Settings.Select(s => new SettingValue(s.Key, s.ValueJson, s.Version)).ToList();
    }
}

/// <summary>Tuỳ chọn bộ tiêu thụ setting.changed (mục <c>Gddd:SettingEvents</c>).</summary>
public sealed class SettingEventsOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Gddd:SettingEvents";

    /// <summary>Topic theo contracts/events/catalog.yaml.</summary>
    public const string Topic = "gddd.domain.setting";

    /// <summary>
    /// Chạy bộ tiêu thụ. Tắt chỉ dùng cho kiểm thử không có Kafka; khi tắt, đệm vẫn hết hạn theo
    /// <see cref="SettingCacheOptions.CacheDuration"/>. Không liên quan ghi mốc hay nhật ký kiểm toán.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Khoảng chờ trước khi đọc lại khi Kafka lỗi.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(5);
}

/// <summary>
/// Tiêu thụ setting.changed (gddd.domain.setting) để làm mới đệm cấu hình. Mỗi tiến trình một group.id riêng vì mọi bản
/// chạy đều phải làm mới đệm của mình; đọc từ cuối topic (đệm rỗng lúc khởi động thì tự hỏi SettingService).
/// libs/dotnet chưa có bộ tiêu thụ Kafka dùng chung (ghi ở "Cần sửa hợp đồng" của báo cáo T2.2e).
/// </summary>
public sealed partial class SettingChangedConsumer(
    CachedSystemSettings cache,
    IOptions<SettingEventsOptions> options,
    IOptions<OutboxOptions> outboxOptions,
    ILogger<SettingChangedConsumer> logger) : BackgroundService
{
    /// <summary>Tên sự kiện.</summary>
    public const string EventName = "setting.changed";

    /// <summary>Đọc một thông điệp setting.changed và cập nhật đệm; thông điệp khác hoặc sai vỏ thì bỏ qua.</summary>
    public static bool Apply(CachedSystemSettings cache, ReadOnlySpan<byte> value)
    {
        ArgumentNullException.ThrowIfNull(cache);
        try
        {
            using var doc = JsonDocument.Parse(value.ToArray());
            var root = doc.RootElement;
            if (!root.TryGetProperty("event_name", out var name) || name.GetString() != EventName
                || !root.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object
                || !payload.TryGetProperty("setting_key", out var key) || key.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var newValue = payload.TryGetProperty("new_value", out var v) && v.ValueKind != JsonValueKind.Null ? v.GetRawText() : null;
            cache.OnSettingChanged(key.GetString()!, newValue);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        options.Value.Enabled ? Task.Run(() => RunAsync(stoppingToken), stoppingToken) : Task.CompletedTask;

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        var config = new ConsumerConfig
        {
            BootstrapServers = outboxOptions.Value.BootstrapServers,
            GroupId = "identity-service.settings." + Guid.NewGuid().ToString("N"),
            EnableAutoCommit = true,
            AutoOffsetReset = AutoOffsetReset.Latest,
        };
        using var consumer = new ConsumerBuilder<string, byte[]>(config).Build();
        consumer.Subscribe(SettingEventsOptions.Topic);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var result = consumer.Consume(stoppingToken);
                    if (result?.Message?.Value is { } bytes && !Apply(cache, bytes))
                    {
                        LogIgnored(logger, result.Offset.Value);
                    }
                }
                catch (ConsumeException ex)
                {
                    LogConsumeError(logger, ex.Error.Reason);
                    await Task.Delay(options.Value.RetryDelay, stoppingToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            consumer.Close();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Lỗi đọc Kafka topic gddd.domain.setting: {Reason}")]
    private static partial void LogConsumeError(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Bỏ qua thông điệp không phải setting.changed hợp lệ, offset {Offset}")]
    private static partial void LogIgnored(ILogger logger, long offset);
}
