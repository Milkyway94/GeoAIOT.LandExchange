using System.Text.Json.Nodes;
using Confluent.Kafka;
using Gddd.Testing;
using Json.Schema;

namespace Gddd.Pricing.Integration.Tests;

/// <summary>Đọc topic Kafka từ đầu bằng nhóm tiêu thụ riêng của kiểm thử.</summary>
internal static class KafkaReader
{
    public static async Task<List<byte[]>> ReadAsync(string bootstrap, string topic, int expected, TimeSpan timeout)
    {
        using var consumer = new ConsumerBuilder<string, byte[]>(new ConsumerConfig
        {
            BootstrapServers = bootstrap,
            GroupId = "kiem-thu-" + Guid.NewGuid().ToString("N"),
            AutoOffsetReset = AutoOffsetReset.Earliest,
            AllowAutoCreateTopics = true,
        }).Build();
        consumer.Subscribe(topic);
        var result = new List<byte[]>();
        var deadline = DateTime.UtcNow + timeout;
        await Task.Yield();
        while (result.Count < expected && DateTime.UtcNow < deadline)
        {
            var message = consumer.Consume(TimeSpan.FromSeconds(1));
            if (message?.Message?.Value is { } value)
            {
                result.Add(value);
            }
        }

        consumer.Close();
        return result;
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

    public static EvaluationResults Evaluate(string relativePath, byte[] json)
    {
        var options = new EvaluationOptions { RequireFormatValidation = true, OutputFormat = OutputFormat.List };
        foreach (var schema in Loaded.Value.Values)
        {
            options.SchemaRegistry.Register(schema);
        }

        return Loaded.Value[relativePath].Evaluate(JsonNode.Parse(json), options);
    }

    public static string Describe(EvaluationResults results) =>
        string.Join("; ", (results.Details ?? []).Where(d => d.Errors is { Count: > 0 })
            .SelectMany(d => d.Errors!.Select(e => d.InstanceLocation + ": " + e.Value)));
}
