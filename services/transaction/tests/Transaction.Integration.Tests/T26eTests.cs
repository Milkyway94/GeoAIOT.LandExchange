using System.Text.Json.Nodes;
using Gddd.Transaction.V1;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.Extensions.DependencyInjection;
using Transaction.Application;
using Transaction.Infrastructure;
using static Transaction.Integration.Tests.FakeOfficerAccess;

namespace Transaction.Integration.Tests;

/// <summary>
/// T2.6e: hợp đồng đổi ở T2.C5 — SettingService.GetSettings, giấy tiếp nhận qua DocumentService.GetDownloadUrl, quyền ghi
/// chú gửi công dân (CC-181), quyền refresh, kết quả máy kiểm là sơ bộ, decision_anchor của lần trả lại.
/// </summary>
public sealed class T26eTests(ServiceFixture fixture)
{
    private async Task<(string Id, Guid Citizen)> ReceivedAsync()
    {
        var (id, citizen, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var officer = fixture.Officer(OfficerTa);
        var received = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/receive", new JsonObject(), ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id));
        Assert.True(received.Status == 200, received.Body);
        return (id, citizen);
    }

    private static async Task<ApiResponse> ClaimAsync(HttpClient officer, string id) =>
        await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/verification/claim", ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id));

    private static Task<ApiResponse> NoteAsync(HttpClient officer, string id, string visibility) =>
        Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/notes",
            new JsonObject { ["text"] = "Ghi chú giả lập " + visibility, ["visibility"] = visibility });

    private SettingService.SettingServiceClient SettingClient(out GrpcChannel channel)
    {
        channel = GrpcChannel.ForAddress(fixture.Factory.Server.BaseAddress, new GrpcChannelOptions { HttpHandler = fixture.Factory.Server.CreateHandler() });
        return new SettingService.SettingServiceClient(channel);
    }

    // ---------------- SettingService ----------------

    [Fact]
    public async Task GetSettings_ReturnsExistingKeys_OmitsUnknown()
    {
        var client = SettingClient(out var channel);
        using (channel)
        {
            var request = new GetSettingsRequest();
            request.Keys.Add("sla_step3_verify_days");
            request.Keys.Add("khoa_khong_ton_tai");
            request.Keys.Add("sla_step3_verify_days");

            var response = await client.GetSettingsAsync(request, cancellationToken: TestContext.Current.CancellationToken);

            var setting = Assert.Single(response.Settings);
            Assert.Equal("sla_step3_verify_days", setting.Key);
            var expected = await fixture.ScalarAsync<string>("SELECT value::text FROM transaction.system_setting WHERE key = 'sla_step3_verify_days'");
            Assert.Equal(expected, setting.ValueJson);
            Assert.Equal(3, JsonNode.Parse(setting.ValueJson)!.GetValue<int>());
            Assert.Equal("integer", setting.ValueType);
            Assert.True(setting.Version >= 1);
            Assert.NotNull(setting.UpdatedAt);
        }
    }

