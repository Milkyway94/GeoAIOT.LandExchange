using Confluent.Kafka;
using Microsoft.Extensions.Options;

namespace Gddd.Outbox;

/// <summary>Đẩy một thông điệp lên hạ tầng sự kiện; hoàn tất khi broker đã xác nhận.</summary>
public interface IEventPublisher
{
    /// <summary>Đẩy và chờ xác nhận. Ném lỗi khi không đẩy được.</summary>
    Task PublishAsync(OutboundEvent message, CancellationToken cancellationToken);
}

/// <summary>Cấu hình outbox và Kafka.</summary>
public sealed class OutboxOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Gddd:Outbox";

    /// <summary>Danh sách broker Kafka. Lấy từ cấu hình triển khai, không viết cứng.</summary>
    public string BootstrapServers { get; set; } = string.Empty;

    /// <summary>client.id gửi lên Kafka, thường là tên service.</summary>
    public string ClientId { get; set; } = "gddd-outbox-relay";

    /// <summary>Số dòng tối đa mỗi lượt phát. Tham số kỹ thuật, đề xuất của building block.</summary>
    public int BatchSize { get; set; } = 100;

    /// <summary>Khoảng nghỉ giữa hai lượt khi outbox rỗng. Tham số kỹ thuật, đề xuất của building block.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Thời hạn chờ broker xác nhận một thông điệp.</summary>
    public TimeSpan MessageTimeout { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// Producer Kafka bật idempotence và acks=all, nên broker không ghi trùng khi producer tự thử lại.
/// Ghi trùng do relay phát lại (đã đẩy nhưng chưa kịp ghi published_at) được bên tiêu thụ khử theo
/// event_id (QT-E1).
/// </summary>
public sealed class KafkaEventPublisher : IEventPublisher, IDisposable
{
    private readonly IProducer<string, byte[]> _producer;

    /// <summary>Tạo producer từ cấu hình.</summary>
    public KafkaEventPublisher(IOptions<OutboxOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var value = options.Value;
        if (string.IsNullOrWhiteSpace(value.BootstrapServers))
        {
            throw new InvalidOperationException($"Thiếu cấu hình {OutboxOptions.SectionName}:BootstrapServers.");
        }

        var config = new ProducerConfig
        {
            BootstrapServers = value.BootstrapServers,
            ClientId = value.ClientId,
            EnableIdempotence = true,
            Acks = Acks.All,
            MessageTimeoutMs = (int)value.MessageTimeout.TotalMilliseconds,
        };
        _producer = new ProducerBuilder<string, byte[]>(config)
            .SetKeySerializer(Serializers.Utf8)
            .SetValueSerializer(Serializers.ByteArray)
            .Build();
    }

    /// <inheritdoc />
    public async Task PublishAsync(OutboundEvent message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        var headers = new Headers();
        foreach (var (key, val) in message.Headers)
        {
            headers.Add(key, EventEnvelope.HeaderBytes(val));
        }

        await _producer.ProduceAsync(
            message.Topic,
            new Message<string, byte[]> { Key = message.Key, Value = message.Value.ToArray(), Headers = headers },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _producer.Flush(TimeSpan.FromSeconds(5));
        _producer.Dispose();
    }
}
