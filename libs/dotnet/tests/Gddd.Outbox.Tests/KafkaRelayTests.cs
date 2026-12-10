using System.Text;
using Confluent.Kafka;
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

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}

[Collection(PostgresFixtureGroup.Name)]
public sealed class KafkaRelayTests(PostgresDatabase database, KafkaBroker broker) : IClassFixture<KafkaBroker>
{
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
        await using (var db = OutboxTestContext.Create(database.ConnectionString))
        {
            auditId = AuditRecorder.Record(db, Samples.ApprovalEntry(caseId, Guid.CreateVersion7()),
                EventActor.Officer(Samples.OfficerId, "Cán bộ thử"), "req-kafka", DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(ct);
        }

        var options = Options.Create(new OutboxOptions { BootstrapServers = broker.BootstrapServers, ClientId = "kiem-thu" });
        using var publisher = new KafkaEventPublisher(options);
        var services = new ServiceCollection();
        services.AddDbContext<OutboxTestContext>(o => o.UseNpgsql(database.ConnectionString));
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
        consumer.Subscribe("gddd.domain.audit");
        var result = consumer.Consume(TimeSpan.FromSeconds(30));
        consumer.Close();

        Assert.NotNull(result);
        Assert.Equal(auditId.ToString("D"), result.Message.Key);
        Assert.Equal("audit.entry_recorded", Encoding.UTF8.GetString(result.Message.Headers.GetLastBytes(EventEnvelope.EventNameHeader)));
        Assert.Equal("req-kafka", Encoding.UTF8.GetString(result.Message.Headers.GetLastBytes(EventEnvelope.RequestIdHeader)));
        var validation = EventSchemas.Evaluate("schemas/audit.entry_recorded.v1.schema.json", result.Message.Value);
        Assert.True(validation.IsValid, EventSchemas.Describe(validation));
    }
}