    [Fact]
    public async Task GetSettings_EmptyKeys_IsInvalidArgument()
    {
        var client = SettingClient(out var channel);
        using (channel)
        {
            var ex = await Assert.ThrowsAsync<RpcException>(async () => await client.GetSettingsAsync(new GetSettingsRequest(), cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(StatusCode.InvalidArgument, ex.StatusCode);
        }
    }

    // ---------------- Giấy tiếp nhận ----------------

    private async Task SetIntakeKeyAsync(string id, string key) =>
        await fixture.ExecuteAsync(
            """
            SET session_replication_role = replica;
            UPDATE transaction.case_state_history SET signed_document_key = @key WHERE case_id = @id AND action_code = 'receive';
            SET session_replication_role = origin;
            """,
            ("id", Guid.Parse(id)), ("key", key));

    [Fact]
    public async Task IntakeReceipt_WithStoredKey_ReturnsPresignedUrl_WithoutStorageKey()
    {
        var (id, citizen) = await ReceivedAsync();
        var key = "intake/" + Guid.NewGuid().ToString("N") + ".pdf";
        await SetIntakeKeyAsync(id, key);
        fixture.Documents.StoredKeys[(Guid.Parse(id), key)] = true;

        var r = await Api.GetAsync(fixture.Citizen(citizen), $"/api/v1/cases/{id}/intake-receipt");

        Assert.True(r.Status == 200, r.Body);
        OpenApiContract.AssertResponse("/cases/{id}/intake-receipt", "get", 200, r.Body);
        Assert.StartsWith("https://document.invalid/", r.Data["download_url"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("giay-tiep-nhan.pdf", r.Data["file_name"]!.GetValue<string>());
        Assert.NotNull(r.Data["expires_at"]);
        Assert.Null(r.Data["storage_key"]);
    }

    [Fact]
    public async Task IntakeReceipt_KeyUnknownToDocumentService_IsNotGenerated()
    {
        var (id, citizen) = await ReceivedAsync();
        await SetIntakeKeyAsync(id, "intake/khong-co.pdf");

        var r = await Api.GetAsync(fixture.Citizen(citizen), $"/api/v1/cases/{id}/intake-receipt");

        Assert.Equal(404, r.Status);
        OpenApiContract.AssertError(r.Body, "NOT_FOUND");
        Assert.Contains("not_generated", r.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IntakeReceipt_DocumentServiceDown_Is502()
    {
        var (id, citizen) = await ReceivedAsync();
        await SetIntakeKeyAsync(id, "intake/bat-ky.pdf");
        fixture.Documents.Unavailable[Guid.Parse(id)] = true;

        var r = await Api.GetAsync(fixture.Citizen(citizen), $"/api/v1/cases/{id}/intake-receipt");

        Assert.Equal(502, r.Status);
        OpenApiContract.AssertError(r.Body, "INTEGRATION_UNAVAILABLE");
    }

    [Fact]
    public async Task IntakeReceipt_OtherCitizen_Is404()
    {
        var (id, _) = await ReceivedAsync();
        var r = await Api.GetAsync(fixture.Citizen(Guid.CreateVersion7()), $"/api/v1/cases/{id}/intake-receipt");
        Assert.Equal(404, r.Status);
    }

    // ---------------- Ghi chú gửi công dân (CC-181) ----------------

    [Fact]
    public async Task CitizenNote_RequiresAssignmentOrUnitLeader_InternalNoteDoesNot()
    {
        var (id, _) = await ReceivedAsync();
        var unassigned = fixture.Officer(OfficerTaMortgageOnly);

        // Chưa ai được phân công: ghi chú nội bộ được, ghi chú gửi công dân thì không.
        Assert.Equal(201, (await NoteAsync(unassigned, id, "internal")).Status);
        var denied = await NoteAsync(unassigned, id, "citizen");
        Assert.Equal(403, denied.Status);
        OpenApiContract.AssertError(denied.Body, "PERMISSION_DENIED");

        // Lãnh đạo đơn vị trong phạm vi: được.
        var leader = await NoteAsync(fixture.Officer(LeaderTa), id, "citizen");
        Assert.True(leader.Status == 201, leader.Body);

        // Cán bộ đang được phân công: được.
        var officer = fixture.Officer(OfficerTa);
        Assert.True((await ClaimAsync(officer, id)).Status == 200);
        var assigned = await NoteAsync(officer, id, "citizen");
        Assert.True(assigned.Status == 201, assigned.Body);

        // Ngoài phạm vi: không lộ hồ sơ.
        Assert.Equal(404, (await NoteAsync(fixture.Officer(OfficerNk), id, "citizen")).Status);
    }

    // ---------------- Refresh và kết quả sơ bộ ----------------

    [Fact]
    public async Task Refresh_OnlyAssignedVerificationOfficer_ResultsArePreliminary()
    {
        var (id, _) = await ReceivedAsync();
        var officer = fixture.Officer(OfficerTa);
        var claimed = await ClaimAsync(officer, id);
        Assert.True(claimed.Status == 200, claimed.Body);

        // Claim: máy kiểm ghi sơ bộ, chưa có kết luận chính thức.
        Assert.Equal(0L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.verification_check WHERE case_id = @id AND NOT is_preliminary", ("id", Guid.Parse(id))));
        Assert.Equal(0L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.supplementary_check WHERE case_id = @id AND NOT is_preliminary", ("id", Guid.Parse(id))));

        // Lãnh đạo có case.verify.claim nhưng không phải cán bộ xác thực được phân công: 403.
        var leader = await Api.SendAsync(fixture.Officer(LeaderTa), HttpMethod.Post, $"/api/v1/admin/cases/{id}/verification/refresh");
        Assert.Equal(403, leader.Status);
        OpenApiContract.AssertError(leader.Body, "PERMISSION_DENIED");

        // Ngoài phạm vi: 404; không token: 401.
        Assert.Equal(404, (await Api.SendAsync(fixture.Officer(OfficerNk), HttpMethod.Post, $"/api/v1/admin/cases/{id}/verification/refresh")).Status);
        Assert.Equal(401, (await Api.SendAsync(fixture.Client(), HttpMethod.Post, $"/api/v1/admin/cases/{id}/verification/refresh")).Status);

        var refreshed = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/verification/refresh");
        Assert.True(refreshed.Status == 200, refreshed.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}/verification/refresh", "post", 200, refreshed.Body);
        Assert.Equal(0L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.verification_check WHERE case_id = @id AND NOT is_preliminary", ("id", Guid.Parse(id))));
        Assert.Equal(0L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.supplementary_check WHERE case_id = @id AND NOT is_preliminary", ("id", Guid.Parse(id))));
        Assert.Equal(0L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.verification_check WHERE case_id = @id AND is_preliminary AND checked_by IS NOT NULL", ("id", Guid.Parse(id))));
    }

    // ---------------- decision_anchor của lần trả lại ----------------

    [Fact]
    public async Task ReturnedCase_DecisionAnchor_UsesCaseStepChange_OfReturnHistory()
    {
        var (id, citizen, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var officer = fixture.Officer(OfficerTa);
        var request = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/request-supplement", new JsonObject
        {
            ["requested_document_types"] = new JsonArray("transfer_contract_draft"),
            ["reason_text"] = "Bản dự thảo hợp đồng thiếu chữ ký của bên nhận (giả lập)",
        }, ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id));
        Assert.True(request.Status == 201, request.Body);
        await fixture.ExecuteAsync("UPDATE transaction.supplement_request SET requested_at = now() - interval '16 days', due_at = now() - interval '1 minute' WHERE case_id = @id", ("id", Guid.Parse(id)));
        await using (var scope = SystemScopes.Create(fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>(), "case-timers"))
        {
            await scope.ServiceProvider.GetRequiredService<SystemCaseCommands>().ExpireSupplementsAsync(CancellationToken.None);
        }

        var returnId = await fixture.ScalarAsync<Guid>(
            "SELECT id FROM transaction.case_state_history WHERE case_id = @id AND action_code = 'return'", ("id", Guid.Parse(id)));
        Assert.Equal(returnId.ToString("D"), await fixture.ScalarAsync<string>(
            "SELECT payload->'ledger_record'->>'record_id' FROM transaction.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id AND payload->>'action_code' = 'case.return'",
            ("id", id)));

        // Chưa xác nhận: đang chờ ghi mốc, không mã giả.
        var pending = await Api.GetAsync(fixture.Citizen(citizen), "/api/v1/cases/" + id);
        Assert.True(pending.Status == 200, pending.Body);
        OpenApiContract.AssertResponse("/cases/{id}", "get", 200, pending.Body);
        Assert.Equal("pending", pending.Data["decision_anchor"]!["status"]!.GetValue<string>());
        Assert.Null(pending.Data["decision_anchor"]!["verification_code"]);
        Assert.Contains(fixture.Anchors.Calls, c => c.RecordType == "case_step_change" && c.RecordId == returnId);

        // Đã xác nhận trên sổ cái (giả lập): hiện mã của đúng bản ghi trả lại.
        fixture.Anchors.Confirmed[("case_step_change", returnId)] = new AnchorStatusInfo("confirmed", "GL-MA-XAC-MINH-GIA-LAP", DateTimeOffset.UtcNow);
        var confirmed = await Api.GetAsync(fixture.Citizen(citizen), "/api/v1/cases/" + id);
        Assert.True(confirmed.Status == 200, confirmed.Body);
        OpenApiContract.AssertResponse("/cases/{id}", "get", 200, confirmed.Body);
        Assert.Equal("confirmed", confirmed.Data["decision_anchor"]!["status"]!.GetValue<string>());
        Assert.Equal("GL-MA-XAC-MINH-GIA-LAP", confirmed.Data["decision_anchor"]!["verification_code"]!.GetValue<string>());
    }
}
