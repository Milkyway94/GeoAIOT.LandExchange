using System.Text.Json.Nodes;

namespace Transaction.Integration.Tests;

/// <summary>
/// Task T2.6f (báo cáo V2 G2, G3, G4; hợp đồng T2.C10): kiểm chữ ký số qua document-service trước khi ghi (QT-SIG1–QT-SIG5,
/// QT-C18a), lỗi sinh mã hồ sơ là 422 (QT-C4a), vai trò thẩm quyền trong actor_role_code (docs/06 AC-060). Dữ liệu giả lập.
/// </summary>
public sealed class T26fTests(ServiceFixture fixture)
{
    private static readonly Guid OfficerTa = FakeOfficerAccess.OfficerTa;

    private async Task<string> VerifyingAsync(Guid officerId)
    {
        var (id, _, _) = await CaseFlowTests.SubmittedAsync(fixture);
        return await ReceiveAndClaimAsync(id, officerId);
    }

    private async Task<string> ReceiveAndClaimAsync(string id, Guid officerId)
    {
        var officer = fixture.Officer(officerId);
        var received = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/receive", new JsonObject(), ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id));
        Assert.True(received.Status == 200, received.Body);
        var claimed = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/verification/claim", ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id));
        Assert.True(claimed.Status == 200, claimed.Body);
        return id;
    }

    private static JsonObject ApproveBody(JsonObject signature) => new()
    {
        ["verification_results"] = new JsonArray(
            Condition("has_certificate", "ilis"), Condition("no_dispute", "court"),
            Condition("no_seizure", "enforcement_agency"), Condition("within_term", "ilis")),
        ["supplementary_check_results"] = new JsonArray(new JsonObject { ["check_code"] = "no_right_restriction", ["result"] = "pass", ["data_source"] = "planning_db" }),
        ["signature"] = signature,
    };

    private static JsonObject Condition(string code, string source) => new()
    {
        ["condition_code"] = code,
        ["result"] = "pass",
        ["data_source"] = source,
        ["source_reference"] = "Tra cứu giả lập",
    };

    private Task<string?> StateAsync(string id) =>
        fixture.ScalarAsync<string>("SELECT state::text FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(id)));

    private Task<string?> HistoryRoleAsync(string id, string action) =>
        fixture.ScalarAsync<string>(
            "SELECT actor_role_code FROM transaction.case_state_history WHERE case_id = @id AND action_code = @action ORDER BY occurred_at DESC LIMIT 1",
            ("id", Guid.Parse(id)), ("action", action));

    private Task<string?> AuditRoleAsync(string id, string actionCode) =>
        fixture.ScalarAsync<string>(
            "SELECT payload->>'actor_role_code' FROM transaction.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id AND payload->>'action_code' = @action ORDER BY occurred_at DESC LIMIT 1",
            ("id", id), ("action", actionCode));

    private Task<long> DecisionAuditCountAsync(string id, string recordType) =>
        fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id AND payload->'ledger_record'->>'record_type' = @type",
            ("id", id), ("type", recordType));

    [Fact]
    public async Task Approve_ValidSignature_VerifiesSignedObject_RecordsSignature_AndAuthorityRole()
    {
        var id = await VerifyingAsync(OfficerTa);
        var officer = fixture.Officer(OfficerTa);
        var version = await CaseFlowTests.OfficerVersionAsync(officer, id);
        var signature = Api.Signature();
        var signatureId = signature["signature_id"]!.GetValue<string>();

        var approve = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/approve", ApproveBody(signature), ifMatch: version, idempotent: true);
        Assert.True(approve.Status == 200, approve.Body);

        // QT-SIG1: signed_object năm khoá, target_version là If-Match chuẩn hoá, thân bỏ khối signature, người ký là cán bộ.
        var call = fixture.Signatures.Last(signatureId);
        Assert.Equal("case.approve", call.Action.ActionCode);
        Assert.Equal("transaction_case", call.Action.TargetType);
        Assert.Equal(id, call.Action.TargetId);
        Assert.Equal(version.ToString(System.Globalization.CultureInfo.InvariantCulture), call.Action.TargetVersion);
        Assert.DoesNotContain("signature", System.Text.Encoding.UTF8.GetString(call.Action.ToCanonicalJson()), StringComparison.Ordinal);
        Assert.Equal(OfficerTa, call.Signer.OfficerId);
        Assert.Null(call.Signer.CitizenId);

        // QT-SIG5 và AC-060: cán bộ có receiving_officer và verification_officer duyệt thì ghi verification_officer.
        Assert.Equal(signatureId, await fixture.ScalarAsync<string>(
            "SELECT signature_id FROM transaction.case_state_history WHERE case_id = @id AND action_code = 'approve'", ("id", Guid.Parse(id))));
        Assert.Equal("verification_officer", await HistoryRoleAsync(id, "approve"));
        Assert.Equal("verification_officer", await AuditRoleAsync(id, "case.approve"));
        Assert.Equal("receiving_officer", await HistoryRoleAsync(id, "receive"));

        var history = await Api.GetAsync(officer, $"/api/v1/admin/cases/{id}/history?page_size=100");
        Assert.True(history.Status == 200, history.Body);
        Assert.Contains(history.Data.AsArray(), h => h!["action_code"]?.GetValue<string>() == "approve" && h["actor_role_code"]?.GetValue<string>() == "verification_officer");
    }

