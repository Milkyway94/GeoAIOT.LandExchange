using System.Text.Json.Nodes;
using static Transaction.Integration.Tests.FakeOfficerAccess;

namespace Transaction.Integration.Tests;

/// <summary>
/// T2.6d: thay đổi phá vỡ của T2.C3 (V005 và hợp đồng API): từ chối không có lý do tự do, thân đóng, verification_check
/// chỉ thêm, supplementary_check, nhận việc xác thực, cán bộ nhận phân công, giấy tiếp nhận, thủ tục theo hình thức,
/// tra theo case_code, state_counts, khối mới của CitizenCaseDetail, ghi chú action_code = note.
/// </summary>
public sealed class T26dTests(ServiceFixture fixture)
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

    private Task<long> CountAsync(string sql, string id) => fixture.ScalarAsync<long>(sql, ("id", Guid.Parse(id)));

    [Fact]
    public async Task Claim_MovesReceivedToVerifying_AssignsCaller_AndWritesBothCheckTables()
    {
        var (id, _) = await ReceivedAsync();
        var officer = fixture.Officer(OfficerTa);

        var claimed = await ClaimAsync(officer, id);
        Assert.True(claimed.Status == 200, claimed.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}/verification/claim", "post", 200, claimed.Body);
        Assert.Equal(4, claimed.Data["total_count"]!.GetValue<int>());
        Assert.Single(claimed.Data["supplementary_checks"]!.AsArray());
        Assert.Equal("verifying", await fixture.ScalarAsync<string>("SELECT state::text FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(id))));
        Assert.Equal(1L, await CountAsync(
            $"SELECT count(*) FROM transaction.case_assignment WHERE case_id = @id AND role_code = 'verification_officer' AND released_at IS NULL AND officer_id = '{OfficerTa:D}'", id));
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM transaction.supplementary_check WHERE case_id = @id AND superseded_at IS NULL AND is_preliminary", id));

        // Nhận việc lần hai: hồ sơ đã verifying.
        var again = await ClaimAsync(officer, id);
        Assert.Equal(422, again.Status);
        OpenApiContract.AssertError(again.Body, "CASE_INVALID_TRANSITION");
    }

    [Fact]
    public async Task Claim_AssignedToAnotherOfficer_IsInvalidTransition()
    {
        var (id, _) = await ReceivedAsync();
        var assign = await Api.SendAsync(fixture.Officer(LeaderTa), HttpMethod.Post, $"/api/v1/admin/cases/{id}/assign",
            new JsonObject { ["officer_id"] = LeaderTa.ToString("D"), ["role_code"] = "verification_officer" });
        Assert.True(assign.Status == 200, assign.Body);

        var claimed = await ClaimAsync(fixture.Officer(OfficerTa), id);
        Assert.Equal(422, claimed.Status);
        OpenApiContract.AssertError(claimed.Body, "CASE_INVALID_TRANSITION");
        Assert.Equal("received", await fixture.ScalarAsync<string>("SELECT state::text FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(id))));
    }

    [Fact]
    public async Task Refresh_DoesNotChangeState_AndKeepsOldChecks_AsSuperseded()
    {
        var (id, _) = await ReceivedAsync();
        var officer = fixture.Officer(OfficerTa);

        // received: refresh không còn nhận việc; người gọi chưa được phân công xác thực nên 403 (task T2.C5).
        var early = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/verification/refresh");
        Assert.Equal(403, early.Status);
        OpenApiContract.AssertError(early.Body, "PERMISSION_DENIED");

        Assert.True((await ClaimAsync(officer, id)).Status == 200);
        var before = await CountAsync("SELECT count(*) FROM transaction.verification_check WHERE case_id = @id", id);
        var version = await CaseFlowTests.OfficerVersionAsync(officer, id);

        var refreshed = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/verification/refresh");
        Assert.True(refreshed.Status == 200, refreshed.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}/verification/refresh", "post", 200, refreshed.Body);
        Assert.Equal(version, await CaseFlowTests.OfficerVersionAsync(officer, id));
        Assert.Equal("verifying", await fixture.ScalarAsync<string>("SELECT state::text FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(id))));

        // BR-015: thêm 4 bản mới, 4 bản cũ đặt superseded_*; đúng 4 bản tự kiểm hiện hành.
        Assert.Equal(before + 4, await CountAsync("SELECT count(*) FROM transaction.verification_check WHERE case_id = @id", id));
        Assert.Equal(4L, await CountAsync("SELECT count(*) FROM transaction.verification_check WHERE case_id = @id AND is_preliminary AND superseded_at IS NULL", id));
        Assert.Equal(0L, await CountAsync(
            "SELECT count(*) FROM transaction.verification_check o WHERE o.case_id = @id AND o.superseded_at IS NOT NULL AND NOT EXISTS (SELECT 1 FROM transaction.verification_check n WHERE n.id = o.superseded_by)", id));
        Assert.True(await CountAsync("SELECT count(*) FROM transaction.supplementary_check WHERE case_id = @id AND superseded_at IS NOT NULL", id) >= 1);
    }

    [Fact]
    public async Task DecideCondition_Twice_AppendsOfficialRow_AndSupersedesPrevious()
    {
        var (id, _) = await ReceivedAsync();
        var officer = fixture.Officer(OfficerTa);
        Assert.True((await ClaimAsync(officer, id)).Status == 200);
        foreach (var result in new[] { "manual_check", "pass" })
        {
            var r = await Api.SendAsync(officer, HttpMethod.Patch, $"/api/v1/admin/cases/{id}/verification/no_dispute",
                new JsonObject { ["result"] = result, ["data_source"] = "court", ["source_reference"] = "Tra cứu giả lập" },
                ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id));
            Assert.True(r.Status == 200, r.Body);
            OpenApiContract.AssertResponse("/admin/cases/{id}/verification/{condition_code}", "patch", 200, r.Body);
        }

        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM transaction.verification_check WHERE case_id = @id AND condition_code = 'no_dispute' AND NOT is_preliminary", id));
        Assert.Equal("pass", await fixture.ScalarAsync<string>(
            "SELECT result::text FROM transaction.verification_check WHERE case_id = @id AND condition_code = 'no_dispute' AND NOT is_preliminary AND superseded_at IS NULL", ("id", Guid.Parse(id))));

        var detail = await Api.GetAsync(officer, $"/api/v1/admin/cases/{id}/verification");
        Assert.True(detail.Status == 200, detail.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}/verification", "get", 200, detail.Body);
        Assert.Equal(4, detail.Data["conditions"]!.AsArray().Count);
    }

    [Fact]
    public async Task Approve_SupplementaryFail_WarnsByDefault_AndStoresOfficialSupplementaryCheck()
    {
        var (id, _) = await ReceivedAsync();
        var officer = fixture.Officer(OfficerTa);
        Assert.True((await ClaimAsync(officer, id)).Status == 200);
        var approve = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/approve", new JsonObject
        {
            ["verification_results"] = new JsonArray(
                Pass("has_certificate", "ilis"), Pass("no_dispute", "court"), Pass("no_seizure", "enforcement_agency"), Pass("within_term", "ilis")),
            ["supplementary_check_results"] = new JsonArray(new JsonObject { ["check_code"] = "no_right_restriction", ["result"] = "fail", ["data_source"] = "planning_db" }),
            ["signature"] = Api.Signature(),
        }, ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id), idempotent: true);

        // CC-167 mặc định cảnh báo: vẫn duyệt, ghi kết luận chính thức của kiểm bổ sung (có checked_by).
        Assert.True(approve.Status == 200, approve.Body);
        Assert.Equal("fail", await fixture.ScalarAsync<string>(
            "SELECT result::text FROM transaction.supplementary_check WHERE case_id = @id AND NOT is_preliminary AND superseded_at IS NULL AND checked_by IS NOT NULL", ("id", Guid.Parse(id))));
        Assert.Equal(4L, await CountAsync("SELECT count(*) FROM transaction.verification_check WHERE case_id = @id AND NOT is_preliminary AND superseded_at IS NULL", id));
        Assert.Equal("true", await fixture.ScalarAsync<string>(
            "SELECT payload->'details'->>'supplementary_warning' FROM transaction.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id AND payload->>'action_code' = 'case.approve'",
            ("id", id)));
    }

    [Fact]
    public async Task Reject_StoresNoFreeText_AndCitizenDetail_ShowsReasonAndPendingAnchor()
    {
        var (id, citizen) = await ReceivedAsync();
        var officer = fixture.Officer(OfficerTa);

        var before = await Api.GetAsync(fixture.Citizen(citizen), "/api/v1/cases/" + id);
        Assert.True(before.Status == 200, before.Body);
        OpenApiContract.AssertResponse("/cases/{id}", "get", 200, before.Body);
        Assert.Null(before.Data["decision_anchor"]);
        Assert.Null(before.Data["reject_reason"]);
        Assert.Equal(Seed.UnitTa, before.Data["handling_agency"]!["admin_unit"]!["code"]!.GetValue<string>());
        Assert.Equal(FakeOfficerDirectory.BranchId.ToString("D"), before.Data["handling_agency"]!["registry_branch"]!["id"]!.GetValue<string>());
        Assert.True((await ClaimAsync(officer, id)).Status == 200);

        var unknownField = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/reject",
            new JsonObject { ["reject_reason_code"] = "no_certificate", ["signature"] = Api.Signature(), ["note"] = "Ghi chú tự do" },
            ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id), idempotent: true);
        Assert.Equal(400, unknownField.Status);
        OpenApiContract.AssertError(unknownField.Body, "VALIDATION_FAILED");

        var rejected = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/reject",
            new JsonObject { ["reject_reason_code"] = "no_certificate", ["signature"] = Api.Signature() },
            ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id), idempotent: true);
        Assert.True(rejected.Status == 200, rejected.Body);
        Assert.Equal(1L, await CountAsync(
            "SELECT count(*) FROM transaction.case_state_history WHERE case_id = @id AND action_code = 'reject' AND reason_text IS NULL AND legal_basis_snapshot IS NOT NULL", id));

        var after = await Api.GetAsync(fixture.Citizen(citizen), "/api/v1/cases/" + id);
        Assert.True(after.Status == 200, after.Body);
        OpenApiContract.AssertResponse("/cases/{id}", "get", 200, after.Body);
        Assert.Equal("no_certificate", after.Data["reject_reason"]!["code"]!.GetValue<string>());
        Assert.NotNull(after.Data["reject_reason"]!["appeal_deadline_at"]);

        // Sổ cái chưa xác nhận: "đang chờ ghi mốc", không mã giả (ràng buộc 6).
        Assert.Equal("pending", after.Data["decision_anchor"]!["status"]!.GetValue<string>());
        Assert.Null(after.Data["decision_anchor"]!["verification_code"]);
    }

    [Fact]
    public async Task LeaderApprove_ClosedBody_NoteOnlyWhenApprove()
    {
        var (id, _) = await ReceivedAsync();
        var leader = fixture.Officer(LeaderTa);
        var version = await CaseFlowTests.OfficerVersionAsync(leader, id);

        var withNote = await Api.SendAsync(leader, HttpMethod.Post, $"/api/v1/admin/cases/{id}/leader-approve", new JsonObject
        {
            ["decision"] = "reject",
            ["reject_reason_code"] = "no_certificate",
            ["note"] = "Lý do tự do",
            ["signature"] = Api.Signature(),
        }, ifMatch: version, idempotent: true);
        Assert.Equal(400, withNote.Status);
        OpenApiContract.AssertError(withNote.Body, "VALIDATION_FAILED");

        var unknown = await Api.SendAsync(leader, HttpMethod.Post, $"/api/v1/admin/cases/{id}/leader-approve", new JsonObject
        {
            ["decision"] = "approve",
            ["reason_text"] = "x",
            ["signature"] = Api.Signature(),
        }, ifMatch: version, idempotent: true);
        Assert.Equal(400, unknown.Status);
        OpenApiContract.AssertError(unknown.Body, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task Notes_UseActionCodeNote_InternalHiddenFromCitizen()
    {
        var (id, citizen) = await ReceivedAsync();
        var officer = fixture.Officer(OfficerTa);
        Assert.True((await ClaimAsync(officer, id)).Status == 200);

        var bad = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/notes", new JsonObject { ["content"] = "Nội dung cũ" });
        Assert.Equal(400, bad.Status);
        OpenApiContract.AssertError(bad.Body, "VALIDATION_FAILED");

        foreach (var visibility in new[] { "internal", "citizen" })
        {
            var r = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/notes",
                new JsonObject { ["text"] = "Ghi chú giả lập " + visibility, ["visibility"] = visibility });
            Assert.True(r.Status == 201, r.Body);
            OpenApiContract.AssertResponse("/admin/cases/{id}/notes", "post", 201, r.Body);
            Assert.Equal("note", r.Data["action_code"]!.GetValue<string>());
        }

        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM transaction.case_state_history WHERE case_id = @id AND action_code = 'note' AND from_state = to_state", id));
        var timeline = await Api.GetAsync(fixture.Citizen(citizen), $"/api/v1/cases/{id}/timeline");
        Assert.True(timeline.Status == 200, timeline.Body);
        var notes = timeline.Data.AsArray().Where(e => e!["action_code"]!.GetValue<string>() == "note").ToList();
        Assert.Single(notes);
        Assert.Equal("Ghi chú giả lập citizen", notes[0]!["reason_text"]!.GetValue<string>());
    }

    [Fact]
    public async Task AssignableOfficers_FromIdentity_WithOpenCaseCount()
    {
        var (id, _) = await ReceivedAsync();
        var officer = fixture.Officer(OfficerTa);
        Assert.True((await ClaimAsync(officer, id)).Status == 200);

        var r = await Api.GetAsync(officer, $"/api/v1/admin/cases/{id}/assignable-officers?role_code=verification_officer");
        Assert.True(r.Status == 200, r.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}/assignable-officers", "get", 200, r.Body);
        var me = r.Data.AsArray().Single(o => o!["id"]!.GetValue<string>() == OfficerTa.ToString("D"))!;
        Assert.True(me["open_case_count"]!.GetValue<int>() >= 1);
        Assert.Equal(120, me["case_load_limit"]!.GetValue<int>());
        Assert.Contains(fixture.Directory.Calls, c => c.RoleCode == "verification_officer" && c.AdminUnitCode == Seed.UnitTa);

        Assert.Equal(400, (await Api.GetAsync(officer, $"/api/v1/admin/cases/{id}/assignable-officers")).Status);
        Assert.Equal(400, (await Api.GetAsync(officer, $"/api/v1/admin/cases/{id}/assignable-officers?role_code=system_admin")).Status);
        Assert.Equal(404, (await Api.GetAsync(fixture.Officer(OfficerNk), $"/api/v1/admin/cases/{id}/assignable-officers?role_code=verification_officer")).Status);
    }

    [Fact]
    public async Task IntakeReceipt_NotReceived_Or_TemplateNotSettled_Is404()
    {
        var (submitted, citizen, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var r = await Api.GetAsync(fixture.Citizen(citizen), $"/api/v1/cases/{submitted}/intake-receipt");
        Assert.Equal(404, r.Status);
        OpenApiContract.AssertError(r.Body, "NOT_FOUND");

        var (received, owner) = await ReceivedAsync();
        var noTemplate = await Api.GetAsync(fixture.Citizen(owner), $"/api/v1/cases/{received}/intake-receipt");
        Assert.Equal(404, noTemplate.Status);
        Assert.Contains("not_generated", noTemplate.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CaseProcedures_Public_StepsBySlaSettings()
    {
        var transfer = await Api.GetAsync(fixture.Client(), "/api/v1/case-procedures?case_type=transfer");
        Assert.True(transfer.Status == 200, transfer.Body);
        OpenApiContract.AssertResponse("/case-procedures", "get", 200, transfer.Body);
        var steps = transfer.Data["steps"]!.AsArray();
        Assert.Equal(8, steps.Count);
        Assert.All(steps, s => Assert.True(s!["applies"]!.GetValue<bool>()));
        Assert.Equal(1, steps[1]!["sla_working_days"]!.GetValue<int>());
        Assert.Equal(3, steps[2]!["sla_working_days"]!.GetValue<int>());
        Assert.Null(steps[4]!["sla_working_days"]);

        var mortgage = await Api.GetAsync(fixture.Client(), "/api/v1/case-procedures?case_type=mortgage");
        Assert.True(mortgage.Status == 200, mortgage.Body);
        var ms = mortgage.Data["steps"]!.AsArray();
        Assert.False(ms[3]!["applies"]!.GetValue<bool>());
        Assert.False(ms[4]!["applies"]!.GetValue<bool>());

        Assert.Equal(400, (await Api.GetAsync(fixture.Client(), "/api/v1/case-procedures")).Status);
        Assert.Equal(400, (await Api.GetAsync(fixture.Client(), "/api/v1/case-procedures?case_type=district")).Status);
    }

    [Fact]
    public async Task CaseCode_Filter_And_StateCounts()
    {
        var (id, citizen) = await ReceivedAsync();
        var draft = await CaseFlowTests.DraftAsync(fixture, citizen: citizen);
        var code = await fixture.ScalarAsync<string>("SELECT case_code FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(id)));
        var client = fixture.Citizen(citizen);

        var mine = await Api.GetAsync(client, "/api/v1/cases?case_code=" + Uri.EscapeDataString(code!));
        Assert.True(mine.Status == 200, mine.Body);
        OpenApiContract.AssertResponse("/cases", "get", 200, mine.Body);
        Assert.Single(mine.Data.AsArray());
        var counts = mine.Json["meta"]!["state_counts"]!;
        Assert.Equal(1, counts["received"]!.GetValue<int>());
        Assert.Equal(1, counts["draft"]!.GetValue<int>());

        // state_counts không theo bộ lọc state.
        var filtered = await Api.GetAsync(client, "/api/v1/cases?state=draft");
        Assert.Equal(draft.Id, filtered.Data.AsArray().Single()!["id"]!.GetValue<string>());
        Assert.Equal(1, filtered.Json["meta"]!["state_counts"]!["received"]!.GetValue<int>());

        // Công dân khác: 0 phần tử, không 403.
        var other = await Api.GetAsync(fixture.Citizen(Guid.CreateVersion7()), "/api/v1/cases?case_code=" + Uri.EscapeDataString(code!));
        Assert.Equal(200, other.Status);
        Assert.Empty(other.Data.AsArray());

        var officerList = await Api.GetAsync(fixture.Officer(OfficerTa), "/api/v1/admin/cases?case_code=" + Uri.EscapeDataString(code!));
        Assert.True(officerList.Status == 200, officerList.Body);
        OpenApiContract.AssertResponse("/admin/cases", "get", 200, officerList.Body);
        Assert.Equal(id, officerList.Data.AsArray().Single()!["id"]!.GetValue<string>());
        var outOfScope = await Api.GetAsync(fixture.Officer(OfficerNk), "/api/v1/admin/cases?case_code=" + Uri.EscapeDataString(code!));
        Assert.Empty(outOfScope.Data.AsArray());
    }

    private static JsonObject Pass(string code, string source) => new()
    {
        ["condition_code"] = code,
        ["result"] = "pass",
        ["data_source"] = source,
        ["source_reference"] = "Tra cứu giả lập",
    };
}
