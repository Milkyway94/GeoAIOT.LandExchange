using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Gddd.Testing;
using Json.Schema;
using Npgsql;

namespace Gddd.Document.Integration.Tests;

internal static class Upload
{
    public static async Task<HttpResponseMessage> SendAsync(
        DocumentAppFixture app, Guid citizen, Guid caseId, string type, byte[] content, string fileName = "giay-to.pdf", string contentType = "application/pdf", Guid? supplement = null)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(type), "document_type_code");
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", fileName);
        if (supplement is { } id)
        {
            form.Add(new StringContent(id.ToString("D")), "supplement_request_id");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/cases/{caseId:D}/documents") { Content = form };
        request.Headers.Authorization = app.Citizen(citizen);
        return await app.Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    public static async Task<JsonObject> CreatedAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == System.Net.HttpStatusCode.Created, $"{(int)response.StatusCode}: {body}");
        OpenApiContract.AssertResponse("/cases/{id}/documents", "post", 201, body);
        return JsonNode.Parse(body)!["data"]!.AsObject();
    }
}

/// <summary>Đọc CSDL bằng siêu người dùng (bỏ qua RLS) để kiểm kết quả.</summary>
internal static class Db
{
    public static async Task<T?> ScalarAsync<T>(DocumentAppFixture app, string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(app.Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        var result = await command.ExecuteScalarAsync();
        return result is null or DBNull ? default : (T)result;
    }
}

/// <summary>Schema sự kiện trong contracts/events (nguồn chuẩn).</summary>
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

    public static void AssertValid(string relativePath, ReadOnlyMemory<byte> json)
    {
        var options = new EvaluationOptions { RequireFormatValidation = true, OutputFormat = OutputFormat.List };
        foreach (var schema in Loaded.Value.Values)
        {
            options.SchemaRegistry.Register(schema);
        }

        var result = Loaded.Value[relativePath].Evaluate(JsonNode.Parse(json.Span), options);
        Assert.True(result.IsValid, string.Join("; ", (result.Details ?? []).Where(d => d.Errors is { Count: > 0 })
            .SelectMany(d => d.Errors!.Select(e => d.InstanceLocation + ": " + e.Value))));
    }
}
