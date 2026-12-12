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

/// <summary>Schema sự kiện trong contracts/events (nguồn chuẩn), kiểm vỏ và payload.</summary>
internal static class EventSchemas
{
    private static readonly Lazy<Dictionary<string, JsonSchema>> Loaded = new(Load);

    private static Dictionary<string, JsonSchema> Load()
    {
        var root = Path.Combine(RepoPaths.Contracts, "events");
        var result = new Dictionary<string, JsonSchema>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(root, "*.schema.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            result[Path.GetRelativePath(root, file).Replace('\\', '/')] = JsonSchema.FromFile(file);
        }

        return result;
    }

    /// <summary>Kiểm một sự kiện theo schemas/&lt;event_name&gt;.v1.schema.json; sai thì ném lỗi kèm chi tiết.</summary>
    public static void AssertValid(byte[] json)
    {
        var node = JsonNode.Parse(json)!;
        var name = node["event_name"]!.GetValue<string>();
        var options = new EvaluationOptions { RequireFormatValidation = true, OutputFormat = OutputFormat.List };
        foreach (var schema in Loaded.Value.Values)
        {
            options.SchemaRegistry.Register(schema);
        }

        var result = Loaded.Value[$"schemas/{name}.v1.schema.json"].Evaluate(node, options);
        Assert.True(result.IsValid, name + ": " + string.Join("; ", (result.Details ?? []).Where(d => d.Errors is { Count: > 0 })
            .SelectMany(d => d.Errors!.Select(e => d.InstanceLocation + ": " + e.Value))));
    }
}
