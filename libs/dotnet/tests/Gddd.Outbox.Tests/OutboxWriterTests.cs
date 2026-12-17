using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Gddd.Testing;
using Microsoft.EntityFrameworkCore;

namespace Gddd.Outbox.Tests;

public sealed class OutboxWriterTests
{
    // Chuỗi kết nối không mở: các kiểm thử này chỉ thêm vào bộ theo dõi thay đổi, không chạm CSDL.
    private static OutboxTestContext NewContext() => OutboxTestContext.Create("Host=khong-ket-noi;Database=x");

    private static readonly DateTimeOffset At = new(2026, 12, 8, 14, 32, 8, TimeSpan.FromHours(7));

    [Fact]
    public void Enqueue_takes_version_and_aggregate_type_from_catalog()
    {
        using var db = NewContext();
        var caseId = Guid.CreateVersion7();

        var message = OutboxWriter.Enqueue(db, "case.state_changed", OutboxWriter.FormatAggregateId(caseId),
            EventActor.Officer(Samples.OfficerId, "Cán bộ thử"), "req-1", At, Samples.CaseStateChangedPayload(caseId));

        Assert.Equal(1, message.EventVersion);
        Assert.Equal("transaction_case", message.AggregateType);
        Assert.Equal(caseId.ToString("D"), message.AggregateId);
        Assert.Equal(TimeSpan.Zero, message.OccurredAt.Offset);
        Assert.Equal(At, message.OccurredAt);
        Assert.Equal(EntityState.Added, db.Entry(message).State);
        Assert.Equal(7, message.Id.Version);
    }

    [Fact]
    public void Enqueue_rejects_payload_without_partition_key()
    {
        using var db = NewContext();

        var ex = Assert.Throws<ArgumentException>(() => OutboxWriter.Enqueue(db, "case.state_changed", "x",
            EventActor.System("kiem-thu"), null, At, new JsonObject { ["case_code"] = "CT-TA-001-001" }));
        Assert.Contains("case_id", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Enqueue_rejects_unknown_event()
    {
        using var db = NewContext();

        Assert.Throws<ArgumentException>(() => OutboxWriter.Enqueue(db, "case.invented", "x",
            EventActor.System("kiem-thu"), null, At, new JsonObject()));
    }

    [Fact]
    public void Actor_rules_follow_outbox_check_constraints()
    {
        Assert.Throws<ArgumentException>(() => EventActor.Officer(Guid.Empty, "x"));
        Assert.Throws<ArgumentException>(() => EventActor.System(" "));
        Assert.Null(EventActor.System("dong-bo-ilis").Id);
        Assert.Equal("citizen", EventActor.Citizen(Guid.CreateVersion7(), "Nguyễn V*** A").KindText);
    }

    [Fact]
    public void Envelope_validates_against_envelope_v1_schema()
    {
        using var db = NewContext();
        var caseId = Guid.CreateVersion7();
        var message = OutboxWriter.Enqueue(db, "case.state_changed", OutboxWriter.FormatAggregateId(caseId),
            EventActor.Officer(Samples.OfficerId, "Cán bộ thử"), "req-1", At, Samples.CaseStateChangedPayload(caseId));

        var json = EventEnvelope.Serialize(message);
        var result = EventSchemas.Evaluate("common/envelope.v1.schema.json", json);

        Assert.True(result.IsValid, EventSchemas.Describe(result));
    }

    [Fact]
    public void Envelope_from_system_actor_has_null_id_and_null_request_id()
    {
        using var db = NewContext();
        var caseId = Guid.CreateVersion7();
        var message = OutboxWriter.Enqueue(db, "case.sla_breached", OutboxWriter.FormatAggregateId(caseId),
            EventActor.System("nhac-sla"), null, At, Samples.CaseStateChangedPayload(caseId));

        var json = EventEnvelope.Serialize(message);
        using var doc = JsonDocument.Parse(json);

        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("actor").GetProperty("id").ValueKind);
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("request_id").ValueKind);
        Assert.True(EventSchemas.Evaluate("common/envelope.v1.schema.json", json).IsValid);
    }

    [Fact]
    public void Envelope_with_extra_field_fails_schema_so_the_test_is_meaningful()
    {
        var bad = """{"event_id":"0193b7c2-0000-7000-8000-000000000001","event_name":"case.created","event_version":1,"occurred_at":"2026-12-08T07:32:08Z","aggregate_type":"transaction_case","aggregate_id":"x","actor":{"kind":"system","id":null,"label":"x"},"request_id":null,"payload":{},"extra":1}"""u8;

        Assert.False(EventSchemas.Evaluate("common/envelope.v1.schema.json", bad).IsValid);
    }

