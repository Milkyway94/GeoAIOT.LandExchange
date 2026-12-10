using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Gddd.Common.V1;
using Gddd.Errors;
using Gddd.Pricing.V1;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using YamlDotNet.RepresentationModel;
using Gddd.Testing;

namespace Gddd.Pricing.Integration.Tests;

/// <summary>
/// Giá tham chiếu qua gRPC PricingService và tra bảng giá công khai qua REST, trên bảng giá giả lập do
/// fixture ban hành (2026: 5.000.000 đ/m2, K 1,2; 2027: 6.000.000 đ/m2, K 1,5).
/// </summary>
[Collection(PricingAppGroup.Name)]
public sealed class ReferencePriceTests(PricingAppFixture app)
{
    [Theory]
    [InlineData(2026, 6, 1, 5_000_000, "1.2000", 6_000_000, 600_000_000)]
    [InlineData(2027, 6, 1, 6_000_000, "1.5000", 9_000_000, 900_000_000)]
    [InlineData(2026, 12, 31, 5_000_000, "1.2000", 6_000_000, 600_000_000)]
    public async Task Reference_price_follows_period_at_reference_day(int y, int m, int d, long price, string k, long afterK, long total)
    {
        var response = await Client().GetParcelReferencePriceAsync(Request(TestData.DeclaredParcel, new CalendarDate { Year = y, Month = m, Day = d }),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(price, response.PricePerM2Vnd);
        Assert.Equal(k, response.KCoefficient);
        Assert.Equal(afterK, response.PriceAfterKPerM2Vnd);
        Assert.Equal("100.00", response.AreaM2);
        Assert.Equal(total, response.ReferencePriceVnd);
        Assert.Equal("Z-01", response.ZoneCode);
        Assert.Equal(LandPricePosition.Position1, response.PositionCode);
        Assert.Equal(y, response.ValidFrom.Year);
    }

    [Fact]
    public async Task Deviation_is_computed_from_declared_price()
    {
        var request = Request(TestData.DeclaredParcel, new CalendarDate { Year = 2026, Month = 6, Day = 1 });
        request.DeclaredPriceVnd = 450_000_000;
        var response = await Client().GetParcelReferencePriceAsync(request, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("-25.00", response.PriceDeviationPct);
    }

    [Theory]
    [InlineData("0193b7c2-0000-7000-8000-00000000b002", "price_zone_unresolved")]
    [InlineData("0193b7c2-0000-7000-8000-00000000b003", "k_coefficient_missing")]
    [InlineData("0193b7c2-0000-7000-8000-00000000b0ff", "not_found")]
    public async Task Unresolvable_price_returns_error_not_a_number(string parcelId, string issue)
    {
        var ex = await Assert.ThrowsAsync<RpcException>(async () => await Client().GetParcelReferencePriceAsync(
            Request(Guid.Parse(parcelId), new CalendarDate { Year = 2026, Month = 6, Day = 1 }), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(StatusCode.NotFound, ex.StatusCode);
        var error = GrpcErrors.FromRpcException(ex);
        Assert.Equal(ErrorCodes.NotFound, error.Code);
        Assert.Equal(issue, Assert.Single(error.Details!).Issue);
    }

    [Fact]
    public async Task Day_without_period_is_an_error()
    {
        var ex = await Assert.ThrowsAsync<RpcException>(async () => await Client().GetParcelReferencePriceAsync(
            Request(TestData.DeclaredParcel, new CalendarDate { Year = 2020, Month = 1, Day = 1 }), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("no_effective_period", Assert.Single(GrpcErrors.FromRpcException(ex).Details!).Issue);
    }

    [Fact]
    public async Task Invalid_request_is_invalid_argument()
    {
        var ex = await Assert.ThrowsAsync<RpcException>(async () => await Client().GetParcelReferencePriceAsync(
            new GetParcelReferencePriceRequest { ParcelId = "khong-phai-uuid" }, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(StatusCode.InvalidArgument, ex.StatusCode);
    }

    [Fact]
    public async Task Public_land_price_lookup_returns_price_after_k()
    {
        using var response = await app.Client.GetAsync(
            "/api/v1/land-prices?zone_code=Z-01&land_type_code=ODT&effective_on=2026-06-01", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = (await response.Content.ReadFromJsonAsync<JsonObject>(TestContext.Current.CancellationToken))!["data"]!;
        Assert.Equal("Phường giả lập", (string?)data["zone"]!["admin_unit"]!["name"]);
        Assert.Equal(1.2m, (decimal)data["k_coefficient"]!);
        var positions = data["positions"]!.AsArray();
        Assert.Equal(2, positions.Count);
        Assert.Equal("position_1", (string?)positions[0]!["position_code"]);
        Assert.Equal(5_000_000, (long)positions[0]!["price_per_m2"]!);
        Assert.Equal(6_000_000, (long)positions[0]!["price_after_k_per_m2"]!);
        Assert.Contains("không phải giá thị trường", (string?)data["notice"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Public_zone_list_is_paged()
    {
        using var response = await app.Client.GetAsync(
            "/api/v1/land-prices/zones?admin_unit_code=" + TestData.Ward + "&effective_on=2027-02-01&page_size=1", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<JsonObject>(TestContext.Current.CancellationToken))!;
        Assert.Equal("Z-01", (string?)body["data"]![0]!["zone_code"]);
        Assert.Equal(1, (int)body["meta"]!["total_items"]!);
    }

    [Fact]
    public async Task Bad_query_parameter_is_validation_error()
    {
        using var response = await app.Client.GetAsync("/api/v1/land-prices/zones?admin_unit_code=99001&page_size=1000", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("VALIDATION_FAILED", await AdminPeriodTests.ErrorCodeAsync(response));
    }

    [Fact]
    public void Every_rest_route_is_declared_in_openapi()
    {
        var yaml = new YamlStream();
        using (var reader = File.OpenText(Path.Combine(RepoPaths.Contracts, "openapi", "pricing-service.openapi.yaml")))
        {
            yaml.Load(reader);
        }

        var paths = (YamlMappingNode)((YamlMappingNode)yaml.Documents[0].RootNode).Children[new YamlScalarNode("paths")];
        var declared = paths.Children.SelectMany(p => ((YamlMappingNode)p.Value).Children.Keys
                .Select(m => ((YamlScalarNode)m).Value!.ToUpperInvariant() + " " + ((YamlScalarNode)p.Key).Value))
            .ToHashSet(StringComparer.Ordinal);

        var routes = app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/v1/", StringComparison.Ordinal))
            .SelectMany(e => e.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()!.HttpMethods
                .Select(m => m + " " + e.RoutePattern.RawText!["/api/v1".Length..]))
            .ToList();

        Assert.NotEmpty(routes);
        Assert.All(routes, r => Assert.Contains(r, declared));
    }

    private PricingService.PricingServiceClient Client() => new(app.Channel);

    private static GetParcelReferencePriceRequest Request(Guid parcelId, CalendarDate day) =>
        new() { ParcelId = parcelId.ToString("D"), EffectiveOn = day };
}
