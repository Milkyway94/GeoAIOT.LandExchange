using System.Net;
using System.Text.Json.Nodes;

namespace Gddd.Pricing.Integration.Tests;

/// <summary>
/// Bốn endpoint tra giá bảng công khai, mọi phản hồi kiểm theo contracts/openapi/pricing-service.openapi.yaml.
/// Bảng giá giả lập do fixture ban hành: vùng Z-01 của phường giả lập 99001; ODT vị trí 1 và 2, CLN vị trí 1;
/// chỉ ODT có hệ số K (2026: 5.000.000 đ/m2, K 1,2; 2027: 6.000.000 đ/m2, K 1,5).
/// </summary>
[Collection(PricingAppGroup.Name)]
public sealed class PublicLandPriceApiTests(PricingAppFixture app)
{
    [Fact]
    public async Task Lookup_returns_price_after_k_with_period_meta()
    {
        var body = await GetOkAsync("/land-prices", "?zone_code=Z-01&land_type_code=ODT&effective_on=2026-06-01");
        var data = body["data"]!;
        Assert.Equal("Phường giả lập", (string?)data["zone"]!["admin_unit"]!["name"]);
        Assert.Equal(TestData.Ward, (string?)data["zone"]!["admin_unit"]!["code"]);
        Assert.Equal("ward", (string?)data["zone"]!["admin_unit"]!["level"]);
        Assert.Equal("ODT", (string?)data["land_type"]!["code"]);
        Assert.Equal(1.2m, (decimal)data["k_coefficient"]!);
        var positions = data["positions"]!.AsArray();
        Assert.Equal(2, positions.Count);
        Assert.Equal("position_1", (string?)positions[0]!["position_code"]);
        Assert.Equal(5_000_000, (long)positions[0]!["price_per_m2"]!);
        Assert.Equal(6_000_000, (long)positions[0]!["price_after_k_per_m2"]!);
        Assert.Contains("không phải giá thị trường", (string?)data["notice"], StringComparison.Ordinal);
        Assert.Equal("2026-06-01", (string?)body["meta"]!["effective_on"]);
        Assert.Equal("2026-01-01", (string?)body["meta"]!["period"]!["valid_from"]);
        Assert.Equal("2027-01-01", (string?)body["meta"]!["period"]!["valid_to"]);
    }

