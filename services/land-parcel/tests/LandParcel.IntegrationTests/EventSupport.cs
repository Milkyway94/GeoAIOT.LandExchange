using System.Text.Json.Nodes;
using Confluent.Kafka;
using Gddd.Testing;
using Json.Schema;

namespace LandParcel.IntegrationTests;

/// <summary>Đọc topic Kafka từ đầu bằng nhóm tiêu thụ riêng của kiểm thử, dừng khi gặp thông điệp khớp.</summary>
internal static class KafkaEvents
{
    public static async Task<byte[]> FindAsync(string bootstrap, string topic, Func<JsonNode, bool> match, TimeSpan timeout)
    {
        using var consumer = new ConsumerBuilder<string, byte[]>(new ConsumerConfig
        {
            BootstrapServers = bootstrap,
            GroupId = "kiem-thu-" + Guid.NewGuid().ToString("N"),
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
        }).Build();
        consumer.Subscribe(topic);
        var deadline = DateTime.UtcNow + timeout;
        await Task.Yield();
        try
        {
            while (DateTime.UtcNow < deadline)
            {
                var message = consumer.Consume(TimeSpan.FromSeconds(1));
                if (message?.Message?.Value is { } value && JsonNode.Parse(value) is { } node && match(node))
                {
                    return value;
                }
            }
        }
        finally
        {
            consumer.Close();
        }

        Assert.Fail($"Không thấy sự kiện mong đợi trên {topic}.");
        return [];
    }
}

/// <summary>
/// Schema sự kiện trong contracts/events (nguồn chuẩn), kiểm vỏ và payload.
/// An toàn luồng: mỗi lần kiểm nạp bộ <see cref="JsonSchema"/> và registry riêng, không dùng chung đối tượng schema
/// giữa các test chạy song song. JsonSchema.Net 7 dựng và lưu trạng thái đánh giá (ràng buộc, URI gốc) ngay trên
/// đối tượng schema ở lần đánh giá đầu và khi đăng ký vào registry; hai luồng làm việc đó cùng lúc trên cùng đối tượng
/// thì $ref sang vỏ chung có lúc không ghi nhận thuộc tính đã đánh giá, unevaluatedProperties: false báo sai
/// "All values fail against the false schema" (ghi nhận G12, báo cáo V2 lần 2).
/// </summary>
internal static class EventSchemas
{
    private static readonly string Root = Path.Combine(RepoPaths.Contracts, "events");

    // Chỉ giữ danh sách đường dẫn tệp (bất biến); đối tượng schema dựng mới cho từng lần kiểm.
    private static readonly Lazy<IReadOnlyList<string>> Files = new(() =>
        Directory.EnumerateFiles(Root, "*.schema.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray());

    private static Dictionary<string, JsonSchema> LoadFresh()
    {
        var result = new Dictionary<string, JsonSchema>(StringComparer.Ordinal);
        foreach (var file in Files.Value)
        {
            result[Path.GetRelativePath(Root, file).Replace('\\', '/')] = JsonSchema.FromFile(file);
        }

        return result;
    }

    /// <summary>Kiểm một sự kiện theo schemas/&lt;event_name&gt;.v1.schema.json; sai thì ném lỗi kèm chi tiết.</summary>
    public static void AssertValid(byte[] json)
    {
        var node = JsonNode.Parse(json)!;
        var name = node["event_name"]!.GetValue<string>();
        var key = $"schemas/{name}.v1.schema.json";
        var schemas = LoadFresh();
        Assert.True(schemas.ContainsKey(key), "Không có schema cho " + key);
        var options = new EvaluationOptions { RequireFormatValidation = true, OutputFormat = OutputFormat.List };
        foreach (var schema in schemas.Values)
        {
            options.SchemaRegistry.Register(schema);
        }

        var result = schemas[key].Evaluate(node, options);
        Assert.True(result.IsValid, name + ": " + string.Join("; ", (result.Details ?? []).Where(d => d.Errors is { Count: > 0 })
            .SelectMany(d => d.Errors!.Select(e => d.InstanceLocation + ": " + e.Value))));
    }
}
