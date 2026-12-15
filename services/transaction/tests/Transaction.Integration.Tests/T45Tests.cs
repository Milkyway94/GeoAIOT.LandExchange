using System.Text.Json.Nodes;
using Gddd.DataScope;
using Gddd.Errors;
using Microsoft.Extensions.DependencyInjection;
using Transaction.Application;
using Transaction.Domain;
using static Transaction.Integration.Tests.FakeOfficerAccess;

namespace Transaction.Integration.Tests;

/// <summary>
/// Task T4.5: cấu hình hệ thống (/admin/settings), phản ánh, khiếu nại, tố cáo, chi tiết hồ sơ của cán bộ (QT-CD1–QT-CD4),
/// SetParcelCaseHold mang case_code, case_ended và lệnh gửi lại. Chỉ sửa khoá cấu hình không test nào khác dùng.
/// </summary>
public sealed class T45Tests(ServiceFixture fixture)
{
    private const string IdleKey = "officer_session_idle_minutes";

    // ------------------------------------------------------------------ Cấu hình

    [Fact]
    public async Task Settings_ListAndGet_RequireConfigPermission()
    {
        var admin = fixture.Officer(SettingsAdmin);
        var list = await Api.GetAsync(admin, "/api/v1/admin/settings");
        Assert.True(list.Status == 200, list.Body);
        var sla = list.Data["sla"]!.AsArray();
        Assert.Contains(sla, s => s!["key"]!.GetValue<string>() == "complaint_feedback_days");
        // Không có khoá nào bật tắt việc ghi mốc (ràng buộc 6).
        var keys = list.Data.AsObject().SelectMany(g => g.Value!.AsArray()).Select(s => s!["key"]!.GetValue<string>()).ToList();
        Assert.DoesNotContain(keys, k => k.Contains("anchor_enabled", StringComparison.Ordinal) || k.Contains("ledger_enabled", StringComparison.Ordinal));

        var one = await Api.GetAsync(admin, "/api/v1/admin/settings/" + IdleKey);
        Assert.True(one.Status == 200, one.Body);
        OpenApiContract.AssertResponse("/admin/settings/{key}", "get", 200, one.Body);
        Assert.Equal(one.Data["version"]!.GetValue<int>(), one.Version);
        Assert.Equal(5, one.Data["min_value"]!.GetValue<decimal>());

        // Quản trị hệ thống không có config.*, cán bộ nghiệp vụ: 403. Khoá không có: 404.
        var noConfig = await Api.GetAsync(fixture.Officer(SystemAdmin), "/api/v1/admin/settings");
        Assert.Equal(403, noConfig.Status);
        OpenApiContract.AssertError(noConfig.Body, "PERMISSION_DENIED");
        Assert.Equal(403, (await Api.GetAsync(fixture.Officer(OfficerTa), "/api/v1/admin/settings/" + IdleKey)).Status);
        Assert.Equal(404, (await Api.GetAsync(admin, "/api/v1/admin/settings/khoa_khong_co")).Status);
    }

