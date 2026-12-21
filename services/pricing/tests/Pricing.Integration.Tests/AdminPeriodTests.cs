using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;

namespace Gddd.Pricing.Integration.Tests;

/// <summary>Ban hành bảng giá kỳ mới qua REST (quyền config.land_price) và ghi kiểm toán qua outbox.</summary>
[Collection(PricingAppGroup.Name)]
public sealed class AdminPeriodTests(PricingAppFixture app)
{
    [Fact]
    public async Task Issuing_returns_201_with_period()
    {
        Assert.True(app.Issue2026!.StatusCode == HttpStatusCode.Created, CapturedLog.Dump());
        Assert.Equal(HttpStatusCode.Created, app.Issue2027!.StatusCode);
        var text = await app.Issue2027.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        OpenApiContract.AssertResponse("/admin/land-prices/periods", "post", 201, text);
        var body = JsonNode.Parse(text)!.AsObject();
        Assert.Equal("2027-01-01", (string?)body!["data"]!["period"]!["valid_from"]);
        Assert.Equal(1, (int)body["data"]!["k_coefficient_count"]!);
    }

    [Fact]
    public async Task New_period_closes_previous_instead_of_editing_it()
    {
        var periods = await GetAsync("/api/v1/admin/land-prices/periods");
        var items = periods["data"]!.AsArray();
        Assert.Equal(2, items.Count);
        Assert.Equal(2, (int)periods["meta"]!["total_items"]!);
        Assert.Equal("2027-01-01", (string?)items[0]!["valid_from"]);
        Assert.Null(items[0]!["valid_to"]);
        Assert.Equal("2026-01-01", (string?)items[1]!["valid_from"]);
        Assert.Equal("2027-01-01", (string?)items[1]!["valid_to"]);
        Assert.Equal(3, (int)items[1]!["price_row_count"]!);

        var ks = (await GetAsync("/api/v1/admin/k-coefficients"))["data"]!.AsArray();
        Assert.Equal(2, ks.Count);
        Assert.Equal(1.5m, (decimal)ks[0]!["coefficient"]!);
        Assert.Equal("2027-01-01", (string?)ks[1]!["valid_to"]);
    }

