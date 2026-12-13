using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Outbox;
using Gddd.Testing;
using Json.Schema;

namespace Transaction.Integration.Tests;

/// <summary>Phản hồi HTTP đã đọc.</summary>
public sealed record ApiResponse(int Status, string Body, string? ETag)
{
    public JsonNode Json => JsonNode.Parse(Body)!;

    public JsonNode Data => Json["data"]!;

    public int Version => int.Parse(ETag!.Trim('"'), System.Globalization.CultureInfo.InvariantCulture);
}

internal static class Api
{
    public static async Task<ApiResponse> SendAsync(HttpClient client, HttpMethod method, string url, JsonObject? body = null, int? ifMatch = null, bool idempotent = false)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        }

        if (ifMatch is { } v)
        {
            request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{v}\""));
        }

        if (idempotent)
        {
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        }

        using var response = await client.SendAsync(request);
        return new ApiResponse((int)response.StatusCode, await response.Content.ReadAsStringAsync(), response.Headers.ETag?.Tag);
    }

    public static Task<ApiResponse> GetAsync(HttpClient client, string url) => SendAsync(client, HttpMethod.Get, url);

    public static JsonObject Signature(string prefix = "sig-gia-lap-") => new() { ["signature_id"] = prefix + Guid.NewGuid().ToString("N"), ["certificate_serial"] = "GL-SERIAL-01" };
}

/// <summary>Nạp schema sự kiện trong contracts/events để kiểm vỏ và payload (cùng cách với libs/dotnet/tests).</summary>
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

    /// <summary>Kiểm một sự kiện đã phát theo schemas/&lt;event_name&gt;.v&lt;n&gt;.schema.json.</summary>
    public static void AssertValid(OutboundEvent e)
    {
        var name = e.Headers[EventEnvelope.EventNameHeader];
        var version = e.Headers[EventEnvelope.EventVersionHeader];
        var key = $"schemas/{name}.v{version}.schema.json";
        Assert.True(Loaded.Value.ContainsKey(key), "Không có schema cho " + key);
        var options = new EvaluationOptions { RequireFormatValidation = true, OutputFormat = OutputFormat.List };
        foreach (var schema in Loaded.Value.Values)
        {
            options.SchemaRegistry.Register(schema);
        }

        var node = JsonNode.Parse(e.Value.Span);
        var result = Loaded.Value[key].Evaluate(node, options);
        Assert.True(result.IsValid, $"{name} không khớp schema: " + string.Join("; ", (result.Details ?? [])
            .Where(d => d.Errors is { Count: > 0 }).SelectMany(d => d.Errors!.Select(x => d.InstanceLocation + ": " + x.Value))) + "\n" + Encoding.UTF8.GetString(e.Value.Span));
    }

    public static JsonNode Payload(OutboundEvent e) => JsonNode.Parse(e.Value.Span)!["payload"]!;
}

internal static class Wait
{
    /// <summary>Chờ relay outbox đẩy sự kiện thoả điều kiện (tối đa 15 giây).</summary>
    public static async Task<OutboundEvent> ForEventAsync(FakeEventPublisher events, string name, Func<JsonNode, bool> match)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            var hit = events.For(name).FirstOrDefault(e => match(EventSchemas.Payload(e)));
            if (hit is not null)
            {
                return hit;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException("Không thấy sự kiện " + name);
    }

    public static bool IsCase(JsonNode payload, string caseId) => payload["case_id"]?.GetValue<string>() == caseId;
}
