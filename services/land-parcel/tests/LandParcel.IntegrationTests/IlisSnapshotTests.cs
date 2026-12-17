using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Confluent.Kafka;
using LandParcel.Application;
using LandParcel.Application.Commands;
using LandParcel.Domain;
using LandParcel.Infrastructure;
using LandParcel.Infrastructure.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace LandParcel.IntegrationTests;

/// <summary>
/// Giả lập IlisService của integration-gateway: họ tên đầy đủ chủ sử dụng theo ilis_parcel_id (dữ liệu giả lập).
/// Ghi số lần gọi để kiểm chỉ gọi khi tập chủ sử dụng đổi.
/// </summary>
public sealed class FakeIlisLandUsers : IIlisLandUserSource
{
    private readonly ConcurrentDictionary<string, IReadOnlyList<IlisLandUserDetail>> _users = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _calls = new(StringComparer.Ordinal);

    public void Set(string ilisParcelId, params IlisLandUserDetail[] users) => _users[ilisParcelId] = users;

    public int Calls(string ilisParcelId) => _calls.GetValueOrDefault(ilisParcelId);

    public Task<IReadOnlyList<IlisLandUserDetail>> GetLandUsersAsync(string ilisParcelId, CancellationToken cancellationToken)
    {
        _calls.AddOrUpdate(ilisParcelId, 1, (_, n) => n + 1);
        return _users.TryGetValue(ilisParcelId, out var users)
            ? Task.FromResult(users)
            : throw new Gddd.Errors.GdddException(Gddd.Errors.ErrorCodes.NotFound);
    }
}

