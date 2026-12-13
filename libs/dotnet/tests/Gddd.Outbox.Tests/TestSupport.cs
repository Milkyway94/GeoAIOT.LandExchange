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

/// <summary>
/// Nạp schema sự kiện trong contracts/events để kiểm vỏ và payload.
/// An toàn luồng (cùng cách T2.7f ở services/land-parcel/tests/LandParcel.IntegrationTests/EventSupport.cs, ghi nhận
/// G12 của báo cáo V2 lần 2): mỗi lần kiểm dựng mới bộ <see cref="JsonSchema"/> bằng JsonSchema.FromFile và một registry
/// mới, không dùng chung đối tượng schema giữa các test chạy song song. JsonSchema.Net lưu trạng thái đánh giá ngay trên
/// đối tượng schema ở lần đánh giá đầu và khi đăng ký vào registry; hai luồng cùng làm trên một đối tượng thì có lúc
/// báo sai "All values fail against the false schema".
/// </summary>
internal static class EventSchemas
{
    private static readonly string Root = Path.Combine(RepoPaths.Contracts, "events");

    // Chỉ giữ danh sách đường dẫn tệp (bất biến); đối tượng schema dựng mới cho từng lần kiểm.
    private static readonly Lazy<IReadOnlyList<string>> Files = new(() =>
        Directory.EnumerateFiles(Root, "*.schema.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray());

    // Mỗi schema có URI gốc là URI tệp; $ref tương đối giải theo URI đó trong registry riêng của lần kiểm.
    private static Dictionary<string, JsonSchema> LoadFresh()
    {
        var result = new Dictionary<string, JsonSchema>(StringComparer.Ordinal);
        foreach (var file in Files.Value)
        {
            result[Path.GetRelativePath(Root, file).Replace('\\', '/')] = JsonSchema.FromFile(file);
        }

        return result;
    }

    public static EvaluationResults Evaluate(string relativePath, ReadOnlySpan<byte> json)
    {
        var node = JsonNode.Parse(json.ToArray());
        var schemas = LoadFresh();
        Assert.True(schemas.ContainsKey(relativePath), "Không có schema " + relativePath);
        var options = new EvaluationOptions { RequireFormatValidation = true, OutputFormat = OutputFormat.List };
        foreach (var schema in schemas.Values)
        {
            options.SchemaRegistry.Register(schema);
        }

        return schemas[relativePath].Evaluate(node, options);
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
