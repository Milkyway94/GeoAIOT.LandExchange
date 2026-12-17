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
            AllowAutoCreateTopics = false,
        }).Build();
        consumer.Subscribe(topic);
        var result = new List<byte[]>();
        var deadline = DateTime.UtcNow + timeout;
        await Task.Yield();
        while (result.Count < expected && DateTime.UtcNow < deadline)
        {
            ConsumeResult<string, byte[]>? message;
            try
            {
                message = consumer.Consume(TimeSpan.FromSeconds(1));
            }
            catch (ConsumeException e) when (e.Error.Code == ErrorCode.UnknownTopicOrPart)
            {
                // metadata của consumer chưa thấy topic: đợi tiếp tới hết hạn, không bỏ qua lỗi khác
                await Task.Delay(TimeSpan.FromMilliseconds(250));
                continue;
            }

            if (message?.Message?.Value is { } value)
            {
                result.Add(value);
            }
        }

        consumer.Close();
        return result;
    }
}

/// <summary>
/// Schema sự kiện trong contracts/events (nguồn chuẩn), kiểm vỏ và payload.
/// An toàn luồng: mỗi lần kiểm nạp bộ <see cref="JsonSchema"/> và registry riêng, không dùng chung đối tượng schema
/// giữa các test chạy song song. JsonSchema.Net 7 dựng và lưu trạng thái đánh giá (ràng buộc, URI gốc) ngay trên
/// đối tượng schema ở lần đánh giá đầu và khi đăng ký vào registry; hai luồng làm việc đó cùng lúc trên cùng đối tượng
/// thì $ref sang vỏ chung có lúc không ghi nhận thuộc tính đã đánh giá, unevaluatedProperties: false báo sai
/// "All values fail against the false schema" (ghi nhận G12, báo cáo V2 lần 2; cách sửa theo T2.7f).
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

    public static EvaluationResults Evaluate(string relativePath, byte[] json)
    {
        var schemas = LoadFresh();
        Assert.True(schemas.ContainsKey(relativePath), "Không có schema cho " + relativePath);
        var options = new EvaluationOptions { RequireFormatValidation = true, OutputFormat = OutputFormat.List };
        foreach (var schema in schemas.Values)
        {
            options.SchemaRegistry.Register(schema);
        }

        return schemas[relativePath].Evaluate(JsonNode.Parse(json), options);
    }

    public static string Describe(EvaluationResults results) =>
        string.Join("; ", (results.Details ?? []).Where(d => d.Errors is { Count: > 0 })
            .SelectMany(d => d.Errors!.Select(e => d.InstanceLocation + ": " + e.Value)));
}
