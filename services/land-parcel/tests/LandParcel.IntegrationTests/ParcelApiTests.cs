using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace LandParcel.IntegrationTests;

/// <summary>REST thửa đất: phạm vi theo phường xã, đường công khai, đường công dân, đối chiếu hợp đồng OpenAPI.</summary>
public sealed class ParcelApiTests(ServiceFixture fx)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(HttpStatusCode Status, string Body, JsonElement Root)> GetAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(new Uri(url, UriKind.Relative), Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        using var doc = JsonDocument.Parse(body.Length == 0 ? "{}" : body);
        return (response.StatusCode, body, doc.RootElement.Clone());
    }

    private static IEnumerable<string> Codes(JsonElement root) =>
        root.GetProperty("data").EnumerateArray().Select(p => p.GetProperty("parcel_code").GetString()!);

    [Fact]
    public async Task Officer_of_commune_A_sees_only_parcels_of_A()
    {
        var (status, body, root) = await GetAsync(fx.Officer(FakeOfficerAccess.OfficerTa), "/api/v1/admin/parcels?page_size=100");

        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse("/admin/parcels", "get", 200, body);
        var codes = Codes(root).ToList();
        Assert.Contains("GL-TA-001", codes);
        Assert.DoesNotContain(codes, c => c.StartsWith("GL-NK", StringComparison.Ordinal));
        Assert.All(root.GetProperty("data").EnumerateArray(),
            p => Assert.Equal("92TA", p.GetProperty("admin_unit").GetProperty("code").GetString()));
    }

    [Fact]
    public async Task Officer_of_commune_A_cannot_read_parcel_of_B_by_id_or_by_filter()
    {
        var officer = fx.Officer(FakeOfficerAccess.OfficerTa);
        var (status, body, _) = await GetAsync(officer, $"/api/v1/admin/parcels/{Seed.ParcelNk1:D}");
        Assert.Equal(HttpStatusCode.NotFound, status);
        OpenApiContract.AssertError(body, "NOT_FOUND");

        var (listStatus, listBody, root) = await GetAsync(officer, "/api/v1/admin/parcels?admin_unit_code=92NK");
        Assert.Equal(HttpStatusCode.OK, listStatus);
        OpenApiContract.AssertResponse("/admin/parcels", "get", 200, listBody);
        Assert.Empty(root.GetProperty("data").EnumerateArray());
        Assert.True(root.GetProperty("meta").GetProperty("scope_filtered").GetBoolean());
    }

    [Fact]
    public async Task Officer_of_B_reads_own_parcel_detail_with_owner()
    {
        var (status, body, root) = await GetAsync(fx.Officer(FakeOfficerAccess.OfficerNk), $"/api/v1/admin/parcels/{Seed.ParcelNk1:D}");

        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse("/admin/parcels/{id}", "get", 200, body);
        Assert.Equal("GL-NK-001", root.GetProperty("data").GetProperty("parcel_code").GetString());
        Assert.Contains("Giả Lập", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Officer_without_permission_or_inactive_account_is_denied()
    {
        var (status, body, _) = await GetAsync(fx.Officer(FakeOfficerAccess.OfficerNoPermission), "/api/v1/admin/parcels");
        Assert.Equal(HttpStatusCode.Forbidden, status);
        OpenApiContract.AssertError(body, "PERMISSION_DENIED");

        var (lockedStatus, lockedBody, _) = await GetAsync(fx.Officer(FakeOfficerAccess.OfficerLocked), "/api/v1/admin/parcels");
        Assert.Equal(HttpStatusCode.Forbidden, lockedStatus);
        OpenApiContract.AssertError(lockedBody, "PERMISSION_DENIED");
    }

    [Fact]
    public async Task Admin_path_requires_officer_token()
    {
        var (anonymous, body, _) = await GetAsync(fx.Client(), "/api/v1/admin/parcels");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous);
        OpenApiContract.AssertError(body, "AUTH_REQUIRED");

        // Token công dân không mở được cổng quản trị.
        var (citizen, _, _) = await GetAsync(fx.Citizen(Seed.CitizenOwnerTa1), "/api/v1/admin/parcels");
        Assert.Equal(HttpStatusCode.Unauthorized, citizen);
    }

    [Fact]
    public async Task Public_path_returns_only_public_columns()
    {
        var (status, body, root) = await GetAsync(fx.Client(), "/api/v1/parcels/GL-TA-001");

        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse("/parcels/{parcel_code}", "get", 200, body);
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            // Cột của view shared.public_land_parcel (tên phường xã, loại đất lấy từ danh mục công khai).
            "parcel_code", "map_sheet_no", "parcel_no", "admin_unit", "address_text", "land_type", "area_m2",
            "term_type", "planning_status", "trade_status", "centroid",
        };
        var keys = root.GetProperty("data").EnumerateObject().Select(p => p.Name).ToList();
        Assert.All(keys, k => Assert.Contains(k, allowed));
        Assert.DoesNotContain("Nguyễn", body, StringComparison.Ordinal);
        Assert.DoesNotContain("GL-CERT-001", body, StringComparison.Ordinal);
        Assert.DoesNotContain("0920", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Public_path_unknown_parcel_is_not_found()
    {
        var (status, body, _) = await GetAsync(fx.Client(), "/api/v1/parcels/KHONG-CO");
        Assert.Equal(HttpStatusCode.NotFound, status);
        OpenApiContract.AssertError(body, "NOT_FOUND");
    }

    [Fact]
    public async Task Citizen_sees_only_own_parcels()
    {
        var (status, body, root) = await GetAsync(fx.Citizen(Seed.CitizenOwnerTa1), "/api/v1/me/parcels");
        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse("/me/parcels", "get", 200, body);
        Assert.Equal(["GL-TA-001"], Codes(root));
        Assert.True(root.GetProperty("meta").GetProperty("ilis_available").GetBoolean()); // gateway giả lập mặc định: đầu nối dùng được

        var (detail, detailBody, _) = await GetAsync(fx.Citizen(Seed.CitizenOwnerTa1), "/api/v1/me/parcels/GL-TA-001");
        Assert.Equal(HttpStatusCode.OK, detail);
        OpenApiContract.AssertResponse("/me/parcels/{parcel_code}", "get", 200, detailBody);

        var (other, _, _) = await GetAsync(fx.Citizen(Seed.CitizenOther), "/api/v1/me/parcels/GL-TA-001");
        Assert.Equal(HttpStatusCode.NotFound, other);
    }

    private static async Task<(HttpStatusCode Status, string Body, JsonElement Root, System.Net.Http.Headers.HttpResponseHeaders Headers)> PostAsync(
        HttpClient client, string url, string json, string? idempotencyKey)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(url, UriKind.Relative))
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        using var response = await client.SendAsync(request, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        using var doc = JsonDocument.Parse(body.Length == 0 ? "{}" : body);
        return (response.StatusCode, body, doc.RootElement.Clone(), response.Headers);
    }

    [Fact]
    public async Task Citizen_reconcile_request_is_queued_once_per_idempotency_key()
    {
        const string Url = "/api/v1/me/parcels/reconcile-request";
        const string Body = """{"certificate_no":"CS 000777 (giả lập)","admin_unit_code":"92TA","note":"Không thấy thửa trong danh sách (giả lập)"}""";
        var citizen = fx.Citizen(Seed.CitizenOther);
        var key = Guid.NewGuid().ToString("D");

        var (status, body, root, _) = await PostAsync(citizen, Url, Body, key);
        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse("/me/parcels/reconcile-request", "post", 200, body);
        var requestId = Guid.Parse(root.GetProperty("data").GetProperty("request_id").GetString()!);
        Assert.Equal("open", root.GetProperty("data").GetProperty("status").GetString());
        Assert.Equal(LandParcel.Application.Commands.ReconcileRequestCommands.IdFor(Seed.CitizenOther, key), requestId);
        var sent = fx.Grpc.Ilis.Received[requestId];
        Assert.Equal("CS 000777 (giả lập)", sent.CertificateNo);
        Assert.Equal(Seed.CitizenOther.ToString("D"), sent.CitizenId);
        Assert.Equal("92TA", sent.AdminUnitCode);
        Assert.False(sent.HasMapSheetNo); // không khai thì vắng mặt
        Assert.False(sent.HasParcelNo);
        Assert.Equal(
            LandParcel.Application.Commands.ReconcileRequestCommands.PayloadSha256(
                LandParcel.Application.Commands.ReconcileRequestCommands.Parse(System.Text.Json.Nodes.JsonNode.Parse(Body)!.AsObject())),
            sent.PayloadSha256.ToByteArray());

        // Cùng khoá, cùng thân: phát lại. Cùng khoá, thân khác: IDEMPOTENCY_KEY_REUSED.
        var (again, _, againRoot, headers) = await PostAsync(citizen, Url, Body, key);
        Assert.Equal(HttpStatusCode.OK, again);
        Assert.Equal(requestId.ToString("D"), againRoot.GetProperty("data").GetProperty("request_id").GetString());
        Assert.Equal("true", headers.GetValues("Idempotent-Replay").Single());
        var (reused, reusedBody, _, _) = await PostAsync(citizen, Url, """{"certificate_no":"CS 000778 (giả lập)"}""", key);
        Assert.Equal(HttpStatusCode.Conflict, reused);
        OpenApiContract.AssertError(reusedBody, "IDEMPOTENCY_KEY_REUSED");

        // Thiếu khoá, trường lạ, phường xã không hiện hành, cán bộ gọi: bị chặn.
        var (noKey, noKeyBody, _, _) = await PostAsync(citizen, Url, Body, null);
        Assert.Equal(HttpStatusCode.BadRequest, noKey);
        OpenApiContract.AssertError(noKeyBody, "IDEMPOTENCY_KEY_REQUIRED");
        var (extra, extraBody, _, _) = await PostAsync(citizen, Url, """{"certificate_no":"x","cccd_image":"y"}""", Guid.NewGuid().ToString("D"));
        Assert.Equal(HttpStatusCode.BadRequest, extra);
        OpenApiContract.AssertResponse("/me/parcels/reconcile-request", "post", 400, extraBody);
        Assert.Contains("unknown_field", extraBody, StringComparison.Ordinal);
        var (legacy, legacyBody, _, _) = await PostAsync(citizen, Url, """{"certificate_no":"x","admin_unit_code":"92L03"}""", Guid.NewGuid().ToString("D"));
        Assert.Equal(HttpStatusCode.BadRequest, legacy);
        Assert.Contains("admin_unit_code", legacyBody, StringComparison.Ordinal);
        var (officer, _, _, _) = await PostAsync(fx.Officer(FakeOfficerAccess.OfficerTa), Url, Body, Guid.NewGuid().ToString("D"));
        Assert.Equal(HttpStatusCode.Unauthorized, officer);

        // Gateway không ghi được: 502 INTEGRATION_UNAVAILABLE, không trả request_id (QT-P5).
        var (down, downBody, _, _) = await PostAsync(citizen, Url,
            $$"""{"certificate_no":"{{FakeIlisService.UnavailableCertificate}}"}""", Guid.NewGuid().ToString("D"));
        Assert.Equal(HttpStatusCode.BadGateway, down);
        OpenApiContract.AssertResponse("/me/parcels/reconcile-request", "post", 502, downBody);
        OpenApiContract.AssertError(downBody, "INTEGRATION_UNAVAILABLE");
    }

    [Fact]
    public async Task Citizen_parcel_list_meta_reports_ilis_connector_state_from_gateway()
    {
        var ilis = fx.Grpc.Ilis;
        var citizen = fx.Citizen(Seed.CitizenOwnerTa1);
        try
        {
            // Đầu nối dùng được: available và last_success_at lấy nguyên từ GetIlisAvailability.
            ilis.AvailabilityMode = FakeIlisAvailabilityMode.Available;
            var (okStatus, okBody, ok) = await GetAsync(citizen, "/api/v1/me/parcels");
            Assert.Equal(HttpStatusCode.OK, okStatus);
            OpenApiContract.AssertResponse("/me/parcels", "get", 200, okBody);
            Assert.True(ok.GetProperty("meta").GetProperty("ilis_available").GetBoolean());
            Assert.Equal(ilis.LastSuccessAt, ok.GetProperty("meta").GetProperty("ilis_synced_at").GetDateTimeOffset());

            // Đầu nối hỏng: false, mốc thành công gần nhất vẫn theo gateway; danh sách vẫn đọc từ bản sao.
            ilis.AvailabilityMode = FakeIlisAvailabilityMode.Down;
            var (_, _, down) = await GetAsync(citizen, "/api/v1/me/parcels");
            Assert.False(down.GetProperty("meta").GetProperty("ilis_available").GetBoolean());
            Assert.Equal(ilis.LastSuccessAt, down.GetProperty("meta").GetProperty("ilis_synced_at").GetDateTimeOffset());
            Assert.Equal(["GL-TA-001"], Codes(down));

            // Không gọi được gateway: false và null (QT-P6), không suy ra từ bản sao; danh sách vẫn trả 200.
            ilis.AvailabilityMode = FakeIlisAvailabilityMode.Unreachable;
            var (unreachableStatus, unreachableBody, unreachable) = await GetAsync(citizen, "/api/v1/me/parcels");
            Assert.Equal(HttpStatusCode.OK, unreachableStatus);
            OpenApiContract.AssertResponse("/me/parcels", "get", 200, unreachableBody);
            Assert.False(unreachable.GetProperty("meta").GetProperty("ilis_available").GetBoolean());
            // Quy ước chung của service (WhenWritingNull): trường null không xuất hiện; không có mốc nào được bịa.
            Assert.True(!unreachable.GetProperty("meta").TryGetProperty("ilis_synced_at", out var syncedAt) || syncedAt.ValueKind == JsonValueKind.Null);
            Assert.Equal(["GL-TA-001"], Codes(unreachable));
        }
        finally
        {
            ilis.AvailabilityMode = FakeIlisAvailabilityMode.Available;
        }
    }

    [Fact]
    public async Task Spatial_filters_find_parcels_by_point_radius_bbox_and_boundary()
    {
        var city = fx.Officer(FakeOfficerAccess.OfficerCity);
        var (s1, b1, near) = await GetAsync(city, "/api/v1/admin/parcels?lon=105.78005&lat=10.03005&radius_m=50");
        Assert.Equal(HttpStatusCode.OK, s1);
        OpenApiContract.AssertResponse("/admin/parcels", "get", 200, b1);
        Assert.Equal(["GL-TA-001"], Codes(near));

        var (_, _, box) = await GetAsync(city, "/api/v1/admin/parcels?bbox=105.79,10.02,105.81,10.04");
        Assert.Equal(["GL-NK-001"], Codes(box));

        var (_, _, within) = await GetAsync(city, "/api/v1/admin/parcels?within_admin_unit=92TA");
        Assert.Equal(["GL-TA-001"], Codes(within));

        var (bad, badBody, _) = await GetAsync(city, "/api/v1/admin/parcels?bbox=1,2,3");
        Assert.Equal(HttpStatusCode.BadRequest, bad);
        OpenApiContract.AssertError(badBody, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task Unknown_sort_is_rejected()
    {
        var (status, body, _) = await GetAsync(fx.Officer(FakeOfficerAccess.OfficerTa), "/api/v1/admin/parcels?sort=owner_name");
        Assert.Equal(HttpStatusCode.BadRequest, status);
        OpenApiContract.AssertError(body, "VALIDATION_SORT_NOT_ALLOWED");
    }

    [Fact]
    public async Task Map_clusters_group_public_parcels_by_ward()
    {
        var (status, body, root) = await GetAsync(fx.Client(), "/api/v1/map/clusters?bbox=105.7,10.0,105.9,10.1&zoom=12");
        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse("/map/clusters", "get", 200, body);
        Assert.True(root.GetProperty("meta").GetProperty("total_in_viewport").GetInt32() >= 2);

        var (missing, missingBody, _) = await GetAsync(fx.Client(), "/api/v1/map/clusters?bbox=105.7,10.0,105.9,10.1");
        Assert.Equal(HttpStatusCode.BadRequest, missing);
        OpenApiContract.AssertResponse("/map/clusters", "get", 400, missingBody);
    }

    [Fact]
    public async Task Health_and_readiness()
    {
        var client = fx.Client();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/healthz", UriKind.Relative), Ct)).StatusCode);
        var ready = await client.GetFromJsonAsync<JsonElement>(new Uri("/readyz", UriKind.Relative), Ct);
        Assert.Equal("ready", ready.GetProperty("status").GetString());
    }
}
