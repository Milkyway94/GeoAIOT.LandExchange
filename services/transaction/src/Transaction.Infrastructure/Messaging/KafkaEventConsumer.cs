using System.Text.Json;
using Confluent.Kafka;
using Gddd.Observability;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Transaction.Infrastructure.Messaging;

/// <summary>Cấu hình tiêu thụ Kafka của transaction-service.</summary>
public sealed class ConsumerOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Consumers";

    /// <summary>Danh sách broker; trống thì dùng Gddd:Outbox:BootstrapServers.</summary>
    public string BootstrapServers { get; set; } = string.Empty;

    /// <summary>group.id.</summary>
    public string GroupId { get; set; } = "transaction-service";

    /// <summary>Chạy bộ tiêu thụ. Tắt chỉ dùng cho kiểm thử gọi thẳng bộ xử lý; không liên quan ghi mốc.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Khoảng chờ trước khi thử lại một thông điệp xử lý lỗi.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(5);
}

/// <summary>Một sự kiện đã đọc vỏ (contracts/events/common/envelope.v1.schema.json).</summary>
/// <param name="EventId">event_id.</param>
/// <param name="EventName">event_name.</param>
/// <param name="EventVersion">event_version.</param>
/// <param name="RequestId">request_id.</param>
/// <param name="Payload">payload.</param>
public sealed record ReceivedEvent(Guid EventId, string EventName, int EventVersion, string? RequestId, JsonElement Payload)
{
    /// <summary>Đọc vỏ sự kiện; null khi thông điệp không đúng vỏ.</summary>
    public static ReceivedEvent? Parse(ReadOnlySpan<byte> value)
    {
        try
        {
            using var doc = JsonDocument.Parse(value.ToArray());
            var root = doc.RootElement;
            if (!Guid.TryParse(root.GetProperty("event_id").GetString(), out var id))
            {
                return null;
            }

            var requestId = root.TryGetProperty("request_id", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
            return new ReceivedEvent(id, root.GetProperty("event_name").GetString() ?? string.Empty,
                root.GetProperty("event_version").GetInt32(), requestId, root.GetProperty("payload").Clone());
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}

/// <summary>
/// Bộ tiêu thụ Kafka chung: xác nhận offset chỉ sau khi xử lý xong; lỗi thì thử lại cùng thông điệp,
/// không bỏ qua (sự kiện lệch dữ liệu không được mất). Thông điệp sai vỏ thì ghi nhật ký rồi bỏ qua.
/// </summary>
public abstract partial class KafkaEventConsumer(
    IOptions<ConsumerOptions> options,
    IOptions<Gddd.Outbox.OutboxOptions> outboxOptions,
    ILogger logger) : BackgroundService
{
    /// <summary>Cấu hình tiêu thụ.</summary>
    protected ConsumerOptions Options => options.Value;

    /// <summary>Topic theo contracts/events/catalog.yaml.</summary>
    protected abstract string Topic { get; }

    /// <summary>Hậu tố group.id: mỗi bộ tiêu thụ một nhóm riêng, offset không phụ thuộc nhau.</summary>
    protected abstract string GroupSuffix { get; }

    /// <summary>Xử lý một sự kiện.</summary>
    protected abstract Task HandleAsync(ReceivedEvent received, CancellationToken cancellationToken);

    /// <inheritdoc />
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        options.Value.Enabled ? Task.Run(() => RunAsync(stoppingToken), stoppingToken) : Task.CompletedTask;

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        var bootstrap = string.IsNullOrWhiteSpace(options.Value.BootstrapServers) ? outboxOptions.Value.BootstrapServers : options.Value.BootstrapServers;
        var config = new ConsumerConfig
        {
            BootstrapServers = bootstrap,
            GroupId = options.Value.GroupId + "." + GroupSuffix,
            EnableAutoCommit = false,
            AutoOffsetReset = AutoOffsetReset.Earliest,
        };
        using var consumer = new ConsumerBuilder<string, byte[]>(config).Build();
        consumer.Subscribe(Topic);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                ConsumeResult<string, byte[]>? result;
                try
                {
                    result = consumer.Consume(stoppingToken);
                }
                catch (ConsumeException ex)
                {
                    LogConsumeError(logger, Topic, ex.Error.Reason);
                    await Task.Delay(options.Value.RetryDelay, stoppingToken);
                    continue;
                }

                if (result?.Message is null)
                {
                    continue;
                }

                await ProcessWithRetryAsync(result, stoppingToken);
                consumer.Commit(result);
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

    private async Task ProcessWithRetryAsync(ConsumeResult<string, byte[]> result, CancellationToken stoppingToken)
    {
        var received = ReceivedEvent.Parse(result.Message.Value);
        if (received is null)
        {
            LogMalformed(logger, Topic, result.Offset.Value);
            return;
        }

        await EventRetry.RunAsync(
            ct =>
            {
                if (received.RequestId is { Length: > 0 } rid && RequestId.IsAcceptable(rid))
                {
                    RequestId.SetCurrent(rid);
                }

                return HandleAsync(received, ct);
            },
            options.Value.RetryDelay,
            ex => LogHandleFailed(logger, ex, received.EventId, received.EventName),
            stoppingToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Lỗi đọc Kafka topic {Topic}: {Reason}")]
    private static partial void LogConsumeError(ILogger logger, string topic, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Bỏ qua thông điệp sai vỏ sự kiện ở {Topic}, offset {Offset}")]
    private static partial void LogMalformed(ILogger logger, string topic, long offset);

    [LoggerMessage(Level = LogLevel.Error, Message = "Xử lý sự kiện {EventId} ({EventName}) lỗi; thử lại")]
    private static partial void LogHandleFailed(ILogger logger, Exception exception, Guid eventId, string eventName);
}

/// <summary>
/// Chạy lại một việc tới khi thành công hoặc tiến trình dừng: lỗi thì báo <c>onError</c>, chờ <c>delay</c> rồi thử lại. Bộ
/// tiêu thụ dùng để không xác nhận offset khi xử lý lỗi (ví dụ land-parcel-service tạm không phản hồi), nên sự kiện
/// không mất. Trả số lần đã chạy.
/// </summary>
public static class EventRetry
{
    /// <summary>Chạy <paramref name="work"/> tới khi không ném lỗi.</summary>
    public static async Task<int> RunAsync(Func<CancellationToken, Task> work, TimeSpan delay, Action<Exception> onError, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(onError);
        var attempts = 0;
        while (true)
        {
            attempts++;
            try
            {
                await work(cancellationToken);
                return attempts;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                onError(ex);
                await Task.Delay(delay, cancellationToken);
            }
        }
    }
}
