using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LandParcel.Application.Queries;

namespace LandParcel.Infrastructure.Search;

/// <summary>Cấu hình Elasticsearch 8 (ADR-016).</summary>
public sealed class ElasticsearchOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Elasticsearch";

    /// <summary>Địa chỉ cụm, ví dụ http://elasticsearch:9200. Lấy từ cấu hình triển khai.</summary>
    public Uri? Url { get; set; }

    /// <summary>Tên chỉ mục công khai của thửa đất.</summary>
    public string PublicParcelIndex { get; set; } = "gddd-public-land-parcel";

    /// <summary>Chu kỳ dựng lại toàn bộ chỉ mục từ PostgreSQL. Tham số kỹ thuật, đề xuất của service.</summary>
    public TimeSpan FullReindexInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Số dòng mỗi lô khi dựng lại.</summary>
    public int BatchSize { get; set; } = 500;
}

/// <summary>
/// Tài liệu của chỉ mục công khai. CHỈ gồm cột của view shared.public_land_parcel cộng tên danh mục
/// công khai (tên phường, xã hiện hành và tên các đơn vị cũ đã sáp nhập vào, tên loại đất) để tìm theo
/// địa chỉ cũ (ADR-016). Không có chủ sử dụng, Giấy chứng nhận, địa chỉ cũ nguyên văn của thửa.
/// CẦN CHỐT: T1.C1-PUBLIC-COLUMNS.
/// </summary>
public sealed record PublicParcelDocument
{
    /// <summary>id.</summary>
    [JsonPropertyName("id")]
    public required Guid Id { get; init; }

    /// <summary>parcel_code.</summary>
    [JsonPropertyName("parcel_code")]
    public required string ParcelCode { get; init; }

    /// <summary>map_sheet_no.</summary>
    [JsonPropertyName("map_sheet_no")]
    public required string MapSheetNo { get; init; }

    /// <summary>parcel_no.</summary>
    [JsonPropertyName("parcel_no")]
    public required string ParcelNo { get; init; }

    /// <summary>admin_unit_code.</summary>
    [JsonPropertyName("admin_unit_code")]
    public required string AdminUnitCode { get; init; }

    /// <summary>Tên phường, xã hiện hành (danh mục).</summary>
    [JsonPropertyName("admin_unit_name")]
    public string? AdminUnitName { get; init; }

    /// <summary>Tên các đơn vị cũ đã sáp nhập vào đơn vị hiện hành (danh mục).</summary>
    [JsonPropertyName("legacy_admin_unit_names")]
    public IReadOnlyList<string> LegacyAdminUnitNames { get; init; } = [];

    /// <summary>address_text.</summary>
    [JsonPropertyName("address_text")]
    public string? AddressText { get; init; }

    /// <summary>land_type_code.</summary>
    [JsonPropertyName("land_type_code")]
    public required string LandTypeCode { get; init; }

    /// <summary>Tên loại đất (danh mục).</summary>
    [JsonPropertyName("land_type_name")]
    public string? LandTypeName { get; init; }

    /// <summary>area_m2.</summary>
    [JsonPropertyName("area_m2")]
    public decimal AreaM2 { get; init; }

    /// <summary>term_type.</summary>
    [JsonPropertyName("term_type")]
    public required string TermType { get; init; }

    /// <summary>planning_status.</summary>
    [JsonPropertyName("planning_status")]
    public string? PlanningStatus { get; init; }

    /// <summary>trade_status.</summary>
    [JsonPropertyName("trade_status")]
    public required string TradeStatus { get; init; }
}

/// <summary>Bộ tuần tự hoá sinh sẵn cho Elasticsearch.</summary>
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(PublicParcelDocument))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(string))]
internal sealed partial class SearchJsonContext : JsonSerializerContext;

