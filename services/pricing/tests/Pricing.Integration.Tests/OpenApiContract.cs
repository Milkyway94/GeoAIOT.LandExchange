using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Testing;
using Json.Pointer;
using Json.Schema;
using YamlDotNet.Serialization;

namespace Gddd.Pricing.Integration.Tests;

/// <summary>
/// Kiểm thân phản hồi theo lược đồ trong contracts/openapi/pricing-service.openapi.yaml (OpenAPI 3.1,
/// lược đồ là JSON Schema 2020-12). Tham chiếu sang common.yaml giải bằng sổ đăng ký JsonSchema.Net.
/// </summary>
internal static class OpenApiContract
{
    private static readonly Uri ServiceUri = new("https://contracts.gddd.test/openapi/pricing-service.openapi.yaml");
    private static readonly Uri CommonUri = new("https://contracts.gddd.test/openapi/common.yaml");
    private static readonly Lazy<(EvaluationOptions Options, JsonNode Service)> Loaded = new(Load);

    private static EvaluationOptions Options => Loaded.Value.Options;

    private static (EvaluationOptions, JsonNode) Load()
    {
        var options = new EvaluationOptions { OutputFormat = OutputFormat.List, RequireFormatValidation = true };
        var dir = Path.Combine(RepoPaths.Contracts, "openapi");
        var service = ReadYaml(Path.Combine(dir, "pricing-service.openapi.yaml"));
        options.SchemaRegistry.Register(new JsonNodeBaseDocument(service, ServiceUri));
        options.SchemaRegistry.Register(new JsonNodeBaseDocument(ReadYaml(Path.Combine(dir, "common.yaml")), CommonUri));
        return (options, service);
    }

    private static JsonNode ReadYaml(string path)
    {
        // Giá trị không đặt trong nháy (true, 900) giữ kiểu bool, số như YAML 1.2 (const: true, minimum: 1 trong hợp đồng);
        // không có tuỳ chọn này mọi vô hướng thành chuỗi và từ khoá kiểu số, bool bị so sai.
        var yaml = new DeserializerBuilder().WithAttemptingUnquotedStringTypeDeserialization().Build().Deserialize<object>(File.ReadAllText(path));
        var json = new SerializerBuilder().JsonCompatible().Build().Serialize(yaml);
        return JsonNode.Parse(json)!;
    }

    /// <summary>Kiểm <paramref name="body"/> theo lược đồ phản hồi của một thao tác; sai thì ném lỗi kèm chi tiết.</summary>
    public static void AssertResponse(string path, string method, int status, string body)
    {
        var code = status.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var response = Loaded.Value.Service["paths"]?[path]?[method]?["responses"]?[code]
            ?? throw new InvalidOperationException($"Hợp đồng không khai phản hồi {method} {path} {code}.");
        // Phản hồi dùng chung (common.yaml#/components/responses/...) thì theo tham chiếu.
        var target = response["$ref"]?.GetValue<string>() is { } shared
            ? new Uri(ServiceUri, shared) + "/content/application~1json/schema"
            : $"{ServiceUri}#{JsonPointer.Create("paths", path, method, "responses", code, "content", "application/json", "schema")}";
        var schema = JsonSchema.FromText($$"""{"$ref": "{{target}}"}""");
        using var doc = JsonDocument.Parse(body);
        var result = schema.Evaluate(doc.RootElement, Options);
        if (!result.IsValid)
        {
            var errors = string.Join("\n", (result.Details ?? []).Where(d => d.Errors is { Count: > 0 })
                .Select(d => $"{d.InstanceLocation} ({d.EvaluationPath}): {string.Join("; ", d.Errors!.Values)}"));
            Assert.Fail($"Phản hồi {method.ToUpperInvariant()} {path} {status} không khớp hợp đồng:\n{errors}\nThân: {body}");
        }
    }

    /// <summary>Kiểm thân lỗi theo ErrorEnvelope của common.yaml.</summary>
    public static void AssertError(string body, string expectedCode)
    {
        var schema = JsonSchema.FromText($$"""{"$ref": "{{CommonUri}}#/components/schemas/ErrorEnvelope"}""");
        using var doc = JsonDocument.Parse(body);
        var result = schema.Evaluate(doc.RootElement, Options);
        Assert.True(result.IsValid, "Thân lỗi không khớp ErrorEnvelope: " + body);
        Assert.Equal(expectedCode, doc.RootElement.GetProperty("error").GetProperty("code").GetString());
    }
}
