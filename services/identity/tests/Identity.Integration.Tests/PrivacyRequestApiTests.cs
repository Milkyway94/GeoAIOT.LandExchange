using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Identity.Application;
using Identity.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Identity.Integration.Tests;

/// <summary>
/// Yêu cầu của chủ thể dữ liệu (task T4.2, docs/04 mục 3.21): tiếp nhận ở cổng công dân, 72 giờ liên tục không nới được,
/// phạm vi và phân công ở cổng quản trị, trả lời và từ chối có kiểm toán kèm ghi mốc, nhắc hạn và quá hạn. Dữ liệu giả lập.
/// </summary>
[Collection(IdentityAppGroup.Name)]
public sealed class PrivacyRequestApiTests(IdentityAppFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Officer(OfficerSeed seed) => IdentityAppFixture.OfficerToken(seed.ExternalId);

    [Fact]
    public async Task Citizen_Submit_Is72HoursIdempotentAndOwnOnly()
    {
        var (citizen, citizenId) = await CitizenAsync(TestData.WardA1);

        using (var noKey = await app.SendAsync(HttpMethod.Post, "/api/v1/me/privacy-requests", citizen, Create("deletion")))
        {
            Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
            OpenApiContract.AssertError(await noKey.Content.ReadAsStringAsync(Ct), "IDEMPOTENCY_KEY_REQUIRED");
        }

        var key = "kiem-thu-" + Guid.NewGuid().ToString("N");
        using var created = await SubmitAsync(citizen, Create("deletion"), key);
        var createdText = await created.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        OpenApiContract.AssertResponse("/me/privacy-requests", "post", 201, createdText);
        var data = JsonNode.Parse(createdText)!["data"]!;
        var id = Guid.Parse(data["id"]!.GetValue<string>());
        Assert.Matches("^YC-CTDL-[0-9]{4}-[0-9]{5,}$", data["request_code"]!.GetValue<string>());
        Assert.Equal("submitted", data["status"]!.GetValue<string>());
        Assert.Equal("khoan_5_dieu_16_nd_13_2023", data["due_basis"]!.GetValue<string>());
        Assert.Equal(72, data["deadline_hours"]!.GetValue<int>());
        Assert.True(data["deadline_counts_calendar_hours"]!.GetValue<bool>());
        Assert.Equal(12, data["reminder_before_hours"]!.GetValue<int>());
        Assert.False(data["is_overdue"]!.GetValue<bool>());
        Assert.Null(data["assigned_officer"]);
        var received = DateTimeOffset.Parse(data["received_at"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture);
        var due = DateTimeOffset.Parse(data["due_at"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(TimeSpan.FromHours(72), due - received);

        // CSDL giữ cùng hạn (trigger tính lại khi INSERT) và đã ghi lượt "received" có bản ghi kiểm toán.
        Assert.Equal(true, await app.ScalarAsync(
            "SELECT due_at = received_at + interval '72 hours' AND admin_unit_code = @u FROM identity.data_subject_request WHERE id = @id",
            ("id", id), ("u", TestData.WardA1)));
        Assert.Equal(1L, await app.ScalarAsync(
            "SELECT count(*) FROM identity.data_subject_request_action WHERE request_id = @id AND action_code = 'received' AND audit_log_id IS NOT NULL", ("id", id)));

        // Bấm lại cùng khoá: cùng yêu cầu, không sinh yêu cầu thứ hai (docs/04 mục 1.6).
        using (var replay = await SubmitAsync(citizen, Create("deletion"), key))
        {
            Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
            Assert.Equal(id.ToString("D"), JsonNode.Parse(await replay.Content.ReadAsStringAsync(Ct))!["data"]!["id"]!.GetValue<string>());
        }

        Assert.Equal(1L, await app.ScalarAsync("SELECT count(*) FROM identity.data_subject_request WHERE citizen_id = @c", ("c", citizenId)));

        // 72 giờ không nới được, kể cả bằng câu lệnh ghi trực tiếp vào CSDL.
        var ex = await Assert.ThrowsAsync<PostgresException>(() => app.ScalarAsync(
            "UPDATE identity.data_subject_request SET due_at = due_at + interval '24 hours' WHERE id = @id", ("id", id)));
        Assert.Contains("72", ex.MessageText, StringComparison.Ordinal);

        // related_case_code đã bỏ khỏi thân (T4.C0, phá tương thích): khoá lạ.
        using (var oldField = await SubmitAsync(citizen, new JsonObject
        {
            ["request_type"] = "access",
            ["subject_scope"] = "all",
            ["request_text"] = "x",
            ["related_case_code"] = "CT-TA-012-033",
        }, NewKey()))
        {
            Assert.Equal(HttpStatusCode.BadRequest, oldField.StatusCode);
        }

        using (var badScope = await SubmitAsync(citizen, Create("access", scope: "khong_co_trong_danh_muc"), NewKey()))
        {
            Assert.Equal(HttpStatusCode.BadRequest, badScope.StatusCode);
        }

        using (var unknownField = await SubmitAsync(citizen, new JsonObject { ["request_type"] = "access", ["subject_scope"] = "all", ["request_text"] = "x", ["due_at"] = "2099-01-01T00:00:00Z" }, NewKey()))
        {
            Assert.Equal(HttpStatusCode.BadRequest, unknownField.StatusCode);
        }

        using var list = await app.SendAsync(HttpMethod.Get, "/api/v1/me/privacy-requests", citizen);
        var listText = await list.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        OpenApiContract.AssertResponse("/me/privacy-requests", "get", 200, listText);
        Assert.Single(JsonNode.Parse(listText)!["data"]!.AsArray());

        using var one = await app.SendAsync(HttpMethod.Get, $"/api/v1/me/privacy-requests/{id}", citizen);
        Assert.Equal(HttpStatusCode.OK, one.StatusCode);
        OpenApiContract.AssertResponse("/me/privacy-requests/{id}", "get", 200, await one.Content.ReadAsStringAsync(Ct));

        var (other, _) = await CitizenAsync(TestData.WardA1);
        using var foreign = await app.SendAsync(HttpMethod.Get, $"/api/v1/me/privacy-requests/{id}", other);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);

        await app.WaitForEventAsync("audit.entry_recorded", e => e["payload"]?["action_code"]?.GetValue<string>() == "privacy.request.submit"
            && e["payload"]?["target_id"]?.GetValue<string>() == id.ToString("D"));
    }

    [Fact]
    public async Task Citizen_ShortcutRoutes_ShareOneQueue()
    {
        var (citizen, citizenId) = await CitizenAsync(TestData.WardA2);

        using var first = await app.SendAsync(HttpMethod.Get, "/api/v1/me/data-export", citizen);
        var firstText = await first.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        OpenApiContract.AssertResponse("/me/data-export", "get", 200, firstText);
        var exportId = JsonNode.Parse(firstText)!["data"]!["id"]!.GetValue<string>();
        Assert.Equal("export", JsonNode.Parse(firstText)!["data"]!["request_type"]!.GetValue<string>());

        using var second = await app.SendAsync(HttpMethod.Get, "/api/v1/me/data-export", citizen);
        Assert.Equal(exportId, JsonNode.Parse(await second.Content.ReadAsStringAsync(Ct))!["data"]!["id"]!.GetValue<string>());

        using var deletion = await app.SendAsync(HttpMethod.Post, "/api/v1/me/deletion-request", citizen,
            new JsonObject { ["subject_scope"] = "all", ["request_text"] = "Đề nghị xoá dữ liệu giả lập" }, r => r.Headers.Add("Idempotency-Key", NewKey()));
        var deletionText = await deletion.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.Created, deletion.StatusCode);
        OpenApiContract.AssertResponse("/me/deletion-request", "post", 201, deletionText);
        Assert.Equal("deletion", JsonNode.Parse(deletionText)!["data"]!["request_type"]!.GetValue<string>());

        Assert.Equal(2L, await app.ScalarAsync("SELECT count(*) FROM identity.data_subject_request WHERE citizen_id = @c", ("c", citizenId)));
    }

    [Fact]
    public async Task Officer_ScopeAssignViewRefuse_WithAuditAndLedger()
    {
        var (citizen, citizenId) = await CitizenAsync(TestData.WardA1);
        var id = await SubmitIdAsync(citizen, Create("deletion"));

        // Quản trị hệ thống không xem yêu cầu của người cụ thể (ràng buộc 9, AC-008a).
        using (var admin = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/privacy-requests", Officer(TestData.Admin)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, admin.StatusCode);
        }

        using (var adminOne = await app.SendAsync(HttpMethod.Get, $"/api/v1/admin/privacy-requests/{id}", Officer(TestData.Admin)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, adminOne.StatusCode);
        }

        // Lãnh đạo chi nhánh A thấy yêu cầu ở phường A1; cán bộ xác thực chưa được giao thì không thấy.
        using var leaderList = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/privacy-requests?status=submitted&request_type=deletion", Officer(TestData.LeaderA));
        var leaderListText = await leaderList.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, leaderList.StatusCode);
        OpenApiContract.AssertResponse("/admin/privacy-requests", "get", 200, leaderListText);
        Assert.Contains(JsonNode.Parse(leaderListText)!["data"]!.AsArray(), r => r!["id"]!.GetValue<string>() == id.ToString("D"));

        using (var verifierList = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/privacy-requests", Officer(TestData.VerifierA)))
        {
            Assert.Equal(HttpStatusCode.OK, verifierList.StatusCode);
            Assert.DoesNotContain(JsonNode.Parse(await verifierList.Content.ReadAsStringAsync(Ct))!["data"]!.AsArray(), r => r!["id"]!.GetValue<string>() == id.ToString("D"));
        }

        using (var notAssigned = await app.SendAsync(HttpMethod.Get, $"/api/v1/admin/privacy-requests/{id}", Officer(TestData.VerifierA)))
        {
            Assert.Equal(HttpStatusCode.NotFound, notAssigned.StatusCode);
        }

        // Không giao được cho cán bộ có phạm vi không chứa phường của yêu cầu.
        using (var outOfScope = await AssignAsync(id, TestData.VerifierB.Id))
        {
            Assert.Equal(HttpStatusCode.BadRequest, outOfScope.StatusCode);
        }

        using (var toAdmin = await AssignAsync(id, TestData.Admin.Id))
        {
            Assert.Equal(HttpStatusCode.BadRequest, toAdmin.StatusCode);
        }

        using (var stale = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/privacy-requests/{id}/assign", Officer(TestData.LeaderA),
            new JsonObject { ["assigned_officer_id"] = TestData.VerifierA.Id.ToString("D") }, r => r.Headers.TryAddWithoutValidation("If-Match", "\"99\"")))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        }

        using var assigned = await AssignAsync(id, TestData.VerifierA.Id);
        var assignedText = await assigned.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        var assignedData = JsonNode.Parse(assignedText)!["data"]!;
        Assert.Equal("assigned", assignedData["status"]!.GetValue<string>());
        Assert.Equal(TestData.VerifierA.Id.ToString("D"), assignedData["assigned_officer"]!["id"]!.GetValue<string>());

        // Cán bộ được giao mở yêu cầu: processing, ghi personal_data_viewed và kiểm toán nêu chủ thể (AC-009).
        using var viewed = await app.SendAsync(HttpMethod.Get, $"/api/v1/admin/privacy-requests/{id}", Officer(TestData.VerifierA));
        var viewedText = await viewed.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, viewed.StatusCode);
        OpenApiContract.AssertResponse("/admin/privacy-requests/{id}", "get", 200, viewedText);
        Assert.Equal("processing", JsonNode.Parse(viewedText)!["data"]!["status"]!.GetValue<string>());
        Assert.Equal(1L, await app.ScalarAsync(
            "SELECT count(*) FROM identity.data_subject_request_action WHERE request_id = @id AND action_code = 'personal_data_viewed' AND officer_id = @o",
            ("id", id), ("o", TestData.VerifierA.Id)));
        await app.WaitForEventAsync("audit.entry_recorded", e => e["payload"]?["action_code"]?.GetValue<string>() == "privacy.request.view"
            && e["payload"]?["target_type"]?.GetValue<string>() == "citizen"
            && e["payload"]?["target_id"]?.GetValue<string>() == citizenId.ToString("D"));

        // Cán bộ xác thực không có quyền từ chối.
        using (var verifierRefuse = await RefuseAsync(TestData.VerifierA, id, "Căn cứ giả lập"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, verifierRefuse.StatusCode);
        }

        using (var noBasis = await RefuseAsync(TestData.LeaderA, id, null))
        {
            Assert.Equal(HttpStatusCode.BadRequest, noBasis.StatusCode);
        }

        using var refused = await RefuseAsync(TestData.LeaderA, id, "Căn cứ pháp lý giả lập về lưu trữ hồ sơ");
        var refusedText = await refused.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        var refusedData = JsonNode.Parse(refusedText)!["data"]!;
        Assert.Equal("refused", refusedData["status"]!.GetValue<string>());
        Assert.NotNull(refusedData["answered_at"]);

        // Quyết định ghi kiểm toán kèm bản ghi ghi mốc (ràng buộc 6), nguồn là dòng data_subject_request_action.
        var audit = await app.WaitForEventAsync("audit.entry_recorded", e => e["payload"]?["action_code"]?.GetValue<string>() == "privacy.request.refuse"
            && e["payload"]?["details"]?["request_id"]?.GetValue<string>() == id.ToString("D"));
        var ledger = audit["payload"]!["ledger_record"]!;
        Assert.Equal("data_subject_request_action", ledger["source_table"]!.GetValue<string>());
        Assert.Equal("privacy_request_decision", ledger["record_type"]!.GetValue<string>());
        Assert.Equal("immediate", audit["payload"]!["anchor_mode"]!.GetValue<string>());
        Assert.Equal(TestData.LeaderA.Id.ToString("D"), audit["actor"]!["id"]!.GetValue<string>());
        var actionId = Guid.Parse(ledger["record_id"]!.GetValue<string>());
        Assert.Equal("refused", (await app.ScalarAsync(
            "SELECT action_code::text FROM identity.data_subject_request_action WHERE id = @a AND audit_log_id = @l",
            ("a", actionId), ("l", Guid.Parse(audit["aggregate_id"]!.GetValue<string>()))))?.ToString());

        // Đã đóng thì không trả lời, phân công, từ chối lại: 422 PRIVACY_REQUEST_INVALID_TRANSITION, status/already_closed (QT-PR12, T4.C1).
        using (var again = await RespondAsync(TestData.LeaderA, id))
        {
            AssertInvalidTransition(again.StatusCode, await again.Content.ReadAsStringAsync(Ct), "status", "already_closed");
        }

        using (var reassign = await AssignAsync(id, TestData.VerifierA.Id))
        {
            AssertInvalidTransition(reassign.StatusCode, await reassign.Content.ReadAsStringAsync(Ct), "status", "already_closed");
        }

        using (var refuseAgain = await RefuseAsync(TestData.LeaderA, id, "Căn cứ giả lập"))
        {
            AssertInvalidTransition(refuseAgain.StatusCode, await refuseAgain.Content.ReadAsStringAsync(Ct), "status", "already_closed");
        }

        using var own = await app.SendAsync(HttpMethod.Get, $"/api/v1/me/privacy-requests/{id}", citizen);
        var ownData = JsonNode.Parse(await own.Content.ReadAsStringAsync(Ct))!["data"]!;
        Assert.Equal("refused", ownData["status"]!.GetValue<string>());
        Assert.Equal("Căn cứ pháp lý giả lập về lưu trữ hồ sơ", ownData["refusal_legal_basis"]!.GetValue<string>());
    }

    [Fact]
    public async Task Officer_Respond_ByAssignee_AndRefuseOnlyDeletion()
    {
        var (citizen, _) = await CitizenAsync(TestData.WardA1);
        var id = await SubmitIdAsync(citizen, Create("access"));

        using (var refuseAccess = await RefuseAsync(TestData.LeaderA, id, "Căn cứ giả lập"))
        {
            AssertInvalidTransition(refuseAccess.StatusCode, await refuseAccess.Content.ReadAsStringAsync(Ct), "request_type", "refuse_only_deletion");
        }

        using (var notYours = await RespondAsync(TestData.VerifierA, id))
        {
            Assert.Equal(HttpStatusCode.NotFound, notYours.StatusCode);
        }

        using (var assigned = await AssignAsync(id, TestData.VerifierA.Id))
        {
            Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        }

        using var answered = await RespondAsync(TestData.VerifierA, id);
        var answeredText = await answered.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, answered.StatusCode);
        Assert.Equal("answered", JsonNode.Parse(answeredText)!["data"]!["status"]!.GetValue<string>());
        var audit = await app.WaitForEventAsync("audit.entry_recorded", e => e["payload"]?["action_code"]?.GetValue<string>() == "privacy.request.answer"
            && e["payload"]?["details"]?["request_id"]?.GetValue<string>() == id.ToString("D"));
        Assert.Equal("privacy_request_decision", audit["payload"]!["ledger_record"]!["record_type"]!.GetValue<string>());
        Assert.Equal("immediate", audit["payload"]!["anchor_mode"]!.GetValue<string>());
        Assert.Equal(TestData.VerifierA.Id.ToString("D"), (await app.ScalarAsync(
            "SELECT answered_by_officer_id FROM identity.data_subject_request WHERE id = @id", ("id", id)))!.ToString());
    }

    [Fact]
    public async Task DeadlineWorker_RemindsThenFlagsOverdue_WithoutChangingDueAt()
    {
        var (_, citizenId) = await CitizenAsync(TestData.WardA1);
        // received_at trong quá khứ: trigger tự tính due_at = received_at + 72 giờ.
        var dueSoon = await InsertAsync(citizenId, "61 hours");
        var late = await InsertAsync(citizenId, "73 hours");
        var fresh = await InsertAsync(citizenId, "1 hour");
        var dueBefore = await app.ScalarAsync("SELECT due_at FROM identity.data_subject_request WHERE id = @id", ("id", late));

        var worker = app.Services.GetRequiredService<PrivacyDeadlineWorker>();
        Assert.True(await worker.RunOnceAsync(Ct) >= 2);

        Assert.Equal("submitted", (await app.ScalarAsync("SELECT status::text FROM identity.data_subject_request WHERE id = @id", ("id", dueSoon)))!.ToString());
        Assert.Equal(true, await app.ScalarAsync("SELECT reminder_sent_at IS NOT NULL FROM identity.data_subject_request WHERE id = @id", ("id", dueSoon)));
        Assert.Equal("overdue", (await app.ScalarAsync("SELECT status::text FROM identity.data_subject_request WHERE id = @id", ("id", late)))!.ToString());
        Assert.Equal(dueBefore, await app.ScalarAsync("SELECT due_at FROM identity.data_subject_request WHERE id = @id", ("id", late)));
        Assert.Equal(true, await app.ScalarAsync("SELECT reminder_sent_at IS NULL AND status = 'submitted' FROM identity.data_subject_request WHERE id = @id", ("id", fresh)));
        Assert.Equal(1L, await app.ScalarAsync(
            "SELECT count(*) FROM identity.data_subject_request_action WHERE request_id = @id AND action_code = 'overdue_flagged' AND officer_id IS NULL", ("id", late)));

        // Chạy lại không nhắc, không đánh dấu lần hai.
        await worker.RunOnceAsync(Ct);
        Assert.Equal(1L, await app.ScalarAsync(
            "SELECT count(*) FROM identity.data_subject_request_action WHERE request_id = @id AND action_code IN ('reminder_sent', 'overdue_flagged')", ("id", late)));
        Assert.Equal(1L, await app.ScalarAsync(
            "SELECT count(*) FROM identity.data_subject_request_action WHERE request_id = @id AND action_code = 'reminder_sent'", ("id", dueSoon)));

        // Sự kiện riêng privacy_request.* (T4.C0), không còn security.alert_raised; đúng schema, không có dữ liệu cá nhân.
        var overdueEvent = await app.WaitForEventAsync("privacy_request.overdue", e => e["payload"]?["request_id"]?.GetValue<string>() == late.ToString("D")
            && e["payload"]?["admin_unit_code"]?.GetValue<string>() == TestData.WardA1);
        var dueSoonEvent = await app.WaitForEventAsync("privacy_request.due_soon", e => e["payload"]?["request_id"]?.GetValue<string>() == dueSoon.ToString("D"));
        foreach (var (evt, schemaFile) in new[] { (overdueEvent, "privacy_request.overdue"), (dueSoonEvent, "privacy_request.due_soon") })
        {
            var result = EventSchemas.Evaluate($"schemas/{schemaFile}.v1.schema.json", System.Text.Encoding.UTF8.GetBytes(evt.ToJsonString()));
            Assert.True(result.IsValid, EventSchemas.Describe(result));
        }

        await app.WaitForEventAsync("audit.entry_recorded", e => e["payload"]?["action_code"]?.GetValue<string>() == "privacy.request.overdue"
            && e["payload"]?["target_id"]?.GetValue<string>() == late.ToString("D"));

        // Quá hạn vẫn hiện trong bộ lọc quá hạn của lãnh đạo và vẫn trả lời được (không tự đóng).
        using var overdueList = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/privacy-requests?is_overdue=true&page_size=100", Officer(TestData.LeaderA));
        var overdueData = JsonNode.Parse(await overdueList.Content.ReadAsStringAsync(Ct))!["data"]!.AsArray();
        Assert.Contains(overdueData, r => r!["id"]!.GetValue<string>() == late.ToString("D") && r["is_overdue"]!.GetValue<bool>());
        Assert.DoesNotContain(overdueData, r => r!["id"]!.GetValue<string>() == fresh.ToString("D"));
        using var lateAnswer = await RespondAsync(TestData.LeaderA, late);
        Assert.Equal(HttpStatusCode.OK, lateAnswer.StatusCode);
        Assert.True(JsonNode.Parse(await lateAnswer.Content.ReadAsStringAsync(Ct))!["data"]!["is_overdue"]!.GetValue<bool>());

        // Bộ lọc is_overdue (T4.C0): true chỉ yêu cầu quá hạn mà chưa trả lời; đã trả lời (kể cả trễ) thuộc false.
        using var afterAnswer = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/privacy-requests?is_overdue=true&page_size=100", Officer(TestData.LeaderA));
        var afterText = await afterAnswer.Content.ReadAsStringAsync(Ct);
        OpenApiContract.AssertResponse("/admin/privacy-requests", "get", 200, afterText);
        Assert.DoesNotContain(JsonNode.Parse(afterText)!["data"]!.AsArray(), r => r!["id"]!.GetValue<string>() == late.ToString("D"));
        using var notOverdue = await app.SendAsync(
            HttpMethod.Get, "/api/v1/admin/privacy-requests?is_overdue=false&request_type=restriction&page_size=100", Officer(TestData.LeaderA));
        var notOverdueData = JsonNode.Parse(await notOverdue.Content.ReadAsStringAsync(Ct))!["data"]!.AsArray();
        Assert.Contains(notOverdueData, r => r!["id"]!.GetValue<string>() == late.ToString("D"));
        Assert.Contains(notOverdueData, r => r!["id"]!.GetValue<string>() == fresh.ToString("D"));
        Assert.All(notOverdueData, r => Assert.Equal("restriction", r!["request_type"]!.GetValue<string>()));
    }

    [Fact]
    public async Task RelatedCase_CheckedByCaseAccess_AndCodeResolvedOnRead()
    {
        var (citizen, citizenId) = await CitizenAsync(TestData.WardA1);
        var ownCase = Guid.CreateVersion7();
        var partyCase = Guid.CreateVersion7();
        var foreignCase = Guid.CreateVersion7();
        app.CaseReferences.Cases[ownCase] = new CaseReference(ownCase, "CT-TA-012-033", citizenId, []);
        app.CaseReferences.Cases[partyCase] = new CaseReference(partyCase, "TC-TA-012-040", Guid.CreateVersion7(), [citizenId]);
        app.CaseReferences.Cases[foreignCase] = new CaseReference(foreignCase, "CT-NK-025-148", Guid.CreateVersion7(), [Guid.CreateVersion7()]);

        // Hồ sơ không có và hồ sơ của người khác trả cùng một lỗi trên trường related_case_id, không ghi gì.
        foreach (var bad in new[] { Guid.CreateVersion7(), foreignCase })
        {
            using var rejected = await SubmitAsync(citizen, Create("access", relatedCase: bad), NewKey());
            var text = await rejected.Content.ReadAsStringAsync(Ct);
            AssertInvalidTransition(rejected.StatusCode, text, "related_case_id", "related_case_not_accessible");
        }

        var unreachable = Guid.CreateVersion7();
        app.CaseReferences.Unavailable[unreachable] = true;
        using (var down = await SubmitAsync(citizen, Create("access", relatedCase: unreachable), NewKey()))
        {
            Assert.Equal(HttpStatusCode.BadGateway, down.StatusCode);
            OpenApiContract.AssertError(await down.Content.ReadAsStringAsync(Ct), "INTEGRATION_UNAVAILABLE");
        }

        Assert.Equal(0L, await app.ScalarAsync("SELECT count(*) FROM identity.data_subject_request WHERE citizen_id = @c", ("c", citizenId)));

        using var created = await SubmitAsync(citizen, Create("access", relatedCase: ownCase), NewKey());
        var createdText = await created.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        OpenApiContract.AssertResponse("/me/privacy-requests", "post", 201, createdText);
        var data = JsonNode.Parse(createdText)!["data"]!;
        Assert.Equal(ownCase.ToString("D"), data["related_case_id"]!.GetValue<string>());
        Assert.Equal("CT-TA-012-033", data["related_case_code"]!.GetValue<string>());
        Assert.Null(data["subject_full_name"]); // khối chủ thể chỉ ở /admin/privacy-requests**
        var id = Guid.Parse(data["id"]!.GetValue<string>());
        Assert.Equal(ownCase, (Guid)(await app.ScalarAsync("SELECT related_case_id FROM identity.data_subject_request WHERE id = @id", ("id", id)))!);

        using (var asParty = await SubmitAsync(citizen, Create("correction", relatedCase: partyCase), NewKey()))
        {
            Assert.Equal(HttpStatusCode.Created, asParty.StatusCode);
        }

        // Không gọi được transaction-service lúc đọc: related_case_code null, related_case_id vẫn có.
        app.CaseReferences.Unavailable[ownCase] = true;
        try
        {
            using var own = await app.SendAsync(HttpMethod.Get, $"/api/v1/me/privacy-requests/{id}", citizen);
            var ownData = JsonNode.Parse(await own.Content.ReadAsStringAsync(Ct))!["data"]!;
            Assert.Equal(HttpStatusCode.OK, own.StatusCode);
            Assert.Equal(ownCase.ToString("D"), ownData["related_case_id"]!.GetValue<string>());
            Assert.Null(ownData["related_case_code"]);
        }
        finally
        {
            app.CaseReferences.Unavailable.TryRemove(ownCase, out _);
        }

        // Phía cán bộ: chủ thể đã che (A-17), mã hồ sơ, và bản ghi kiểm toán danh sách nêu từng yêu cầu.
        using var leaderOne = await app.SendAsync(HttpMethod.Get, $"/api/v1/admin/privacy-requests/{id}", Officer(TestData.LeaderA));
        var leaderText = await leaderOne.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, leaderOne.StatusCode);
        OpenApiContract.AssertResponse("/admin/privacy-requests/{id}", "get", 200, leaderText);
        var leaderData = JsonNode.Parse(leaderText)!["data"]!;
        Assert.Equal("CT-TA-012-033", leaderData["related_case_code"]!.GetValue<string>());
        Assert.False(string.IsNullOrWhiteSpace(leaderData["subject_full_name"]!.GetValue<string>()));
        var masked = leaderData["subject_national_id_masked"]!.GetValue<string>();
        var stored = (string)(await app.ScalarAsync("SELECT national_id_masked FROM identity.citizen WHERE id = @c", ("c", citizenId)))!;
        Assert.Equal(stored, masked);
        Assert.Contains('•', masked);

        using var leaderList = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/privacy-requests?request_type=access,correction&status=submitted,processing&page_size=100", Officer(TestData.LeaderA));
        var listText = await leaderList.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, leaderList.StatusCode);
        OpenApiContract.AssertResponse("/admin/privacy-requests", "get", 200, listText);
        Assert.Contains(JsonNode.Parse(listText)!["data"]!.AsArray(), r => r!["id"]!.GetValue<string>() == id.ToString("D")
            && r["subject_national_id_masked"]!.GetValue<string>() == stored);
        await app.WaitForEventAsync("audit.entry_recorded", e => e["payload"]?["action_code"]?.GetValue<string>() == "privacy.request.list"
            && e["payload"]?["details"]?["request_ids"] is JsonArray ids && ids.Any(x => x?.GetValue<string>() == id.ToString("D")));
    }

    [Fact]
    public async Task Consent_CaseProcessing_WithdrawOnlyWithoutOpenCases_AndHistoryKept()
    {
        var (citizen, citizenId) = await CitizenAsync(TestData.WardA1);
        using (var mandatory = await app.SendAsync(HttpMethod.Post, "/api/v1/me/consents", citizen, new JsonObject { ["purpose"] = "case_processing", ["policy_version"] = "2026.1" }))
        {
            Assert.Equal(HttpStatusCode.Created, mandatory.StatusCode);
        }

        using (var granted = await app.SendAsync(HttpMethod.Post, "/api/v1/me/consents", citizen, new JsonObject { ["purpose"] = "analytics", ["policy_version"] = "2026.1" }))
        {
            Assert.Equal(HttpStatusCode.Created, granted.StatusCode);
        }

        using (var regranted = await app.SendAsync(HttpMethod.Post, "/api/v1/me/consents", citizen, new JsonObject { ["purpose"] = "analytics", ["policy_version"] = "2026.2" }))
        {
            Assert.Equal(HttpStatusCode.Created, regranted.StatusCode);
        }

        using (var openCases = await app.SendAsync(HttpMethod.Delete, "/api/v1/me/consents/case_processing", citizen))
        {
            Assert.Equal(HttpStatusCode.Forbidden, openCases.StatusCode);
        }

        app.OpenCases.Unavailable[citizenId] = true;
        using (var down = await app.SendAsync(HttpMethod.Delete, "/api/v1/me/consents/case_processing", citizen))
        {
            Assert.Equal(HttpStatusCode.BadGateway, down.StatusCode);
        }

        app.OpenCases.Unavailable.TryRemove(citizenId, out _);
        app.OpenCases.NoOpenCases[citizenId] = true;
        using var withdrawn = await app.SendAsync(HttpMethod.Delete, "/api/v1/me/consents/case_processing", citizen);
        var withdrawnText = await withdrawn.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, withdrawn.StatusCode);
        OpenApiContract.AssertResponse("/me/consents/{purpose}", "delete", 200, withdrawnText);
        Assert.Equal("withdrawn", JsonNode.Parse(withdrawnText)!["data"]!["status"]!.GetValue<string>());

        // Lịch sử: bản cũ bị thay bằng phiên bản chính sách mới vẫn còn, trạng thái withdrawn.
        using var history = await app.SendAsync(HttpMethod.Get, "/api/v1/me/consents", citizen);
        var historyData = JsonNode.Parse(await history.Content.ReadAsStringAsync(Ct))!["data"]!.AsArray();
        Assert.Equal(2, historyData.Count(c => c!["purpose"]!.GetValue<string>() == "analytics"));
        Assert.Single(historyData, c => c!["purpose"]!.GetValue<string>() == "analytics" && c["status"]!.GetValue<string>() == "granted");
        Assert.Single(historyData, c => c!["purpose"]!.GetValue<string>() == "case_processing" && c["status"]!.GetValue<string>() == "withdrawn");
    }

    [Fact]
    public async Task AdminUser_GetOne_ScopedWithETagVersion()
    {
        using var one = await app.SendAsync(HttpMethod.Get, $"/api/v1/admin/users/{TestData.VerifierA.Id}", Officer(TestData.Admin));
        var text = await one.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, one.StatusCode);
        OpenApiContract.AssertResponse("/admin/users/{id}", "get", 200, text);
        var data = JsonNode.Parse(text)!["data"]!;
        Assert.Equal($"\"{data["version"]!.GetValue<int>()}\"", one.Headers.ETag!.Tag);
        Assert.Contains(data["roles"]!.AsArray(), r => r!.GetValue<string>() == "verification_officer");
        Assert.Equal("GL-A", data["registry_branch"]!["branch_code"]!.GetValue<string>());

        // Ngoài phạm vi: như không tồn tại. Không có user.list: 403. Id công dân: 404 (chỉ bảng officer).
        using (var outOfScope = await app.SendAsync(HttpMethod.Get, $"/api/v1/admin/users/{TestData.VerifierB.Id}", Officer(TestData.LeaderA)))
        {
            Assert.Equal(HttpStatusCode.NotFound, outOfScope.StatusCode);
        }

        using (var noPermission = await app.SendAsync(HttpMethod.Get, $"/api/v1/admin/users/{TestData.VerifierB.Id}", Officer(TestData.VerifierA)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, noPermission.StatusCode);
        }

        var (_, citizenId) = await CitizenAsync(TestData.WardA1);
        using (var citizenRow = await app.SendAsync(HttpMethod.Get, $"/api/v1/admin/users/{citizenId}", Officer(TestData.Admin)))
        {
            Assert.Equal(HttpStatusCode.NotFound, citizenRow.StatusCode);
        }

        using var me = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", Officer(TestData.VerifierA));
        var meText = await me.Content.ReadAsStringAsync(Ct);
        OpenApiContract.AssertResponse("/admin/me", "get", 200, meText);
        Assert.NotNull(JsonNode.Parse(meText)!["data"]!["version"]);
    }

    private async Task<(string Token, Guid CitizenId)> CitizenAsync(string residence)
    {
        var subject = "vneid-" + Guid.NewGuid().ToString("N");
        var nationalId = "0920" + RandomNumberGenerator.GetInt32(10_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var (login, token) = await CitizenApiTests.LoginAsync(app, subject, nationalId, "level_2");
        login.Dispose();
        await app.ScalarAsync("UPDATE identity.citizen SET residence_admin_unit_code = @u WHERE vneid_subject_id = @s", ("u", residence), ("s", subject));
        var id = (Guid)(await app.ScalarAsync("SELECT id FROM identity.citizen WHERE vneid_subject_id = @s", ("s", subject)))!;
        return (token, id);
    }

    private static JsonObject Create(string type, string scope = "all", Guid? relatedCase = null) => new()
    {
        ["request_type"] = type,
        ["subject_scope"] = scope,
        ["request_text"] = "Nội dung yêu cầu giả lập",
        ["related_case_id"] = relatedCase?.ToString("D"),
    };

    private static string NewKey() => "kiem-thu-" + Guid.NewGuid().ToString("N");

    private Task<HttpResponseMessage> SubmitAsync(string citizen, JsonObject body, string key) =>
        app.SendAsync(HttpMethod.Post, "/api/v1/me/privacy-requests", citizen, body, r => r.Headers.Add("Idempotency-Key", key));

    private async Task<Guid> SubmitIdAsync(string citizen, JsonObject body)
    {
        using var response = await SubmitAsync(citizen, body, NewKey());
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return Guid.Parse(JsonNode.Parse(text)!["data"]!["id"]!.GetValue<string>());
    }

    private Task<HttpResponseMessage> AssignAsync(Guid id, Guid officerId) =>
        app.SendAsync(HttpMethod.Post, $"/api/v1/admin/privacy-requests/{id}/assign", Officer(TestData.LeaderA),
            new JsonObject { ["assigned_officer_id"] = officerId.ToString("D"), ["note"] = "Phân công giả lập" });

    private Task<HttpResponseMessage> RespondAsync(OfficerSeed officer, Guid id) =>
        app.SendAsync(HttpMethod.Post, $"/api/v1/admin/privacy-requests/{id}/respond", Officer(officer),
            new JsonObject { ["response_text"] = "Văn bản trả lời giả lập" });

    private Task<HttpResponseMessage> RefuseAsync(OfficerSeed officer, Guid id, string? legalBasis) =>
        app.SendAsync(HttpMethod.Post, $"/api/v1/admin/privacy-requests/{id}/refuse", Officer(officer),
            new JsonObject { ["refusal_legal_basis"] = legalBasis, ["response_text"] = "Văn bản trả lời giả lập" });

    private async Task<Guid> InsertAsync(Guid citizenId, string age)
    {
        var id = Guid.CreateVersion7();
#pragma warning disable CA2100 // Khoảng thời gian là hằng của kiểm thử, không phải dữ liệu ngoài.
        await app.ScalarAsync(
            $"""
            INSERT INTO identity.data_subject_request
              (id, request_code, citizen_id, request_type, subject_scope, request_text, admin_unit_code, received_at, due_at, due_basis)
            VALUES (@id, @code, @c, 'restriction', 'all', 'Yêu cầu giả lập', @u, now() - interval '{age}', now(), 'khoan_6_dieu_9_nd_13_2023')
            """,
            ("id", id), ("code", "YC-CTDL-GL-" + id.ToString("N")), ("c", citizenId), ("u", TestData.WardA1));
#pragma warning restore CA2100
        return id;
    }

    /// <summary>422 PRIVACY_REQUEST_INVALID_TRANSITION, details[0] {field, issue} (docs/04 QT-PR12, QT-PR14; T4.C1).</summary>
    private static void AssertInvalidTransition(HttpStatusCode status, string body, string field, string issue)
    {
        Assert.True(status == HttpStatusCode.UnprocessableEntity, $"{(int)status}: {body}");
        OpenApiContract.AssertError(body, "PRIVACY_REQUEST_INVALID_TRANSITION");
        var detail = JsonNode.Parse(body)!["error"]!["details"]![0]!;
        Assert.Equal(field, detail["field"]!.GetValue<string>());
        Assert.Equal(issue, detail["issue"]!.GetValue<string>());
    }
}