/// <summary>
/// Chỉ mục công khai của thửa đất trên Elasticsearch 8, gọi REST qua HttpClient (không phụ thuộc thư
/// viện phản chiếu). PostgreSQL là nguồn sự thật; chỉ mục dựng lại được toàn bộ (ADR-016).
/// </summary>
public sealed class PublicParcelIndex(HttpClient http, Microsoft.Extensions.Options.IOptions<ElasticsearchOptions> options) : IPublicParcelSearch
{
    /// <summary>
    /// Ánh xạ chặt (dynamic: strict): tài liệu có trường ngoài danh sách thì Elasticsearch từ chối, nên
    /// không thể vô tình đưa cột không công khai vào chỉ mục.
    /// </summary>
    public const string IndexDefinition = """
        {
          "settings": {
            "number_of_shards": 1,
            "analysis": {
              "analyzer": {
                "vi_folding": { "type": "custom", "tokenizer": "standard", "filter": ["lowercase", "asciifolding"] }
              }
            }
          },
          "mappings": {
            "dynamic": "strict",
            "properties": {
              "id": { "type": "keyword" },
              "parcel_code": { "type": "keyword" },
              "map_sheet_no": { "type": "keyword" },
              "parcel_no": { "type": "keyword" },
              "admin_unit_code": { "type": "keyword" },
              "admin_unit_name": { "type": "text", "analyzer": "vi_folding" },
              "legacy_admin_unit_names": { "type": "text", "analyzer": "vi_folding" },
              "address_text": { "type": "text", "analyzer": "vi_folding" },
              "land_type_code": { "type": "keyword" },
              "land_type_name": { "type": "text", "analyzer": "vi_folding" },
              "area_m2": { "type": "scaled_float", "scaling_factor": 100 },
              "term_type": { "type": "keyword" },
              "planning_status": { "type": "keyword" },
              "trade_status": { "type": "keyword" }
            }
          }
        }
        """;

    private string Index => options.Value.PublicParcelIndex;

    /// <summary>Tạo chỉ mục nếu chưa có.</summary>
    public async Task EnsureIndexAsync(CancellationToken cancellationToken)
    {
        using var head = new HttpRequestMessage(HttpMethod.Head, Index);
        using var exists = await http.SendAsync(head, cancellationToken);
        if (exists.StatusCode == HttpStatusCode.OK)
        {
            return;
        }

        using var content = new StringContent(IndexDefinition, Encoding.UTF8, "application/json");
        using var response = await http.PutAsync(new Uri(Index, UriKind.Relative), content, cancellationToken);
        if (response.StatusCode != HttpStatusCode.BadRequest)
        {
            response.EnsureSuccessStatusCode(); // 400 resource_already_exists khi hai bản tạo cùng lúc
        }
    }

    /// <summary>Ghi (tạo hoặc thay) một lô tài liệu bằng _bulk; lỗi một dòng thì ném lỗi.</summary>
    public async Task UpsertAsync(IReadOnlyCollection<PublicParcelDocument> documents, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(documents);
        if (documents.Count == 0)
        {
            return;
        }

        var body = new StringBuilder();
        foreach (var doc in documents)
        {
            body.Append("{\"index\":{\"_index\":").Append(JsonSerializer.Serialize(Index, SearchJsonContext.Default.String))
                .Append(",\"_id\":\"").Append(doc.Id.ToString("D")).Append("\"}}\n")
                .Append(JsonSerializer.Serialize(doc, SearchJsonContext.Default.PublicParcelDocument)).Append('\n');
        }

        await BulkAsync(body.ToString(), cancellationToken);
    }

