using System.Text.Json;
using LandParcel.Infrastructure.Search;
using Microsoft.Extensions.DependencyInjection;

namespace LandParcel.IntegrationTests;

/// <summary>Chỉ mục Elasticsearch 8 công khai chỉ chứa cột công khai; tìm được theo tên phường cũ.</summary>
public sealed class SearchIndexTests(ServiceFixture fx)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Public_index_holds_only_public_fields_and_finds_by_legacy_ward_name()
    {
        var indexer = fx.Factory.Services.GetRequiredService<PublicParcelIndexer>();
        var index = fx.Factory.Services.GetRequiredService<PublicParcelIndex>();
        var count = await indexer.ReindexAllAsync(Ct);
        Assert.True(count >= 6);

        var source = await index.GetSourceAsync(Seed.ParcelTa1, Ct);
        Assert.NotNull(source);
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "id", "parcel_code", "map_sheet_no", "parcel_no", "admin_unit_code", "admin_unit_name", "legacy_admin_unit_names",
            "address_text", "land_type_code", "land_type_name", "area_m2", "term_type", "planning_status", "trade_status",
        };
        Assert.All(source.Value.EnumerateObject(), p => Assert.Contains(p.Name, allowed));
        var raw = source.Value.GetRawText();
        Assert.DoesNotContain("Nguyễn", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("GL-CERT-001", raw, StringComparison.Ordinal);

        // Tên phường cũ (giả lập), gõ không dấu.
        var hits = await index.SearchParcelCodesAsync("phuong cu mot", 20, Ct);
        Assert.Contains("GL-TA-001", hits);
    }

    [Fact]
    public async Task Index_mapping_is_strict()
    {
        var index = fx.Factory.Services.GetRequiredService<PublicParcelIndex>();
        await index.EnsureIndexAsync(Ct);
        using var http = new HttpClient { BaseAddress = fx.ElasticsearchUrl };
        var mapping = await http.GetStringAsync(new Uri($"{ServiceFixture.IndexName}/_mapping", UriKind.Relative), Ct);
        using var doc = JsonDocument.Parse(mapping);
        Assert.Equal("strict", doc.RootElement.GetProperty(ServiceFixture.IndexName).GetProperty("mappings").GetProperty("dynamic").GetString());
    }
}
