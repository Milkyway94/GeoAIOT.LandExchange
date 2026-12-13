using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gddd.Landparcel.V1;
using Grpc.Core;
using Grpc.Net.Client;

namespace LandParcel.IntegrationTests;

/// <summary>Danh mục hành chính có phiên bản, tra địa chỉ cũ, xác nhận đơn vị, gRPC.</summary>
public sealed class AdminUnitApiTests(ServiceFixture fx)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(HttpStatusCode Status, string Body, JsonElement Root)> SendAsync(HttpClient client, HttpMethod method, string url, object? body = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(url, UriKind.Relative));
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        using var response = await client.SendAsync(request, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        using var doc = JsonDocument.Parse(text.Length == 0 ? "{}" : text);
        return (response.StatusCode, text, doc.RootElement.Clone());
    }

    [Fact]
    public async Task Legacy_code_split_into_two_units_requires_officer_confirmation()
    {
        var (status, body, root) = await SendAsync(fx.Officer(FakeOfficerAccess.OfficerTa), HttpMethod.Get,
            "/api/v1/admin/admin-units/mappings/resolve?q=92L03&document_date=2015-05-02");

        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse("/admin/admin-units/mappings/resolve", "get", 200, body);
        var data = root.GetProperty("data");
        Assert.True(data.GetProperty("requires_officer_confirmation").GetBoolean());
        Assert.Equal(["92NK", "92PD"], data.GetProperty("candidates").EnumerateArray()
            .Select(c => c.GetProperty("current_unit").GetProperty("code").GetString()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Merged_legacy_code_resolves_to_one_current_unit_by_name()
    {
        var (status, body, root) = await SendAsync(fx.Officer(FakeOfficerAccess.OfficerTa), HttpMethod.Get,
            "/api/v1/admin/admin-units/mappings/resolve?q=" + Uri.EscapeDataString("Phường Cũ Một"));

        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse("/admin/admin-units/mappings/resolve", "get", 200, body);
        var candidate = Assert.Single(root.GetProperty("data").GetProperty("candidates").EnumerateArray());
        Assert.Equal("92TA", candidate.GetProperty("current_unit").GetProperty("code").GetString());
        Assert.False(root.GetProperty("data").GetProperty("requires_officer_confirmation").GetBoolean());
    }

    [Fact]
    public async Task Current_units_and_versions_have_no_district()
    {
        var officer = fx.Officer(FakeOfficerAccess.OfficerTa);
        var (status, body, root) = await SendAsync(officer, HttpMethod.Get, "/api/v1/admin/admin-units?page_size=100");
        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse("/admin/admin-units", "get", 200, body);
        var levels = root.GetProperty("data").EnumerateArray().Select(u => u.GetProperty("level").GetString()).Distinct().ToList();
        Assert.All(levels, l => Assert.Contains(l, new[] { "ward", "commune" }));
        Assert.DoesNotContain(root.GetProperty("data").EnumerateArray(), u => u.GetProperty("code").GetString() == "92L01");

        var (vStatus, vBody, versions) = await SendAsync(officer, HttpMethod.Get, "/api/v1/admin/admin-units/versions?valid_on=2020-01-01&page_size=100");
        Assert.Equal(HttpStatusCode.OK, vStatus);
        OpenApiContract.AssertResponse("/admin/admin-units/versions", "get", 200, vBody);
        var codes = versions.GetProperty("data").EnumerateArray().Select(u => u.GetProperty("code").GetString()).ToList();
        Assert.Contains("92L01", codes);
        Assert.DoesNotContain("92TA", codes);
    }

    [Fact]
    public async Task Mapping_list_is_scoped_by_new_unit()
    {
        var (status, body, root) = await SendAsync(fx.Officer(FakeOfficerAccess.OfficerTa), HttpMethod.Get, "/api/v1/admin/admin-units/mappings");
        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse("/admin/admin-units/mappings", "get", 200, body);
        Assert.NotEmpty(root.GetProperty("data").EnumerateArray());
        Assert.All(root.GetProperty("data").EnumerateArray(), m => Assert.Equal("92TA", m.GetProperty("current_unit").GetProperty("code").GetString()));
    }

    [Fact]
    public async Task Officer_confirms_admin_unit_with_audit_and_ledger_record()
    {
        var city = fx.Officer(FakeOfficerAccess.OfficerCity);
        var (bad, badBody, _) = await SendAsync(city, HttpMethod.Post, $"/api/v1/admin/parcels/{Seed.ParcelLegacyConfirm:D}/confirm-admin-unit",
            new { admin_unit_code = "92TA", note = "Đối chiếu hồ sơ giả lập" });
        Assert.Equal(HttpStatusCode.BadRequest, bad);
        OpenApiContract.AssertError(badBody, "VALIDATION_FAILED");

        var (status, body, root) = await SendAsync(city, HttpMethod.Post, $"/api/v1/admin/parcels/{Seed.ParcelLegacyConfirm:D}/confirm-admin-unit",
            new { admin_unit_code = "92PD", note = "Đối chiếu tờ bản đồ giả lập" });
        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse("/admin/parcels/{id}/confirm-admin-unit", "post", 200, body);
        Assert.Equal("92PD", root.GetProperty("data").GetProperty("admin_unit").GetProperty("code").GetString());

        Assert.Equal("confirmed", await fx.ScalarAsync<string>(
            "SELECT address_resolution_status FROM shared.land_parcel WHERE id = @id", ("id", Seed.ParcelLegacyConfirm)));
        var audit = await fx.ScalarAsync<string>(
            "SELECT payload::text FROM land_parcel.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = 'parcel.confirm_admin_unit'");
        Assert.NotNull(audit);
        using var doc = JsonDocument.Parse(audit);
        Assert.Equal("data_edit", doc.RootElement.GetProperty("category").GetString());
        Assert.Equal("immediate", doc.RootElement.GetProperty("anchor_mode").GetString());
        Assert.Equal("legal_data_change", doc.RootElement.GetProperty("ledger_record").GetProperty("record_type").GetString());
    }

    [Fact]
    public async Task Mapping_import_only_adds_new_rows_and_is_idempotent()
    {
        var city = fx.Officer(FakeOfficerAccess.OfficerCity);
        var file = new { _note = "Dữ liệu giả lập", mappings = new[] { new { old_unit_code = "92L02", new_unit_code = "92NK", is_ambiguous = true, effective_date = "2025-07-01" } } };

        async Task<(HttpStatusCode, string, JsonElement)> ImportAsync()
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/v1/admin/admin-units/mappings/import", UriKind.Relative))
            {
                Content = JsonContent.Create(file),
            };
            request.Headers.Add("Idempotency-Key", "import-test-1");
            using var response = await city.SendAsync(request, Ct);
            var text = await response.Content.ReadAsStringAsync(Ct);
            return (response.StatusCode, text, JsonDocument.Parse(text).RootElement.Clone());
        }

        var (s1, b1, first) = await ImportAsync();
        Assert.Equal(HttpStatusCode.OK, s1);
        OpenApiContract.AssertResponse("/admin/admin-units/mappings/import", "post", 200, b1);
        Assert.Equal(1, first.GetProperty("data").GetProperty("mappings_inserted").GetInt32());
        var (_, _, second) = await ImportAsync();
        Assert.Equal(0, second.GetProperty("data").GetProperty("mappings_inserted").GetInt32());
        Assert.Equal(1, second.GetProperty("data").GetProperty("mappings_unchanged").GetInt32());

        var (noKey, noKeyBody, _) = await SendAsync(city, HttpMethod.Post, "/api/v1/admin/admin-units/mappings/import", file);
        Assert.Equal(HttpStatusCode.BadRequest, noKey);
        OpenApiContract.AssertError(noKeyBody, "IDEMPOTENCY_KEY_REQUIRED");
    }

    [Fact]
    public async Task Catalog_import_never_edits_an_existing_unit()
    {
        // Tệp mẫu (giả lập) đặt tên 92TA khác bản đã nạp: phải từ chối cả tệp, không sửa bản ghi.
        var path = Path.Combine(Gddd.Testing.RepoPaths.Root, "services", "land-parcel", "data", "admin-units.sample.json");
        await using var stream = File.OpenRead(path);
        var file = await JsonSerializer.DeserializeAsync(stream, LandParcel.Application.Commands.CatalogJsonContext.Default.CatalogFile, Ct);
        Assert.NotNull(file);
        Assert.Contains("GIẢ LẬP", file.Note, StringComparison.Ordinal);

        var scopes = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<Microsoft.Extensions.DependencyInjection.IServiceScopeFactory>(fx.Factory.Services);
        await using var scope = LandParcel.Infrastructure.SystemScopes.Create(scopes, "admin-unit-import");
        var commands = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<LandParcel.Application.Commands.AdminUnitCommands>(scope.ServiceProvider);
        var ex = await Assert.ThrowsAsync<Gddd.Errors.GdddException>(() => commands.ImportAsync(file, Ct));
        Assert.Equal("CONFLICT_DUPLICATE", ex.Code);
        Assert.Equal("Phường Tân An (giả lập)", await fx.ScalarAsync<string>("SELECT name FROM land_parcel.admin_unit WHERE code = '92TA'"));
    }

    [Fact]
    public async Task Database_rejects_direct_edit_of_admin_unit()
    {
        // Ràng buộc 2: kể cả tài khoản service cũng không sửa được tên đơn vị (trigger guard_admin_unit_version).
        await using var connection = new Npgsql.NpgsqlConnection(fx.ServiceConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new Npgsql.NpgsqlCommand("UPDATE land_parcel.admin_unit SET name = 'Sửa trực tiếp' WHERE code = '92NK'", connection);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
    }

    [Fact]
    public async Task Officer_without_resolve_permission_cannot_confirm()
    {
        var (status, body, _) = await SendAsync(fx.Officer(FakeOfficerAccess.OfficerNk), HttpMethod.Post,
            $"/api/v1/admin/parcels/{Seed.ParcelLegacyLookup:D}/confirm-admin-unit", new { admin_unit_code = "92NK", note = "Giả lập" });
        Assert.Equal(HttpStatusCode.Forbidden, status);
        OpenApiContract.AssertError(body, "PERMISSION_DENIED");
    }

    [Fact]
    public async Task Address_resolution_queue_lists_parcels_needing_confirmation()
    {
        var city = fx.Officer(FakeOfficerAccess.OfficerCity);
        var (status, body, root) = await SendAsync(city, HttpMethod.Get, "/api/v1/admin/parcels/address-resolution");
        Assert.Equal(HttpStatusCode.OK, status);
        OpenApiContract.AssertResponse("/admin/parcels/address-resolution", "get", 200, body);
        var data = root.GetProperty("data");
        Assert.All(data.GetProperty("items").EnumerateArray(),
            p => Assert.NotEqual("confirmed", p.GetProperty("address_resolution_status").GetString()));
        Assert.True(data.GetProperty("count_by_status").GetProperty("auto_matched").GetInt32() >= 1); // khác confirmed: có cả auto_matched
        Assert.Equal(data.GetProperty("items").GetArrayLength(), Math.Min(root.GetProperty("meta").GetProperty("total_items").GetInt32(), 20));

        // Lọc theo address_resolution_status.
        var (filtered, filteredBody, filteredRoot) = await SendAsync(city, HttpMethod.Get, "/api/v1/admin/parcels/address-resolution?address_resolution_status=auto_matched");
        Assert.Equal(HttpStatusCode.OK, filtered);
        OpenApiContract.AssertResponse("/admin/parcels/address-resolution", "get", 200, filteredBody);
        var items = filteredRoot.GetProperty("data").GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(items, p => p.GetProperty("parcel_code").GetString() == "GL-NK-003");
        Assert.All(items, p => Assert.Equal("auto_matched", p.GetProperty("address_resolution_status").GetString()));

        var (invalid, invalidBody, _) = await SendAsync(city, HttpMethod.Get, "/api/v1/admin/parcels/address-resolution?address_resolution_status=confirmed");
        Assert.Equal(HttpStatusCode.BadRequest, invalid);
        OpenApiContract.AssertResponse("/admin/parcels/address-resolution", "get", 400, invalidBody);

        // Quyền parcel.admin_unit.resolve (contracts, task T2.C3).
        var (denied, deniedBody, _) = await SendAsync(fx.Officer(FakeOfficerAccess.OfficerReceivingTa), HttpMethod.Get, "/api/v1/admin/parcels/address-resolution");
        Assert.Equal(HttpStatusCode.Forbidden, denied);
        OpenApiContract.AssertError(deniedBody, "PERMISSION_DENIED");
    }

    [Fact]
    public async Task Grpc_lookup_by_legacy_admin_unit_returns_parcels_and_restrictions_owners_status()
    {
        using var channel = GrpcChannel.ForAddress(fx.Factory.Server.BaseAddress, new GrpcChannelOptions { HttpHandler = fx.Factory.Server.CreateHandler() });
        var client = new LandParcelService.LandParcelServiceClient(channel);

        var byLocation = await client.GetParcelByLocationAsync(
            new GetParcelByLocationRequest { MapSheetNo = "7", ParcelNo = "21", AdminUnitCode = "92L03" }, cancellationToken: Ct);
        Assert.Equal("92L03", byLocation.RequestedAdminUnit.Code);
        Assert.Equal(AdminUnitStatus.Dissolved, byLocation.RequestedAdminUnit.Status);
        Assert.Equal("GL-NK-003", Assert.Single(byLocation.Parcels).ParcelCode);

        var parcel = await client.GetParcelAsync(new GetParcelRequest { ParcelId = Seed.ParcelTa1.ToString("D") }, cancellationToken: Ct);
        Assert.Equal("125.40", parcel.Parcel.AreaM2);
        Assert.Equal("GL-CERT-001", Assert.Single(parcel.Certificates).CertificateNo);

        var owners = await client.ListParcelOwnersAsync(new ListParcelOwnersRequest { ParcelId = Seed.ParcelTa1.ToString("D") }, cancellationToken: Ct);
        Assert.Equal(Seed.CitizenOwnerTa1.ToString("D"), Assert.Single(owners.Owners).CitizenId);

        var status = await client.GetParcelTradeStatusAsync(new GetParcelTradeStatusRequest { ParcelId = Seed.ParcelNk1.ToString("D") }, cancellationToken: Ct);
        Assert.Equal(ParcelTradeStatus.Tradable, status.TradeStatus);

        Assert.Empty((await client.ListActiveRestrictionsAsync(new ListActiveRestrictionsRequest { ParcelId = Seed.ParcelNk1.ToString("D") }, cancellationToken: Ct)).Restrictions);

        var unit = await client.GetAdminUnitAsync(new GetAdminUnitRequest { Code = "92L03" }, cancellationToken: Ct);
        Assert.Equal(["92NK", "92PD"], unit.SuccessorMappings.Select(m => m.NewUnitCode));
        Assert.All(unit.SuccessorMappings, m => Assert.True(m.IsAmbiguous));

        var missing = await Assert.ThrowsAsync<RpcException>(async () =>
            await client.GetParcelAsync(new GetParcelRequest { ParcelId = Guid.CreateVersion7().ToString("D") }, cancellationToken: Ct));
        Assert.Equal(StatusCode.NotFound, missing.StatusCode);
        var invalid = await Assert.ThrowsAsync<RpcException>(async () =>
            await client.GetParcelAsync(new GetParcelRequest { ParcelId = "khong-phai-uuid" }, cancellationToken: Ct));
        Assert.Equal(StatusCode.InvalidArgument, invalid.StatusCode);
    }
}
