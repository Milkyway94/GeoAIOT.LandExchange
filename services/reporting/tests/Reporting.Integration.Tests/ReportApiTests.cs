using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Gddd.Reporting.Integration.Tests;

[Collection(ReportingAppGroup.Name)]
public sealed class ReportApiTests(ReportingAppFixture app)
{
    private const string Period = "period_from=2026-11-01&period_to=2026-11-30";

    private async Task<JsonNode> GetOkAsync(string path, string query, Guid? officer)
    {
        using var response = await app.SendAsync(HttpMethod.Get, "/api/v1" + path + "?" + query, officer);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {body}\n{CapturedLog.Dump()}");
        OpenApiContract.AssertResponse(path, "get", 200, body);
        return JsonNode.Parse(body)!;
    }

    [Fact]
    public async Task Dashboard_counts_follow_data_scope_at_query_layer()
    {
        var city = await GetOkAsync("/admin/dashboard", Period, TestData.StatsCity);
        Assert.Equal(4, city["data"]!["case_count"]!.GetValue<long>());
        Assert.Equal(1, city["data"]!["previous_case_count"]!.GetValue<long>());
        Assert.Equal(1_200_000_000, city["data"]!["total_value_vnd"]!.GetValue<long>());
        Assert.Equal(1, city["data"]!["overdue_case_count"]!.GetValue<long>());
        // CẦN CHỐT T4.1-AVG-PROCESSING, T4.1-USER-COUNT: chưa chốt thì null, không bịa số.
        Assert.Null(city["data"]!["avg_processing_days"]);
        Assert.Null(city["data"]!["user_count"]);

        // Luật 10: cán bộ phường chỉ thấy hồ sơ phường mình.
        var ward = await GetOkAsync("/admin/dashboard", Period, TestData.StatsWard);
        Assert.Equal(3, ward["data"]!["case_count"]!.GetValue<long>());

        // Luật 9: system_admin không có địa bàn, không thấy số liệu hồ sơ nào kể cả khi có report.read.
        var admin = await GetOkAsync("/admin/dashboard", Period, TestData.Admin);
        Assert.Equal(0, admin["data"]!["case_count"]!.GetValue<long>());
        Assert.Equal(0, admin["data"]!["digitization"]!["digitized_parcel_count"]!.GetValue<long>());
    }

    [Fact]
    public async Task By_admin_unit_lists_only_units_in_scope_and_keeps_rejected_returned_apart()
    {
        var ward = await GetOkAsync("/admin/reports/by-admin-unit", Period, TestData.StatsWard);
        var codes = ward["data"]!.AsArray().Select(r => r!["admin_unit"]!["code"]!.GetValue<string>()).ToList();
        Assert.Equal([TestData.WardA], codes);

        var types = await GetOkAsync("/admin/reports/by-case-type", Period, TestData.StatsCity);
        var items = types["data"]!["items"]!.AsArray();
        var transfer = items.Single(r => r!["case_type"]!.GetValue<string>() == "transfer")!;
        var gift = items.Single(r => r!["case_type"]!.GetValue<string>() == "gift")!;
        Assert.Equal(0, transfer["rejected_count"]!.GetValue<long>());
        Assert.Equal(1, transfer["returned_count"]!.GetValue<long>());
        Assert.Equal(1, gift["rejected_count"]!.GetValue<long>());
        Assert.Equal(0, gift["returned_count"]!.GetValue<long>());
    }

    [Fact]
    public async Task By_admin_unit_groups_by_legacy_province()
    {
        var body = await GetOkAsync("/admin/reports/by-admin-unit", Period + "&group_by=legacy_province", TestData.StatsCity);
        var rows = body["data"]!.AsArray();
        Assert.Contains(rows, r => r!["legacy_province"]?["code"]?.GetValue<string>() == TestData.LegacyProvince
            || r!["legacy_province_code"]?.GetValue<string>() == TestData.LegacyProvince);
    }

