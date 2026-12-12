using System.Net;
using System.Text.Json;
using LandParcel.Infrastructure.Search;
using Microsoft.Extensions.DependencyInjection;

namespace LandParcel.IntegrationTests;

/// <summary>Đường công khai mới theo T1.C6: /admin-units, /land-types, /map/geocode, /map/parcels/{code}/planning.</summary>
public sealed class PublicApiTests(ServiceFixture fx)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(HttpStatusCode Status, string Body, JsonElement Root)> GetAsync(string url)
    {
        using var response = await fx.Client().GetAsync(new Uri(url, UriKind.Relative), Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        using var doc = JsonDocument.Parse(body.Length == 0 ? "{}" : body);
        return (response.StatusCode, body, doc.RootElement.Clone());
    }

    private static List<string> Codes(JsonElement root, string property = "code") =>
        [.. root.GetProperty("data").EnumerateArray().Select(u => u.GetProperty(property).GetString()!)];

    [Fact]
    public async Task Public_admin_units_follow_catalog_version_and_have_no_district()
    {
        var (status, body, root) = await GetAsync("/api/v1/admin-units");
        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse("/admin-units", "get", 200, body);
        var codes = Codes(root);
        Assert.Contains("92TA", codes);
        Assert.DoesNotContain("92L01", codes);
        Assert.All(root.GetProperty("data").EnumerateArray(), u => Assert.Contains(u.GetProperty("level").GetString(), new[] { "ward", "commune" }));

        var (oldStatus, oldBody, old) = await GetAsync("/api/v1/admin-units?valid_on=2020-01-01");
        Assert.Equal(HttpStatusCode.OK, oldStatus);
        OpenApiContract.AssertResponse("/admin-units", "get", 200, oldBody);
        Assert.Contains("92L01", Codes(old));
        Assert.DoesNotContain("92TA", Codes(old));

        var (_, _, communes) = await GetAsync("/api/v1/admin-units?level=commune");
        Assert.Equal(["92PD"], Codes(communes));

        var (bad, badBody, _) = await GetAsync("/api/v1/admin-units?level=district");
        Assert.Equal(HttpStatusCode.BadRequest, bad);
        OpenApiContract.AssertResponse("/admin-units", "get", 400, badBody);
    }

    [Fact]
    public async Task Public_land_types_are_active_rows_in_sort_order()
    {
        var (status, body, root) = await GetAsync("/api/v1/land-types");
        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse("/land-types", "get", 200, body);
        var codes = Codes(root);
        Assert.Equal("ODT", codes[0]);
        Assert.Contains("ONT", codes);
    }

    [Fact]
    public async Task Geocode_finds_ward_without_diacritics_and_parcel_by_code()
    {
        await fx.Factory.Services.GetRequiredService<PublicParcelIndexer>().ReindexAllAsync(Ct);

        var (status, body, root) = await GetAsync("/api/v1/map/geocode?q=" + Uri.EscapeDataString("phuong tan an"));
        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse("/map/geocode", "get", 200, body);
        var first = root.GetProperty("data")[0];
        Assert.Equal("admin_unit", first.GetProperty("kind").GetString());
        Assert.Equal("92TA", first.GetProperty("admin_unit").GetProperty("code").GetString());

        var (pStatus, pBody, parcel) = await GetAsync("/api/v1/map/geocode?q=GL-TA-001");
        Assert.Equal(HttpStatusCode.OK, pStatus);
        OpenApiContract.AssertResponse("/map/geocode", "get", 200, pBody);
        var hit = Assert.Single(parcel.GetProperty("data").EnumerateArray(), r => r.GetProperty("kind").GetString() == "parcel");
        Assert.Equal("GL-TA-001", hit.GetProperty("parcel_code").GetString());
        Assert.Equal(105.78005, hit.GetProperty("point").GetProperty("lon").GetDouble(), 5);
        Assert.DoesNotContain("Nguyễn", pBody, StringComparison.Ordinal);

        var (_, emptyBody, empty) = await GetAsync("/api/v1/map/geocode?q=khongcogi");
        OpenApiContract.AssertResponse("/map/geocode", "get", 200, emptyBody);
        Assert.Empty(empty.GetProperty("data").EnumerateArray());

        var (shortStatus, shortBody, _) = await GetAsync("/api/v1/map/geocode?q=a");
        Assert.Equal(HttpStatusCode.BadRequest, shortStatus);
        OpenApiContract.AssertResponse("/map/geocode", "get", 400, shortBody);
    }

    [Fact]
    public async Task Planning_returns_known_fields_only_and_404_for_unknown()
    {
        var (status, body, root) = await GetAsync("/api/v1/map/parcels/GL-TA-001/planning");
        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse("/map/parcels/{parcel_code}/planning", "get", 200, body);
        var data = root.GetProperty("data");
        Assert.Equal("GL-TA-001", data.GetProperty("parcel_code").GetString());

        // Không có dữ liệu thì không trả is_affected (không được hiểu là "không vướng quy hoạch").
        Assert.False(data.TryGetProperty("is_affected", out _));

        var (missing, missingBody, _) = await GetAsync("/api/v1/map/parcels/KHONG-CO/planning");
        Assert.Equal(HttpStatusCode.NotFound, missing);
        OpenApiContract.AssertResponse("/map/parcels/{parcel_code}/planning", "get", 404, missingBody);
    }

    [Fact]
    public async Task Public_parcel_has_centroid_from_public_geometry_view_and_trade_status()
    {
        var (status, body, root) = await GetAsync("/api/v1/parcels/GL-TA-001");
        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse("/parcels/{parcel_code}", "get", 200, body);
        var data = root.GetProperty("data");
        Assert.Equal(10.03005, data.GetProperty("centroid").GetProperty("lat").GetDouble(), 5);
        Assert.Equal("tradable", data.GetProperty("trade_status").GetString());
    }

    [Fact]
    public async Task Mapping_returns_real_db_columns()
    {
        using var response = await fx.Officer(FakeOfficerAccess.OfficerCity)
            .GetAsync(new Uri("/api/v1/admin/admin-units/mappings?old_unit_code=92L03", UriKind.Relative), Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        OpenApiContract.AssertResponse("/admin/admin-units/mappings", "get", 200, body);
        using var doc = JsonDocument.Parse(body);
        var row = doc.RootElement.GetProperty("data")[0];
        Assert.Equal("92L03", row.GetProperty("old_unit_code").GetString());
        Assert.True(row.GetProperty("is_ambiguous").GetBoolean());
        Assert.Equal("2025-07-01", row.GetProperty("effective_date").GetString());
        Assert.Equal("Giả lập", row.GetProperty("legal_basis").GetString());
        Assert.Equal("Theo số tờ bản đồ (giả lập)", row.GetProperty("resolution_hint").GetString());
    }
}