    [Theory]
    [InlineData("?land_type_code=ODT", "zone_code")]
    [InlineData("?zone_code=Z-01", "land_type_code")]
    [InlineData("?zone_code=Z-01&land_type_code=ODT&effective_on=2026-13-01", "effective_on")]
    public async Task Lookup_bad_parameter_is_400(string query, string field)
    {
        var error = await GetErrorAsync("/land-prices", query, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Contains(error["details"]!.AsArray(), d => (string?)d!["field"] == field);
    }

    [Theory]
    [InlineData("?zone_code=Z-01&land_type_code=ODT&effective_on=2020-01-01", "no_effective_period")]
    [InlineData("?zone_code=Z-99&land_type_code=ODT&effective_on=2026-06-01", "not_found")]
    [InlineData("?zone_code=Z-01&land_type_code=LUC&effective_on=2026-06-01", "not_found")]
    public async Task Lookup_unknown_period_zone_or_land_type_is_404(string query, string issue)
    {
        var error = await GetErrorAsync("/land-prices", query, HttpStatusCode.NotFound, "NOT_FOUND");
        Assert.Equal(issue, (string?)error["details"]![0]!["issue"]);
    }

    [Fact]
    public async Task Lookup_without_k_is_price_reference_unavailable()
    {
        var error = await GetErrorAsync(
            "/land-prices", "?zone_code=Z-01&land_type_code=CLN&effective_on=2026-06-01", (HttpStatusCode)422, "PRICE_REFERENCE_UNAVAILABLE");
        Assert.Equal("k_coefficient", (string?)error["details"]![0]!["field"]);
        Assert.Equal("k_coefficient_missing", (string?)error["details"]![0]!["issue"]);
    }

    [Fact]
    public async Task Zones_returns_admin_unit_object_and_period_meta()
    {
        var body = await GetOkAsync("/land-prices/zones", "?admin_unit_code=" + TestData.Ward + "&effective_on=2027-02-01&page_size=1");
        var zone = body["data"]![0]!;
        Assert.Equal("Z-01", (string?)zone["zone_code"]);
        Assert.Equal("Phường giả lập", (string?)zone["admin_unit"]!["name"]);
        Assert.Equal("Đường giả lập", (string?)zone["street_name"]);
        var meta = body["meta"]!;
        Assert.Equal(1, (int)meta["total_items"]!);
        Assert.Equal(1, (int)meta["page_size"]!);
        Assert.Equal("2027-01-01", (string?)meta["period"]!["valid_from"]);
        Assert.Equal("2027-02-01", (string?)meta["effective_on"]);
    }

    [Theory]
    [InlineData("CLN", 1)]
    [InlineData("LUC", 0)]
    public async Task Zones_filter_by_land_type(string landType, int expected)
    {
        var body = await GetOkAsync("/land-prices/zones", "?admin_unit_code=" + TestData.Ward + "&land_type_code=" + landType + "&effective_on=2026-06-01");
        Assert.Equal(expected, body["data"]!.AsArray().Count);
        Assert.Equal(expected, (int)body["meta"]!["total_items"]!);
    }

    [Theory]
    [InlineData("?page_size=1000")]
    [InlineData("")]
    public async Task Zones_bad_parameter_is_400(string query)
    {
        var path = query.Length == 0 ? "" : "?admin_unit_code=" + TestData.Ward + "&" + query[1..];
        await GetErrorAsync("/land-prices/zones", path, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task Compare_defaults_to_position_1()
    {
        var body = await GetOkAsync("/land-prices/compare", "?admin_unit_code=" + TestData.Ward + "&land_type_code=ODT&effective_on=2027-06-01");
        var item = Assert.Single(body["data"]!.AsArray())!;
        Assert.Equal("Z-01", (string?)item["zone"]!["zone_code"]);
        Assert.Equal(6_000_000, (long)item["price_per_m2"]!);
        Assert.Equal(9_000_000, (long)item["price_after_k_per_m2"]!);
        var meta = body["meta"]!;
        Assert.Equal("position_1", (string?)meta["position_code"]);
        Assert.Equal("ODT", (string?)meta["land_type"]!["code"]);
        Assert.Equal(1.5m, (decimal)meta["k_coefficient"]!);
        Assert.Equal("2027-01-01", (string?)meta["period"]!["valid_from"]);
    }

    [Fact]
    public async Task Compare_by_position()
    {
        var body = await GetOkAsync("/land-prices/compare", "?admin_unit_code=" + TestData.Ward + "&land_type_code=ODT&position_code=position_2&effective_on=2026-06-01");
        Assert.Equal(2_500_000, (long)Assert.Single(body["data"]!.AsArray())!["price_per_m2"]!);
    }

    [Fact]
    public async Task Compare_without_matching_zone_is_empty()
    {
        var body = await GetOkAsync("/land-prices/compare", "?admin_unit_code=" + TestData.Ward + "&land_type_code=ODT&position_code=position_4&effective_on=2026-06-01");
        Assert.Empty(body["data"]!.AsArray());
    }

    [Theory]
    [InlineData("?land_type_code=ODT", "admin_unit_code")]
    [InlineData("?admin_unit_code=99001&land_type_code=ODT&position_code=position_9", "position_code")]
    public async Task Compare_bad_parameter_is_400(string query, string field)
    {
        var error = await GetErrorAsync("/land-prices/compare", query, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Contains(error["details"]!.AsArray(), d => (string?)d!["field"] == field);
    }

    [Fact]
    public async Task Compare_without_k_is_price_reference_unavailable()
    {
        await GetErrorAsync(
            "/land-prices/compare", "?admin_unit_code=" + TestData.Ward + "&land_type_code=CLN&effective_on=2026-06-01",
            (HttpStatusCode)422, "PRICE_REFERENCE_UNAVAILABLE");
    }

    [Fact]
    public async Task Compare_without_period_is_404()
    {
        await GetErrorAsync("/land-prices/compare", "?admin_unit_code=" + TestData.Ward + "&land_type_code=ODT&effective_on=2020-01-01",
            HttpStatusCode.NotFound, "NOT_FOUND");
    }

    [Fact]
    public async Task Parcel_price_by_code_uses_get_parcel_by_code()
    {
        var json = await GetOkAsync("/land-prices/parcel/{parcel_code}", "?effective_on=2026-06-01", "GL-b001");
        var data = json["data"]!;
        Assert.Equal("GL-b001", (string?)data["parcel_code"]);
        Assert.Equal("Z-01", (string?)data["zone"]!["zone_code"]);
        Assert.Equal("position_1", (string?)data["position_code"]);
        Assert.Equal(5_000_000, (long)data["price_per_m2"]!);
        Assert.Equal(TestData.Ward, (string?)data["admin_unit"]!["code"]);
        Assert.Equal(TestData.LegacyProvince, (string?)data["admin_unit"]!["legacy_province_code"]);
        Assert.Equal(TestData.LegacyProvinceName, (string?)data["admin_unit"]!["legacy_province_name"]);
    }

    [Theory]
    [InlineData("/healthz", "ok")]
    [InlineData("/readyz", "ready")]
    public async Task Health_endpoints_answer_without_token(string path, string status)
    {
        using var response = await app.Client.GetAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;
        Assert.Equal(status, (string?)json["status"]);
    }

    [Fact]
    public async Task Parcel_price_unknown_code_is_404()
    {
        var error = await GetErrorAsync("/land-prices/parcel/{parcel_code}", "?effective_on=2026-06-01", HttpStatusCode.NotFound, "NOT_FOUND", "GL-ffff");
        Assert.Equal("parcel_code", (string?)error["details"]![0]!["field"]);
    }

    [Fact]
    public async Task Parcel_price_without_period_is_404()
    {
        await GetErrorAsync("/land-prices/parcel/{parcel_code}", "?effective_on=2020-01-01", HttpStatusCode.NotFound, "NOT_FOUND", "GL-b001");
    }

    private async Task<JsonObject> GetOkAsync(string path, string query, string? parcelCode = null)
    {
        var concrete = parcelCode is null ? path : path.Replace("{parcel_code}", Uri.EscapeDataString(parcelCode), StringComparison.Ordinal);
        using var response = await app.Client.GetAsync("/api/v1" + concrete + query, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        OpenApiContract.AssertResponse(path, "get", 200, text);
        return JsonNode.Parse(text)!.AsObject();
    }

    /// <summary>Gọi và kiểm phản hồi lỗi theo hợp đồng của thao tác; trả nút <c>error</c>.</summary>
    private async Task<JsonNode> GetErrorAsync(string path, string query, HttpStatusCode status, string code, string? parcelCode = null)
    {
        var concrete = parcelCode is null ? path : path.Replace("{parcel_code}", Uri.EscapeDataString(parcelCode), StringComparison.Ordinal);
        using var response = await app.Client.GetAsync("/api/v1" + concrete + query, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == status, text);
        OpenApiContract.AssertResponse(path, "get", (int)status, text);
        OpenApiContract.AssertError(text, code);
        return JsonNode.Parse(text)!["error"]!;
    }
}
