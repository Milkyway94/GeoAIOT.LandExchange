using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Transaction.Api.Auth;
using Transaction.Application;
using static Transaction.Integration.Tests.FakeOfficerAccess;

namespace Transaction.Integration.Tests;

/// <summary>
/// Task T4.16 (hợp đồng T4.C2): phê duyệt, từ chối đề nghị cấu hình (QT-S6–QT-S9), mã khiếu nại từ
/// business_code_sequence (QT-K9), lọc danh sách khiếu nại, ghi mốc văn bản trả lời cuối cùng (QT-K8).
/// Chỉ dùng khoá export_approval_records (không test nào khác của transaction-service sửa).
/// </summary>
public sealed class T416Tests(ServiceFixture fixture)
{
    private const string Key = "export_approval_records";
    private const string Url = "/api/v1/admin/settings/" + Key;

    [Fact]
    public async Task Settings_ProposeRejectReplaceApprove_SelfApprovalForbidden_LedgerAndHistory()
    {
        var leader = fixture.Officer(SettingsLeader);
        var before = await Api.GetAsync(leader, Url);
        Assert.True(before.Status == 200, before.Body);
        var original = before.Data["value"]!.GetValue<int>();

        // Đề nghị: giá trị, version không đổi, có pending_change.
        var proposed = await Propose(leader, original + 100, before.Version);
        Assert.True(proposed.Status == 200, proposed.Body);
        OpenApiContract.AssertResponse("/admin/settings/{key}", "put", 200, proposed.Body);
        Assert.Equal(original, proposed.Data["value"]!.GetValue<int>());
        Assert.Equal(before.Version, proposed.Version);
        var proposalId = Guid.Parse(proposed.Data["pending_change"]!["proposal_id"]!.GetValue<string>());

        // QT-S8: người đề nghị không tự phê duyệt, tự từ chối.
        var self = await T45Tests.DecideAsync(fixture, SettingsLeader, Key, "approve", proposalId);
        Assert.Equal(403, self.Status);
        OpenApiContract.AssertError(self.Body, "PUBLISH_SELF_APPROVAL_FORBIDDEN");
        var selfReject = await T45Tests.DecideAsync(fixture, SettingsLeader, Key, "reject", proposalId, "Tự từ chối đề nghị của mình");
        Assert.Equal(403, selfReject.Status);

        // Từ chối: bắt buộc decision_note tối thiểu 10 ký tự; proposal_id lạ là 409 not_pending.
        Assert.Equal(400, (await T45Tests.DecideAsync(fixture, ComplaintLeaderTa, Key, "reject", proposalId)).Status);
        Assert.Equal(400, (await T45Tests.DecideAsync(fixture, ComplaintLeaderTa, Key, "reject", proposalId, "ngắn")).Status);
        var stranger = await T45Tests.DecideAsync(fixture, ComplaintLeaderTa, Key, "reject", Guid.CreateVersion7(), "Đề nghị không tồn tại");
        Assert.Equal(409, stranger.Status);
        Assert.Contains("not_pending", stranger.Body, StringComparison.Ordinal);
        var rejected = await T45Tests.DecideAsync(fixture, ComplaintLeaderTa, Key, "reject", proposalId, "Chưa có căn cứ nâng ngưỡng kết xuất");
        Assert.True(rejected.Status == 200, rejected.Body);
        OpenApiContract.AssertResponse("/admin/settings/{key}/reject", "post", 200, rejected.Body);
        Assert.Equal(original, rejected.Data["value"]!.GetValue<int>());
        Assert.Null(rejected.Data["pending_change"]);
        Assert.Equal(before.Version, rejected.Version);

        // Lịch sử: dòng rejected trỏ tới đề nghị, effective_from rỗng.
        var history = await Api.GetAsync(fixture.Officer(SettingsAdmin), "/api/v1/admin/settings/history?setting_key=" + Key);
        Assert.True(history.Status == 200, history.Body);
        OpenApiContract.AssertResponse("/admin/settings/history", "get", 200, history.Body);
        var top = history.Data.AsArray()[0]!;
        Assert.Equal("rejected", top["change_kind"]!.GetValue<string>());
        Assert.Equal(proposalId.ToString("D"), top["proposal_id"]!.GetValue<string>());
        Assert.Equal(ComplaintLeaderTa.ToString("D"), top["rejected_by_officer_id"]!.GetValue<string>());
        Assert.Null(top["effective_from"]);
        var proposalRow = history.Data.AsArray().Single(r => r!["id"]!.GetValue<string>() == proposalId.ToString("D"))!;
        Assert.Equal("proposed", proposalRow["change_kind"]!.GetValue<string>());
        Assert.False(proposalRow["pending"]!.GetValue<bool>());

        // QT-S9: dòng rejected ghi mốc setting_change, dòng proposed chỉ kiểm toán.
        await AssertLedgerAsync(top["audit_log_id"]!.GetValue<string>(), top["id"]!.GetValue<string>());
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM \"transaction\".outbox_event WHERE event_name = 'audit.entry_recorded' AND aggregate_id = @a AND payload->'ledger_record' = 'null'::jsonb",
            ("a", proposalRow["audit_log_id"]!.GetValue<string>())));

        // QT-S7: đề nghị mới thay đề nghị cũ; đề nghị cũ không phê duyệt được nữa.
        var first = await Propose(leader, original + 200, before.Version);
        var second = await Propose(leader, original + 300, before.Version);
        Assert.Equal(original + 300, second.Data["pending_change"]!["new_value"]!.GetValue<int>());
        var stale = await T45Tests.DecideAsync(fixture, ComplaintLeaderTa, Key, "approve", Guid.Parse(first.Data["pending_change"]!["proposal_id"]!.GetValue<string>()));
        Assert.Equal(409, stale.Status);

        // GET /admin/settings nhóm theo group_code, có pending_change.
        var list = await Api.GetAsync(leader, "/api/v1/admin/settings");
        Assert.True(list.Status == 200, list.Body);
        OpenApiContract.AssertResponse("/admin/settings", "get", 200, list.Body);
        var row = list.Data["control_threshold"]!.AsArray().Single(s => s!["key"]!.GetValue<string>() == Key)!;
        Assert.Equal(original + 300, row["pending_change"]!["new_value"]!.GetValue<int>());

        // Phê duyệt: áp dụng, tăng version, phát setting.changed, ghi mốc.
        var approved = await T45Tests.DecideAsync(fixture, ComplaintLeaderTa, Key, "approve",
            Guid.Parse(second.Data["pending_change"]!["proposal_id"]!.GetValue<string>()), "Đồng ý nâng ngưỡng theo đề nghị");
        Assert.True(approved.Status == 200, approved.Body);
        Assert.Equal(original + 300, approved.Data["value"]!.GetValue<int>());
        Assert.Equal(before.Version + 1, approved.Version);
        Assert.NotNull(approved.Data["effective_from"]);
        EventSchemas.AssertValid(await Wait.ForEventAsync(fixture.Events, "setting.changed",
            p => p["setting_key"]?.GetValue<string>() == Key && p["new_value"]?.GetValue<int>() == original + 300));
        var approvedRow = (await Api.GetAsync(fixture.Officer(SettingsAdmin), "/api/v1/admin/settings/history?setting_key=" + Key)).Data.AsArray()[0]!;
        Assert.Equal("approved", approvedRow["change_kind"]!.GetValue<string>());
        Assert.Equal("Đồng ý nâng ngưỡng theo đề nghị", approvedRow["decision_note"]!.GetValue<string>());
        await AssertLedgerAsync(approvedRow["audit_log_id"]!.GetValue<string>(), approvedRow["id"]!.GetValue<string>());

        // Trả lại giá trị gốc.
        var back = await Propose(leader, original, approved.Version);
        var restored = await T45Tests.DecideAsync(fixture, ComplaintLeaderTa, Key, "approve", Guid.Parse(back.Data["pending_change"]!["proposal_id"]!.GetValue<string>()));
        Assert.True(restored.Status == 200, restored.Body);
        Assert.Equal(original, restored.Data["value"]!.GetValue<int>());
    }

    /// <summary>
    /// Task T4.23: đồng hồ hệ thống lùi giữa hai lần ghi (systemd-timesyncd trên WSL2 bước lùi khoảng 2 giây mỗi chu kỳ
    /// đồng bộ). Thứ tự lịch sử và "đề nghị đang chờ" phải theo thứ tự ghi của khoá, không theo đồng hồ treo tường: đề
    /// nghị sau vẫn là đề nghị chờ, dòng rejected vẫn đứng đầu lịch sử. Cùng lớp với test trên vì dùng chung khoá (chạy tuần tự).
    /// </summary>
    [Fact]
    public async Task Settings_WallClockStepsBack_HistoryAndPendingFollowWriteOrder()
    {
        var clock = new SteppingClock();
        await using var factory = fixture.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(clock);
        }));
        HttpClient As(Guid officerId)
        {
            var client = factory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fixture.Token(AuthOptions.OfficerScheme, officerId));
            return client;
        }

        var leader = As(SettingsLeader);
        var before = await Api.GetAsync(leader, Url);
        Assert.True(before.Status == 200, before.Body);
        var original = before.Data["value"]!.GetValue<int>();

        var first = await Propose(leader, original + 400, before.Version);
        Assert.True(first.Status == 200, first.Body);
        clock.Offset = TimeSpan.FromSeconds(-2);
        var second = await Propose(leader, original + 500, before.Version);
        Assert.True(second.Status == 200, second.Body);
        var firstId = first.Data["pending_change"]!["proposal_id"]!.GetValue<string>();
        var secondId = second.Data["pending_change"]!["proposal_id"]!.GetValue<string>();

        // Đọc lại từ CSDL: đề nghị ghi sau là đề nghị chờ; đề nghị trước không quyết được nữa (QT-S7).
        var current = await Api.GetAsync(leader, Url);
        Assert.Equal(secondId, current.Data["pending_change"]!["proposal_id"]!.GetValue<string>());
        var decide = new JsonObject { ["proposal_id"] = firstId };
        Assert.Equal(409, (await Api.SendAsync(As(ComplaintLeaderTa), HttpMethod.Post, Url + "/approve", decide)).Status);

        clock.Offset = TimeSpan.FromSeconds(-4);
        var rejected = await Api.SendAsync(As(ComplaintLeaderTa), HttpMethod.Post, Url + "/reject",
            new JsonObject { ["proposal_id"] = secondId, ["decision_note"] = "Kiểm thử đồng hồ lùi khi từ chối" });
        Assert.True(rejected.Status == 200, rejected.Body);
        Assert.Null(rejected.Data["pending_change"]);
        Assert.Null((await Api.GetAsync(leader, Url)).Data["pending_change"]);

        var history = await Api.GetAsync(As(SettingsAdmin), "/api/v1/admin/settings/history?setting_key=" + Key);
        Assert.True(history.Status == 200, history.Body);
        var rows = history.Data.AsArray();
        Assert.Equal(["rejected", "proposed", "proposed"], rows.Take(3).Select(r => r!["change_kind"]!.GetValue<string>()));
        Assert.Equal(secondId, rows[0]!["proposal_id"]!.GetValue<string>());
        Assert.Equal(secondId, rows[1]!["id"]!.GetValue<string>());
        Assert.Equal(firstId, rows[2]!["id"]!.GetValue<string>());
        Assert.All(rows.Take(3), r => Assert.False(r!["pending"]!.GetValue<bool>()));
        var times = rows.Take(3).Select(r => DateTimeOffset.Parse(r!["created_at"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture)).ToList();
        Assert.All(times.Zip(times.Skip(1)), p => Assert.True(p.First > p.Second, history.Body));
    }

    /// <summary>
    /// Task T4.31 (transaction V014, docs/03 mục 2.8): "đề nghị đang chờ" và thứ tự lịch sử xét theo seq do CSDL cấp, không
    /// theo created_at. Hai đề nghị ghi thẳng vào CSDL (giả lập đồng hồ máy khác lùi một giờ): đề nghị ghi sau mang created_at
    /// sớm hơn vẫn là đề nghị chờ và đứng trước trong lịch sử. Cùng lớp với hai test trên vì dùng chung khoá (chạy tuần tự).
    /// </summary>
    [Fact]
    public async Task Settings_LaterProposalWithEarlierCreatedAt_PendingAndHistoryFollowSeq()
    {
        var leader = fixture.Officer(SettingsLeader);
        var before = await Api.GetAsync(leader, Url);
        Assert.True(before.Status == 200, before.Body);
        var original = before.Data["value"]!.GetValue<int>();
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        const string insert = """
            INSERT INTO "transaction".system_setting_history
              (id, setting_key, old_value, new_value, change_note, changed_by_officer_id, changed_by_label, change_kind, effective_from, created_at)
            VALUES (@id, @key, to_jsonb(@old), to_jsonb(@new), 'Đề nghị kiểm thử thứ tự seq (giả lập)', @by, 'Cán bộ giả lập', 'proposed', @at, @at)
            """;
        var now = DateTimeOffset.UtcNow;
        await fixture.ExecuteAsync(insert, ("id", first), ("key", Key), ("old", original), ("new", original + 600), ("by", SettingsAdmin), ("at", now));
        await fixture.ExecuteAsync(insert, ("id", second), ("key", Key), ("old", original), ("new", original + 700), ("by", SettingsAdmin), ("at", now.AddHours(-1)));
        Assert.True(await fixture.ScalarAsync<bool>(
            "SELECT (SELECT seq FROM \"transaction\".system_setting_history WHERE id = @a) < (SELECT seq FROM \"transaction\".system_setting_history WHERE id = @b)",
            ("a", first), ("b", second)));

        var current = await Api.GetAsync(leader, Url);
        Assert.Equal(second.ToString("D"), current.Data["pending_change"]!["proposal_id"]!.GetValue<string>());
        var history = await Api.GetAsync(fixture.Officer(SettingsAdmin), "/api/v1/admin/settings/history?setting_key=" + Key);
        Assert.True(history.Status == 200, history.Body);
        var rows = history.Data.AsArray();
        Assert.Equal(second.ToString("D"), rows[0]!["id"]!.GetValue<string>());
        Assert.True(rows[0]!["pending"]!.GetValue<bool>());
        Assert.Equal(first.ToString("D"), rows[1]!["id"]!.GetValue<string>());
        Assert.False(rows[1]!["pending"]!.GetValue<bool>());
        Assert.Equal(409, (await T45Tests.DecideAsync(fixture, ComplaintLeaderTa, Key, "approve", first)).Status);

        // Dọn: từ chối đề nghị chờ (người quyết định khác người đề nghị), khoá về trạng thái không có đề nghị chờ.
        var rejected = await T45Tests.DecideAsync(fixture, ComplaintLeaderTa, Key, "reject", second, "Dọn đề nghị kiểm thử thứ tự seq");
        Assert.True(rejected.Status == 200, rejected.Body);
        Assert.Null(rejected.Data["pending_change"]);
        Assert.Equal(original, rejected.Data["value"]!.GetValue<int>());
    }

    [Fact]
    public async Task Complaint_CodeFromBusinessSequence_Filters_FinalResponseAnchored()
    {
        var (caseId, citizen, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var client = fixture.Citizen(citizen);
        var created = await Api.SendAsync(client, HttpMethod.Post, "/api/v1/complaints", new JsonObject
        {
            ["complaint_type"] = "feedback",
            ["case_id"] = caseId,
            ["title"] = "Phản ánh kiểm thử bộ đếm mã",
            ["content"] = "Nội dung giả lập dùng cho kiểm thử, đủ dài theo quy định tối thiểu.",
            ["declaration_confirmed"] = true,
        }, idempotent: true);
        Assert.True(created.Status == 201, created.Body);
        var code = created.Data["complaint_code"]!.GetValue<string>();
        var id = created.Data["id"]!.GetValue<string>();

        // QT-K9: số thứ tự của mã không vượt bộ đếm complaint của năm; BN- cùng số.
        var year = int.Parse(code.AsSpan(3, 4), System.Globalization.CultureInfo.InvariantCulture);
        var last = await fixture.ScalarAsync<long>(
            "SELECT last_value FROM \"transaction\".business_code_sequence WHERE code_kind = 'complaint' AND code_year = @y", ("y", year));
        Assert.True(int.Parse(code[8..], System.Globalization.CultureInfo.InvariantCulture) <= last);
        Assert.Equal("BN-" + code[3..], created.Data["receipt_no"]!.GetValue<string>());

        // Lọc nhiều trạng thái và quá hạn.
        var leader = fixture.Officer(ComplaintLeaderTa);
        var listed = await Api.GetAsync(leader, "/api/v1/admin/complaints?status=submitted&status=processing&complaint_type=feedback&complaint_type=appeal&overdue=false&page_size=100");
        Assert.True(listed.Status == 200, listed.Body);
        OpenApiContract.AssertResponse("/admin/complaints", "get", 200, listed.Body);
        var item = listed.Data.AsArray().Single(k => k!["id"]!.GetValue<string>() == id)!;
        Assert.False(item["overdue"]!.GetValue<bool>());
        Assert.False(item["filed_after_deadline"]!.GetValue<bool>());
        Assert.True(item.AsObject().ContainsKey("closed_at"));
        var overdue = await Api.GetAsync(leader, "/api/v1/admin/complaints?overdue=true&page_size=100");
        Assert.DoesNotContain(overdue.Data.AsArray(), k => k!["id"]!.GetValue<string>() == id);
        var answeredOnly = await Api.GetAsync(leader, "/api/v1/admin/complaints?status=answered&page_size=100");
        Assert.DoesNotContain(answeredOnly.Data.AsArray(), k => k!["id"]!.GetValue<string>() == id);

        // Văn bản chưa cuối cùng: không ghi mốc. Văn bản cuối cùng: ghi mốc complaint_response (QT-K8).
        var verifier = fixture.Officer(ComplaintVerifierTa);
        var draft = await Api.SendAsync(verifier, HttpMethod.Post, $"/api/v1/admin/complaints/{id}/responses", new JsonObject
        {
            ["content"] = "Văn bản trung gian (giả lập).",
            ["legal_basis"] = "Luật Tiếp công dân 2013 (DỮ LIỆU GIẢ LẬP)",
            ["conclusion"] = "transferred",
            ["responded_by_unit"] = "Chi nhánh giả lập khu vực I",
            ["is_final"] = false,
        });
        Assert.True(draft.Status == 201, draft.Body);
        var final = await Api.SendAsync(verifier, HttpMethod.Post, $"/api/v1/admin/complaints/{id}/responses", new JsonObject
        {
            ["content"] = "Đã tiếp thu phản ánh (văn bản giả lập).",
            ["legal_basis"] = "Luật Tiếp công dân 2013 (DỮ LIỆU GIẢ LẬP)",
            ["conclusion"] = "accepted",
            ["responded_by_unit"] = "Chi nhánh giả lập khu vực I",
        });
        Assert.True(final.Status == 201, final.Body);
        Assert.Equal("answered", final.Data["status"]!.GetValue<string>());

        var finalId = await fixture.ScalarAsync<Guid>(
            "SELECT id FROM \"transaction\".complaint_response WHERE complaint_id = @c AND is_final", ("c", Guid.Parse(id)));
        var sql = "SELECT count(*) FROM \"transaction\".outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = 'complaint.respond' AND payload->>'target_id' = @c AND payload->'ledger_record' <> 'null'::jsonb";
        Assert.Equal(1L, await fixture.ScalarAsync<long>(sql, ("c", id)));
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM \"transaction\".outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->'ledger_record'->>'record_type' = 'complaint_response' AND payload->'ledger_record'->>'record_id' = @r AND payload->>'anchor_mode' = 'batch'",
            ("r", finalId.ToString("D"))));
    }

    private static Task<ApiResponse> Propose(HttpClient client, int value, int version) =>
        Api.SendAsync(client, HttpMethod.Put, Url, new JsonObject { ["value"] = value, ["change_note"] = "Kiểm thử T4.16 đề nghị ngưỡng kết xuất" }, ifMatch: version);

    private async Task AssertLedgerAsync(string auditId, string historyId)
    {
        var recordType = await fixture.ScalarAsync<string>(
            "SELECT payload->'ledger_record'->>'record_type' FROM \"transaction\".outbox_event WHERE event_name = 'audit.entry_recorded' AND aggregate_id = @a",
            ("a", auditId));
        Assert.Equal("setting_change", recordType);
        Assert.Equal(historyId, await fixture.ScalarAsync<string>(
            "SELECT payload->'ledger_record'->>'record_id' FROM \"transaction\".outbox_event WHERE event_name = 'audit.entry_recorded' AND aggregate_id = @a",
            ("a", auditId)));
    }
}

/// <summary>Đồng hồ hệ thống cộng độ lệch đặt được (mô phỏng đồng hồ treo tường bị đồng bộ NTP kéo lùi).</summary>
internal sealed class SteppingClock : TimeProvider
{
    public TimeSpan Offset { get; set; }

    public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + Offset;
}