    [Fact]
    public void Outbound_uses_catalog_topic_and_partition_key()
    {
        using var db = NewContext();
        var caseId = Guid.CreateVersion7();
        OutboxMessage message;
        using (new System.Diagnostics.Activity("yeu-cau").SetParentId("00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01").Start())
        {
            message = OutboxWriter.Enqueue(db, "case.state_changed", "khac-voi-case-id",
                EventActor.Officer(Samples.OfficerId, "Cán bộ thử"), "req-7", At, Samples.CaseStateChangedPayload(caseId));
        }

        var outbound = EventEnvelope.ToOutbound(message);

        Assert.Equal("gddd.domain.case", outbound.Topic);
        Assert.Equal(caseId.ToString("D"), outbound.Key);
        Assert.Equal(message.Id.ToString("D"), outbound.Headers[EventEnvelope.EventIdHeader]);
        Assert.Equal("req-7", outbound.Headers[EventEnvelope.RequestIdHeader]);
        Assert.Equal(message.TraceParent, outbound.Headers[EventEnvelope.TraceParentHeader]);
        Assert.StartsWith("00-0af7651916cd43dd8448eb211c80319c-", message.TraceParent, StringComparison.Ordinal);
    }

    [Fact]
    public void No_activity_or_non_w3c_activity_stores_no_traceparent()
    {
        using var db = NewContext();
        var caseId = Guid.CreateVersion7();
        var plain = OutboxWriter.Enqueue(db, "case.state_changed", "a",
            EventActor.Officer(Samples.OfficerId, "Cán bộ thử"), "req-8", At, Samples.CaseStateChangedPayload(caseId));
        OutboxMessage hierarchical;
        var activity = new System.Diagnostics.Activity("cu");
        activity.SetIdFormat(System.Diagnostics.ActivityIdFormat.Hierarchical);
        using (activity.Start())
        {
            hierarchical = OutboxWriter.Enqueue(db, "case.state_changed", "b",
                EventActor.Officer(Samples.OfficerId, "Cán bộ thử"), "req-9", At, Samples.CaseStateChangedPayload(caseId));
        }

        Assert.Null(plain.TraceParent);
        Assert.Null(hierarchical.TraceParent);
        Assert.False(EventEnvelope.ToOutbound(plain).Headers.ContainsKey(EventEnvelope.TraceParentHeader));
    }
}

