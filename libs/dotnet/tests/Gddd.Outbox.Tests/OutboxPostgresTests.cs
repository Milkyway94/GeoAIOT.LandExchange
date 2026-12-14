using System.Collections.Concurrent;
using System.Reflection;
using Gddd.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Gddd.Outbox.Tests;

[CollectionDefinition(Name)]
public sealed class PostgresFixtureGroup : ICollectionFixture<OutboxDatabase>
{
    public const string Name = "postgres";
}

/// <summary>
/// Cơ sở dữ liệu đã nạp db/ cộng chuỗi kết nối bằng svc_transaction: service ghi và phát outbox của
/// schema transaction bằng tài khoản của chính nó (S I U trên outbox_event, không DELETE). Dọn bảng và
/// đếm dòng dùng siêu người dùng.
/// </summary>
public sealed class OutboxDatabase : IAsyncLifetime
{
    private readonly PostgresDatabase _postgres = new();

    /// <summary>Siêu người dùng, chỉ để dọn và kiểm.</summary>
    public string ConnectionString => _postgres.ConnectionString;

    /// <summary>Tài khoản ứng dụng của transaction-service.</summary>
    public string SvcTransaction { get; private set; } = string.Empty;

    public string LoadOutput => _postgres.LoadOutput;

    public async ValueTask InitializeAsync()
    {
        await _postgres.InitializeAsync();
        SvcTransaction = await _postgres.ConnectionStringForRoleAsync("svc_transaction");
    }

    public async ValueTask DisposeAsync() => await _postgres.DisposeAsync();
}

/// <summary>Bộ phát giả: ghi lại thông điệp, có thể lỗi theo khoá phân vùng.</summary>
internal sealed class RecordingPublisher : IEventPublisher
{
    public ConcurrentQueue<OutboundEvent> Sent { get; } = new();

    public HashSet<string> FailingKeys { get; } = new(StringComparer.Ordinal);

    public TimeSpan Delay { get; init; }

    public async Task PublishAsync(OutboundEvent message, CancellationToken cancellationToken)
    {
        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, cancellationToken);
        }

        if (FailingKeys.Contains(message.Key))
        {
            throw new InvalidOperationException("broker không phản hồi (giả lập)");
        }

        Sent.Enqueue(message);
    }
}

[Collection(PostgresFixtureGroup.Name)]
public sealed class OutboxPostgresTests(OutboxDatabase database)
{
    private static readonly DateTimeOffset At = new(2026, 12, 8, 14, 32, 8, 123, TimeSpan.FromHours(7));

