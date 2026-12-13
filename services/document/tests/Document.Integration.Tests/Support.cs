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

/// <summary>
/// Schema sự kiện trong contracts/events (nguồn chuẩn).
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

    public static void AssertValid(string relativePath, ReadOnlyMemory<byte> json)
    {
        var schemas = LoadFresh();
        Assert.True(schemas.ContainsKey(relativePath), "Không có schema cho " + relativePath);
        var options = new EvaluationOptions { RequireFormatValidation = true, OutputFormat = OutputFormat.List };
        foreach (var schema in schemas.Values)
        {
            options.SchemaRegistry.Register(schema);
        }

        var result = schemas[relativePath].Evaluate(JsonNode.Parse(json.Span), options);
        Assert.True(result.IsValid, string.Join("; ", (result.Details ?? []).Where(d => d.Errors is { Count: > 0 })
            .SelectMany(d => d.Errors!.Select(e => d.InstanceLocation + ": " + e.Value))));
    }
}