public sealed class AuditRecorderTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 8, 14, 32, 8, TimeSpan.FromHours(7));

    private static OutboxMessage RecordAndGet(OutboxTestContext db, AuditEntry entry, IReadOnlySet<LedgerRecordType>? extra = null)
    {
        AuditRecorder.Record(db, entry, EventActor.Officer(Samples.OfficerId, "Cán bộ thử"), "req-a", At, extra);
        return db.ChangeTracker.Entries<OutboxMessage>().Single().Entity;
    }

    [Fact]
    public void Approval_produces_audit_entry_recorded_valid_against_its_schema()
    {
        using var db = OutboxTestContext.Create("Host=khong-ket-noi;Database=x");
        var message = RecordAndGet(db, Samples.ApprovalEntry(Guid.CreateVersion7(), Guid.CreateVersion7()));

        var json = EventEnvelope.Serialize(message);
        var result = EventSchemas.Evaluate("schemas/audit.entry_recorded.v1.schema.json", json);

        Assert.Equal("audit.entry_recorded", message.EventName);
        Assert.Equal("audit_log", message.AggregateType);
        Assert.True(result.IsValid, EventSchemas.Describe(result));
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("immediate", doc.RootElement.GetProperty("payload").GetProperty("anchor_mode").GetString());
        Assert.Equal(message.AggregateId, EventEnvelope.PartitionKey(message));
    }

    [Fact]
    public void Schema_itself_rejects_case_decision_with_null_ledger_so_validation_is_meaningful()
    {
        using var db = OutboxTestContext.Create("Host=khong-ket-noi;Database=x");
        var message = RecordAndGet(db, Samples.ApprovalEntry(Guid.CreateVersion7(), Guid.CreateVersion7()));
        var node = JsonNode.Parse(EventEnvelope.Serialize(message))!;
        node["payload"]!["ledger_record"] = null;

        var result = EventSchemas.Evaluate("schemas/audit.entry_recorded.v1.schema.json", System.Text.Encoding.UTF8.GetBytes(node.ToJsonString()));

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Case_decision_without_ledger_record_is_rejected()
    {
        using var db = OutboxTestContext.Create("Host=khong-ket-noi;Database=x");
        var entry = Samples.ApprovalEntry(Guid.CreateVersion7(), Guid.CreateVersion7()) with { LedgerRecord = null };

        Assert.Throws<ArgumentException>(() => AuditRecorder.Record(db, entry, EventActor.System("x"), null, At));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public void Approval_and_rejection_must_be_case_decision()
    {
        using var db = OutboxTestContext.Create("Host=khong-ket-noi;Database=x");
        var entry = Samples.ApprovalEntry(Guid.CreateVersion7(), Guid.CreateVersion7()) with { Category = AuditCategory.DataEdit };

        Assert.Throws<ArgumentException>(() => AuditRecorder.Record(db, entry, EventActor.System("x"), null, At));
    }

    [Theory]
    [InlineData(LedgerRecordType.CaseApproval, AnchorMode.Immediate)]
    [InlineData(LedgerRecordType.CaseRejection, AnchorMode.Immediate)]
    [InlineData(LedgerRecordType.LegalDataChange, AnchorMode.Immediate)]
    [InlineData(LedgerRecordType.CaseStepChange, AnchorMode.Batch)]
    [InlineData(LedgerRecordType.RestrictionAdd, AnchorMode.Immediate)]
    [InlineData(LedgerRecordType.RestrictionRemove, AnchorMode.Batch)]
    [InlineData(LedgerRecordType.PrivacyRequestDecision, AnchorMode.Immediate)]
    [InlineData(LedgerRecordType.RetentionLegalHold, AnchorMode.Batch)]
    [InlineData(LedgerRecordType.SettingChange, AnchorMode.Batch)]
    [InlineData(LedgerRecordType.ComplaintResponse, AnchorMode.Batch)]
    public void Mandatory_immediate_types_are_always_immediate(LedgerRecordType type, AnchorMode expected)
    {
        var record = new LedgerRecord(type, Guid.CreateVersion7(), "case_state_history", new string('b', 64));

        // Truyền tập bổ sung rỗng: không có cách nào bớt loại bắt buộc.
        Assert.Equal(expected, AuditRecorder.ResolveAnchorMode(record, new HashSet<LedgerRecordType>()));
    }

    [Fact]
    public void Ledger_record_type_text_matches_latest_db_enum()
    {
        // Bản CREATE TYPE cuối cùng trong db/blockchain/migrations thắng (blockchain V008 thêm setting_change, complaint_response).
        var latest = Directory.GetFiles(Path.Combine(RepoPaths.Db, "blockchain", "migrations"), "V*.sql")
            .Order(StringComparer.Ordinal)
            .Select(File.ReadAllText)
            .Select(sql => Regex.Match(
                sql, @"CREATE TYPE ledger_record_type AS ENUM \(([^;]*)\);", RegexOptions.Singleline))
            .Where(m => m.Success)
            .Last();
        var fromDb = Regex.Matches(latest.Groups[1].Value, "'([a-z_]+)'")
            .Select(m => m.Groups[1].Value)
            .ToArray();

        Assert.Equal(fromDb, Enum.GetValues<LedgerRecordType>().Select(AuditRecorder.ToText).ToArray());
    }

    [Fact]
    public void Additional_immediate_types_from_setting_can_only_add()
    {
        var record = new LedgerRecord(LedgerRecordType.CaseStepChange, Guid.CreateVersion7(), "case_state_history", new string('c', 64));

        Assert.Equal(AnchorMode.Immediate, AuditRecorder.ResolveAnchorMode(record, new HashSet<LedgerRecordType> { LedgerRecordType.CaseStepChange }));
    }

    [Fact]
    public void Non_decision_entry_without_ledger_is_batch_and_valid()
    {
        using var db = OutboxTestContext.Create("Host=khong-ket-noi;Database=x");
        var entry = new AuditEntry
        {
            Category = AuditCategory.DataAccess,
            ActionCode = "citizen.read_personal_data",
            ActionLabel = "Xem dữ liệu cá nhân",
            IsSensitive = true,
        };

        var message = RecordAndGet(db, entry);
        var json = EventEnvelope.Serialize(message);
        var result = EventSchemas.Evaluate("schemas/audit.entry_recorded.v1.schema.json", json);

        Assert.True(result.IsValid, EventSchemas.Describe(result));
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("batch", doc.RootElement.GetProperty("payload").GetProperty("anchor_mode").GetString());
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("payload").GetProperty("ledger_record").ValueKind);
    }

    [Fact]
    public void Source_service_is_written_when_set_and_validates_against_schema()
    {
        using var db = OutboxTestContext.Create("Host=khong-ket-noi;Database=x");
        var entry = new AuditEntry
        {
            Category = AuditCategory.DataAccess,
            ActionCode = "citizen.read_personal_data",
            ActionLabel = "Xem dữ liệu cá nhân",
            SourceService = "identity-service",
        };

        var json = EventEnvelope.Serialize(RecordAndGet(db, entry));
        var result = EventSchemas.Evaluate("schemas/audit.entry_recorded.v1.schema.json", json);

        Assert.True(result.IsValid, EventSchemas.Describe(result));
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("identity-service", doc.RootElement.GetProperty("payload").GetProperty("source_service").GetString());
    }

    [Fact]
    public void Source_service_is_omitted_when_not_set()
    {
        using var db = OutboxTestContext.Create("Host=khong-ket-noi;Database=x");
        var entry = new AuditEntry
        {
            Category = AuditCategory.DataAccess,
            ActionCode = "citizen.read_personal_data",
            ActionLabel = "Xem dữ liệu cá nhân",
        };

        var json = EventEnvelope.Serialize(RecordAndGet(db, entry));
        using var doc = JsonDocument.Parse(json);
        Assert.False(doc.RootElement.GetProperty("payload").TryGetProperty("source_service", out _));
    }

    [Fact]
    public void Unknown_source_service_is_rejected()
    {
        using var db = OutboxTestContext.Create("Host=khong-ket-noi;Database=x");
        var entry = new AuditEntry
        {
            Category = AuditCategory.DataAccess,
            ActionCode = "citizen.read_personal_data",
            ActionLabel = "Xem dữ liệu cá nhân",
            SourceService = "audit-service",
        };

        Assert.Throws<ArgumentException>(() => AuditRecorder.Record(db, entry, EventActor.System("x"), null, At));
    }

    [Fact]
    public void Ledger_record_validates_hash_and_table()
    {
        Assert.Throws<ArgumentException>(() => new LedgerRecord(LedgerRecordType.CaseApproval, Guid.CreateVersion7(), "case_state_history", "ABC"));
        Assert.Throws<ArgumentException>(() => new LedgerRecord(LedgerRecordType.CaseApproval, Guid.CreateVersion7(), "Bad-Table", new string('a', 64)));
        Assert.Throws<ArgumentException>(() => new LedgerRecord(LedgerRecordType.CaseApproval, Guid.Empty, "case_state_history", new string('a', 64)));
    }

    [Fact]
    public void Explicit_audit_id_becomes_aggregate_id_and_sync_error_resolution_record_id()
    {
        using var db = OutboxTestContext.Create("Host=khong-ket-noi;Database=x");
        var auditId = Guid.CreateVersion7();
        var entry = new AuditEntry
        {
            Category = AuditCategory.CaseDecision,
            ActionCode = "treasury.reconcile_resolve",
            ActionLabel = "Xử lý dòng đối soát Kho bạc lệch",
            TargetType = "treasury_reconciliation",
            TargetId = Guid.CreateVersion7(),
            LedgerRecord = new LedgerRecord(LedgerRecordType.SyncErrorResolution, auditId, "treasury_reconciliation", new string('d', 64)),
        };

        var returned = AuditRecorder.Record(db, entry, EventActor.Officer(Samples.OfficerId, "Cán bộ thử"), "req-a", At, auditId: auditId);
        var message = db.ChangeTracker.Entries<OutboxMessage>().Single().Entity;
        var json = EventEnvelope.Serialize(message);
        var result = EventSchemas.Evaluate("schemas/audit.entry_recorded.v1.schema.json", json);

        Assert.Equal(auditId, returned);
        Assert.Equal(auditId.ToString("D"), message.AggregateId);
        Assert.True(result.IsValid, EventSchemas.Describe(result));
        using var doc = JsonDocument.Parse(json);
        var ledger = doc.RootElement.GetProperty("payload").GetProperty("ledger_record");
        Assert.Equal("sync_error_resolution", ledger.GetProperty("record_type").GetString());
        Assert.Equal(auditId.ToString("D"), ledger.GetProperty("record_id").GetString());
    }

    [Fact]
    public void Sync_error_resolution_record_id_must_equal_audit_id()
    {
        using var db = OutboxTestContext.Create("Host=khong-ket-noi;Database=x");
        var entry = new AuditEntry
        {
            Category = AuditCategory.CaseDecision,
            ActionCode = "treasury.reconcile_resolve",
            ActionLabel = "Xử lý dòng đối soát Kho bạc lệch",
            LedgerRecord = new LedgerRecord(LedgerRecordType.SyncErrorResolution, Guid.CreateVersion7(), "treasury_reconciliation", new string('e', 64)),
        };

        Assert.Throws<ArgumentException>(() => AuditRecorder.Record(db, entry, EventActor.System("kiem-thu"), null, At));
        Assert.Throws<ArgumentException>(() => AuditRecorder.Record(db, entry, EventActor.System("kiem-thu"), null, At, auditId: Guid.CreateVersion7()));
        Assert.Throws<ArgumentException>(() => AuditRecorder.Record(db, entry, EventActor.System("kiem-thu"), null, At, auditId: Guid.Empty));
        Assert.Empty(db.ChangeTracker.Entries());
    }
}