    /// <summary>Xoá một tài liệu (thửa không còn trong view công khai).</summary>
    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        using var response = await http.DeleteAsync(new Uri($"{Index}/_doc/{id:D}", UriKind.Relative), cancellationToken);
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            response.EnsureSuccessStatusCode();
        }
    }

    /// <summary>Làm mới để tài liệu vừa ghi tìm thấy ngay (kiểm thử, dựng lại toàn bộ).</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        using var response = await http.PostAsync(new Uri($"{Index}/_refresh", UriKind.Relative), null, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    /// <summary>Lấy nguồn của một tài liệu dạng JSON thô; null khi không có.</summary>
    public async Task<JsonElement?> GetSourceAsync(Guid id, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(new Uri($"{Index}/_source/{id:D}", UriKind.Relative), cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(SearchJsonContext.Default.JsonElement, cancellationToken);
    }

    /// <summary>Tìm theo địa chỉ, tên phường xã (cả tên cũ), mã thửa; có dấu hoặc không dấu.</summary>
    public async Task<IReadOnlyList<string>> SearchParcelCodesAsync(string text, int size, CancellationToken cancellationToken)
    {
        var query = new StringBuilder()
            .Append("{\"size\":").Append(size).Append(",\"_source\":[\"parcel_code\"],\"query\":{\"multi_match\":{\"query\":")
            .Append(JsonSerializer.Serialize(text, SearchJsonContext.Default.String))
            .Append(",\"fields\":[\"parcel_code^3\",\"address_text\",\"admin_unit_name\",\"legacy_admin_unit_names\"]}}}")
            .ToString();
        using var content = new StringContent(query, Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(new Uri($"{Index}/_search", UriKind.Relative), content, cancellationToken);
        response.EnsureSuccessStatusCode();
        var root = await response.Content.ReadFromJsonAsync(SearchJsonContext.Default.JsonElement, cancellationToken);
        return [.. root.GetProperty("hits").GetProperty("hits").EnumerateArray()
            .Select(h => h.GetProperty("_source").GetProperty("parcel_code").GetString()!)];
    }

    /// <summary>
    /// Tìm cho /map/geocode: mã thửa khớp đúng được ưu tiên, rồi địa chỉ, tên phường xã (cả tên cũ); lọc
    /// theo phường, xã nếu có. Chỉ trả cột công khai.
    /// </summary>
    public async Task<IReadOnlyList<PublicParcelHit>> SearchAsync(string text, string? adminUnitCode, int size, CancellationToken cancellationToken)
    {
        var q = JsonSerializer.Serialize(text, SearchJsonContext.Default.String);
        var filter = string.IsNullOrEmpty(adminUnitCode)
            ? string.Empty
            : ",\"filter\":[{\"term\":{\"admin_unit_code\":" + JsonSerializer.Serialize(adminUnitCode, SearchJsonContext.Default.String) + "}}]";
        var query = new StringBuilder()
            .Append("{\"size\":").Append(size.ToString(CultureInfo.InvariantCulture))
            .Append(",\"_source\":[\"id\",\"parcel_code\",\"admin_unit_code\",\"address_text\"],\"query\":{\"bool\":{\"should\":[")
            .Append("{\"term\":{\"parcel_code\":{\"value\":").Append(q).Append(",\"boost\":10}}},")
            .Append("{\"multi_match\":{\"query\":").Append(q)
            .Append(",\"fields\":[\"address_text^2\",\"admin_unit_name\",\"legacy_admin_unit_names\"],\"operator\":\"and\"}}")
            .Append("],\"minimum_should_match\":1").Append(filter).Append("}}}")
            .ToString();
        using var content = new StringContent(query, Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(new Uri($"{Index}/_search", UriKind.Relative), content, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return []; // chỉ mục chưa dựng
        }

        response.EnsureSuccessStatusCode();
        var root = await response.Content.ReadFromJsonAsync(SearchJsonContext.Default.JsonElement, cancellationToken);
        return [.. root.GetProperty("hits").GetProperty("hits").EnumerateArray().Select(h =>
        {
            var s = h.GetProperty("_source");
            return new PublicParcelHit(
                Guid.Parse(s.GetProperty("id").GetString()!, CultureInfo.InvariantCulture),
                s.GetProperty("parcel_code").GetString()!,
                s.GetProperty("admin_unit_code").GetString()!,
                s.TryGetProperty("address_text", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null);
        })];
    }

    private async Task BulkAsync(string ndjson, CancellationToken cancellationToken)
    {
        using var content = new StringContent(ndjson, Encoding.UTF8, "application/x-ndjson");
        using var response = await http.PostAsync(new Uri("_bulk", UriKind.Relative), content, cancellationToken);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync(SearchJsonContext.Default.JsonElement, cancellationToken);
        if (result.TryGetProperty("errors", out var errors) && errors.GetBoolean())
        {
            throw new InvalidOperationException("Elasticsearch từ chối một phần lô ghi chỉ mục công khai.");
        }
    }
}