    [Fact]
    public async Task Article55_reports_exactly_four_conditions()
    {
        var body = await GetOkAsync("/admin/reports/article55-pass-rate", Period, TestData.StatsCity);
        var conditions = body["data"]!["conditions"]!.AsArray().Select(r => r!["condition_code"]!.GetValue<string>()).ToList();
        Assert.Equal(["has_certificate", "no_dispute", "no_seizure", "within_term"], conditions);
    }

    [Fact]
    public async Task Case_volume_revenue_and_processing_time_match_contract()
    {
        await GetOkAsync("/admin/reports/case-volume", Period, TestData.StatsCity);
        var revenue = await GetOkAsync("/admin/reports/revenue", Period, TestData.StatsCity);
        Assert.Contains("5000000", revenue.ToJsonString(), StringComparison.Ordinal);
        await GetOkAsync("/admin/reports/processing-time", "from=2026-11-01&to=2026-11-30", TestData.StatsCity);
    }

    [Fact]
    public async Task Processing_time_for_unit_outside_scope_is_denied()
    {
        using var response = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/reports/processing-time?from=2026-11-01&to=2026-11-30&admin_unit_code=" + TestData.WardB, TestData.StatsWard);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        OpenApiContract.AssertError(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "DATA_SCOPE_DENIED");
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized, "AUTH_REQUIRED")]
    [InlineData("0193b7c2-0000-7000-8000-0000000000d5", HttpStatusCode.Forbidden, "PERMISSION_DENIED")]
    [InlineData("0193b7c2-0000-7000-8000-0000000000d6", HttpStatusCode.Unauthorized, "AUTH_REQUIRED")]
    public async Task Permission_is_checked_inside_the_service(string? officer, HttpStatusCode expected, string code)
    {
        using var response = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/dashboard?" + Period, officer is null ? null : Guid.Parse(officer));
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(expected == response.StatusCode, body);
        OpenApiContract.AssertError(body, code);
    }

    [Fact]
    public async Task Revoked_session_is_rejected()
    {
        using var response = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/dashboard?" + Period, null,
            configure: r => r.Headers.Authorization = ReportingAppFixture.Bearer(TestData.StatsCity, sid: "revoked-1"));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Missing_period_and_unknown_sort_are_validation_errors()
    {
        using var missing = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/reports/case-volume", TestData.StatsCity);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        using var sort = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/reports/by-admin-unit?" + Period + "&sort=citizen_name", TestData.StatsCity);
        Assert.Equal(HttpStatusCode.BadRequest, sort.StatusCode);
        OpenApiContract.AssertError(await sort.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "VALIDATION_SORT_NOT_ALLOWED");
    }

    [Fact]
    public async Task Report_queries_are_audited_through_outbox()
    {
        await GetOkAsync("/admin/reports/case-volume", Period + "&case_type=gift", TestData.StatsCity);
        await using var connection = new NpgsqlConnection(app.Database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM reporting.outbox_event WHERE payload::text LIKE '%report.query%' AND actor_id = @actor", connection);
        command.Parameters.AddWithValue("actor", TestData.StatsCity);
        Assert.True((long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))! >= 1);
    }

    [Fact]
    public async Task Public_market_prices_and_digitization_are_anonymous_and_contain_no_case_keys()
    {
        var prices = await GetOkAsync("/market-prices", "admin_unit_code=GL001&land_type_code=ODT&period_from=2026-11-01&period_to=2026-11-30&recent_limit=5", null);
        Assert.DoesNotContain(ClickHouseSeed.Case1, prices.ToJsonString(), StringComparison.Ordinal);
        Assert.Contains("10000000", prices.ToJsonString(), StringComparison.Ordinal);

        var coverage = await GetOkAsync("/digitization-coverage", string.Empty, null);
        Assert.Contains("GL001", coverage.ToJsonString(), StringComparison.Ordinal);

        using var csv = await app.SendAsync(HttpMethod.Get, "/api/v1/market-prices/export?admin_unit_code=GL001&period_from=2026-11-01&period_to=2026-11-30", null);
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
    }
}
