using System.Text.Json.Nodes;
using Gddd.Errors;
using Npgsql;

namespace Transaction.Integration.Tests;

/// <summary>
/// Task T2.6g (hợp đồng T2.C12, báo cáo V2 lần 3 lỗi L10): từ chối chỉ bằng mẫu lý do đang hiệu lực (QT-AC10a); quá hạn bổ
/// sung là trả lại `returned`, không phải lý do từ chối; PATCH không trả `parties` (QT-C9a). Dữ liệu giả lập.
/// </summary>
public sealed class T26gTests(ServiceFixture fixture)
{
    private static readonly Guid OfficerTa = FakeOfficerAccess.OfficerTa;

    private async Task<string> VerifyingAsync()
    {
        var (id, _, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var officer = fixture.Officer(OfficerTa);
        var received = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/receive", new JsonObject(), ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id));
        Assert.True(received.Status == 200, received.Body);
        var claimed = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/verification/claim", ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id));
        Assert.True(claimed.Status == 200, claimed.Body);
        return id;
    }

    private Task<string?> StateAsync(string id) =>
        fixture.ScalarAsync<string>("SELECT state::text FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(id)));

    private Task<long> HistoryCountAsync(string id, string action) =>
        fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.case_state_history WHERE case_id = @id AND action_code = @action",
            ("id", Guid.Parse(id)), ("action", action));

    private Task<long> OutboxCountAsync(string id, string eventName) =>
        fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.outbox_event WHERE event_name = @name AND (aggregate_id = @id OR payload->>'target_id' = @id)",
            ("name", eventName), ("id", id));

