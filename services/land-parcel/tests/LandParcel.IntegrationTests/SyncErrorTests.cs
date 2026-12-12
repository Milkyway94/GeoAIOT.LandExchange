using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Confluent.Kafka;
using LandParcel.Application.Commands;
using LandParcel.Infrastructure;
using LandParcel.Infrastructure.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace LandParcel.IntegrationTests;

/// <summary>
/// Lệch dữ liệu iLIS: sync.error_queued (integration-gateway) qua Kafka ⇒ thửa bị tạm khoá, mục hàng đợi
/// cán bộ vẫn mở (không tự hoà giải), kiểm toán và parcel.locked đi qua outbox trong cùng giao dịch.
/// </summary>
public sealed class SyncErrorTests(ServiceFixture fx)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static byte[] Envelope(Guid eventId, Guid syncErrorId, string errorCode, Guid parcelId) =>
        Encoding.UTF8.GetBytes(new JsonObject
        {
            ["event_id"] = eventId.ToString("D"),
            ["event_name"] = "sync.error_queued",
            ["event_version"] = 1,
            ["occurred_at"] = "2026-03-02T01:00:00Z",
            ["aggregate_type"] = "sync_error",
            ["aggregate_id"] = syncErrorId.ToString("D"),
            ["actor"] = new JsonObject { ["kind"] = "system", ["id"] = null, ["label"] = "ilis-sync" },
            ["request_id"] = "req-sync-test",
            ["payload"] = new JsonObject
            {
                ["sync_error_id"] = syncErrorId.ToString("D"),
                ["endpoint_code"] = "ilis",
                ["error_code"] = errorCode,
                ["parcel_id"] = parcelId.ToString("D"),
                ["occurrence_count"] = 1,
            },
        }.ToJsonString());

    private static async Task<T> EventuallyAsync<T>(Func<Task<T>> probe, Func<T, bool> done, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        T value;
        do
        {
            value = await probe();
            if (done(value))
            {
                return value;
            }

            await Task.Delay(250, Ct);
        }
        while (DateTime.UtcNow < deadline);

        Assert.Fail("Hết thời gian chờ: " + what);
        return value;
    }

    [Fact]
    public async Task Mismatch_event_over_kafka_locks_parcel_writes_audit_and_parcel_locked_via_outbox()
    {
        using (var producer = new ProducerBuilder<string, byte[]>(new ProducerConfig { BootstrapServers = fx.KafkaBootstrap }).Build())
        {
            await producer.ProduceAsync("gddd.domain.sync",
                new Message<string, byte[]> { Key = Seed.SyncErrorLock.ToString("D"), Value = Envelope(Guid.CreateVersion7(), Seed.SyncErrorLock, "e_mismatch_owner", Seed.ParcelTaLock) },
                Ct);
        }

        var trade = await EventuallyAsync(
            () => fx.ScalarAsync<string>("SELECT trade_status::text FROM shared.land_parcel WHERE id = @id", ("id", Seed.ParcelTaLock)),
            v => v == "locked", "thửa bị khoá");
        Assert.Equal("locked", trade);
        Assert.Equal("mismatched_owner",
            await fx.ScalarAsync<string>("SELECT sync_status::text FROM shared.land_parcel WHERE id = @id", ("id", Seed.ParcelTaLock)));

        var parcelIdText = Seed.ParcelTaLock.ToString("D");
        Assert.Equal(1L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.outbox_event WHERE event_name = 'parcel.locked' AND payload->>'parcel_id' = @p AND payload->>'sync_error_id' = @s",
            ("p", parcelIdText), ("s", Seed.SyncErrorLock.ToString("D"))));
        var audit = await fx.ScalarAsync<string>(
            "SELECT payload::text FROM land_parcel.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @p",
            ("p", parcelIdText));
        Assert.NotNull(audit);
        using (var doc = JsonDocument.Parse(audit))
        {
            Assert.Equal("integration", doc.RootElement.GetProperty("category").GetString());
            Assert.Equal("parcel.lock_sync_mismatch", doc.RootElement.GetProperty("action_code").GetString());
        }

        // trade_status đổi thì phát parcel.trade_status_changed (QT-R8), đúng schema v1.
        EventSchemas.AssertValid(await KafkaEvents.FindAsync(fx.KafkaBootstrap, "gddd.domain.parcel",
            n => n["event_name"]?.GetValue<string>() == "parcel.trade_status_changed" && n["payload"]?["parcel_id"]?.GetValue<string>() == parcelIdText
                && n["payload"]?["to_status"]?.GetValue<string>() == "locked",
            TimeSpan.FromSeconds(60)));

        // Không tự hoà giải: mục hàng đợi cán bộ vẫn mở; service không ghi bảng của integration-gateway.
        Assert.Equal("open", await fx.ScalarAsync<string>(
            "SELECT status::text FROM land_parcel.sync_error_queue WHERE id = @id", ("id", Seed.SyncErrorLock)));

        // Relay outbox phát lên Kafka: chỉ mục công khai nhận parcel.locked và ghi lại trade_status.
        await EventuallyAsync(
            () => fx.ScalarAsync<DateTime?>("SELECT published_at FROM land_parcel.outbox_event WHERE event_name = 'parcel.locked' AND payload->>'parcel_id' = @p",
                ("p", parcelIdText)),
            v => v is not null, "outbox phát parcel.locked");
        var es = new HttpClient { BaseAddress = fx.ElasticsearchUrl };
        await EventuallyAsync(async () =>
        {
            using var r = await es.GetAsync(new Uri($"{ServiceFixture.IndexName}/_source/{parcelIdText}", UriKind.Relative), Ct);
            return r.IsSuccessStatusCode ? await r.Content.ReadAsStringAsync(Ct) : string.Empty;
        }, s => s.Contains("\"trade_status\":\"locked\"", StringComparison.Ordinal), "chỉ mục công khai cập nhật trade_status");
    }

    [Fact]
    public async Task Redelivered_event_is_applied_once()
    {
        var evt = new SyncErrorQueuedEvent(Guid.CreateVersion7(), "req-redeliver", Seed.SyncErrorRedeliver, "e_area_diff", Seed.ParcelTaRedeliver, 1);
        var scopes = fx.Factory.Services.GetRequiredService<IServiceScopeFactory>();
        var results = new List<SyncErrorHandling>();
        for (var i = 0; i < 2; i++)
        {
            await using var scope = SystemScopes.Create(scopes, SyncErrorConsumer.ProcessName, evt.RequestId);
            results.Add(await scope.ServiceProvider.GetRequiredService<ParcelCommands>().HandleSyncErrorQueuedAsync(evt, Ct));
        }

        Assert.Equal([SyncErrorHandling.Locked, SyncErrorHandling.AlreadyApplied], results);
        Assert.Equal(1L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.outbox_event WHERE event_name = 'parcel.locked' AND payload->>'parcel_id' = @p",
            ("p", Seed.ParcelTaRedeliver.ToString("D"))));
        Assert.Equal("mismatched_area",
            await fx.ScalarAsync<string>("SELECT sync_status::text FROM shared.land_parcel WHERE id = @id", ("id", Seed.ParcelTaRedeliver)));
    }

    [Fact]
    public async Task Non_locking_error_code_does_not_touch_parcel()
    {
        var evt = new SyncErrorQueuedEvent(Guid.CreateVersion7(), null, Guid.CreateVersion7(), "e_treasury_ref", Seed.ParcelTa1, 1);
        var scopes = fx.Factory.Services.GetRequiredService<IServiceScopeFactory>();
        await using var scope = SystemScopes.Create(scopes, SyncErrorConsumer.ProcessName);
        Assert.Equal(SyncErrorHandling.NotApplicable, await scope.ServiceProvider.GetRequiredService<ParcelCommands>().HandleSyncErrorQueuedAsync(evt, Ct));
        Assert.Equal("tradable",
            await fx.ScalarAsync<string>("SELECT trade_status::text FROM shared.land_parcel WHERE id = @id", ("id", Seed.ParcelTa1)));
    }
}
