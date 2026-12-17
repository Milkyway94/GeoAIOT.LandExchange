using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Confluent.Kafka;
using Gddd.Landparcel.V1;
using Grpc.Net.Client;
using LandParcel.Application;
using LandParcel.Application.Commands;
using LandParcel.Domain;
using LandParcel.Infrastructure;
using LandParcel.Infrastructure.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace LandParcel.IntegrationTests;

/// <summary>
/// sync.error_resolved (QT-I6): hệ quả trên bản sao theo hành động của cán bộ (QT-I2 cập nhật theo iLIS, QT-I3
/// gán phường xã, QT-I4 mở khoá), mỗi hệ quả ghi kiểm toán kèm ghi mốc legal_data_change qua outbox; khử trùng theo
/// event_id. SetParcelCaseHold (QT-R8) và parcel.trade_status_changed đúng schema. Đăng nhập theo sub và sid.
/// </summary>
public sealed class SyncResolutionTests(ServiceFixture fx)
{
    private static readonly Guid DecidingOfficer = FakeOfficerAccess.OfficerCity;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SyncErrorResolvedEvent Resolved(Guid syncErrorId, Guid? parcelId, string action, bool unlock, string? adminUnitCode = null, string? ilis = null) =>
        new(Guid.CreateVersion7(), "req-resolve-" + syncErrorId.ToString("N")[..8], DecidingOfficer, syncErrorId, parcelId, ilis, action, adminUnitCode, unlock);

    private async Task<SyncResolutionHandling> HandleAsync(SyncErrorResolvedEvent evt)
    {
        var scopes = fx.Factory.Services.GetRequiredService<IServiceScopeFactory>();
        await using var scope = SystemScopes.Create(scopes, SyncErrorConsumer.ProcessName, evt.RequestId);
        return await scope.ServiceProvider.GetRequiredService<SyncResolutionCommands>().HandleAsync(evt, Ct);
    }

    private Task<string?> ColumnAsync(string column, Guid parcelId) =>
#pragma warning disable CA2100 // tên cột là hằng trong kiểm thử
        fx.ScalarAsync<string>($"SELECT {column}::text FROM shared.land_parcel WHERE id = @id", ("id", parcelId));
#pragma warning restore CA2100

    private async Task<JsonNode> AuditAsync(string actionCode, Guid parcelId)
    {
        var text = await fx.ScalarAsync<string>(
            "SELECT payload::text FROM land_parcel.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = @a " +
            "AND payload->>'target_id' = @t ORDER BY occurred_at DESC LIMIT 1",
            ("a", actionCode), ("t", parcelId.ToString("D")));
        Assert.NotNull(text);
        return JsonNode.Parse(text)!;
    }

    private Task<long> OpenCaseRowsAsync(Guid parcelId) =>
        fx.ScalarAsync<long>("SELECT count(*) FROM land_parcel.parcel_open_case WHERE parcel_id = @p", ("p", parcelId));

    /// <summary>
    /// open_case.case_id của GET /me/parcels/{parcel_code} (QT-P7); null khi vắng hoặc null. Kiểm cả danh sách GET
    /// /me/parcels trả cùng giá trị và phản hồi khớp đặc tả.
    /// </summary>
    private static async Task<string?> OpenCaseAsync(HttpClient citizen, string parcelCode, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await citizen.GetAsync(new Uri($"/api/v1/me/parcels/{parcelCode}", UriKind.Relative), Ct);
        Assert.Equal(expected, response.StatusCode);
        if (expected != HttpStatusCode.OK)
        {
            return null;
        }

        var body = await response.Content.ReadAsStringAsync(Ct);
        OpenApiContract.AssertResponse("/me/parcels/{parcel_code}", "get", 200, body);
        var detail = OpenCaseId(JsonNode.Parse(body)!["data"]!);

        using var list = await citizen.GetAsync(new Uri("/api/v1/me/parcels", UriKind.Relative), Ct);
        var listBody = await list.Content.ReadAsStringAsync(Ct);
        OpenApiContract.AssertResponse("/me/parcels", "get", 200, listBody);
        var item = JsonNode.Parse(listBody)!["data"]!.AsArray().Single(p => p!["parcel_code"]!.GetValue<string>() == parcelCode)!;
        Assert.Equal(detail, OpenCaseId(item));
        return detail;
    }