    private static void AssertReasonIssue(ApiResponse result, string issue)
    {
        Assert.True(result.Status == 422, result.Body);
        OpenApiContract.AssertError(result.Body, "CASE_REJECT_REASON_REQUIRED");
        var detail = Assert.Single(result.Json["error"]!["details"]!.AsArray());
        Assert.Equal("reject_reason_code", detail!["field"]!.GetValue<string>());
        Assert.Equal(issue, detail["issue"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("supplement_expired", "inactive")]
    [InlineData("ly_do_khong_co", "unknown")]
    public async Task Reject_WithInactiveOrUnknownReason_Returns422_WritesNothing_NoVerifyCall(string code, string issue)
    {
        var id = await VerifyingAsync();
        var officer = fixture.Officer(OfficerTa);
        var signature = Api.Signature();

        var rejected = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/reject",
            new JsonObject { ["reject_reason_code"] = code, ["signature"] = signature },
            ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id), idempotent: true);

        AssertReasonIssue(rejected, issue);
        Assert.Equal("verifying", await StateAsync(id));
        Assert.Equal(0L, await HistoryCountAsync(id, "reject"));
        Assert.Equal(0L, await OutboxCountAsync(id, "case.rejected"));
        Assert.Equal(0L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id AND payload->>'action_code' = 'case.reject'",
            ("id", id)));
        Assert.DoesNotContain(fixture.Signatures.Calls, c => c.Signature.SignatureId == signature["signature_id"]!.GetValue<string>());
    }

    [Fact]
    public async Task LeaderReject_WithSupplementExpired_Returns422Inactive_KeepsPending()
    {
        var (id, citizen, _) = await CaseFlowTests.DraftAsync(fixture);
        var client = fixture.Citizen(citizen);
        var detail = await Api.GetAsync(client, "/api/v1/cases/" + id);
        var patched = await Api.SendAsync(client, HttpMethod.Patch, "/api/v1/cases/" + id,
            new JsonObject { ["declared_price_vnd"] = 20_000_000_000L }, ifMatch: detail.Data["version"]!.GetValue<int>());
        Assert.True(patched.Status == 200, patched.Body);
        var submitted = await Api.SendAsync(client, HttpMethod.Post, $"/api/v1/cases/{id}/submit",
            new JsonObject { ["confirm_declaration"] = true, ["signature"] = Api.Signature() }, idempotent: true);
        Assert.True(submitted.Status == 200, submitted.Body);
        var officer = fixture.Officer(OfficerTa);
        Assert.Equal(200, (await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/receive", new JsonObject(), ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id))).Status);
        Assert.Equal(200, (await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/verification/claim", ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id))).Status);
        var approve = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/approve", ApproveBody(),
            ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id), idempotent: true);
        Assert.True(approve.Status == 200, approve.Body);
        Assert.Equal("pending_leader_approval", await StateAsync(id));

        var leader = fixture.Officer(FakeOfficerAccess.LeaderTa);
        var signature = Api.Signature();
        var decided = await Api.SendAsync(leader, HttpMethod.Post, $"/api/v1/admin/cases/{id}/leader-approve",
            new JsonObject { ["decision"] = "reject", ["reject_reason_code"] = "supplement_expired", ["signature"] = signature },
            ifMatch: await CaseFlowTests.OfficerVersionAsync(leader, id), idempotent: true);

        AssertReasonIssue(decided, "inactive");
        Assert.Equal("pending_leader_approval", await StateAsync(id));
        Assert.Equal(0L, await HistoryCountAsync(id, "reject"));
        Assert.DoesNotContain(fixture.Signatures.Calls, c => c.Signature.SignatureId == signature["signature_id"]!.GetValue<string>());
    }

    [Fact]
    public async Task RejectReasonCatalog_DoesNotListSupplementExpired()
    {
        var page = await Api.GetAsync(fixture.Officer(OfficerTa), "/api/v1/admin/reject-reasons?page_size=100");
        Assert.True(page.Status == 200, page.Body);
        Assert.DoesNotContain(page.Json["data"]!.AsArray(), r => r!["code"]!.GetValue<string>() == "supplement_expired");
    }

    [Fact]
    public async Task Database_TriggerOnInactiveReason_MapsTo422Inactive_ShapeChecksAre500()
    {
        var (id, _, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var caseId = Guid.Parse(id);

        // Dòng reject lọt tới CSDL với mẫu đã ngừng dùng: trg_csh_reject_reason_active chặn; libs dịch theo docs/04
        // mục 1.5 (task T2.C13) sang 422 CASE_REJECT_REASON_REQUIRED, issue inactive, cùng dạng kiểm QT-AC10a.
        var trigger = await InsertHistoryAsync(caseId, "rejected", "reject", "supplement_expired");
        Assert.True(DatabaseConstraintErrors.TryTranslate(trigger, out var mapped));
        Assert.Equal(422, mapped.Definition.HttpStatus);
        Assert.Equal(ErrorCodes.CaseRejectReasonRequired, mapped.Code);
        Assert.Equal(new ErrorDetail("reject_reason_code", "inactive"), Assert.Single(mapped.Details!));

        // Hình dạng reject -> rejected, return -> returned (V007): lỗi lập trình của service, 500 INTERNAL_ERROR kèm tên
        // ràng buộc (docs/04 mục 1.5, task T2.C13).
        foreach (var (toState, action, reason, constraint) in new[]
        {
            ("returned", "reject", "no_certificate", "chk_csh_reject_to_rejected"),
            ("rejected", "return", (string?)null, "chk_csh_return_to_returned"),
        })
        {
            var ex = await InsertHistoryAsync(caseId, toState, action, reason);
            Assert.Equal(constraint, ex.ConstraintName);
            Assert.True(DatabaseConstraintErrors.TryTranslate(ex, out var translated));
            Assert.Equal(500, translated.Definition.HttpStatus);
            Assert.Equal(ErrorCodes.InternalError, translated.Definition.Code);
            Assert.Equal(constraint, translated.Reason);
        }

        Assert.Equal(0L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.case_state_history WHERE case_id = @id AND action_code IN ('reject', 'return')", ("id", caseId)));
    }

    private async Task<PostgresException> InsertHistoryAsync(Guid caseId, string toState, string action, string? reason)
    {
        var ex = await Assert.ThrowsAsync<PostgresException>(() => fixture.ExecuteAsync(
            """
            INSERT INTO transaction.case_state_history (case_id, from_state, to_state, action_code, actor_kind, reject_reason_code, signature_id)
            VALUES (@case, 'verifying', @to::common.case_state, @action, 'system', @reason, 'sig-gia-lap')
            """,
            ("case", caseId), ("to", toState), ("action", action), ("reason", (object?)reason ?? DBNull.Value)));
        Assert.Equal(PostgresErrorCodes.CheckViolation, ex.SqlState);
        return ex;
    }

    [Fact]
    public async Task Patch_WithParties_ResponseHasNoParties()
    {
        var (id, citizen, _) = await CaseFlowTests.DraftAsync(fixture);
        var client = fixture.Citizen(citizen);
        var detail = await Api.GetAsync(client, "/api/v1/cases/" + id);

        var patched = await Api.SendAsync(client, HttpMethod.Patch, "/api/v1/cases/" + id, new JsonObject
        {
            ["parties"] = new JsonArray(new JsonObject { ["role"] = "transferee", ["party_kind"] = "citizen", ["national_id"] = "092000000002" }),
        }, ifMatch: detail.Data["version"]!.GetValue<int>());

        Assert.True(patched.Status == 200, patched.Body);
        OpenApiContract.AssertResponse("/cases/{id}", "patch", 200, patched.Body);
        Assert.False(patched.Data.AsObject().ContainsKey("parties"));
        Assert.DoesNotContain("092000000002", patched.Body, StringComparison.Ordinal);
    }

    private static JsonObject ApproveBody() => new()
    {
        ["verification_results"] = new JsonArray(
            Condition("has_certificate", "ilis"), Condition("no_dispute", "court"),
            Condition("no_seizure", "enforcement_agency"), Condition("within_term", "ilis")),
        ["supplementary_check_results"] = new JsonArray(new JsonObject { ["check_code"] = "no_right_restriction", ["result"] = "pass", ["data_source"] = "planning_db" }),
        ["signature"] = Api.Signature(),
    };

    private static JsonObject Condition(string code, string source) => new()
    {
        ["condition_code"] = code,
        ["result"] = "pass",
        ["data_source"] = source,
        ["source_reference"] = "Tra cứu giả lập",
    };
}