    [Fact]
    public async Task Settings_Update_IfMatch_Validation_History_AuditAndEvent()
    {
        var admin = fixture.Officer(SettingsAdmin);
        var url = "/api/v1/admin/settings/" + IdleKey;
        var current = await Api.GetAsync(admin, url);
        var version = current.Version;
        var original = current.Data["value"]!.GetValue<int>();
        var target = original == 45 ? 46 : 45;

        // If-Match bắt buộc và phải khớp.
        var missing = await Api.SendAsync(admin, HttpMethod.Put, url, new JsonObject { ["value"] = target, ["change_note"] = "Kiểm thử If-Match bắt buộc" });
        Assert.Equal(400, missing.Status);
        Assert.Contains("If-Match", missing.Body, StringComparison.Ordinal);
        var stale = await Api.SendAsync(admin, HttpMethod.Put, url, new JsonObject { ["value"] = target, ["change_note"] = "Kiểm thử phiên bản cũ" }, ifMatch: version + 100);
        Assert.Equal(409, stale.Status);
        OpenApiContract.AssertError(stale.Body, "CONFLICT_STALE_VERSION");

        // Kiểu, giới hạn, ghi chú.
        var below = await Api.SendAsync(admin, HttpMethod.Put, url, new JsonObject { ["value"] = 4, ["change_note"] = "Dưới mức tối thiểu cho phép" }, ifMatch: version);
        Assert.Equal(400, below.Status);
        Assert.Contains("below_min", below.Body, StringComparison.Ordinal);
        var wrongType = await Api.SendAsync(admin, HttpMethod.Put, url, new JsonObject { ["value"] = "45", ["change_note"] = "Sai kiểu dữ liệu giá trị" }, ifMatch: version);
        Assert.Equal(400, wrongType.Status);
        var shortNote = await Api.SendAsync(admin, HttpMethod.Put, url, new JsonObject { ["value"] = target, ["change_note"] = "ngắn" }, ifMatch: version);
        Assert.Equal(400, shortNote.Status);

        // Cán bộ nghiệp vụ không sửa được.
        Assert.Equal(403, (await Api.SendAsync(fixture.Officer(LeaderTa), HttpMethod.Put, url, new JsonObject { ["value"] = target, ["change_note"] = "Không có quyền cấu hình" }, ifMatch: version)).Status);

        var updated = await Api.SendAsync(admin, HttpMethod.Put, url, new JsonObject { ["value"] = target, ["change_note"] = "Kiểm thử T4.5 đổi thời gian hết phiên" }, ifMatch: version);
        Assert.True(updated.Status == 200, updated.Body);
        OpenApiContract.AssertResponse("/admin/settings/{key}", "put", 200, updated.Body);
        Assert.Equal(target, updated.Data["value"]!.GetValue<int>());
        Assert.Equal(version + 1, updated.Version);
        Assert.NotNull(updated.Data["effective_from"]);

        var changed = await Wait.ForEventAsync(fixture.Events, "setting.changed",
            p => p["setting_key"]?.GetValue<string>() == IdleKey && p["new_value"]?.GetValue<int>() == target);
        EventSchemas.AssertValid(changed);
        Assert.Equal(SettingsAdmin.ToString("D"), EventSchemas.Payload(changed)["changed_by_officer_id"]!.GetValue<string>());

        var history = await Api.GetAsync(admin, "/api/v1/admin/settings/history?setting_key=" + IdleKey);
        Assert.True(history.Status == 200, history.Body);
        OpenApiContract.AssertResponse("/admin/settings/history", "get", 200, history.Body);
        var row = history.Data.AsArray()[0]!;
        Assert.Equal(target, row["new_value"]!.GetValue<int>());
        Assert.Equal("applied", row["change_kind"]!.GetValue<string>());
        Assert.False(row["pending"]!.GetValue<bool>());
        var auditId = Guid.Parse(row["audit_log_id"]!.GetValue<string>());
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM \"transaction\".outbox_event WHERE event_name = 'audit.entry_recorded' AND aggregate_id = @a AND payload->>'category' = 'config_change' AND payload->>'target_type' = 'system_setting_history'",
            ("a", auditId.ToString("D"))));

        // Cùng giá trị: không ghi gì thêm.
        var same = await Api.SendAsync(admin, HttpMethod.Put, url, new JsonObject { ["value"] = target, ["change_note"] = "Gửi lại cùng giá trị cũ" }, ifMatch: updated.Version);
        Assert.Equal(updated.Version, same.Version);

        // Trả lại giá trị gốc.
        var restored = await Api.SendAsync(admin, HttpMethod.Put, url, new JsonObject { ["value"] = original, ["change_note"] = "Kiểm thử T4.5 trả giá trị gốc" }, ifMatch: updated.Version);
        Assert.True(restored.Status == 200, restored.Body);
    }

    [Fact]
    public async Task Settings_NotEditableKey_AndAnchorImmediate_CannotDropMandatory()
    {
        var admin = fixture.Officer(SettingsAdmin);
        var prefix = await Api.GetAsync(admin, "/api/v1/admin/settings/case_code_province_prefix");
        var locked = await Api.SendAsync(admin, HttpMethod.Put, "/api/v1/admin/settings/case_code_province_prefix",
            new JsonObject { ["value"] = "HG", ["change_note"] = "Thử sửa khoá không sửa được" }, ifMatch: prefix.Version);
        Assert.Equal(403, locked.Status);
        Assert.Contains("not_editable", locked.Body, StringComparison.Ordinal);

        var anchor = await Api.GetAsync(admin, "/api/v1/admin/settings/anchor_immediate");
        var dropped = await Api.SendAsync(admin, HttpMethod.Put, "/api/v1/admin/settings/anchor_immediate",
            new JsonObject { ["value"] = new JsonArray("case_approval", "case_rejection"), ["change_note"] = "Thử bỏ loại bắt buộc ghi mốc" }, ifMatch: anchor.Version);
        Assert.Equal(400, dropped.Status);
        Assert.Contains("mandatory_immediate_removed", dropped.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Settings_LedgerPrimary_ProposalApproval_CutoverConditions()
    {
        var admin = fixture.Officer(SettingsAdmin);
        const string url = "/api/v1/admin/settings/ledger_primary_network";
        var before = await Api.GetAsync(admin, url);
        Assert.Equal("local_hash_chain", before.Data["value"]!.GetValue<string>());

        // Lớp ghi kép trùng lớp primary hiện hành: 409.
        var secondary = await Api.GetAsync(admin, "/api/v1/admin/settings/ledger_secondary_network");
        var dup = await Api.SendAsync(admin, HttpMethod.Put, "/api/v1/admin/settings/ledger_secondary_network",
            new JsonObject { ["value"] = "local_hash_chain", ["change_note"] = "Ghi kép trùng lớp primary" }, ifMatch: secondary.Version);
        Assert.Equal(409, dup.Status);
        OpenApiContract.AssertError(dup.Body, "LEDGER_CUTOVER_NOT_READY");

        // NDAChain chưa kết nối (QT-S2c) và lớp không đọc được trạng thái: 409, không ghi đề nghị.
        var nda = await Api.SendAsync(admin, HttpMethod.Put, url, new JsonObject { ["value"] = "ndachain", ["change_note"] = "Chuyển primary sang NDAChain" }, ifMatch: before.Version);
        Assert.Equal(409, nda.Status);
        Assert.Contains("target_not_connected", nda.Body, StringComparison.Ordinal);
        var unknown = await Api.SendAsync(admin, HttpMethod.Put, url, new JsonObject { ["value"] = "besu", ["change_note"] = "Chuyển primary sang Besu" }, ifMatch: before.Version);
        Assert.Equal(409, unknown.Status);
        Assert.Contains("ledger_status_unavailable", unknown.Body, StringComparison.Ordinal);

        // Lớp đích healthy, không còn bản ghi chờ: PUT chỉ ghi đề nghị (requires_leader_approval), giá trị chưa đổi.
        fixture.Ledger.Layers["besu"] = new LedgerLayerStatus("besu", "healthy", 0);
        fixture.Ledger.Layers["local_hash_chain"] = new LedgerLayerStatus("local_hash_chain", "healthy", 0);
        var proposed = await Api.SendAsync(admin, HttpMethod.Put, url, new JsonObject { ["value"] = "besu", ["change_note"] = "Chuyển primary sang Besu theo lộ trình" }, ifMatch: before.Version);
        Assert.True(proposed.Status == 200, proposed.Body);
        Assert.Equal("local_hash_chain", proposed.Data["value"]!.GetValue<string>());
        Assert.Equal(before.Version, proposed.Version);
        var proposalId = Guid.Parse(proposed.Data["pending_change"]!["proposal_id"]!.GetValue<string>());

        // Người phê duyệt phải là lãnh đạo đơn vị; trạng thái lớp kiểm lại lúc phê duyệt.
        var notLeader = await DecideAsync(SettingsAdmin, "ledger_primary_network", "approve", proposalId);
        Assert.Equal(403, notLeader.Status);
        OpenApiContract.AssertError(notLeader.Body, "PERMISSION_DENIED");
        fixture.Ledger.Layers["besu"] = new LedgerLayerStatus("besu", "healthy", 3);
        var pending = await DecideAsync(ComplaintLeaderTa, "ledger_primary_network", "approve", proposalId);
        Assert.Equal(409, pending.Status);
        OpenApiContract.AssertError(pending.Body, "LEDGER_CUTOVER_NOT_READY");
        fixture.Ledger.Layers["besu"] = new LedgerLayerStatus("besu", "healthy", 0);
        var approved = await DecideAsync(ComplaintLeaderTa, "ledger_primary_network", "approve", proposalId);
        Assert.True(approved.Status == 200, approved.Body);
        OpenApiContract.AssertResponse("/admin/settings/{key}/approve", "post", 200, approved.Body);
        Assert.Equal("besu", approved.Data["value"]!.GetValue<string>());
        Assert.Equal(before.Version + 1, approved.Version);

        var changed = await Wait.ForEventAsync(fixture.Events, "audit.ledger_primary_changed", p => p["to_network"]?.GetValue<string>() == "besu");
        EventSchemas.AssertValid(changed);
        Assert.Equal("local_hash_chain", EventSchemas.Payload(changed)["from_network"]!.GetValue<string>());
        Assert.Equal(SettingsAdmin.ToString("D"), EventSchemas.Payload(changed)["changed_by"]!.GetValue<string>());
        EventSchemas.AssertValid(await Wait.ForEventAsync(fixture.Events, "setting.changed",
            p => p["setting_key"]?.GetValue<string>() == "ledger_primary_network" && p["new_value"]?.GetValue<string>() == "besu"));

        // Phê duyệt lại cùng đề nghị: không còn chờ.
        var again = await DecideAsync(ComplaintLeaderTa, "ledger_primary_network", "approve", proposalId);
        Assert.Equal(409, again.Status);
        OpenApiContract.AssertError(again.Body, "CONFLICT_STALE_VERSION");
        Assert.Contains("not_pending", again.Body, StringComparison.Ordinal);

        // Trả về local_hash_chain.
        var now = await Api.GetAsync(admin, url);
        var back = await Api.SendAsync(admin, HttpMethod.Put, url, new JsonObject { ["value"] = "local_hash_chain", ["change_note"] = "Kiểm thử T4.5 trả lại lớp primary" }, ifMatch: now.Version);
        Assert.True(back.Status == 200, back.Body);
        var restored = await DecideAsync(ComplaintLeaderTa, "ledger_primary_network", "approve", Guid.Parse(back.Data["pending_change"]!["proposal_id"]!.GetValue<string>()));
        Assert.True(restored.Status == 200, restored.Body);
        Assert.Equal("local_hash_chain", (await Api.GetAsync(admin, url)).Data["value"]!.GetValue<string>());
    }

    /// <summary>POST /admin/settings/{key}/approve|reject (QT-S6) với thân SettingDecisionRequest.</summary>
    internal static Task<ApiResponse> DecideAsync(ServiceFixture fixture, Guid officerId, string key, string decision, Guid proposalId, string? note = null)
    {
        var body = new JsonObject { ["proposal_id"] = proposalId.ToString("D") };
        if (note is not null)
        {
            body["decision_note"] = note;
        }

        return Api.SendAsync(fixture.Officer(officerId), HttpMethod.Post, $"/api/v1/admin/settings/{key}/{decision}", body);
    }

    private Task<ApiResponse> DecideAsync(Guid officerId, string key, string decision, Guid proposalId, string? note = null) =>
        DecideAsync(fixture, officerId, key, decision, proposalId, note);

    // ------------------------------------------------------------------ Khiếu nại, tố cáo

    private static JsonObject ComplaintBody(string type, string? caseId, string title = "Phản ánh về thời gian xử lý hồ sơ") => new()
    {
        ["complaint_type"] = type,
        ["case_id"] = caseId,
        ["title"] = title,
        ["content"] = "Nội dung giả lập dùng cho kiểm thử, đủ dài theo quy định tối thiểu.",
        ["declaration_confirmed"] = true,
    };

    [Fact]
    public async Task Complaint_Feedback_ReceiptDueAt_ScopeAndAdminDenied()
    {
        var (caseId, citizen, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var client = fixture.Citizen(citizen);

        // QT-K4: phải cam đoan.
        var body = ComplaintBody("feedback", caseId);
        body["declaration_confirmed"] = false;
        Assert.Equal(400, (await Api.SendAsync(client, HttpMethod.Post, "/api/v1/complaints", body, idempotent: true)).Status);
        Assert.Equal(400, (await Api.SendAsync(client, HttpMethod.Post, "/api/v1/complaints", ComplaintBody("feedback", caseId))).Status);

        var created = await Api.SendAsync(client, HttpMethod.Post, "/api/v1/complaints", ComplaintBody("feedback", caseId), idempotent: true);
        Assert.True(created.Status == 201, created.Body);
        OpenApiContract.AssertResponse("/complaints", "post", 201, created.Body);
        var data = created.Data;
        var code = data["complaint_code"]!.GetValue<string>();
        Assert.Matches("^PA-[0-9]{4}-[0-9]{5}$", code);
        Assert.Equal("BN-" + code[3..], data["receipt_no"]!.GetValue<string>());
        Assert.Equal("submitted", data["status"]!.GetValue<string>());
        Assert.Equal("Chi nhánh giả lập khu vực I", data["assigned_unit"]!.GetValue<string>());
        var submittedAt = DateTimeOffset.Parse(data["submitted_at"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture);
        var dueAt = DateTimeOffset.Parse(data["due_at"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(ComplaintRules.EndOfDayAfter(submittedAt, 15, Gddd.Time.VietnamTime.Zone), dueAt);
        var id = data["id"]!.GetValue<string>();

        var evt = await Wait.ForEventAsync(fixture.Events, "complaint.submitted", p => p["complaint_id"]?.GetValue<string>() == id);
        EventSchemas.AssertValid(evt);

        // Công dân: danh sách và chi tiết của mình; công dân khác: 404.
        var mine = await Api.GetAsync(client, "/api/v1/complaints");
        Assert.True(mine.Status == 200, mine.Body);
        OpenApiContract.AssertResponse("/complaints", "get", 200, mine.Body);
        Assert.Contains(mine.Data.AsArray(), k => k!["id"]!.GetValue<string>() == id);
        Assert.Equal(404, (await Api.GetAsync(fixture.Citizen(Guid.CreateVersion7()), "/api/v1/complaints/" + id)).Status);

        // Cán bộ cùng địa bàn thấy; địa bàn khác không thấy (ràng buộc 10); quản trị hệ thống bị chặn (ràng buộc 9).
        var ta = await Api.GetAsync(fixture.Officer(ComplaintVerifierTa), "/api/v1/admin/complaints?complaint_type=feedback&page_size=100");
        Assert.True(ta.Status == 200, ta.Body);
        OpenApiContract.AssertResponse("/admin/complaints", "get", 200, ta.Body);
        Assert.Contains(ta.Data.AsArray(), k => k!["id"]!.GetValue<string>() == id);
        var nk = await Api.GetAsync(fixture.Officer(ComplaintVerifierNk), "/api/v1/admin/complaints?page_size=100");
        Assert.True(nk.Status == 200, nk.Body);
        Assert.DoesNotContain(nk.Data.AsArray(), k => k!["id"]!.GetValue<string>() == id);
        Assert.Equal(403, (await Api.GetAsync(fixture.Officer(SystemAdmin), "/api/v1/admin/complaints")).Status);
        Assert.Equal(403, (await Api.GetAsync(fixture.Officer(SettingsAdmin), "/api/v1/admin/complaints")).Status);

        // Lớp 2 (RLS) cũng chặn: phiên quản trị hệ thống không đọc được dòng nào kể cả khi bỏ bộ lọc lớp 1.
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.ForOfficer(SettingsAdmin, ["system_admin"], isCityWide: true, adminUnitCodes: [], canViewCaseContent: false));
        var db = scope.ServiceProvider.GetRequiredService<ITransactionDb>();
        Assert.Equal(0, await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.CountAsync(
            Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.IgnoreQueryFilters(db.Complaints), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Denunciation_IdentityMaskedAtQueryLayer_RevealAudited()
    {
        var (caseId, citizen, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var created = await Api.SendAsync(fixture.Citizen(citizen), HttpMethod.Post, "/api/v1/complaints",
            ComplaintBody("denunciation", caseId, "Tố cáo hành vi của cán bộ tiếp nhận"), idempotent: true);
        Assert.True(created.Status == 201, created.Body);
        var id = created.Data["id"]!.GetValue<string>();
        Assert.StartsWith("TC-", created.Data["complaint_code"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.True(await fixture.ScalarAsync<bool>("SELECT is_identity_protected FROM \"transaction\".complaint WHERE id = @id", ("id", Guid.Parse(id))));

        // Không có complaint.view_protected: danh tính không ra khỏi CSDL.
        var verifier = await Api.GetAsync(fixture.Officer(ComplaintVerifierTa), "/api/v1/admin/complaints?complaint_type=denunciation&page_size=100");
        var masked = verifier.Data.AsArray().Single(k => k!["id"]!.GetValue<string>() == id)!;
        Assert.True(masked["identity_hidden"]!.GetValue<bool>());
        Assert.Null(masked["reporter_citizen_id"]);
        Assert.DoesNotContain(citizen.ToString("D"), verifier.Body, StringComparison.Ordinal);

        // Lãnh đạo đơn vị có quyền: thấy, và lần xem được ghi nhật ký kiểm toán data_access.
        var leader = await Api.GetAsync(fixture.Officer(ComplaintLeaderTa), "/api/v1/admin/complaints?complaint_type=denunciation&page_size=100");
        var revealed = leader.Data.AsArray().Single(k => k!["id"]!.GetValue<string>() == id)!;
        Assert.False(revealed["identity_hidden"]!.GetValue<bool>());
        Assert.Equal(citizen.ToString("D"), revealed["reporter_citizen_id"]!.GetValue<string>());
        Assert.True(await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM \"transaction\".outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = 'complaint.identity_view' AND payload->>'target_id' = @id AND payload->>'category' = 'data_access'",
            ("id", id)) >= 1);
    }

    [Fact]
    public async Task Complaint_WithoutCase_OnlyCityWideScope_ProtectedHiddenWithoutPermission()
    {
        var citizen = Guid.CreateVersion7();
        var created = await Api.SendAsync(fixture.Citizen(citizen), HttpMethod.Post, "/api/v1/complaints",
            ComplaintBody("denunciation", null, "Tố cáo không gắn hồ sơ cụ thể nào"), idempotent: true);
        Assert.True(created.Status == 201, created.Body);
        var id = created.Data["id"]!.GetValue<string>();
        Assert.Null(created.Data["assigned_unit"]);

        var ta = await Api.GetAsync(fixture.Officer(ComplaintLeaderTa), "/api/v1/admin/complaints?page_size=100");
        Assert.DoesNotContain(ta.Data.AsArray(), k => k!["id"]!.GetValue<string>() == id);
        var city = await Api.GetAsync(fixture.Officer(ComplaintCityLeader), "/api/v1/admin/complaints?complaint_type=denunciation&page_size=100");
        Assert.True(city.Status == 200, city.Body);
        var row = city.Data.AsArray().Single(k => k!["id"]!.GetValue<string>() == id)!;
        Assert.Null(row["reporter_citizen_id"]);
    }

    [Fact]
    public async Task Appeal_AssignRespondAndSecondRound_BR071()
    {
        var (caseId, citizen, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var officer = fixture.Officer(OfficerTa);
        var rejected = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{caseId}/reject",
            new JsonObject { ["reject_reason_code"] = "no_certificate", ["signature"] = Api.Signature() },
            ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, caseId), idempotent: true);
        Assert.True(rejected.Status == 200, rejected.Body);

        var client = fixture.Citizen(citizen);
        var created = await Api.SendAsync(client, HttpMethod.Post, "/api/v1/complaints",
            ComplaintBody("appeal", caseId, "Không đồng ý quyết định từ chối hồ sơ"), idempotent: true);
        Assert.True(created.Status == 201, created.Body);
        var id = created.Data["id"]!.GetValue<string>();
        Assert.StartsWith("KN-", created.Data["complaint_code"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.NotNull(created.Data["appeal_deadline_at"]);

        var leader = fixture.Officer(ComplaintLeaderTa);
        // BR-071: không giao cho người đã ra quyết định bị khiếu nại.
        var self = await Api.SendAsync(leader, HttpMethod.Post, $"/api/v1/admin/complaints/{id}/assign",
            new JsonObject { ["assigned_unit"] = "Chi nhánh giả lập khu vực I", ["assigned_officer_id"] = OfficerTa.ToString("D") });
        Assert.Equal(403, self.Status);
        Assert.Contains("decision_maker_cannot_handle", self.Body, StringComparison.Ordinal);
        // Chỉ lãnh đạo đơn vị chuyển đơn vị giải trình.
        Assert.Equal(403, (await Api.SendAsync(fixture.Officer(ComplaintVerifierTa), HttpMethod.Post, $"/api/v1/admin/complaints/{id}/assign",
            new JsonObject { ["assigned_unit"] = "Chi nhánh giả lập khu vực I" })).Status);

        var assigned = await Api.SendAsync(leader, HttpMethod.Post, $"/api/v1/admin/complaints/{id}/assign",
            new JsonObject { ["assigned_unit"] = "Chi nhánh giả lập khu vực I", ["assigned_officer_id"] = ComplaintVerifierTa.ToString("D"), ["note"] = "Giao thẩm định lại" });
        Assert.True(assigned.Status == 200, assigned.Body);
        OpenApiContract.AssertResponse("/admin/complaints/{id}/assign", "post", 200, assigned.Body);
        Assert.Equal("processing", assigned.Data["status"]!.GetValue<string>());

        // Trả lời: căn cứ pháp lý và kết luận bắt buộc.
        var verifier = fixture.Officer(ComplaintVerifierTa);
        var noBasis = await Api.SendAsync(verifier, HttpMethod.Post, $"/api/v1/admin/complaints/{id}/responses",
            new JsonObject { ["content"] = "Giữ nguyên quyết định", ["conclusion"] = "upheld" });
        Assert.Equal(400, noBasis.Status);
        var badConclusion = await Api.SendAsync(verifier, HttpMethod.Post, $"/api/v1/admin/complaints/{id}/responses",
            new JsonObject { ["content"] = "Giữ nguyên", ["legal_basis"] = "Luật Khiếu nại 2011", ["conclusion"] = "dispute_resolved" });
        Assert.Equal(400, badConclusion.Status);
        var answered = await Api.SendAsync(verifier, HttpMethod.Post, $"/api/v1/admin/complaints/{id}/responses", new JsonObject
        {
            ["content"] = "Giữ nguyên quyết định từ chối hồ sơ (văn bản giả lập).",
            ["legal_basis"] = "Luật Khiếu nại 2011; Luật Đất đai 2024 (DỮ LIỆU GIẢ LẬP)",
            ["conclusion"] = "upheld",
            ["response_no"] = "GL-01/TL",
        });
        Assert.True(answered.Status == 201, answered.Body);
        OpenApiContract.AssertResponse("/admin/complaints/{id}/responses", "post", 201, answered.Body);
        Assert.Equal("answered", answered.Data["status"]!.GetValue<string>());
        EventSchemas.AssertValid(await Wait.ForEventAsync(fixture.Events, "complaint.answered", p => p["complaint_id"]?.GetValue<string>() == id));

        var detail = await Api.GetAsync(client, "/api/v1/complaints/" + id);
        Assert.True(detail.Status == 200, detail.Body);
        OpenApiContract.AssertResponse("/complaints/{id}", "get", 200, detail.Body);
        var response = Assert.Single(detail.Data["responses"]!.AsArray())!;
        Assert.Equal("upheld", response["conclusion"]!.GetValue<string>());
        Assert.Null(response["document_url"]);

        // Khiếu nại lần hai: văn bản mới appeal_round = 2, văn bản lần một đóng; không khiếu nại lần ba.
        var second = await Api.SendAsync(client, HttpMethod.Post, $"/api/v1/complaints/{id}/appeal",
            new JsonObject { ["content"] = "Không đồng ý kết quả giải quyết lần đầu, đề nghị xem xét lại.", ["declaration_confirmed"] = true });
        Assert.True(second.Status == 200, second.Body);
        OpenApiContract.AssertResponse("/complaints/{id}/appeal", "post", 200, second.Body);
        Assert.Equal(2, second.Data["appeal_round"]!.GetValue<int>());
        Assert.Equal("closed", (await Api.GetAsync(client, "/api/v1/complaints/" + id)).Data["status"]!.GetValue<string>());
        var third = await Api.SendAsync(client, HttpMethod.Post, $"/api/v1/complaints/{second.Data["id"]!.GetValue<string>()}/appeal",
            new JsonObject { ["content"] = "Thử khiếu nại lần ba trên văn bản lần hai.", ["declaration_confirmed"] = true });
        Assert.Equal(400, third.Status);
    }

    [Fact]
    public async Task Appeal_AfterWindow_AcceptedAndMarkedFiledAfterDeadline()
    {
        var (caseId, citizen, _) = await CaseFlowTests.SubmittedAsync(fixture);
        // DỮ LIỆU GIẢ LẬP: một quyết định từ chối đã ra 40 ngày trước (case_state_history chỉ thêm, không sửa được).
        await fixture.ExecuteAsync(
            """
            INSERT INTO "transaction".case_state_history
              (id, case_id, from_state, to_state, action_code, actor_kind, actor_officer_id, reject_reason_code, signature_id, occurred_at)
            VALUES (gen_random_uuid(), @c, 'verifying', 'rejected', 'reject', 'officer', @o, 'no_certificate', 'sig-gia-lap-t45', now() - interval '40 days')
            """, ("c", Guid.Parse(caseId)), ("o", OfficerTa));

        // BR-074 (task T4.C2): quá thời hiệu vẫn nhận, ghi rõ filed_after_deadline, không 422.
        var late = await Api.SendAsync(fixture.Citizen(citizen), HttpMethod.Post, "/api/v1/complaints",
            ComplaintBody("appeal", caseId, "Khiếu nại quá thời hiệu"), idempotent: true);
        Assert.True(late.Status == 201, late.Body);
        OpenApiContract.AssertResponse("/complaints", "post", 201, late.Body);
        Assert.True(late.Data["filed_after_deadline"]!.GetValue<bool>());
        Assert.Equal("submitted", late.Data["status"]!.GetValue<string>());

        var onTime = await Api.SendAsync(fixture.Citizen(citizen), HttpMethod.Post, "/api/v1/complaints",
            ComplaintBody("feedback", caseId, "Phản ánh không gắn quyết định"), idempotent: true);
        Assert.False(onTime.Data["filed_after_deadline"]!.GetValue<bool>());
    }

    // ------------------------------------------------------------------ Chi tiết hồ sơ của cán bộ

    [Fact]
    public async Task OfficerCaseDetail_CertificateParcelDetailSlaAndFees()
    {
        var (caseId, _, parcel) = await CaseFlowTests.SubmittedAsync(fixture);
        var officer = fixture.Officer(OfficerTa);
        var detail = await Api.GetAsync(officer, "/api/v1/admin/cases/" + caseId);
        Assert.True(detail.Status == 200, detail.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}", "get", 200, detail.Body);
        Assert.True(detail.Data.AsObject().ContainsKey("current_certificate_id"));
        // QT-CD5 (T4.C3): reference_price_vnd cùng nguồn với CasePriceAssessment (transaction_case.reference_price_vnd).
        var storedReference = await fixture.ScalarAsync<long?>(
            "SELECT reference_price_vnd::bigint FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(caseId)));
        Assert.NotNull(storedReference);
        Assert.Equal(storedReference, detail.Data["reference_price_vnd"]!.GetValue<long>());
        var pd = detail.Data["parcel_detail"]!;
        Assert.Equal("confirmed", pd["address_resolution_status"]!.GetValue<string>());
        var cert = Assert.Single(pd["certificates"]!.AsArray())!;
        Assert.Equal(parcel.Info.Certificates[0].CertificateNo, cert["certificate_no"]!.GetValue<string>());
        Assert.Equal("issued", cert["status"]!.GetValue<string>());
        Assert.NotNull(cert["issued_date"]);
        Assert.NotNull(detail.Data["sla"]!["step_limit_working_days"]);
        foreach (var item in detail.Data["fees"]?["items"]?.AsArray() ?? [])
        {
            Assert.True(item!.AsObject().ContainsKey("waive_reason"));
        }

        // Hồ sơ đã kết thúc: bước hiện tại không có hạn, step_limit_working_days là null (QT-CD3).
        var rejected = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{caseId}/reject",
            new JsonObject { ["reject_reason_code"] = "no_certificate", ["signature"] = Api.Signature() },
            ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, caseId), idempotent: true);
        Assert.True(rejected.Status == 200, rejected.Body);
        var closed = await Api.GetAsync(officer, "/api/v1/admin/cases/" + caseId);
        Assert.True(closed.Data["sla"]!.AsObject().ContainsKey("step_limit_working_days"));
        Assert.Null(closed.Data["sla"]!["step_limit_working_days"]);

        // land-parcel-service không gọi được: 502 INTEGRATION_UNAVAILABLE, không trả parcel_detail thiếu trường (QT-CD2).
        fixture.Parcels.Unavailable[parcel.Info.Id] = true;
        try
        {
            var down = await Api.GetAsync(officer, "/api/v1/admin/cases/" + caseId);
            Assert.Equal(502, down.Status);
            OpenApiContract.AssertError(down.Body, "INTEGRATION_UNAVAILABLE");
        }
        finally
        {
            fixture.Parcels.Unavailable.TryRemove(parcel.Info.Id, out _);
        }
    }

    // ------------------------------------------------------------------ CaseAccessService (hợp đồng T4.C1)

    internal static async Task<Gddd.Transaction.V1.GetCaseAccessContextResponse> AccessContextAsync(ServiceFixture fixture, string caseId)
    {
        using var channel = Grpc.Net.Client.GrpcChannel.ForAddress(fixture.Factory.Server.BaseAddress,
            new Grpc.Net.Client.GrpcChannelOptions { HttpHandler = fixture.Factory.Server.CreateHandler() });
        var client = new Gddd.Transaction.V1.CaseAccessService.CaseAccessServiceClient(channel);
        return await client.GetCaseAccessContextAsync(new Gddd.Transaction.V1.GetCaseAccessContextRequest { CaseId = caseId }, cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task CaseAccessContext_DecisionIssuedAt_FromRejectNotReturn_CompletedAtAbsentUntilCompleted()
    {
        var (caseId, _, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var open = await AccessContextAsync(fixture, caseId);
        Assert.Null(open.CompletedAt);
        Assert.Null(open.DecisionIssuedAt);

        var officer = fixture.Officer(OfficerTa);
        var rejected = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{caseId}/reject",
            new JsonObject { ["reject_reason_code"] = "no_certificate", ["signature"] = Api.Signature() },
            ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, caseId), idempotent: true);
        Assert.True(rejected.Status == 200, rejected.Body);
        var decided = await AccessContextAsync(fixture, caseId);
        Assert.Null(decided.CompletedAt);
        var expected = await fixture.ScalarAsync<DateTime>(
            "SELECT occurred_at FROM \"transaction\".case_state_history WHERE case_id = @c AND action_code = 'reject'", ("c", Guid.Parse(caseId)));
        Assert.Equal(new DateTimeOffset(DateTime.SpecifyKind(expected, DateTimeKind.Utc)), decided.DecisionIssuedAt.ToDateTimeOffset());

        // return (trả lại vì quá hạn bổ sung) không phải quyết định về nội dung.
        var (other, _, _) = await CaseFlowTests.SubmittedAsync(fixture);
        await fixture.ExecuteAsync(
            """
            INSERT INTO "transaction".case_state_history (id, case_id, from_state, to_state, action_code, actor_kind, occurred_at)
            VALUES (gen_random_uuid(), @c, 'awaiting_supplement', 'returned', 'return', 'system', now())
            """, ("c", Guid.Parse(other)));
        Assert.Null((await AccessContextAsync(fixture, other)).DecisionIssuedAt);
    }

    // ------------------------------------------------------------------ SetParcelCaseHold gửi lại

    [Fact]
    public async Task ResendOpenCaseHolds_SendsCaseCodeAndCaseEndedFalse_Idempotent()
    {
        var open = await CaseFlowTests.SubmittedAsync(fixture);
        var draft = await CaseFlowTests.DraftAsync(fixture);
        var hold = new FakeParcelHold();
        var ct = TestContext.Current.CancellationToken;

        async Task<ParcelHoldResyncResult> RunAsync()
        {
            await using var scope = fixture.Factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.ForServiceAccount("t45-resync"));
            scope.ServiceProvider.GetRequiredService<ActorContext>().SetSystem("t45-resync");
            var sp = scope.ServiceProvider;
            var commands = new SystemCaseCommands(sp.GetRequiredService<ITransactionDb>(), sp.GetRequiredService<CaseWorkflow>(), sp.GetRequiredService<OfficerCaseCommands>(), hold);
            return await commands.ResendOpenCaseHoldsAsync(7, ct);
        }

        var first = await RunAsync();
        Assert.Equal(0, first.Failed);
        var call = Assert.Single(hold.Calls, c => c.CaseId == Guid.Parse(open.Id));
        Assert.True(call.HasOpenCase);
        Assert.False(call.CaseEnded);
        Assert.Equal(open.Parcel.Info.Id, call.ParcelId);
        Assert.False(string.IsNullOrEmpty(call.CaseCode));
        Assert.DoesNotContain(hold.Calls, c => c.CaseId == Guid.Parse(draft.Id));

        // Chạy lại: cùng lời gọi, không có gì khác (idempotent).
        var second = await RunAsync();
        Assert.Equal(0, second.Failed);
        Assert.Equal(2, hold.Calls.Count(c => c.CaseId == Guid.Parse(open.Id)));
        Assert.All(hold.Calls.Where(c => c.CaseId == Guid.Parse(open.Id)), c => Assert.Equal(call, c));

        // Thửa tạm lỗi: đếm vào Failed, không dừng cả lượt.
        hold.FailuresLeft[open.Parcel.Info.Id] = 1;
        var third = await RunAsync();
        Assert.Equal(1, third.Failed);
    }
}