    [Fact]
    public async Task Export_returns_xlsx_of_effective_period()
    {
        using var response = await app.Client.GetAsync("/api/v1/land-prices/export", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", response.Content.Headers.ContentType?.MediaType);
        var bytes = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        Assert.True(bytes.Length > 4 && bytes[0] == (byte)'P' && bytes[1] == (byte)'K');
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes), System.IO.Compression.ZipArchiveMode.Read);
        using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var xml = await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.Contains("Tên kỳ", xml);
        Assert.Contains("Mã vùng", xml);
        Assert.Contains("Z-01", xml);
        Assert.Contains("Đường giả lập", xml);
        Assert.Contains("position_1", xml);
    }

    [Fact]
    public async Task Same_key_same_content_replays_without_new_write()
    {
        var before = await CountAuditEventsAsync();
        using var response = await app.IssueAsync(TestData.Period("Bảng giá giả lập 2027", "2027-01-01", 6_000_000, 1.5m), TestData.Key2027);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("true", response.Headers.GetValues("Idempotent-Replay").Single());
        Assert.Equal(before, await CountAuditEventsAsync());
    }

    [Fact]
    public async Task Same_key_other_content_is_rejected()
    {
        using var response = await app.IssueAsync(TestData.Period("Bảng giá giả lập 2027", "2027-01-01", 6_100_000, 1.5m), TestData.Key2027);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("IDEMPOTENCY_KEY_REUSED", await ErrorCodeAsync(response));
    }

    [Fact]
    public async Task Missing_idempotency_key_is_rejected()
    {
        using var response = await app.IssueAsync(TestData.Period("Kỳ giả lập", "2030-01-01", 1_000_000, 1m), key: null);
        Assert.Equal("IDEMPOTENCY_KEY_REQUIRED", await ErrorCodeAsync(response));
    }

    [Fact]
    public async Task Period_overlapping_current_one_is_rejected_and_nothing_is_written()
    {
        var before = await CountAuditEventsAsync();
        using var response = await app.IssueAsync(TestData.Period("Kỳ chồng lấn giả lập", "2026-06-01", 1_000_000, 1m), "kiem-thu-chong-lan");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonObject>(TestContext.Current.CancellationToken);
        Assert.Equal("VALIDATION_FAILED", (string?)body!["error"]!["code"]);
        Assert.Equal("overlaps_existing_period", (string?)body["error"]!["details"]![0]!["issue"]);
        Assert.Equal(before, await CountAuditEventsAsync());
        Assert.Equal(2, (int)(await GetAsync("/api/v1/admin/land-prices/periods"))["meta"]!["total_items"]!);
    }

    [Fact]
    public async Task Invalid_body_lists_field_errors()
    {
        var body = TestData.Period("Kỳ giả lập", "2030-13-01", -5, 0m);
        using var response = await app.IssueAsync(body, "kiem-thu-sai-du-lieu");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonObject>(TestContext.Current.CancellationToken);
        var fields = json!["error"]!["details"]!.AsArray().Select(d => (string?)d!["field"]).ToList();
        Assert.Contains("valid_from", fields);
        Assert.Contains("prices[0].price_per_m2", fields);
        Assert.Contains("k_coefficients[0].coefficient", fields);
    }

    [Fact]
    public async Task Without_token_is_401()
    {
        using var response = await app.Client.GetAsync("/api/v1/admin/land-prices/periods", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("AUTH_REQUIRED", await ErrorCodeAsync(response));
    }

    [Theory]
    [InlineData("0193b7c2-0000-7000-8000-0000000000a2")] // cán bộ xác thực, không có config.land_price
    [InlineData("0193b7c2-0000-7000-8000-0000000000a3")] // quản trị bị khoá
    public async Task Officer_without_permission_is_403(string officerId)
    {
        using var response = await app.IssueAsync(TestData.Period("Kỳ giả lập", "2030-01-01", 1_000_000, 1m), "kiem-thu-khong-quyen", Guid.Parse(officerId));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("PERMISSION_DENIED", await ErrorCodeAsync(response));
    }

    [Fact]
    public async Task Officer_unknown_to_identity_service_is_401()
    {
        using var response = await SendAdminGetAsync(PricingAppFixture.Bearer(Guid.Parse("0193b7c2-0000-7000-8000-0000000000ff")));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("AUTH_REQUIRED", await ErrorCodeAsync(response));
    }

    [Fact]
    public async Task Revoked_session_is_401()
    {
        using var response = await SendAdminGetAsync(PricingAppFixture.Bearer(TestData.AdminOfficer, sid: TestData.RevokedSidPrefix + "1"));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("AUTH_REQUIRED", await ErrorCodeAsync(response));
    }

    [Fact]
    public async Task Token_without_sid_or_officer_id_claim_is_accepted()
    {
        using var response = await SendAdminGetAsync(PricingAppFixture.Bearer(TestData.AdminOfficer, sid: null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Officer_id_claim_mismatch_is_401()
    {
        using var response = await SendAdminGetAsync(
            PricingAppFixture.Bearer(TestData.AdminOfficer, officerIdClaim: TestData.ClerkOfficer, includeOfficerIdClaim: true));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("AUTH_TOKEN_INVALID", await ErrorCodeAsync(response));
    }

    [Fact]
    public async Task Officer_id_claim_matching_is_accepted()
    {
        using var response = await SendAdminGetAsync(PricingAppFixture.Bearer(TestData.AdminOfficer, includeOfficerIdClaim: true));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Token_with_wrong_audience_is_401()
    {
        using var response = await SendAdminGetAsync(PricingAppFixture.Bearer(TestData.AdminOfficer, audience: "gddd-public-api"));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("AUTH_TOKEN_INVALID", await ErrorCodeAsync(response));
    }

    [Fact]
    public async Task Issuing_records_audit_in_outbox_in_same_transaction()
    {
        await using var connection = new NpgsqlConnection(app.Database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT actor_kind, actor_id, payload::text, actor_label FROM pricing.outbox_event WHERE event_name = 'audit.entry_recorded' ORDER BY created_at",
            connection);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var rows = new List<(string Kind, Guid Actor, JsonObject Payload, string Label)>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            rows.Add((reader.GetString(0), reader.GetGuid(1), JsonNode.Parse(reader.GetString(2))!.AsObject(), reader.GetString(3)));
        }

        // QT-AA1: nhãn hiển thị họ tên và tên vai trò, không phải officer:<uuid>.
        Assert.All(rows, r => Assert.Equal("Quản Trị Giả Lập (Quản trị hệ thống)", r.Label));

        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal("officer", r.Kind));
        Assert.All(rows, r => Assert.Equal(TestData.AdminOfficer, r.Actor));
        // Chọn theo nội dung, không theo thứ tự created_at (hai giao dịch có thể trùng mốc thời gian).
        var second = Assert.Single(rows, r => (string?)r.Payload["details"]?["valid_from"] == "2027-01-01").Payload;
        Assert.Equal("land_price.period_issue", (string?)second["action_code"]);
        Assert.All(rows, r => Assert.Equal("pricing-service", (string?)r.Payload["source_service"]));
        Assert.Equal("config_change", (string?)second["category"]);
        var closed = second["details"]!["closed_periods"]!.AsArray();
        Assert.Equal("2027-01-01", (string?)Assert.Single(closed)!["valid_to_new"]);
        Assert.Single(second["details"]!["closed_k_coefficients"]!.AsArray());
    }

    [Fact]
    public async Task Audit_event_is_relayed_to_kafka_and_matches_contract_schema()
    {
        var messages = await KafkaReader.ReadAsync(app.KafkaBootstrap, TestData.AuditTopic, expected: 2, TimeSpan.FromSeconds(60));
        Assert.Equal(2, messages.Count);
        foreach (var message in messages)
        {
            var result = EventSchemas.Evaluate("schemas/audit.entry_recorded.v1.schema.json", message);
            Assert.True(result.IsValid, EventSchemas.Describe(result));
        }
    }

    private async Task<HttpResponseMessage> SendAdminGetAsync(AuthenticationHeaderValue authorization)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/admin/land-prices/periods");
        request.Headers.Authorization = authorization;
        return await app.Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private async Task<JsonObject> GetAsync(string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = PricingAppFixture.Bearer(TestData.AdminOfficer);
        using var response = await app.Client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        OpenApiContract.AssertResponse(path.Split('?')[0]["/api/v1".Length..], "get", 200, text);
        return JsonNode.Parse(text)!.AsObject();
    }

    private async Task<long> CountAuditEventsAsync()
    {
        await using var connection = new NpgsqlConnection(app.Database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("SELECT count(*) FROM pricing.outbox_event", connection);
        return (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    /// <summary>Mã lỗi của phản hồi; thân lỗi được kiểm theo ErrorEnvelope của common.yaml.</summary>
    internal static async Task<string?> ErrorCodeAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using var doc = JsonDocument.Parse(text);
        var code = doc.RootElement.GetProperty("error").GetProperty("code").GetString();
        OpenApiContract.AssertError(text, code!);
        return code;
    }
}
