using System.Text.Json.Nodes;
using static Transaction.Integration.Tests.FakeOfficerAccess;

namespace Transaction.Integration.Tests;

/// <summary>
/// GET /admin/workload, POST /admin/cases/bulk-assign, POST /admin/workload/rebalance (docs/04 mục 3.6, task T2.C3). Mã quyền
/// case.bulk_assign; phạm vi dữ liệu ở tầng truy vấn; mỗi hồ sơ xử lý độc lập.
/// </summary>
public sealed class WorkloadTests(ServiceFixture fixture)
{
    private const string Verifier = "verification_officer";

    private static JsonObject BulkBody(Guid officerId, params string[] caseIds) => new()
    {
        ["case_ids"] = new JsonArray([.. caseIds.Select(c => (JsonNode)c)]),
        ["officer_id"] = officerId.ToString("D"),
        ["role_code"] = Verifier,
    };

    private Task<long> ActiveAsync(string caseId, Guid officerId) => fixture.ScalarAsync<long>(
        "SELECT count(*) FROM transaction.case_assignment WHERE case_id = @id AND officer_id = @o AND role_code = 'verification_officer' AND released_at IS NULL",
        ("id", Guid.Parse(caseId)), ("o", officerId));

    private static JsonNode? OfficerRow(ApiResponse workload, Guid officerId) =>
        workload.Data["officers"]!.AsArray().FirstOrDefault(o => o!["officer"]!["id"]!.GetValue<string>() == officerId.ToString("D") && o["role_code"]!.GetValue<string>() == Verifier);

    [Fact]
    public async Task BulkAssign_AssignsInScopeCases_AndSkipsOthersIndependently()
    {
        var (ta, _, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var (nk, _, _) = await CaseFlowTests.SubmittedAsync(fixture, Seed.UnitNk);
        var missing = Guid.CreateVersion7().ToString("D");
        var leader = fixture.Officer(LeaderTa);

        var result = await Api.SendAsync(leader, HttpMethod.Post, "/api/v1/admin/cases/bulk-assign", BulkBody(OfficerTa, ta, nk, missing));
        Assert.True(result.Status == 200, result.Body);
        OpenApiContract.AssertResponse("/admin/cases/bulk-assign", "post", 200, result.Body);
        var assigned = Assert.Single(result.Data["assigned"]!.AsArray());
        Assert.Equal(OfficerTa.ToString("D"), assigned!["officer"]!["id"]!.GetValue<string>());
        var skipped = result.Data["skipped"]!.AsArray();
        Assert.Equal(2, skipped.Count);
        Assert.All(skipped, s => Assert.Equal("NOT_FOUND", s!["error_code"]!.GetValue<string>()));
        Assert.Equal(1L, await ActiveAsync(ta, OfficerTa));
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.case_assignment WHERE case_id = @id", ("id", Guid.Parse(nk))));

        // Cùng giao dịch: kiểm toán data_edit và sự kiện case.assigned qua outbox.
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.outbox_event WHERE event_name = 'case.assigned' AND payload->>'case_id' = @id",
            ("id", ta)));
        Assert.Equal("unit_leader", await fixture.ScalarAsync<string>(
            "SELECT payload->>'actor_role_code' FROM transaction.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id AND payload->>'action_code' = 'case.assign' ORDER BY occurred_at DESC LIMIT 1",
            ("id", ta)));

        // Gửi lại: đã giao đúng cán bộ thì giữ nguyên, không thêm dòng.
        var again = await Api.SendAsync(leader, HttpMethod.Post, "/api/v1/admin/cases/bulk-assign", BulkBody(OfficerTa, ta));
        Assert.True(again.Status == 200, again.Body);
        Assert.Single(again.Data["assigned"]!.AsArray());
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.case_assignment WHERE case_id = @id", ("id", Guid.Parse(ta))));