/// <summary>
/// ilis.parcel_snapshot_synced qua Kafka: bản sao đọc cập nhật theo cột db, không ghi bảng của
/// integration-gateway, khử trùng theo event_id, kiểm toán và ghi mốc qua outbox, chỉ mục công khai cập nhật.
/// </summary>
public sealed class IlisSnapshotTests(ServiceFixture fx)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonObject Payload(string ilisParcelId, Guid? parcelId, string address, string ownerHash, string landType = "ODT") => new()
    {
        ["ilis_parcel_id"] = ilisParcelId,
        ["parcel_id"] = parcelId?.ToString("D"),
        ["sync_job_id"] = null,
        ["source_updated_at"] = "2026-12-01T03:00:00Z",
        ["fetched_at"] = "2026-12-02T03:00:00Z",
        ["parcel"] = new JsonObject
        {
            ["map_sheet_no"] = "30",
            ["parcel_no"] = "21",
            ["admin_unit_code"] = "92TA",
            ["address_text"] = address,
            ["area_m2"] = "100.40",
            ["land_type_code"] = landType,
            ["term_type"] = "indefinite",
            ["term_end_date"] = null,
        },
        ["certificates"] = new JsonArray(new JsonObject
        {
            ["ilis_certificate_id"] = "GL-ILIS-CERT-21",
            ["certificate_no"] = "GL-CERT-021",
            ["issued_date"] = "2016-03-04",
            ["status"] = "issued",
        }),
        ["land_users"] = new JsonArray(new JsonObject
        {
            ["owner_kind"] = "citizen",
            ["owner_ref_hash"] = ownerHash,
            ["owner_ref_masked"] = "0920•••••221",
            ["owner_name_masked"] = "T. T. G. L.",
            ["share_ratio"] = null,
        }),
        ["restrictions"] = new JsonArray(new JsonObject
        {
            ["document_no"] = "GL-KB-21",
            ["restriction_type"] = "seizure",
            ["issuing_authority"] = "Cơ quan thi hành án Giả Lập",
            ["effective_from"] = "2026-11-20",
            ["effective_to"] = null,
        }),
    };

    private static byte[] Envelope(Guid eventId, JsonObject payload) =>
        Encoding.UTF8.GetBytes(new JsonObject
        {
            ["event_id"] = eventId.ToString("D"),
            ["event_name"] = "ilis.parcel_snapshot_synced",
            ["event_version"] = 1,
            ["occurred_at"] = "2026-12-02T03:00:01Z",
            ["aggregate_type"] = "ilis_parcel",
            ["aggregate_id"] = payload["ilis_parcel_id"]!.GetValue<string>(),
            ["actor"] = new JsonObject { ["kind"] = "system", ["id"] = null, ["label"] = "ilis-sync" },
            ["request_id"] = "req-ilis-snapshot",
            ["payload"] = payload,
        }.ToJsonString());

    private static IlisParcelSnapshotEvent Parse(Guid eventId, JsonObject payload) =>
        IlisSnapshotConsumer.Parse(ReceivedEvent.Parse(Envelope(eventId, payload.DeepClone().AsObject()))!)
        ?? throw new InvalidOperationException("payload thử sai lược đồ");

    private async Task<IlisSnapshotHandling> HandleAsync(IlisParcelSnapshotEvent evt)
    {
        var scopes = fx.Factory.Services.GetRequiredService<IServiceScopeFactory>();
        await using var scope = SystemScopes.Create(scopes, IlisSnapshotConsumer.ProcessName, evt.RequestId);
        return await scope.ServiceProvider.GetRequiredService<IlisSnapshotCommands>().HandleAsync(evt, Ct);
    }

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
    public async Task Snapshot_over_kafka_updates_replica_audits_and_reindexes()
    {
        fx.LandUsers.Set(Seed.IlisSnapshot, new IlisLandUserDetail(PartyKind.Citizen, "Trần Văn Mới Giả Lập", Convert.FromHexString(Seed.NewOwnerHash), null));
        var eventId = Guid.CreateVersion7();
        var integrationRowsBefore = await fx.ScalarAsync<long>("SELECT count(*) FROM land_parcel.sync_error_queue");
        using (var producer = new ProducerBuilder<string, byte[]>(new ProducerConfig { BootstrapServers = fx.KafkaBootstrap }).Build())
        {
            await producer.ProduceAsync("gddd.domain.ilis", new Message<string, byte[]>
            {
                Key = Seed.IlisSnapshot,
                Value = Envelope(eventId, Payload(Seed.IlisSnapshot, Seed.ParcelSnapshot, "Số 21A đường Giả Lập", Seed.NewOwnerHash)),
            }, Ct);
        }

        var id = ("id", (object)Seed.ParcelSnapshot);
        await EventuallyAsync(() => fx.ScalarAsync<string>("SELECT address_text FROM shared.land_parcel WHERE id = @id", id),
            v => v == "Số 21A đường Giả Lập", "bản sao nhận địa chỉ mới");

        // Thuộc tính thửa theo cột db; diện tích ảnh dữ liệu vào area_m2_cadastral, area_m2 giữ nguyên.
        Assert.Equal(100.40m, await fx.ScalarAsync<decimal>("SELECT area_m2_cadastral FROM shared.land_parcel WHERE id = @id", id));
        Assert.Equal(100.00m, await fx.ScalarAsync<decimal>("SELECT area_m2 FROM shared.land_parcel WHERE id = @id", id));
        Assert.Equal("matched", await fx.ScalarAsync<string>("SELECT sync_status::text FROM shared.land_parcel WHERE id = @id", id));
        Assert.Equal("restricted", await fx.ScalarAsync<string>("SELECT trade_status::text FROM shared.land_parcel WHERE id = @id", id));
        Assert.Equal(1L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.outbox_event WHERE event_name = 'parcel.trade_status_changed' AND payload->>'parcel_id' = @p " +
            "AND payload->>'from_status' = 'tradable' AND payload->>'to_status' = 'restricted'", ("p", Seed.ParcelSnapshot.ToString("D"))));
        Assert.Equal("92TA", await fx.ScalarAsync<string>("SELECT admin_unit_code FROM shared.land_parcel WHERE id = @id", id));

        // Giấy chứng nhận, văn bản ngăn chặn.
        Assert.Equal("GL-ILIS-CERT-21", await fx.ScalarAsync<string>(
            "SELECT ilis_certificate_id FROM land_parcel.certificate WHERE parcel_id = @id AND certificate_no = 'GL-CERT-021'", id));
        Assert.Equal("active/ilis_sync/{no_seizure}", await fx.ScalarAsync<string>(
            "SELECT status::text || '/' || source::text || '/' || affects_condition::text FROM land_parcel.parcel_restriction WHERE parcel_id = @id AND document_no = 'GL-KB-21'", id));
        Assert.Equal("pending_review", await fx.ScalarAsync<string>(
            "SELECT status::text FROM land_parcel.parcel_restriction WHERE parcel_id = @id AND document_no = 'GL-ILIS-OLD-1'", id));
        Assert.Equal("expired", await fx.ScalarAsync<string>(
            "SELECT status::text FROM land_parcel.parcel_restriction WHERE parcel_id = @id AND document_no = 'GL-TOA-1'", id));

        // Chủ sử dụng: người cũ đóng hiệu lực (không xoá), người mới lấy họ tên qua IlisService.
        Assert.Equal(2L, await fx.ScalarAsync<long>("SELECT count(*) FROM land_parcel.parcel_owner WHERE parcel_id = @id", id));
        Assert.NotNull(await fx.ScalarAsync<DateTime?>(
            "SELECT valid_to::timestamp FROM land_parcel.parcel_owner WHERE parcel_id = @id AND full_name = 'Lê Văn Cũ Giả Lập'", id));
        Assert.Equal("0920•••••221", await fx.ScalarAsync<string>(
            "SELECT national_id_masked FROM land_parcel.parcel_owner WHERE parcel_id = @id AND valid_to IS NULL AND full_name = 'Trần Văn Mới Giả Lập'", id));

        // Khử trùng: parcel.synced có mã suy từ event_id; kiểm toán ghi mốc legal_data_change; restriction.created.
        var synced = IlisSnapshotCommands.DedupEventId(eventId);
        Assert.Equal(1L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.outbox_event WHERE id = @e AND event_name = 'parcel.synced'", ("e", synced)));
        var audit = await fx.ScalarAsync<string>(
            "SELECT payload::text FROM land_parcel.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = 'parcel.ilis_snapshot_apply' AND payload->>'target_id' = @p",
            ("p", Seed.ParcelSnapshot.ToString("D")));
        Assert.NotNull(audit);
        using (var doc = JsonDocument.Parse(audit))
        {
            var root = doc.RootElement;
            Assert.Equal("legal_data_change", root.GetProperty("ledger_record").GetProperty("record_type").GetString());
            Assert.Equal("immediate", root.GetProperty("anchor_mode").GetString());
            Assert.DoesNotContain("Trần Văn Mới", root.GetRawText(), StringComparison.Ordinal);
        }

        Assert.Equal(1L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.outbox_event WHERE event_name = 'restriction.created' AND payload->>'parcel_id' = @p",
            ("p", Seed.ParcelSnapshot.ToString("D"))));

        // QT-R5 (T2.C10): văn bản ngăn chặn mới nhận qua iLIS ghi mốc restriction_add ở chế độ immediate.
        var restrictionAudit = await fx.ScalarAsync<string>(
            "SELECT payload::text FROM land_parcel.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = 'restriction.ilis_sync_add' AND payload->>'target_label' = 'GL-KB-21'");
        Assert.NotNull(restrictionAudit);
        using (var doc = JsonDocument.Parse(restrictionAudit))
        {
            var root = doc.RootElement;
            Assert.Equal("restriction_add", root.GetProperty("ledger_record").GetProperty("record_type").GetString());
            Assert.Equal("immediate", root.GetProperty("anchor_mode").GetString());
        }

        // iLIS là nguồn gốc: không ghi bảng tích hợp, không ghi ngược.
        Assert.Equal(integrationRowsBefore, await fx.ScalarAsync<long>("SELECT count(*) FROM land_parcel.sync_error_queue"));

        // Chỉ mục công khai nhận parcel.synced qua relay outbox và ghi lại địa chỉ.
        using var es = new HttpClient { BaseAddress = fx.ElasticsearchUrl };
        await EventuallyAsync(async () =>
        {
            using var r = await es.GetAsync(new Uri($"{ServiceFixture.IndexName}/_source/{Seed.ParcelSnapshot:D}", UriKind.Relative), Ct);
            if (!r.IsSuccessStatusCode)
            {
                return (Address: (string?)null, Trade: (string?)null);
            }

            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
            return (Address: doc.RootElement.GetProperty("address_text").GetString(), Trade: doc.RootElement.GetProperty("trade_status").GetString());
        }, d => d.Address == "Số 21A đường Giả Lập" && d.Trade == "restricted", "chỉ mục công khai cập nhật");
    }

    [Fact]
    public async Task Redelivered_snapshot_is_applied_once_and_unchanged_owners_skip_grpc()
    {
        var payload = Payload(Seed.IlisSnapshotRedeliver, null, "Số 22 đường Giả Lập", "3333333333333333333333333333333333333333333333333333333333333333");
        payload["parcel"]!["parcel_no"] = "22";
        payload["restrictions"] = new JsonArray();
        payload["certificates"] = new JsonArray();
        var evt = Parse(Guid.CreateVersion7(), payload);

        Assert.Equal(IlisSnapshotHandling.Applied, await HandleAsync(evt));
        Assert.Equal(IlisSnapshotHandling.AlreadyApplied, await HandleAsync(evt));

        Assert.Equal(1L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.outbox_event WHERE event_name = 'parcel.synced' AND payload->>'parcel_id' = @p",
            ("p", Seed.ParcelSnapshotRedeliver.ToString("D"))));
        Assert.Equal(0, fx.LandUsers.Calls(Seed.IlisSnapshotRedeliver));

        // Ảnh dữ liệu không đổi dữ liệu pháp lý: không ghi kiểm toán.
        Assert.Equal(0L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @p",
            ("p", Seed.ParcelSnapshotRedeliver.ToString("D"))));

        // Sự kiện khác cùng nội dung vẫn xử lý (khử trùng theo event_id, không theo nội dung).
        Assert.Equal(IlisSnapshotHandling.Applied, await HandleAsync(Parse(Guid.CreateVersion7(), payload)));
    }

    [Fact]
    public async Task Unknown_parcel_and_unknown_land_type_are_not_applied()
    {
        Assert.Equal(IlisSnapshotHandling.ParcelNotFound,
            await HandleAsync(Parse(Guid.CreateVersion7(), Payload("GL-ILIS-KHONG-CO", null, "Giả lập", Seed.NewOwnerHash))));

        var bad = Payload(Seed.IlisSnapshotRedeliver, Seed.ParcelSnapshotRedeliver, "Giả lập", Seed.NewOwnerHash, landType: "XXX");
        Assert.Equal(IlisSnapshotHandling.Rejected, await HandleAsync(Parse(Guid.CreateVersion7(), bad)));
        Assert.Equal("ODT", await fx.ScalarAsync<string>(
            "SELECT land_type_code FROM shared.land_parcel WHERE id = @id", ("id", Seed.ParcelSnapshotRedeliver)));
    }

    [Fact]
    public async Task Snapshot_older_than_stored_source_updated_at_is_not_applied()
    {
        // docs/05 mục 5.11 nguyên tắc 4: so theo source_updated_at; ảnh cũ hơn bản đang lưu thì bỏ qua.
        var payload = Payload(Seed.IlisSnapshotStale, null, "Địa chỉ cũ hơn (giả lập)", Seed.NewOwnerHash);
        payload["parcel"]!["parcel_no"] = "23";
        payload["source_updated_at"] = "2026-12-04T02:00:00Z";
        Assert.Equal(IlisSnapshotHandling.Stale, await HandleAsync(Parse(Guid.CreateVersion7(), payload)));

        Assert.Equal("Số 23 đường Giả Lập", await fx.ScalarAsync<string>(
            "SELECT address_text FROM shared.land_parcel WHERE id = @id", ("id", Seed.ParcelSnapshotStale)));
        Assert.Equal(0L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.outbox_event WHERE payload->>'parcel_id' = @p OR payload->>'target_id' = @p",
            ("p", Seed.ParcelSnapshotStale.ToString("D"))));

        // Ảnh mới hơn thì áp và ghi lại source_updated_at.
        payload["source_updated_at"] = "2026-12-06T02:00:00Z";
        payload["restrictions"] = new JsonArray();
        payload["certificates"] = new JsonArray();
        payload["parcel"]!["area_m2"] = "120.00";
        payload["land_users"] = new JsonArray();
        Assert.Equal(IlisSnapshotHandling.Applied, await HandleAsync(Parse(Guid.CreateVersion7(), payload)));
        Assert.Equal(new DateTime(2026, 12, 6, 2, 0, 0, DateTimeKind.Utc), await fx.ScalarAsync<DateTime>(
            "SELECT source_updated_at FROM shared.land_parcel WHERE id = @id", ("id", Seed.ParcelSnapshotStale)));
    }

    [Fact]
    public async Task Replaced_certificate_follows_ilis_and_links_to_its_replacement()
    {
        // docs/05 mục 5.2 "Giấy chứng nhận bị thay" (T4.C1, G-21): giấy cũ chuyển replaced theo iLIS, replaced_by_id
        // trỏ giấy mới cùng thửa; giấy sàn có mà ảnh không nhắc giữ nguyên (ràng buộc 3); không vào sync_error_queue.
        var payload = Payload(Seed.IlisSnapshotReplaced, null, "Số 25 đường Giả Lập", Seed.NewOwnerHash);
        payload["parcel"]!["parcel_no"] = "25";
        payload["source_updated_at"] = "2026-12-06T02:00:00Z";
        payload["restrictions"] = new JsonArray();
        payload["land_users"] = new JsonArray();
        payload["certificates"] = new JsonArray(
            new JsonObject
            {
                ["ilis_certificate_id"] = "GL-ILIS-CERT-25-CU",
                ["certificate_no"] = "GL-CERT-025-CU",
                ["issued_date"] = "2014-01-02",
                ["status"] = "replaced",
                ["replaced_by_certificate_no"] = "GL-CERT-025-MOI",
            },
            new JsonObject
            {
                ["ilis_certificate_id"] = "GL-ILIS-CERT-25-MOI",
                ["certificate_no"] = "GL-CERT-025-MOI",
                ["issued_date"] = "2026-12-01",
                ["status"] = "issued",
            });
        var evt = Parse(Guid.CreateVersion7(), payload);
        Assert.Equal("GL-CERT-025-MOI", evt.Certificates[0].ReplacedByCertificateNo);
        Assert.Null(evt.Certificates[1].ReplacedByCertificateNo);

        Assert.Equal(IlisSnapshotHandling.Applied, await HandleAsync(evt));

        Assert.Equal("replaced|GL-CERT-025-MOI", await fx.ScalarAsync<string>("""
            SELECT o.status::text || '|' || n.certificate_no
              FROM land_parcel.certificate o JOIN land_parcel.certificate n ON n.id = o.replaced_by_id
             WHERE o.parcel_id = @p AND o.certificate_no = 'GL-CERT-025-CU' AND n.parcel_id = o.parcel_id AND n.status = 'issued'
            """, ("p", Seed.ParcelSnapshotReplaced)));
        Assert.Equal("issued|", await fx.ScalarAsync<string>(
            "SELECT status::text || '|' || coalesce(replaced_by_id::text, '') FROM land_parcel.certificate WHERE parcel_id = @p AND certificate_no = 'GL-CERT-025-KHAC'",
            ("p", Seed.ParcelSnapshotReplaced)));
        Assert.Equal(1L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.certificate WHERE parcel_id = @p AND status = 'issued' AND certificate_no <> 'GL-CERT-025-KHAC'",
            ("p", Seed.ParcelSnapshotReplaced)));
        Assert.Equal(0L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.sync_error_queue WHERE parcel_id = @p", ("p", Seed.ParcelSnapshotReplaced)));

        // Ảnh sau không còn số giấy mới: giữ liên kết đã ghi, không đoán, không xoá.
        payload["source_updated_at"] = "2026-12-07T02:00:00Z";
        payload["certificates"]!.AsArray().RemoveAt(1);
        payload["certificates"]![0]!["replaced_by_certificate_no"] = null;
        await HandleAsync(Parse(Guid.CreateVersion7(), payload));
        Assert.Equal(1L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.certificate WHERE parcel_id = @p AND certificate_no = 'GL-CERT-025-CU' AND replaced_by_id IS NOT NULL",
            ("p", Seed.ParcelSnapshotReplaced)));
    }

    [Fact]
    public async Task Repeated_sync_of_same_parcel_writes_distinct_ledger_record_ids()
    {
        // G-05 (task T4.37): docs/09 mục 9.6 — mỗi quyết định một record_id; đồng bộ lại cùng thửa là quyết định khác,
        // không dùng lại khoá (record_type, record_id) của bản ghi trước.
        var first = Payload(Seed.IlisSnapshotResync, Seed.ParcelSnapshotResync, "Số 26A đường Giả Lập", Seed.NewOwnerHash);
        first["parcel"]!["parcel_no"] = "26";
        first["restrictions"] = new JsonArray();
        first["certificates"] = new JsonArray();
        first["land_users"] = new JsonArray();
        first["source_updated_at"] = "2026-12-06T02:00:00Z";
        Assert.Equal(IlisSnapshotHandling.Applied, await HandleAsync(Parse(Guid.CreateVersion7(), first)));

        var second = first.DeepClone().AsObject();
        second["source_updated_at"] = "2026-12-07T02:00:00Z";
        second["fetched_at"] = "2026-12-07T03:00:00Z";
        second["parcel"]!["area_m2"] = "130.50";
        Assert.Equal(IlisSnapshotHandling.Applied, await HandleAsync(Parse(Guid.CreateVersion7(), second)));

        var ids = await fx.ScalarAsync<string[]>(
            """
            SELECT array_agg(payload->'ledger_record'->>'record_id' ORDER BY occurred_at)
              FROM land_parcel.outbox_event
             WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = 'parcel.ilis_snapshot_apply'
               AND payload->>'target_id' = @p AND payload->'ledger_record'->>'record_type' = 'legal_data_change'
            """,
            ("p", Seed.ParcelSnapshotResync.ToString("D")));
        Assert.NotNull(ids);
        Assert.Equal(2, ids.Length);
        Assert.Equal(2, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(Seed.ParcelSnapshotResync.ToString("D"), ids);
    }

    [Fact]
    public async Task Snapshot_with_plus_seven_offsets_is_stored_as_utc()
    {
        // T3.16: iLIS gửi mốc thời gian độ lệch +07:00; Npgsql chỉ ghi timestamptz độ lệch 0. Trước đây sự kiện
        // lỗi rồi thử lại vô hạn, chặn partition; nay chuẩn hoá về UTC trước khi ghi.
        var payload = Payload(Seed.IlisSnapshotUtc7, null, "Số 24A đường Giả Lập", Seed.NewOwnerHash);
        payload["parcel"]!["parcel_no"] = "24";
        payload["restrictions"] = new JsonArray();
        payload["certificates"] = new JsonArray();
        payload["land_users"] = new JsonArray();
        payload["source_updated_at"] = "2026-12-06T09:00:00+07:00";
        payload["fetched_at"] = "2026-12-06T10:00:00+07:00";

        var parsed = Parse(Guid.CreateVersion7(), payload);
        Assert.Equal(TimeSpan.Zero, parsed.FetchedAt.Offset);
        Assert.Equal(TimeSpan.Zero, parsed.SourceUpdatedAt!.Value.Offset);

        // Lệnh tự chuẩn hoá cả khi bên gọi không qua bộ đọc Kafka.
        var plusSeven = TimeSpan.FromHours(7);
        var raw = parsed with
        {
            SourceUpdatedAt = parsed.SourceUpdatedAt.Value.ToOffset(plusSeven),
            FetchedAt = parsed.FetchedAt.ToOffset(plusSeven),
        };
        Assert.Equal(IlisSnapshotHandling.Applied, await HandleAsync(raw));

        Assert.Equal(new DateTime(2026, 12, 6, 2, 0, 0, DateTimeKind.Utc), await fx.ScalarAsync<DateTime>(
            "SELECT source_updated_at FROM shared.land_parcel WHERE id = @id", ("id", Seed.ParcelSnapshotUtc7)));
        Assert.Equal(new DateTime(2026, 12, 6, 3, 0, 0, DateTimeKind.Utc), await fx.ScalarAsync<DateTime>(
            "SELECT synced_at FROM shared.land_parcel WHERE id = @id", ("id", Seed.ParcelSnapshotUtc7)));
        Assert.Equal("Số 24A đường Giả Lập", await fx.ScalarAsync<string>(
            "SELECT address_text FROM shared.land_parcel WHERE id = @id", ("id", Seed.ParcelSnapshotUtc7)));
    }
}
