using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Testing;
using Json.Schema;
using Microsoft.EntityFrameworkCore;

namespace Gddd.Outbox.Tests;

/// <summary>DbContext tối giản của một service giả định dùng schema transaction.</summary>
public sealed class OutboxTestContext(DbContextOptions<OutboxTestContext> options) : DbContext(options)
{
    public const string Schema = "transaction";

    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ConfigureOutbox(Schema);

    public static OutboxTestContext Create(string connectionString) =>
        new(new DbContextOptionsBuilder<OutboxTestContext>().UseNpgsql(connectionString).Options);
}

/// <summary>Nạp schema sự kiện trong contracts/events để kiểm vỏ và payload.</summary>
internal static class EventSchemas
{
    private static readonly Lazy<(Dictionary<string, JsonSchema> Schemas, int Count)> Loaded = new(Load);

    // Mỗi schema có URI gốc là URI tệp; $ref tương đối giải theo URI đó trong registry riêng của kiểm thử.
    private static (Dictionary<string, JsonSchema>, int) Load()
    {
        var root = Path.Combine(RepoPaths.Contracts, "events");
        var result = new Dictionary<string, JsonSchema>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(root, "*.schema.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var schema = JsonSchema.FromFile(file);
            result[Path.GetRelativePath(root, file).Replace('\\', '/')] = schema;
        }

        return (result, result.Count);
    }

    public static JsonSchema Get(string relativePath) => Loaded.Value.Schemas[relativePath];

    public static EvaluationResults Evaluate(string relativePath, ReadOnlySpan<byte> json)
    {
        var node = JsonNode.Parse(json.ToArray());
        var options = new EvaluationOptions { RequireFormatValidation = true, OutputFormat = OutputFormat.List };
        foreach (var schema in Loaded.Value.Schemas.Values)
        {
            options.SchemaRegistry.Register(schema);
        }

        return Get(relativePath).Evaluate(node, options);
    }

    public static string Describe(EvaluationResults results) =>
        string.Join("; ", (results.Details ?? []).Where(d => d.Errors is { Count: > 0 })
            .SelectMany(d => d.Errors!.Select(e => d.InstanceLocation + ": " + e.Value)));
}

internal static class Samples
{
    public static readonly Guid OfficerId = Guid.Parse("0193b7c2-0000-7000-8000-0000000000a1");

    public static JsonObject CaseStateChangedPayload(Guid caseId) => new()
    {
        ["case_id"] = caseId.ToString("D"),
        ["case_code"] = "CT-TA-001-001",
    };

    public static AuditEntry ApprovalEntry(Guid caseId, Guid historyId) => new()
    {
        Category = AuditCategory.CaseDecision,
        ActionCode = "case.approve",
        ActionLabel = "Duyệt hồ sơ",
        ActorRoleCode = "verification_officer",
        TargetType = "transaction_case",
        TargetId = caseId,
        TargetLabel = "CT-TA-001-001",
        AdminUnitCode = "TEST-A",
        ClientIp = System.Net.IPAddress.Parse("10.0.0.5"),
        UserAgent = "kiem-thu",
        SessionId = "sid-kiem-thu",
        Details = new JsonObject { ["note"] = "dữ liệu giả lập" },
        LedgerRecord = new LedgerRecord(LedgerRecordType.CaseApproval, historyId, "case_state_history", new string('a', 64)),
    };
}