        // Cán bộ nhận ngoài địa bàn hồ sơ: DATA_SCOPE_DENIED, hồ sơ giữ phân công cũ.
        var outOfScope = await Api.SendAsync(leader, HttpMethod.Post, "/api/v1/admin/cases/bulk-assign", BulkBody(OfficerNk, ta));
        Assert.True(outOfScope.Status == 200, outOfScope.Body);
        Assert.Empty(outOfScope.Data["assigned"]!.AsArray());
        Assert.Equal("DATA_SCOPE_DENIED", outOfScope.Data["skipped"]![0]!["error_code"]!.GetValue<string>());
        Assert.Equal(1L, await ActiveAsync(ta, OfficerTa));
    }

    [Fact]
    public async Task BulkAssign_RequiresBulkAssignPermission_AndValidBody()
    {
        var (ta, _, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var denied = await Api.SendAsync(fixture.Officer(OfficerTa), HttpMethod.Post, "/api/v1/admin/cases/bulk-assign", BulkBody(OfficerTa, ta));
        Assert.Equal(403, denied.Status);
        OpenApiContract.AssertError(denied.Body, "PERMISSION_DENIED");

        var leader = fixture.Officer(LeaderTa);
        var badRole = BulkBody(OfficerTa, ta);
        badRole["role_code"] = "unit_leader";
        Assert.Equal(400, (await Api.SendAsync(leader, HttpMethod.Post, "/api/v1/admin/cases/bulk-assign", badRole)).Status);
        Assert.Equal(400, (await Api.SendAsync(leader, HttpMethod.Post, "/api/v1/admin/cases/bulk-assign", BulkBody(OfficerTa))).Status);
        Assert.Equal(400, (await Api.SendAsync(leader, HttpMethod.Post, "/api/v1/admin/cases/bulk-assign", BulkBody(OfficerTa, ta, ta))).Status);
        var extra = BulkBody(OfficerTa, ta);
        extra["force"] = true;
        Assert.Equal(400, (await Api.SendAsync(leader, HttpMethod.Post, "/api/v1/admin/cases/bulk-assign", extra)).Status);
    }

    [Fact]
    public async Task Rebalance_MovesCase_WithGivenReason_AndReleasesPrevious()
    {
        var (ta, _, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var (nk, _, _) = await CaseFlowTests.SubmittedAsync(fixture, Seed.UnitNk);
        var leader = fixture.Officer(LeaderTa);
        Assert.Equal(200, (await Api.SendAsync(leader, HttpMethod.Post, "/api/v1/admin/cases/bulk-assign", BulkBody(OfficerTa, ta))).Status);

        var body = new JsonObject
        {
            ["role_code"] = Verifier,
            ["assignment_reason"] = "auto_rebalance",
            ["moves"] = new JsonArray(
                new JsonObject { ["case_id"] = ta, ["to_officer_id"] = OfficerTaAllTypes.ToString("D") },
                new JsonObject { ["case_id"] = nk, ["to_officer_id"] = OfficerTaAllTypes.ToString("D") }),
        };
        var result = await Api.SendAsync(leader, HttpMethod.Post, "/api/v1/admin/workload/rebalance", body);
        Assert.True(result.Status == 200, result.Body);
        OpenApiContract.AssertResponse("/admin/workload/rebalance", "post", 200, result.Body);
        var moved = Assert.Single(result.Data["assigned"]!.AsArray());
        Assert.Equal("auto_rebalance", moved!["assignment_reason"]!.GetValue<string>());
        Assert.Equal(OfficerTaAllTypes.ToString("D"), moved["officer"]!["id"]!.GetValue<string>());
        Assert.Equal("NOT_FOUND", Assert.Single(result.Data["skipped"]!.AsArray())!["error_code"]!.GetValue<string>());
        Assert.Equal(0L, await ActiveAsync(ta, OfficerTa));
        Assert.Equal(1L, await ActiveAsync(ta, OfficerTaAllTypes));

        // Mặc định reassign; lý do ngoài hai giá trị của hợp đồng là 400.
        body["assignment_reason"] = "manual";
        Assert.Equal(400, (await Api.SendAsync(leader, HttpMethod.Post, "/api/v1/admin/workload/rebalance", body)).Status);
        var back = await Api.SendAsync(leader, HttpMethod.Post, "/api/v1/admin/workload/rebalance", new JsonObject
        {
            ["role_code"] = Verifier,
            ["moves"] = new JsonArray(new JsonObject { ["case_id"] = ta, ["to_officer_id"] = OfficerTa.ToString("D") }),
        });
        Assert.True(back.Status == 200, back.Body);
        Assert.Equal("reassign", back.Data["assigned"]![0]!["assignment_reason"]!.GetValue<string>());
    }

    [Fact]
    public async Task Workload_CountsOnlyCasesInCallerScope()
    {
        var (ta, _, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var (nk, _, _) = await CaseFlowTests.SubmittedAsync(fixture, Seed.UnitNk);
        var leader = fixture.Officer(LeaderTa);
        Assert.Equal(200, (await Api.SendAsync(leader, HttpMethod.Post, "/api/v1/admin/cases/bulk-assign", BulkBody(OfficerTa, ta))).Status);

        // Hồ sơ Ninh Kiều giao cho cán bộ Ninh Kiều (ghi thẳng vào bảng: lãnh đạo Tân An không giao được hồ sơ ngoài phạm vi).
        await fixture.ExecuteAsync(
            "INSERT INTO transaction.case_assignment (case_id, officer_id, role_code, assignment_reason) VALUES (@id, @o, 'verification_officer', 'manual')",
            ("id", Guid.Parse(nk)), ("o", OfficerNk));

        var workload = await Api.GetAsync(leader, "/api/v1/admin/workload");
        Assert.True(workload.Status == 200, workload.Body);
        OpenApiContract.AssertResponse("/admin/workload", "get", 200, workload.Body);
        var row = OfficerRow(workload, OfficerTa);
        Assert.NotNull(row);
        Assert.True(row!["open_case_count"]!.GetValue<int>() >= 1);
        Assert.Equal("Cán bộ Giả Lập A", row["officer"]!["full_name"]!.GetValue<string>());
        Assert.Null(row["avg_processing_days"]);
        Assert.Null(OfficerRow(workload, OfficerNk));

        var steps = workload.Data["steps"]!.AsArray();
        Assert.Equal(Enumerable.Range(1, 8), steps.Select(s => s!["step_no"]!.GetValue<int>()));
        Assert.Null(steps[0]!["limit_days"]);
        Assert.NotNull(steps[2]!["limit_days"]);
        Assert.Null(steps[7]!["limit_days"]);

        // Lọc địa bàn ngoài phạm vi không mở rộng phạm vi: không có cán bộ nào.
        var other = await Api.GetAsync(leader, "/api/v1/admin/workload?admin_unit_code=" + Seed.UnitNk);
        Assert.True(other.Status == 200, other.Body);
        Assert.Empty(other.Data["officers"]!.AsArray());

        Assert.Equal(400, (await Api.GetAsync(leader, "/api/v1/admin/workload?registry_branch_id=abc")).Status);
        Assert.Equal(403, (await Api.GetAsync(fixture.Officer(OfficerTa), "/api/v1/admin/workload")).Status);
    }
}