    private async Task ClearOutboxAsync()
    {
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("DELETE FROM transaction.outbox_event", connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private async Task<long> CountAsync(string where)
    {
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("SELECT count(*) FROM transaction.outbox_event WHERE " + where, connection);
        return (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    private OutboxRelay<OutboxTestContext> NewRelay(IEventPublisher publisher, int batchSize = 100)
    {
        var services = new ServiceCollection();
        services.AddDbContext<OutboxTestContext>(o => o.UseNpgsql(database.SvcTransaction));
        var provider = services.BuildServiceProvider();
        return new OutboxRelay<OutboxTestContext>(
            provider.GetRequiredService<IServiceScopeFactory>(),
            publisher,
            Options.Create(new OutboxOptions { BatchSize = batchSize }),
            TimeProvider.System,
            NullLogger<OutboxRelay<OutboxTestContext>>.Instance);
    }

    private async Task<Guid> EnqueueCaseEventAsync(Guid caseId, string eventName = "case.state_changed")
    {
        await using var db = OutboxTestContext.Create(database.SvcTransaction);
        var message = OutboxWriter.Enqueue(db, eventName, OutboxWriter.FormatAggregateId(caseId),
            EventActor.Officer(Samples.OfficerId, "Cán bộ thử"), "req-db", At, Samples.CaseStateChangedPayload(caseId));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return message.Id;
    }

    [Fact]
    public void Migrations_loaded_without_error()
    {
        Assert.Contains("không lỗi", database.LoadOutput, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Outbox_row_commits_with_business_transaction_and_columns_match_db()
    {
        await ClearOutboxAsync();
        var ct = TestContext.Current.CancellationToken;
        var caseId = Guid.CreateVersion7();

        await using (var db = OutboxTestContext.Create(database.SvcTransaction))
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            OutboxWriter.Enqueue(db, "case.state_changed", OutboxWriter.FormatAggregateId(caseId),
                EventActor.Officer(Samples.OfficerId, "Cán bộ thử"), "req-commit", At, Samples.CaseStateChangedPayload(caseId));
            var auditId = AuditRecorder.Record(db, Samples.ApprovalEntry(caseId, Guid.CreateVersion7()),
                EventActor.Officer(Samples.OfficerId, "Cán bộ thử"), "req-commit", At);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            Assert.NotEqual(Guid.Empty, auditId);
        }

        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            "SELECT event_name, event_version, aggregate_type, aggregate_id, occurred_at, actor_kind, actor_id, request_id, " +
            "pg_typeof(occurred_at)::text, pg_typeof(aggregate_id)::text, published_at, created_at " +
            "FROM transaction.outbox_event ORDER BY event_name", connection);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var rows = new List<(string Name, short Version, string AggType, string AggId, DateTime OccurredAt, string Actor, string? RequestId, string OccType, string AggIdType, bool Published)>();
        while (await reader.ReadAsync(ct))
        {
            rows.Add((reader.GetString(0), reader.GetInt16(1), reader.GetString(2), reader.GetString(3), reader.GetDateTime(4),
                reader.GetString(5), reader.IsDBNull(7) ? null : reader.GetString(7), reader.GetString(8), reader.GetString(9), !reader.IsDBNull(10)));
        }

        Assert.Equal(2, rows.Count);
        Assert.Equal("audit.entry_recorded", rows[0].Name);
        Assert.Equal("audit_log", rows[0].AggType);
        Assert.Equal("case.state_changed", rows[1].Name);
        Assert.Equal(caseId.ToString("D"), rows[1].AggId);
        Assert.All(rows, r =>
        {
            Assert.Equal(1, r.Version);
            Assert.Equal("timestamp with time zone", r.OccType);
            Assert.Equal("text", r.AggIdType);
            Assert.Equal("officer", r.Actor);
            Assert.Equal("req-commit", r.RequestId);
            Assert.Equal(At.UtcDateTime, r.OccurredAt);
            Assert.False(r.Published);
        });
    }

    [Fact]
    public async Task Traceparent_is_stored_at_write_time_and_relay_sends_the_stored_value()
    {
        await ClearOutboxAsync();
        var ct = TestContext.Current.CancellationToken;
        const string Original = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";
        Guid withTrace;
        Guid withoutTrace;
        using (var request = new System.Diagnostics.Activity("yeu-cau-goc").SetParentId(Original).Start())
        {
            withTrace = await EnqueueCaseEventAsync(Guid.CreateVersion7());
            Assert.Equal(request.Id, await StoredTraceParentAsync(withTrace));
        }

        withoutTrace = await EnqueueCaseEventAsync(Guid.CreateVersion7());
        var stored = await StoredTraceParentAsync(withTrace);
        Assert.StartsWith("00-0af7651916cd43dd8448eb211c80319c-", stored, StringComparison.Ordinal);
        Assert.Null(await StoredTraceParentAsync(withoutTrace));

        // Lúc phát đang có một hoạt động khác: header vẫn là giá trị đã lưu, không phải hoạt động lúc phát.
        var publisher = new RecordingPublisher();
        using (new System.Diagnostics.Activity("tac-vu-phat").SetParentId("00-11111111111111111111111111111111-2222222222222222-01").Start())
        {
            Assert.Equal(2, await NewRelay(publisher).RelayOnceAsync(ct));
        }

        var sent = publisher.Sent.ToDictionary(s => s.EventId);
        Assert.Equal(stored, sent[withTrace].Headers[EventEnvelope.TraceParentHeader]);
        Assert.False(sent[withoutTrace].Headers.ContainsKey(EventEnvelope.TraceParentHeader));
    }

    private async Task<string?> StoredTraceParentAsync(Guid id)
    {
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("SELECT traceparent FROM transaction.outbox_event WHERE id = @id", connection);
        command.Parameters.AddWithValue("id", id);
        var value = await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
        return value is DBNull or null ? null : (string)value;
    }

    [Fact]
    public async Task Rolled_back_transaction_leaves_no_outbox_row_and_no_audit()
    {
        await ClearOutboxAsync();
        var ct = TestContext.Current.CancellationToken;
        var caseId = Guid.CreateVersion7();

        await using (var db = OutboxTestContext.Create(database.SvcTransaction))
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            AuditRecorder.Record(db, Samples.ApprovalEntry(caseId, Guid.CreateVersion7()),
                EventActor.Officer(Samples.OfficerId, "Cán bộ thử"), "req-rollback", At);
            await db.SaveChangesAsync(ct);
            await tx.RollbackAsync(ct);
        }

        Assert.Equal(0, await CountAsync("request_id = 'req-rollback'"));
    }

    [Fact]
    public async Task Relay_publishes_each_event_once_and_marks_published()
    {
        await ClearOutboxAsync();
        var ct = TestContext.Current.CancellationToken;
        var ids = new[] { await EnqueueCaseEventAsync(Guid.CreateVersion7()), await EnqueueCaseEventAsync(Guid.CreateVersion7()) };
        var publisher = new RecordingPublisher();
        var relay = NewRelay(publisher);

        var first = await relay.RelayOnceAsync(ct);
        var second = await relay.RelayOnceAsync(ct);

        Assert.Equal(2, first);
        Assert.Equal(0, second);
        Assert.Equal(ids.Order(), publisher.Sent.Select(s => s.EventId).Order());
        Assert.Equal(0, await CountAsync("published_at IS NULL"));
        Assert.Equal(2, await CountAsync("publish_attempts = 1 AND last_error IS NULL"));
    }

    [Fact]
    public async Task Failed_publish_is_kept_retried_and_blocks_later_events_of_same_key()
    {
        await ClearOutboxAsync();
        var ct = TestContext.Current.CancellationToken;
        var blockedCase = Guid.CreateVersion7();
        var otherCase = Guid.CreateVersion7();
        var firstOfBlocked = await EnqueueCaseEventAsync(blockedCase);
        var secondOfBlocked = await EnqueueCaseEventAsync(blockedCase, "case.assigned");
        var other = await EnqueueCaseEventAsync(otherCase);
        var publisher = new RecordingPublisher();
        publisher.FailingKeys.Add(blockedCase.ToString("D"));
        var relay = NewRelay(publisher);

        var published = await relay.RelayOnceAsync(ct);

        Assert.Equal(1, published);
        Assert.Equal([other], publisher.Sent.Select(s => s.EventId));
        Assert.Equal(1, await CountAsync($"id = '{firstOfBlocked}' AND published_at IS NULL AND publish_attempts = 1 AND last_error LIKE '%broker%'"));
        Assert.Equal(1, await CountAsync($"id = '{secondOfBlocked}' AND published_at IS NULL AND publish_attempts = 0"));

        publisher.FailingKeys.Clear();
        var retried = await relay.RelayOnceAsync(ct);

        Assert.Equal(2, retried);
        Assert.Equal([other, firstOfBlocked, secondOfBlocked], publisher.Sent.Select(s => s.EventId));
        Assert.Equal(0, await CountAsync("published_at IS NULL"));
    }

    [Fact]
    public async Task Two_relays_in_parallel_do_not_publish_twice()
    {
        await ClearOutboxAsync();
        var ct = TestContext.Current.CancellationToken;
        for (var i = 0; i < 20; i++)
        {
            await EnqueueCaseEventAsync(Guid.CreateVersion7());
        }

        var publisher = new RecordingPublisher { Delay = TimeSpan.FromMilliseconds(5) };
        var relayA = NewRelay(publisher, batchSize: 5);
        var relayB = NewRelay(publisher, batchSize: 5);

        // Mỗi bộ phát chạy tới khi bảng hết dòng chưa phát, không theo số lượt cố định: lượt không giành được
        // khoá tư vấn trả 0 ngay, nên khi máy tải nặng một bộ phát có thể đốt hết số lượt cố định trong lúc bộ
        // kia giữ khoá, cả hai dừng khi còn dòng chưa phát (hỏng ngắt quãng, T2.12). Hạn chờ chỉ chặn treo.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));

        async Task Drain(OutboxRelay<OutboxTestContext> relay)
        {
            while (await CountAsync("published_at IS NULL") > 0)
            {
                deadline.Token.ThrowIfCancellationRequested();
                if (await relay.RelayOnceAsync(deadline.Token) == 0)
                {
                    await Task.Yield();
                }
            }
        }

        await Task.WhenAll(Drain(relayA), Drain(relayB));

        Assert.Equal(20, publisher.Sent.Count);
        Assert.Equal(20, publisher.Sent.Select(s => s.EventId).Distinct().Count());
        Assert.Equal(0, await CountAsync("published_at IS NULL"));
    }

    [Fact]
    public void Audit_api_has_no_switch_to_skip_audit_or_anchoring()
    {
        // Ràng buộc 6: không có tham số hay thuộc tính nào bỏ qua ghi kiểm toán hoặc chọn cách ghi mốc.
        var recordParameters = typeof(AuditRecorder).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.Name == nameof(AuditRecorder.Record))
            .SelectMany(m => m.GetParameters())
            .ToArray();
        Assert.DoesNotContain(recordParameters, p => p.ParameterType == typeof(bool) || p.ParameterType == typeof(AnchorMode));

        var entryProperties = typeof(AuditEntry).GetProperties();
        Assert.DoesNotContain(entryProperties, p => p.PropertyType == typeof(AnchorMode));
        Assert.Equal([nameof(AuditEntry.IsSensitive)], entryProperties.Where(p => p.PropertyType == typeof(bool)).Select(p => p.Name));
        Assert.DoesNotContain(typeof(OutboxOptions).GetProperties(), p => p.PropertyType == typeof(bool));
    }
}
