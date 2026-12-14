using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Testing;
using Json.Pointer;
using Json.Schema;

namespace Gddd.Document.Integration.Tests;

/// <summary>
/// Kiểm thân phản hồi theo lược đồ trong contracts/openapi/document-service.openapi.yaml (OpenAPI 3.1,
/// lược đồ là JSON Schema 2020-12). Tham chiếu sang common.yaml giải bằng sổ đăng ký JsonSchema.Net.
/// </summary>
internal static class OpenApiContract
{
    private static readonly Uri ServiceUri = new("https://contracts.gddd.test/openapi/document-service.openapi.yaml");
    private static readonly Uri CommonUri = new("https://contracts.gddd.test/openapi/common.yaml");
    // An toàn luồng (G12, cách sửa T2.7f áp ở T2.19): chỉ giữ chung văn bản JSON đã chuyển từ YAML (chuỗi bất biến).
    // Mỗi lần kiểm dựng JsonNode, JsonNodeBaseDocument và EvaluationOptions mới: JsonNodeBaseDocument lưu lược đồ con
    // đã giải, JsonSchema.Net 7 lưu trạng thái đánh giá ngay trên đối tượng lược đồ, JsonNode nạp lười ở lần đọc đầu;
    // dùng chung các đối tượng đó giữa test chạy song song thì kết quả kiểm có lúc sai.
    private static readonly Lazy<(string Service, string Common)> Texts = new(LoadTexts);

    private static (string, string) LoadTexts()
    {
        var dir = Path.Combine(RepoPaths.Contracts, "openapi");
        return (ReadYaml(Path.Combine(dir, "document-service.openapi.yaml")).ToJsonString(), ReadYaml(Path.Combine(dir, "common.yaml")).ToJsonString());
    }

    private static (EvaluationOptions Options, JsonNode Service) LoadFresh()
    {
        var (serviceText, commonText) = Texts.Value;
        var options = new EvaluationOptions { OutputFormat = OutputFormat.List, RequireFormatValidation = true };
        var service = JsonNode.Parse(serviceText)!;
        options.SchemaRegistry.Register(new JsonNodeBaseDocument(service, ServiceUri));
        options.SchemaRegistry.Register(new JsonNodeBaseDocument(JsonNode.Parse(commonText)!, CommonUri));
        return (options, service);
    }

    // Đọc YAML thành JSON giữ kiểu của vô hướng thường (số, true/false, null). Deserialize<object> rồi
    // JsonCompatible biến mọi vô hướng thành chuỗi, nên "minimum: 1" (DocumentType, T2.C3) không đọc được.
    private static JsonNode ReadYaml(string path)
    {
        var stream = new YamlDotNet.RepresentationModel.YamlStream();
        using (var reader = new StringReader(File.ReadAllText(path)))
        {
            stream.Load(reader);
        }

        return ToJson(stream.Documents[0].RootNode)!;
    }

    private static JsonNode? ToJson(YamlDotNet.RepresentationModel.YamlNode node) => node switch
    {
        YamlDotNet.RepresentationModel.YamlMappingNode map => new JsonObject(map.Children.Select(c =>
            KeyValuePair.Create(((YamlDotNet.RepresentationModel.YamlScalarNode)c.Key).Value!, ToJson(c.Value)))),
        YamlDotNet.RepresentationModel.YamlSequenceNode seq => new JsonArray([.. seq.Children.Select(ToJson)]),
        YamlDotNet.RepresentationModel.YamlScalarNode scalar => Scalar(scalar),
        _ => throw new InvalidOperationException("Nút YAML không hỗ trợ: " + node.NodeType),
    };

    private static JsonValue? Scalar(YamlDotNet.RepresentationModel.YamlScalarNode scalar)
    {
        var value = scalar.Value ?? string.Empty;
        if (scalar.Style is not YamlDotNet.Core.ScalarStyle.Plain)
        {
            return JsonValue.Create(value);
        }

        if (value is "null" or "~" or "")
        {
            return null;
        }

        if (value is "true" or "false")
        {
            return JsonValue.Create(value == "true");
        }

        if (long.TryParse(value, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var integer))
        {
            return JsonValue.Create(integer);
        }

        return System.Text.RegularExpressions.Regex.IsMatch(value, "^-?[0-9]+\\.[0-9]+$")
            && double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var real)
            ? JsonValue.Create(real)
            : JsonValue.Create(value);
    }

    /// <summary>Kiểm <paramref name="body"/> theo lược đồ phản hồi của một thao tác; sai thì ném lỗi kèm chi tiết.</summary>
    public static void AssertResponse(string path, string method, int status, string body)
    {
        var (options, service) = LoadFresh();
        var code = status.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var response = service["paths"]?[path]?[method]?["responses"]?[code]
            ?? throw new InvalidOperationException($"Hợp đồng không khai phản hồi {method} {path} {code}.");
        // Phản hồi dùng chung (common.yaml#/components/responses/...) thì theo tham chiếu.
        var target = response["$ref"]?.GetValue<string>() is { } shared
            ? new Uri(ServiceUri, shared) + "/content/application~1json/schema"
            : $"{ServiceUri}#{JsonPointer.Create("paths", path, method, "responses", code, "content", "application/json", "schema")}";
        var schema = JsonSchema.FromText($$"""{"$ref": "{{target}}"}""");
        using var doc = JsonDocument.Parse(body);
        var result = schema.Evaluate(doc.RootElement, options);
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
        var (options, _) = LoadFresh();
        var schema = JsonSchema.FromText($$"""{"$ref": "{{CommonUri}}#/components/schemas/ErrorEnvelope"}""");
        using var doc = JsonDocument.Parse(body);
        var result = schema.Evaluate(doc.RootElement, options);
        Assert.True(result.IsValid, "Thân lỗi không khớp ErrorEnvelope: " + body);
        Assert.Equal(expectedCode, doc.RootElement.GetProperty("error").GetProperty("code").GetString());
    }
}