    private static string? OpenCaseId(JsonNode parcel)
    {
        if (parcel["open_case"] is not JsonObject openCase)
        {
            return null;
        }

        Assert.False(string.IsNullOrWhiteSpace(openCase["case_code"]?.GetValue<string>()));
        Assert.Null(openCase["state"]); // land-parcel-service không giữ trạng thái hồ sơ (QT-P7)
        return openCase["case_id"]!.GetValue<string>();
    }

    private Task<long> CountAsync(string eventName, Guid parcelId) =>
        fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.outbox_event WHERE event_name = @e AND (payload->>'parcel_id' = @p OR payload->>'target_id' = @p)",
            ("e", eventName), ("p", parcelId.ToString("D")));

    private static void AssertLegalDataChange(JsonNode audit)
    {
        Assert.Equal("land-parcel-service", audit["source_service"]!.GetValue<string>());
        Assert.Equal("success", audit["result"]!.GetValue<string>());
        Assert.Equal("legal_data_change", audit["ledger_record"]!["record_type"]!.GetValue<string>());
        Assert.Equal("immediate", audit["anchor_mode"]!.GetValue<string>());
        Assert.Equal(DecidingOfficer.ToString("D"), audit["details"]!["decided_by"]!.GetValue<string>());
    }

    [Fact]
    public async Task Confirm_external_owner_mismatch_updates_owners_from_ilis_unlocks_and_is_applied_once()
    {
        fx.LandUsers.Set(Seed.IlisResolveOwner,
            new IlisLandUserDetail(PartyKind.Citizen, "Ngô Văn Mới Giả Lập", Convert.FromHexString(new string('5', 64)), null));
        var evt = Resolved(Seed.SyncErrorResolveOwner, Seed.ParcelResolveOwner, "confirm_external", unlock: true, ilis: Seed.IlisResolveOwner);

        Assert.Equal(SyncResolutionHandling.Applied, await HandleAsync(evt));
        Assert.Equal(SyncResolutionHandling.AlreadyApplied, await HandleAsync(evt)); // giao lại cùng event_id

        // QT-I2: chủ sử dụng theo iLIS; chủ cũ đóng hiệu lực, không xoá.
        Assert.Equal("Ngô Văn Mới Giả Lập", await fx.ScalarAsync<string>(
            "SELECT full_name FROM land_parcel.parcel_owner WHERE parcel_id = @p AND valid_to IS NULL", ("p", Seed.ParcelResolveOwner)));
        Assert.Equal(1L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.parcel_owner WHERE parcel_id = @p AND valid_to IS NOT NULL", ("p", Seed.ParcelResolveOwner)));
        var applyAudit = await AuditAsync("parcel.sync_resolution_apply_external", Seed.ParcelResolveOwner);
        AssertLegalDataChange(applyAudit);

        // QT-I4: mở khoá, sync_status về matched; parcel.unlocked mang người quyết định.
        Assert.Equal("tradable", await ColumnAsync("trade_status", Seed.ParcelResolveOwner));
        Assert.Equal("matched", await ColumnAsync("sync_status", Seed.ParcelResolveOwner));
        var unlockAudit = await AuditAsync("parcel.sync_resolution_unlock", Seed.ParcelResolveOwner);
        AssertLegalDataChange(unlockAudit);
        // Hai quyết định trên cùng thửa (áp theo iLIS rồi mở khoá): mỗi quyết định một record_id (docs/09 mục 9.6).
        Assert.NotEqual(
            applyAudit["ledger_record"]!["record_id"]!.GetValue<string>(),
            unlockAudit["ledger_record"]!["record_id"]!.GetValue<string>());
        Assert.Equal(1L, await CountAsync("parcel.unlocked", Seed.ParcelResolveOwner));
        Assert.Equal(1L, await CountAsync("parcel.trade_status_changed", Seed.ParcelResolveOwner));
        Assert.Equal(2L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @p",
            ("p", Seed.ParcelResolveOwner.ToString("D"))));

        // Sự kiện qua relay đúng schema.
        EventSchemas.AssertValid(await FindAsync("gddd.domain.parcel", "parcel.unlocked", Seed.ParcelResolveOwner));
        var changed = await FindAsync("gddd.domain.parcel", "parcel.trade_status_changed", Seed.ParcelResolveOwner);
        EventSchemas.AssertValid(changed);
        Assert.Equal("locked", JsonNode.Parse(changed)!["payload"]!["from_status"]!.GetValue<string>());
        Assert.Equal("tradable", JsonNode.Parse(changed)!["payload"]!["to_status"]!.GetValue<string>());
        EventSchemas.AssertValid(await FindAsync("gddd.domain.parcel", "parcel.synced", Seed.ParcelResolveOwner));
    }

    [Fact]
    public async Task Confirm_external_area_diff_copies_ilis_area_and_keeps_lock_without_unlock()
    {
        Assert.Equal(SyncResolutionHandling.Applied,
            await HandleAsync(Resolved(Seed.SyncErrorResolveArea, Seed.ParcelResolveArea, "confirm_external", unlock: false)));

        Assert.Equal(105.30m, await fx.ScalarAsync<decimal>("SELECT area_m2_cadastral FROM shared.land_parcel WHERE id = @id", ("id", Seed.ParcelResolveArea)));
        Assert.Equal(100.00m, await fx.ScalarAsync<decimal>("SELECT area_m2 FROM shared.land_parcel WHERE id = @id", ("id", Seed.ParcelResolveArea)));
        Assert.Equal("locked", await ColumnAsync("trade_status", Seed.ParcelResolveArea));
        Assert.Equal("mismatched_area", await ColumnAsync("sync_status", Seed.ParcelResolveArea));
        AssertLegalDataChange(await AuditAsync("parcel.sync_resolution_apply_external", Seed.ParcelResolveArea));
        Assert.Equal(0L, await CountAsync("parcel.trade_status_changed", Seed.ParcelResolveArea));

        // Không ghi bảng của integration-gateway.
        Assert.Equal("resolved", await fx.ScalarAsync<string>(
            "SELECT status::text FROM land_parcel.sync_error_queue WHERE id = @id", ("id", Seed.SyncErrorResolveArea)));
    }

    [Fact]
    public async Task Select_admin_unit_assigns_candidate_and_unlocks()
    {
        Assert.Equal(SyncResolutionHandling.Applied,
            await HandleAsync(Resolved(Seed.SyncErrorResolveAddress, Seed.ParcelResolveAddress, "select_admin_unit", unlock: true, adminUnitCode: "92PD")));

        Assert.Equal("92PD", await ColumnAsync("admin_unit_code", Seed.ParcelResolveAddress));
        Assert.Equal("confirmed", await ColumnAsync("address_resolution_status", Seed.ParcelResolveAddress));
        Assert.Equal(DecidingOfficer.ToString("D"), await ColumnAsync("address_confirmed_by", Seed.ParcelResolveAddress));
        Assert.Equal("tradable", await ColumnAsync("trade_status", Seed.ParcelResolveAddress));
        var audit = await AuditAsync("parcel.sync_resolution_select_admin_unit", Seed.ParcelResolveAddress);
        AssertLegalDataChange(audit);
        Assert.Equal("92NK", audit["details"]!["previous_admin_unit_code"]!.GetValue<string>());
        var changed = await fx.ScalarAsync<string>(
            "SELECT payload::text FROM land_parcel.outbox_event WHERE event_name = 'parcel.trade_status_changed' AND payload->>'parcel_id' = @p",
            ("p", Seed.ParcelResolveAddress.ToString("D")));
        Assert.Equal("92PD", JsonNode.Parse(changed!)!["admin_unit_code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Select_admin_unit_outside_candidates_changes_nothing_and_needs_review()
    {
        var evt = Resolved(Seed.SyncErrorResolveAddress, Seed.ParcelResolveAddress, "select_admin_unit", unlock: false, adminUnitCode: "92TA");
        await HandleAsync(evt);
        var audit = await AuditAsync("parcel.sync_resolution_select_admin_unit", Seed.ParcelResolveAddress);
        Assert.Equal("failure", audit["result"]!.GetValue<string>());
        Assert.Null(audit["ledger_record"]);
        Assert.NotEqual("92TA", await ColumnAsync("admin_unit_code", Seed.ParcelResolveAddress));
    }

    [Fact]
    public async Task Unlock_is_deferred_while_another_sync_error_is_open()
    {
        Assert.Equal(SyncResolutionHandling.Applied,
            await HandleAsync(Resolved(Seed.SyncErrorResolveDeferred, Seed.ParcelResolveDeferred, "no_action", unlock: true)));

        Assert.Equal("locked", await ColumnAsync("trade_status", Seed.ParcelResolveDeferred));
        Assert.Equal("mismatched_owner", await ColumnAsync("sync_status", Seed.ParcelResolveDeferred));
        var audit = await AuditAsync("parcel.sync_resolution_unlock", Seed.ParcelResolveDeferred);
        Assert.Equal("needs_review", audit["result"]!.GetValue<string>());
        Assert.Null(audit["ledger_record"]);
        Assert.Equal("e_area_diff", audit["details"]!["remaining_error_codes"]![0]!.GetValue<string>());
    }

    [Fact]
    public async Task Unlock_keeps_parcel_restricted_while_restriction_is_not_released()
    {
        Assert.Equal(SyncResolutionHandling.Applied,
            await HandleAsync(Resolved(Seed.SyncErrorResolveRestricted, Seed.ParcelResolveRestricted, "confirm_platform", unlock: true)));

        Assert.Equal("restricted", await ColumnAsync("trade_status", Seed.ParcelResolveRestricted));
        Assert.Equal("matched", await ColumnAsync("sync_status", Seed.ParcelResolveRestricted));
        Assert.Equal(1L, await CountAsync("parcel.unlocked", Seed.ParcelResolveRestricted)); // khoá do lệch đã gỡ
        var changed = await fx.ScalarAsync<string>(
            "SELECT payload->>'to_status' FROM land_parcel.outbox_event WHERE event_name = 'parcel.trade_status_changed' AND payload->>'parcel_id' = @p",
            ("p", Seed.ParcelResolveRestricted.ToString("D")));
        Assert.Equal("restricted", changed);
    }

    [Fact]
    public async Task Resolution_without_parcel_on_platform_is_not_applicable()
    {
        Assert.Equal(SyncResolutionHandling.NotApplicable,
            await HandleAsync(Resolved(Guid.CreateVersion7(), null, "confirm_external", unlock: true, ilis: "GL-ILIS-KHONG-CO")));
    }

    [Fact]
    public async Task Sync_error_resolved_over_kafka_unlocks_parcel()
    {
        var eventId = Guid.CreateVersion7();
        var envelope = new JsonObject
        {
            ["event_id"] = eventId.ToString("D"),
            ["event_name"] = "sync.error_resolved",
            ["event_version"] = 1,
            ["occurred_at"] = "2026-12-13T01:00:00Z",
            ["aggregate_type"] = "sync_error_queue",
            ["aggregate_id"] = Seed.SyncErrorResolveKafka.ToString("D"),
            ["actor"] = new JsonObject { ["kind"] = "officer", ["id"] = DecidingOfficer.ToString("D"), ["label"] = "officer:gia-lap" },
            ["request_id"] = "req-resolve-kafka",
            ["payload"] = new JsonObject
            {
                ["sync_error_id"] = Seed.SyncErrorResolveKafka.ToString("D"),
                ["parcel_id"] = Seed.ParcelResolveKafka.ToString("D"),
                ["ilis_parcel_id"] = "GL-ILIS-058",
                ["resolution_action"] = "no_action",
                ["admin_unit_code"] = null,
                ["unlock_parcel"] = true,
            },
        };
        var bytes = Encoding.UTF8.GetBytes(envelope.ToJsonString());
        EventSchemas.AssertValid(bytes); // thông điệp thử đúng hợp đồng của integration-gateway
        using (var producer = new ProducerBuilder<string, byte[]>(new ProducerConfig { BootstrapServers = fx.KafkaBootstrap }).Build())
        {
            await producer.ProduceAsync("gddd.domain.sync",
                new Message<string, byte[]> { Key = Seed.SyncErrorResolveKafka.ToString("D"), Value = bytes }, Ct);
        }

        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (await ColumnAsync("trade_status", Seed.ParcelResolveKafka) != "tradable" && DateTime.UtcNow < deadline)
        {
            await Task.Delay(250, Ct);
        }

        Assert.Equal("tradable", await ColumnAsync("trade_status", Seed.ParcelResolveKafka));
        var unlocked = await FindAsync("gddd.domain.parcel", "parcel.unlocked", Seed.ParcelResolveKafka);
        EventSchemas.AssertValid(unlocked);
        Assert.Equal(DecidingOfficer.ToString("D"), JsonNode.Parse(unlocked)!["payload"]!["resolved_by"]!.GetValue<string>());
        var marker = SyncResolutionCommands.MarkerEventId(eventId);
        Assert.Equal(1L, await fx.ScalarAsync<long>("SELECT count(*) FROM land_parcel.outbox_event WHERE id = @id", ("id", marker)));
    }

    [Fact]
    public async Task Grpc_set_parcel_case_hold_follows_priority_and_emits_trade_status_changed()
    {
        using var channel = GrpcChannel.ForAddress(fx.Factory.Server.BaseAddress, new GrpcChannelOptions { HttpHandler = fx.Factory.Server.CreateHandler() });
        var client = new LandParcelService.LandParcelServiceClient(channel);
        var parcelId = Seed.ParcelCaseHold.ToString("D");
        var caseId = Guid.CreateVersion7().ToString("D");
        var secondCaseId = Guid.CreateVersion7().ToString("D");

        // Lời gọi mở hồ sơ (T4.C0): trade_status_reason ghi mã hồ sơ, không ghi case_id; thêm dòng parcel_open_case.
        var hold = await client.SetParcelCaseHoldAsync(
            new SetParcelCaseHoldRequest { ParcelId = parcelId, HasOpenCase = true, CaseId = caseId, CaseCode = "CT-TA-056-001", CaseEnded = false }, cancellationToken: Ct);
        Assert.True(hold.Changed);
        Assert.Equal(Gddd.Landparcel.V1.ParcelTradeStatus.InCase, hold.TradeStatus);
        var again = await client.SetParcelCaseHoldAsync(
            new SetParcelCaseHoldRequest { ParcelId = parcelId, HasOpenCase = true, CaseId = caseId, CaseCode = "CT-TA-056-001", CaseEnded = false }, cancellationToken: Ct);
        Assert.False(again.Changed); // idempotent
        var reason = await ColumnAsync("trade_status_reason", Seed.ParcelCaseHold);
        Assert.Equal("Thửa đang có hồ sơ CT-TA-056-001 chưa kết thúc.", reason);
        Assert.DoesNotContain(caseId, reason!, StringComparison.Ordinal);
        Assert.Equal(1L, await OpenCaseRowsAsync(Seed.ParcelCaseHold));
        Assert.Equal(caseId, await OpenCaseAsync(fx.Citizen(Seed.CitizenCaseHold), "GL-TA-056"));

        // Hồ sơ thứ hai mở sau: open_case là hồ sơ có held_at mới nhất.
        await client.SetParcelCaseHoldAsync(
            new SetParcelCaseHoldRequest { ParcelId = parcelId, HasOpenCase = true, CaseId = secondCaseId, CaseCode = "CT-TA-056-002", CaseEnded = false }, cancellationToken: Ct);
        Assert.Equal(2L, await OpenCaseRowsAsync(Seed.ParcelCaseHold));
        Assert.Equal(secondCaseId, await OpenCaseAsync(fx.Citizen(Seed.CitizenCaseHold), "GL-TA-056"));
        Assert.Null(await OpenCaseAsync(fx.Citizen(Seed.CitizenOther), "GL-TA-056", HttpStatusCode.NotFound));

        // Lời gọi sau restriction.released (case_ended vắng) không đổi bản chiếu.
        await client.SetParcelCaseHoldAsync(new SetParcelCaseHoldRequest { ParcelId = parcelId, HasOpenCase = true }, cancellationToken: Ct);
        Assert.Equal(2L, await OpenCaseRowsAsync(Seed.ParcelCaseHold));

        // Hồ sơ thứ hai kết thúc: xoá dòng của nó, open_case quay về hồ sơ đầu.
        var ended = await client.SetParcelCaseHoldAsync(
            new SetParcelCaseHoldRequest { ParcelId = parcelId, HasOpenCase = true, CaseId = secondCaseId, CaseCode = "CT-TA-056-002", CaseEnded = true }, cancellationToken: Ct);
        Assert.False(ended.Changed);
        Assert.Equal(caseId, await OpenCaseAsync(fx.Citizen(Seed.CitizenCaseHold), "GL-TA-056"));

        // case_ended = false thiếu case_code: INVALID_ARGUMENT, không ghi gì.
        var missingCode = await Assert.ThrowsAsync<Grpc.Core.RpcException>(async () => await client.SetParcelCaseHoldAsync(
            new SetParcelCaseHoldRequest { ParcelId = parcelId, HasOpenCase = true, CaseId = Guid.CreateVersion7().ToString("D"), CaseEnded = false }, cancellationToken: Ct));
        Assert.Equal(Grpc.Core.StatusCode.InvalidArgument, missingCode.StatusCode);

        var release = await client.SetParcelCaseHoldAsync(
            new SetParcelCaseHoldRequest { ParcelId = parcelId, HasOpenCase = false, CaseId = caseId, CaseCode = "CT-TA-056-001", CaseEnded = true }, cancellationToken: Ct);
        Assert.True(release.Changed);
        Assert.Equal(Gddd.Landparcel.V1.ParcelTradeStatus.Tradable, release.TradeStatus);
        Assert.Equal(0L, await OpenCaseRowsAsync(Seed.ParcelCaseHold));
        Assert.Null(await OpenCaseAsync(fx.Citizen(Seed.CitizenCaseHold), "GL-TA-056"));
        Assert.Equal(2L, await CountAsync("parcel.trade_status_changed", Seed.ParcelCaseHold));
        var inCase = await KafkaEvents.FindAsync(fx.KafkaBootstrap, "gddd.domain.parcel",
            n => n["event_name"]?.GetValue<string>() == "parcel.trade_status_changed"
                && n["payload"]?["parcel_id"]?.GetValue<string>() == Seed.ParcelCaseHold.ToString("D")
                && n["payload"]?["to_status"]?.GetValue<string>() == "in_case",
            TimeSpan.FromSeconds(60));
        EventSchemas.AssertValid(inCase);

        // Thứ tự ưu tiên: restricted giữ nguyên.
        var restricted = await client.SetParcelCaseHoldAsync(
            new SetParcelCaseHoldRequest { ParcelId = Seed.ParcelCaseHoldRestricted.ToString("D"), HasOpenCase = true }, cancellationToken: Ct);
        Assert.False(restricted.Changed);
        Assert.Equal(Gddd.Landparcel.V1.ParcelTradeStatus.Restricted, restricted.TradeStatus);
        Assert.Equal(0L, await CountAsync("parcel.trade_status_changed", Seed.ParcelCaseHoldRestricted));

        var missing = await Assert.ThrowsAsync<Grpc.Core.RpcException>(async () =>
            await client.SetParcelCaseHoldAsync(new SetParcelCaseHoldRequest { ParcelId = Guid.CreateVersion7().ToString("D"), HasOpenCase = true }, cancellationToken: Ct));
        Assert.Equal(Grpc.Core.StatusCode.NotFound, missing.StatusCode);
        var invalid = await Assert.ThrowsAsync<Grpc.Core.RpcException>(async () =>
            await client.SetParcelCaseHoldAsync(new SetParcelCaseHoldRequest { ParcelId = "khong-phai-uuid", HasOpenCase = true }, cancellationToken: Ct));
        Assert.Equal(Grpc.Core.StatusCode.InvalidArgument, invalid.StatusCode);
    }

    [Fact]
    public async Task Officer_is_resolved_by_sub_and_revoked_session_is_rejected()
    {
        using var active = await fx.Officer(FakeOfficerAccess.OfficerTa).GetAsync(new Uri("/api/v1/admin/restrictions/summary", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, active.StatusCode);

        using var revokedClient = fx.Factory.CreateClient();
        revokedClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",
            fx.Token(LandParcel.Api.Auth.AuthOptions.OfficerScheme, FakeOfficerAccess.OfficerTa, FakeOfficerAccess.RevokedSid));
        using var revoked = await revokedClient.GetAsync(new Uri("/api/v1/admin/restrictions/summary", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        OpenApiContract.AssertError(await revoked.Content.ReadAsStringAsync(Ct), "AUTH_REQUIRED");
    }

    [Fact]
    public async Task Release_is_not_applied_when_signature_is_invalid_or_cannot_be_verified()
    {
        var officer = fx.Officer(FakeOfficerAccess.OfficerNk);
        var url = new Uri($"/api/v1/admin/restrictions/{Seed.RestrictionNk:D}/release", UriKind.Relative);

        async Task<(HttpStatusCode Status, string Body)> ReleaseAsync(string signatureId)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(new JsonObject
                {
                    ["release_note"] = "Thử chữ ký không hợp lệ (giả lập).",
                    ["signature"] = new JsonObject { ["signature_id"] = signatureId, ["certificate_serial"] = "CERT-GIA-LAP" },
                }.ToJsonString(), Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("If-Match", "\"1\"");
            using var response = await officer.SendAsync(request, Ct);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
        }

        var (invalid, invalidBody) = await ReleaseAsync("sig-invalid");
        Assert.Equal(HttpStatusCode.Forbidden, invalid);
        OpenApiContract.AssertError(invalidBody, "AUTH_SIGNATURE_INVALID");

        var (unavailable, unavailableBody) = await ReleaseAsync("sig-unavailable");
        Assert.Equal(HttpStatusCode.BadGateway, unavailable);
        OpenApiContract.AssertError(unavailableBody, "INTEGRATION_UNAVAILABLE");

        Assert.Equal("active", await fx.ScalarAsync<string>(
            "SELECT status::text FROM land_parcel.parcel_restriction WHERE id = @id", ("id", Seed.RestrictionNk)));
    }

    private Task<byte[]> FindAsync(string topic, string eventName, Guid parcelId) =>
        KafkaEvents.FindAsync(fx.KafkaBootstrap, topic,
            n => n["event_name"]?.GetValue<string>() == eventName && n["payload"]?["parcel_id"]?.GetValue<string>() == parcelId.ToString("D"),
            TimeSpan.FromSeconds(60));
}