    [Fact]
    public async Task Approve_InvalidSignature_Returns403_AndWritesNothing()
    {
        var id = await VerifyingAsync(OfficerTa);
        var officer = fixture.Officer(OfficerTa);

        var approve = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/approve",
            ApproveBody(Api.Signature(FakeSignatures.InvalidPrefix)), ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id), idempotent: true);

        Assert.Equal(403, approve.Status);
        OpenApiContract.AssertError(approve.Body, "AUTH_SIGNATURE_INVALID");
        Assert.Contains(approve.Json["error"]!["details"]!.AsArray(), d => d!["field"]!.GetValue<string>() == "signature" && d["issue"]!.GetValue<string>() == "certificate_revoked");
        Assert.DoesNotContain("certificate_revoked", approve.Json["error"]!["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("verifying", await StateAsync(id));
        Assert.Equal(0L, await DecisionAuditCountAsync(id, "case_approval"));
    }

    [Fact]
    public async Task Approve_SignatureNotVerifiable_Returns502_AndWritesNothing()
    {
        var id = await VerifyingAsync(OfficerTa);
        var officer = fixture.Officer(OfficerTa);

        var approve = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/approve",
            ApproveBody(Api.Signature(FakeSignatures.UnavailablePrefix)), ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id), idempotent: true);

        Assert.Equal(502, approve.Status);
        OpenApiContract.AssertError(approve.Body, "INTEGRATION_UNAVAILABLE");
        Assert.Equal("verifying", await StateAsync(id));
        Assert.Equal(0L, await DecisionAuditCountAsync(id, "case_approval"));
    }

    [Fact]
    public async Task Approve_IfMatchWithLeadingZero_Returns400_BeforeVerifying()
    {
        var id = await VerifyingAsync(OfficerTa);
        var officer = fixture.Officer(OfficerTa);
        var version = await CaseFlowTests.OfficerVersionAsync(officer, id);
        var signature = Api.Signature();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/admin/cases/{id}/approve")
        {
            Content = new StringContent(ApproveBody(signature).ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("If-Match", "\"0" + version.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\"");
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));

        using var response = await officer.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(400, (int)response.StatusCode);
        OpenApiContract.AssertError(body, "VALIDATION_FAILED");
        Assert.DoesNotContain(fixture.Signatures.Calls, c => c.Signature.SignatureId == signature["signature_id"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(FakeSignatures.InvalidPrefix, 403, "AUTH_SIGNATURE_INVALID")]
    [InlineData(FakeSignatures.UnavailablePrefix, 502, "INTEGRATION_UNAVAILABLE")]
    public async Task Reject_BadSignature_KeepsState(string prefix, int status, string code)
    {
        var id = await VerifyingAsync(OfficerTa);
        var officer = fixture.Officer(OfficerTa);

        var rejected = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/reject",
            new JsonObject { ["reject_reason_code"] = "no_certificate", ["signature"] = Api.Signature(prefix) },
            ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id), idempotent: true);

        Assert.Equal(status, rejected.Status);
        OpenApiContract.AssertError(rejected.Body, code);
        Assert.Equal("verifying", await StateAsync(id));
        Assert.Equal(0L, await DecisionAuditCountAsync(id, "case_rejection"));
    }

    [Fact]
    public async Task Reject_ValidSignature_SignedObjectUsesCaseReject_AndRoleByFixedOrder()
    {
        var id = await VerifyingAsync(OfficerTa);
        var officer = fixture.Officer(OfficerTa);
        var signature = Api.Signature();

        var rejected = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/reject",
            new JsonObject { ["reject_reason_code"] = "no_certificate", ["signature"] = signature },
            ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id), idempotent: true);
        Assert.True(rejected.Status == 200, rejected.Body);

        var call = fixture.Signatures.Last(signature["signature_id"]!.GetValue<string>());
        Assert.Equal("case.reject", call.Action.ActionCode);
        Assert.Equal("no_certificate", call.Action.Body!["reject_reason_code"]!.GetValue<string>());

        // AC-060: receiving_officer đứng trước trong thứ tự cố định và có case.reject (db/identity V001 mục 12.5).
        Assert.Equal("receiving_officer", await HistoryRoleAsync(id, "reject"));
        Assert.Equal("receiving_officer", await AuditRoleAsync(id, "case.reject"));
    }

    [Fact]
    public async Task Reject_MissingSignature_Returns403Required_WithoutVerifyCall()
    {
        var id = await VerifyingAsync(OfficerTa);
        var officer = fixture.Officer(OfficerTa);

        var rejected = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/reject",
            new JsonObject { ["reject_reason_code"] = "no_certificate" }, ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id), idempotent: true);

        Assert.Equal(403, rejected.Status);
        OpenApiContract.AssertError(rejected.Body, "AUTH_SIGNATURE_REQUIRED");
        Assert.Equal("verifying", await StateAsync(id));
        Assert.DoesNotContain(fixture.Signatures.Calls, c => c.Action.TargetId == id && c.Action.ActionCode == "case.reject");
    }

    /// <summary>Hồ sơ vượt ngưỡng duyệt hai cấp đã được cán bộ duyệt, đang chờ lãnh đạo.</summary>
    private async Task<string> PendingLeaderAsync(Guid verifier)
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

        await ReceiveAndClaimAsync(id, verifier);
        var officer = fixture.Officer(verifier);
        var approve = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/approve",
            ApproveBody(Api.Signature()), ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id), idempotent: true);
        Assert.True(approve.Status == 200, approve.Body);
        Assert.Equal("pending_leader_approval", approve.Data["state"]!.GetValue<string>());
        return id;
    }

    [Fact]
    public async Task LeaderApprove_OfficerWithVerifierAndLeaderRoles_RecordsVerifierThenLeader()
    {
        var id = await PendingLeaderAsync(FakeOfficerAccess.VerifierLeaderTa);

        // AC-060: cán bộ có verification_officer và unit_leader duyệt cấp cán bộ thì ghi verification_officer.
        Assert.Equal("verification_officer", await HistoryRoleAsync(id, "approve"));

        var leader = fixture.Officer(FakeOfficerAccess.VerifierLeaderTa);
        var version = await CaseFlowTests.OfficerVersionAsync(leader, id);
        var signature = Api.Signature();
        var decided = await Api.SendAsync(leader, HttpMethod.Post, $"/api/v1/admin/cases/{id}/leader-approve",
            new JsonObject { ["decision"] = "approve", ["signature"] = signature }, ifMatch: version, idempotent: true);
        Assert.True(decided.Status == 200, decided.Body);

        var call = fixture.Signatures.Last(signature["signature_id"]!.GetValue<string>());
        Assert.Equal("case.leader_approve", call.Action.ActionCode);
        Assert.Equal(version.ToString(System.Globalization.CultureInfo.InvariantCulture), call.Action.TargetVersion);
        Assert.Equal("unit_leader", await HistoryRoleAsync(id, "leader_approve"));
        Assert.Equal("unit_leader", await AuditRoleAsync(id, "case.leader_approve"));
    }

    [Theory]
    [InlineData("approve", FakeSignatures.InvalidPrefix, 403, "AUTH_SIGNATURE_INVALID")]
    [InlineData("approve", FakeSignatures.UnavailablePrefix, 502, "INTEGRATION_UNAVAILABLE")]
    [InlineData("reject", FakeSignatures.InvalidPrefix, 403, "AUTH_SIGNATURE_INVALID")]
    [InlineData("reject", FakeSignatures.UnavailablePrefix, 502, "INTEGRATION_UNAVAILABLE")]
    public async Task LeaderDecision_BadSignature_KeepsPending(string decision, string prefix, int status, string code)
    {
        var id = await PendingLeaderAsync(OfficerTa);
        var leader = fixture.Officer(FakeOfficerAccess.LeaderTa);
        var body = new JsonObject { ["decision"] = decision, ["signature"] = Api.Signature(prefix) };
        if (decision == "reject")
        {
            body["reject_reason_code"] = "no_certificate";
        }

        var decided = await Api.SendAsync(leader, HttpMethod.Post, $"/api/v1/admin/cases/{id}/leader-approve", body,
            ifMatch: await CaseFlowTests.OfficerVersionAsync(leader, id), idempotent: true);

        Assert.Equal(status, decided.Status);
        OpenApiContract.AssertError(decided.Body, code);
        Assert.Equal("pending_leader_approval", await StateAsync(id));
        var expectedAction = decision == "approve" ? "case.leader_approve" : "case.leader_reject";
        Assert.Contains(fixture.Signatures.Calls, c => c.Action.TargetId == id && c.Action.ActionCode == expectedAction);
    }

    [Fact]
    public async Task LeaderReject_ValidSignature_UsesLeaderRejectActionCode()
    {
        var id = await PendingLeaderAsync(OfficerTa);
        var leader = fixture.Officer(FakeOfficerAccess.LeaderTa);
        var signature = Api.Signature();

        var decided = await Api.SendAsync(leader, HttpMethod.Post, $"/api/v1/admin/cases/{id}/leader-approve",
            new JsonObject { ["decision"] = "reject", ["reject_reason_code"] = "no_certificate", ["signature"] = signature },
            ifMatch: await CaseFlowTests.OfficerVersionAsync(leader, id), idempotent: true);

        Assert.True(decided.Status == 200, decided.Body);
        Assert.Equal("case.leader_reject", fixture.Signatures.Last(signature["signature_id"]!.GetValue<string>()).Action.ActionCode);
        Assert.Equal("rejected", await StateAsync(id));
        Assert.Equal("unit_leader", await HistoryRoleAsync(id, "reject"));
    }

    [Fact]
    public async Task Submit_ValidSignature_SignedByCitizen_WithoutTargetVersion()
    {
        var (id, citizen, _) = await CaseFlowTests.DraftAsync(fixture);
        var signature = Api.Signature();

        var submitted = await Api.SendAsync(fixture.Citizen(citizen), HttpMethod.Post, $"/api/v1/cases/{id}/submit",
            new JsonObject { ["confirm_declaration"] = true, ["signature"] = signature }, idempotent: true);
        Assert.True(submitted.Status == 200, submitted.Body);

        var call = fixture.Signatures.Last(signature["signature_id"]!.GetValue<string>());
        Assert.Equal("case.submit", call.Action.ActionCode);
        Assert.Equal("transaction_case", call.Action.TargetType);
        Assert.Equal(id, call.Action.TargetId);
        Assert.Null(call.Action.TargetVersion);
        Assert.Equal(citizen, call.Signer.CitizenId);
        Assert.Null(call.Signer.OfficerId);
        Assert.Equal("citizen", await HistoryRoleAsync(id, "submit"));
    }

    [Theory]
    [InlineData(FakeSignatures.InvalidPrefix, 403, "AUTH_SIGNATURE_INVALID")]
    [InlineData(FakeSignatures.UnavailablePrefix, 502, "INTEGRATION_UNAVAILABLE")]
    public async Task Submit_BadSignature_KeepsDraft(string prefix, int status, string code)
    {
        var (id, citizen, _) = await CaseFlowTests.DraftAsync(fixture);

        var submitted = await Api.SendAsync(fixture.Citizen(citizen), HttpMethod.Post, $"/api/v1/cases/{id}/submit",
            new JsonObject { ["confirm_declaration"] = true, ["signature"] = Api.Signature(prefix) }, idempotent: true);

        Assert.Equal(status, submitted.Status);
        OpenApiContract.AssertError(submitted.Body, code);
        Assert.Equal("draft", await StateAsync(id));
    }

    [Theory]
    [InlineData("GL01")]
    [InlineData("42a")]
    [InlineData("1024")]
    [InlineData("0")]
    public async Task Create_MapSheetUnsupported_Returns422_NoDraft_NoSequence(string mapSheet)
    {
        var owner = Guid.CreateVersion7();
        var parcel = await fixture.NewParcelAsync(Seed.UnitTa, owner, mapSheet);

        var created = await Api.SendAsync(fixture.Citizen(owner), HttpMethod.Post, "/api/v1/cases",
            new JsonObject { ["parcel_code"] = parcel.Info.ParcelCode, ["case_type"] = "transfer" }, idempotent: true);

        Assert.Equal(422, created.Status);
        OpenApiContract.AssertError(created.Body, "PARCEL_NOT_TRADABLE");
        var detail = Assert.Single(created.Json["error"]!["details"]!.AsArray());
        Assert.Equal("parcel_code", detail!["field"]!.GetValue<string>());
        Assert.Equal("case_code_map_sheet_unsupported", detail["issue"]!.GetValue<string>());
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM shared.transaction_case WHERE parcel_id = @id", ("id", parcel.Info.Id)));
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.case_code_sequence WHERE map_sheet_no = @sheet", ("sheet", mapSheet)));
    }

    [Fact]
    public async Task Create_UnitWithoutShortCode_Returns422()
    {
        var owner = Guid.CreateVersion7();
        var parcel = await fixture.NewParcelAsync(Seed.UnitNoShortCode, owner);

        var created = await Api.SendAsync(fixture.Citizen(owner), HttpMethod.Post, "/api/v1/cases",
            new JsonObject { ["parcel_code"] = parcel.Info.ParcelCode, ["case_type"] = "transfer" }, idempotent: true);

        Assert.Equal(422, created.Status);
        OpenApiContract.AssertError(created.Body, "PARCEL_NOT_TRADABLE");
        Assert.Equal("case_code_unit_short_code_missing", created.Json["error"]!["details"]![0]!["issue"]!.GetValue<string>());
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.case_code_sequence WHERE admin_unit_code = @unit", ("unit", Seed.UnitNoShortCode)));
    }

    [Fact]
    public async Task Create_SheetWrittenDifferently_SharesNormalizedSequence()
    {
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        var p1 = await fixture.NewParcelAsync(Seed.UnitNk, first, "397");
        var p2 = await fixture.NewParcelAsync(Seed.UnitNk, second, " 0397 ");

        var c1 = await Api.SendAsync(fixture.Citizen(first), HttpMethod.Post, "/api/v1/cases",
            new JsonObject { ["parcel_code"] = p1.Info.ParcelCode, ["case_type"] = "transfer" }, idempotent: true);
        var c2 = await Api.SendAsync(fixture.Citizen(second), HttpMethod.Post, "/api/v1/cases",
            new JsonObject { ["parcel_code"] = p2.Info.ParcelCode, ["case_type"] = "transfer" }, idempotent: true);

        Assert.True(c1.Status == 201, c1.Body);
        Assert.True(c2.Status == 201, c2.Body);
        var codes = new[] { c1.Data["case_code"]!.GetValue<string>(), c2.Data["case_code"]!.GetValue<string>() };
        Assert.All(codes, code => Assert.StartsWith("CT-NK-397-", code, StringComparison.Ordinal));
        Assert.NotEqual(codes[0], codes[1]);
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.case_code_sequence WHERE admin_unit_code = @unit AND map_sheet_no LIKE '%397%'", ("unit", Seed.UnitNk)));
        Assert.Equal("397", await fixture.ScalarAsync<string>(
            "SELECT map_sheet_no FROM transaction.case_code_sequence WHERE admin_unit_code = @unit AND map_sheet_no LIKE '%397%'", ("unit", Seed.UnitNk)));
    }

    [Fact]
    public async Task Receive_OfficerFromLegacyIdentity_RoleNotGuessed()
    {
        // identity-service chưa trả permission_codes theo vai trò: hai vai trò thì không đoán (không ghi vai trò đầu tiên).
        var (id, _, _) = await CaseFlowTests.SubmittedAsync(fixture);
        var officer = fixture.Officer(FakeOfficerAccess.OfficerTaLegacyIdentity);
        var received = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/receive", new JsonObject(), ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id));
        Assert.True(received.Status == 200, received.Body);
        Assert.Null(await HistoryRoleAsync(id, "receive"));
    }
}
