using System.Text;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Gddd.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Testcontainers.Kafka;

namespace Gddd.Outbox.Tests;

/// <summary>Kafka 3.7 thật (apache/kafka:3.7.2, KRaft một node), cổng ngẫu nhiên, xoá khi xong.</summary>
public sealed class KafkaBroker : IAsyncLifetime
{
    private readonly KafkaContainer _container = new KafkaBuilder("apache/kafka:3.7.2").Build();

    public string BootstrapServers => _container.GetBootstrapAddress();

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    /// <summary>Tạo topic một phân vùng nếu chưa có.</summary>
    public async Task EnsureTopicAsync(string topic)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = BootstrapServers }).Build();
        try
        {
            await admin.CreateTopicsAsync([new TopicSpecification { Name = topic, NumPartitions = 1, ReplicationFactor = 1 }]);
        }
        catch (CreateTopicsException ex) when (ex.Results.TrueForAll(r => r.Error.Code is ErrorCode.TopicAlreadyExists or ErrorCode.NoError))
        {
            // Đã có: dùng lại.
        }
    }

    public ValueTask DisposeAsync() => ContainerCleanup.DisposeQuietlyAsync(_container, "kafka");
}

[Collection(PostgresFixtureGroup.Name)]
public sealed class KafkaRelayTests(OutboxDatabase database, KafkaBroker broker) : IClassFixture<KafkaBroker>
{
    private const string Topic = "gddd.domain.audit";

    /// <summary>Hạn chờ phát và nhận; chỉ để không treo vô hạn, không phải điều kiện của kiểm thử.</summary>
    private static readonly TimeSpan WaitLimit = TimeSpan.FromMinutes(2);

    [Fact]
    public async Task Relay_pushes_audit_event_to_catalog_topic_with_envelope_matching_schema()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var cleanup = OutboxTestContext.Create(database.ConnectionString))
        {
            await cleanup.Database.ExecuteSqlRawAsync("DELETE FROM transaction.outbox_event", ct);
        }

        var caseId = Guid.CreateVersion7();
        Guid auditId;
        await using (var db = OutboxTestContext.Create(database.SvcTransaction))
        {
            auditId = AuditRecorder.Record(db, Samples.ApprovalEntry(caseId, Guid.CreateVersion7()),
                EventActor.Officer(Samples.OfficerId, "Cán bộ thử"), "req-kafka", DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(ct);
        }

        // Tạo topic trước khi phát: không trông vào tự tạo topic của broker (chậm khi máy tải nặng, lượt phát đầu
        // có thể lỗi "unknown topic" và RelayOnceAsync trả 0).
        await broker.EnsureTopicAsync(Topic);
        var options = Options.Create(new OutboxOptions
        {
            BootstrapServers = broker.BootstrapServers,
            ClientId = "kiem-thu",
            MessageTimeout = WaitLimit,
        });
        using var publisher = new KafkaEventPublisher(options);
        var services = new ServiceCollection();
        services.AddDbContext<OutboxTestContext>(o => o.UseNpgsql(database.SvcTransaction));
        await using var provider = services.BuildServiceProvider();
        var relay = new OutboxRelay<OutboxTestContext>(provider.GetRequiredService<IServiceScopeFactory>(), publisher, options,
            TimeProvider.System, NullLogger<OutboxRelay<OutboxTestContext>>.Instance);

        Assert.Equal(1, await relay.RelayOnceAsync(ct));

        using var consumer = new ConsumerBuilder<string, byte[]>(new ConsumerConfig
        {
            BootstrapServers = broker.BootstrapServers,
            GroupId = "kiem-thu-" + Guid.NewGuid().ToString("N"),
            AutoOffsetReset = AutoOffsetReset.Earliest,
        }).Build();
        consumer.Subscribe(Topic);
        // Nhập nhóm người tiêu thụ và lấy phân vùng có thể lâu khi máy tải nặng: đọc lặp tới hạn chờ thay vì một
        // lần Consume với thời gian cố định.
        ConsumeResult<string, byte[]>? result = null;
        var until = DateTime.UtcNow + WaitLimit;
        while (result is null && DateTime.UtcNow < until)
        {
            ct.ThrowIfCancellationRequested();
            result = consumer.Consume(TimeSpan.FromSeconds(1));
        }

        consumer.Close();

        Assert.NotNull(result);
        Assert.Equal(auditId.ToString("D"), result.Message.Key);
        Assert.Equal("audit.entry_recorded", Encoding.UTF8.GetString(result.Message.Headers.GetLastBytes(EventEnvelope.EventNameHeader)));
        Assert.Equal("req-kafka", Encoding.UTF8.GetString(result.Message.Headers.GetLastBytes(EventEnvelope.RequestIdHeader)));
        var validation = EventSchemas.Evaluate("schemas/audit.entry_recorded.v1.schema.json", result.Message.Value);
        Assert.True(validation.IsValid, EventSchemas.Describe(validation));
    }
}
