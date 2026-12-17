using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Gddd.Common.V1;
using Gddd.Document.Application;
using Gddd.Document.Infrastructure.Retention;
using Gddd.Outbox;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Gddd.Document.Integration.Tests;

/// <summary>
/// Task T4.3: danh mục thời hạn lưu trữ, lập mục đến hạn, xác nhận tiêu huỷ (docs/04 mục 3.22). Dòng danh mục thử và
/// số tháng là dữ liệu giả lập, không phải thời hạn thật (QT-RT6 còn CẦN CHỐT).
/// </summary>
[Collection(DocumentAppGroup.Name)]
public sealed class T43RetentionTests(DocumentAppFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private RetentionWorker Worker => app.Services.GetServices<IHostedService>().OfType<RetentionWorker>().Single();

    private async Task SeedPolicyAsync()
    {
        await Db.ScalarAsync<int?>(app, $"""
            INSERT INTO document.retention_policy
              (code, name, document_group, retention_months, is_permanent, start_event, action_on_expiry, legal_basis, effective_from)
            VALUES ('{TestData.RetentionTestPolicy}', 'Bản vẽ (giả lập)', 'ban_ve_gia_lap', 1, false, 'record_created', 'destroy',
                    'Căn cứ giả lập cho kiểm thử', DATE '2000-01-01')
            ON CONFLICT (code) DO NOTHING;
            UPDATE document.document_type SET retention_policy_code = '{TestData.RetentionTestPolicy}'
             WHERE code = 'partial_area_sketch' AND retention_policy_code IS DISTINCT FROM '{TestData.RetentionTestPolicy}';
            """);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, Guid officer, string? json = null, string? idempotencyKey = null, string? ifMatch = null)
    {
        using var request = new HttpRequestMessage(method, "/api/v1" + path);
        request.Headers.Authorization = app.Officer(officer);
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await app.Client.SendAsync(request, Ct);
    }

    /// <summary>Tải một bản vẽ vào hồ sơ thế chấp giả lập, lùi ngày tải về quá khứ, đặt trạng thái hồ sơ, rồi lập mục.</summary>
    private async Task<(Guid CaseId, Guid DocumentId, Guid ItemId)> DueItemAsync(CaseState finalState = CaseState.Completed)
    {
        await SeedPolicyAsync();
        var citizen = Guid.CreateVersion7();
        var caseId = app.Cases.Create(citizen, CaseType.Mortgage);
        using var upload = await Upload.SendAsync(app, citizen, caseId, "partial_area_sketch", TestPdf.Create("ban ve gia lap " + caseId.ToString("N")));
        var documentId = Guid.Parse((await Upload.CreatedAsync(upload))["id"]!.GetValue<string>());
        await Db.ScalarAsync<int?>(app, "UPDATE document.case_document SET uploaded_at = now() - interval '3 months' WHERE id = @id", ("id", documentId));
        app.Cases.SetState(caseId, finalState);
        var (registered, _) = await Worker.RunOnceAsync(Ct);
        Assert.True(registered >= 1);
        var itemId = await Db.ScalarAsync<Guid>(app,
            "SELECT id FROM document.retention_due_item WHERE target_type = 'case_document' AND target_id = @id", ("id", documentId));
        return (caseId, documentId, itemId);
    }

    private static string ConfirmBody(string decision = "QĐ-GIẢ-LẬP-01", string reason = "Hết thời hạn lưu trữ (giả lập)") =>
        new JsonObject { ["reason"] = reason, ["decision_document_no"] = decision }.ToJsonString();

    [Fact]
    public async Task Policy_read_and_update_follow_permissions_and_contract()
    {
        await SeedPolicyAsync();
        using var list = await SendAsync(HttpMethod.Get, "/admin/retention-policies", TestData.ContentAdmin);
        var listBody = await list.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        OpenApiContract.AssertResponse("/admin/retention-policies", "get", 200, listBody);

        using var one = await SendAsync(HttpMethod.Get, "/admin/retention-policies/" + TestData.RetentionTestPolicy, TestData.Leader);
        var oneBody = await one.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, one.StatusCode);
        OpenApiContract.AssertResponse("/admin/retention-policies/{code}", "get", 200, oneBody);
        var version = JsonNode.Parse(oneBody)!["data"]!["version"]!.GetValue<int>();

        using var noRead = await SendAsync(HttpMethod.Get, "/admin/retention-policies", TestData.Receiver);
        Assert.Equal(HttpStatusCode.Forbidden, noRead.StatusCode);
        using var missing = await SendAsync(HttpMethod.Get, "/admin/retention-policies/khong_co", TestData.ContentAdmin);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var today = DateTime.UtcNow.AddHours(7).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        string Body(string basis, string from) => new JsonObject
        {
            ["name"] = "Bản vẽ (giả lập)",
            ["document_group"] = "ban_ve_gia_lap",
            ["retention_months"] = 1,
            ["is_permanent"] = false,
            ["start_event"] = "record_created",
            ["action_on_expiry"] = "destroy",
            ["legal_basis"] = basis,
            ["effective_from"] = from,
            ["effective_to"] = null,
        }.ToJsonString();

        // Lãnh đạo không có retention.policy.update.
        using var leader = await SendAsync(HttpMethod.Put, "/admin/retention-policies/" + TestData.RetentionTestPolicy, TestData.Leader, Body("Căn cứ giả lập", today), ifMatch: $"\"{version}\"");
        Assert.Equal(HttpStatusCode.Forbidden, leader.StatusCode);
        using var blank = await SendAsync(HttpMethod.Put, "/admin/retention-policies/" + TestData.RetentionTestPolicy, TestData.ContentAdmin, Body("  ", today), ifMatch: $"\"{version}\"");
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
        using var retro = await SendAsync(HttpMethod.Put, "/admin/retention-policies/" + TestData.RetentionTestPolicy, TestData.ContentAdmin, Body("Căn cứ giả lập", "2001-01-01"), ifMatch: $"\"{version}\"");
        Assert.Equal(HttpStatusCode.BadRequest, retro.StatusCode);
        Assert.Contains("retroactive", await retro.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        using var stale = await SendAsync(HttpMethod.Put, "/admin/retention-policies/" + TestData.RetentionTestPolicy, TestData.ContentAdmin, Body("Căn cứ giả lập", today), ifMatch: $"\"{version + 7}\"");
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        // effective_from đổi sang hôm nay nhưng mục đã lập giữ nguyên thời hạn đã tính (QT-RT5): khôi phục ở cuối.
        using var ok = await SendAsync(HttpMethod.Put, "/admin/retention-policies/" + TestData.RetentionTestPolicy, TestData.ContentAdmin, Body("Căn cứ giả lập, sửa lần một", today), ifMatch: $"\"{version}\"");
        var okBody = await ok.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        OpenApiContract.AssertResponse("/admin/retention-policies/{code}", "put", 200, okBody);
        Assert.Equal(version + 1, JsonNode.Parse(okBody)!["data"]!["version"]!.GetValue<int>());
        Assert.Equal(1L, await Db.ScalarAsync<long>(app,
            "SELECT count(*) FROM document.outbox_event WHERE payload->>'action_code' = 'retention_policy.update' AND (payload->>'is_sensitive')::boolean AND payload->'details'->'before' IS NOT NULL AND payload->'details'->>'code' = @c AND (payload->'details'->'after'->>'version')::int = @v",
            ("c", TestData.RetentionTestPolicy), ("v", version + 1)));
        // V007: mọi lần sửa dòng danh mục phải tăng version (trg_retention_policy_guard), kể cả lần khôi phục của phép thử.
        await Db.ScalarAsync<int?>(app, "UPDATE document.retention_policy SET effective_from = DATE '2000-01-01', version = version + 1 WHERE code = @c", ("c", TestData.RetentionTestPolicy));
    }

    [Fact]
    public async Task Leader_confirms_destruction_with_audit_and_ledger_record_then_file_is_deleted()
    {
        var (_, documentId, itemId) = await DueItemAsync();
        var key = await Db.ScalarAsync<string>(app, "SELECT storage_key FROM document.case_document WHERE id = @id", ("id", documentId));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            Assert.NotNull(await scope.ServiceProvider.GetRequiredService<IObjectStorage>().HeadAsync(key!, Ct));
        }

        using var list = await SendAsync(HttpMethod.Get, "/admin/retention-due-items?page_size=100", TestData.Leader);
        var listBody = await list.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        OpenApiContract.AssertResponse("/admin/retention-due-items", "get", 200, listBody);
        Assert.Contains(itemId.ToString("D"), listBody, StringComparison.Ordinal);

        var idem = Guid.NewGuid().ToString("N");
        using var confirm = await SendAsync(HttpMethod.Post, $"/admin/retention-due-items/{itemId:D}/confirm-destruction", TestData.Leader, ConfirmBody(), idem);
        var body = await confirm.Content.ReadAsStringAsync(Ct);
        Assert.True(confirm.StatusCode == HttpStatusCode.OK, body);
        OpenApiContract.AssertResponse("/admin/retention-due-items/{id}/confirm-destruction", "post", 200, body);
        var data = JsonNode.Parse(body)!["data"]!;
        Assert.Equal("destroyed", data["status"]!.GetValue<string>());
        Assert.Equal(TestData.Leader.ToString("D"), data["confirmed_by"]!["id"]!.GetValue<string>());

        await using (var scope = app.Services.CreateAsyncScope())
        {
            Assert.Null(await scope.ServiceProvider.GetRequiredService<IObjectStorage>().HeadAsync(key!, Ct));
        }

        // Quyết định ghi kiểm toán kèm ghi mốc retention_destruction trong cùng giao dịch (outbox), nhạy cảm, có số văn bản.
        Assert.Equal(1L, await Db.ScalarAsync<long>(app, """
            SELECT count(*) FROM document.outbox_event
             WHERE event_name = 'audit.entry_recorded'
               AND payload->>'action_code' = 'retention.destroy_confirm'
               AND payload->>'category' = 'data_edit' AND (payload->>'is_sensitive')::boolean
               AND payload->'ledger_record'->>'record_type' = 'retention_destruction'
               AND payload->'ledger_record'->>'record_id' = @id
               AND payload->'details'->>'decision_document_no' = 'QĐ-GIẢ-LẬP-01'
            """, ("id", itemId.ToString("D"))));
        // case_document không bị xoá dòng (QT-RT3 áp cho dấu vết; dòng siêu dữ liệu giữ lại).
        Assert.Equal(1L, await Db.ScalarAsync<long>(app, "SELECT count(*) FROM document.case_document WHERE id = @id", ("id", documentId)));

        OutboundEvent? published = null;
        for (var i = 0; i < 50 && published is null; i++)
        {
            published = app.Events.Published.FirstOrDefault(e =>
                Encoding.UTF8.GetString(e.Value.Span) is var s && s.Contains("retention.destroy_confirm", StringComparison.Ordinal) && s.Contains(itemId.ToString("D"), StringComparison.Ordinal));
            await Task.Delay(200, Ct);
        }

        Assert.NotNull(published);
        EventSchemas.AssertValid("schemas/audit.entry_recorded.v1.schema.json", published.Value);

        // Cùng khoá chống lặp: phát lại phản hồi lần đầu; khoá khác: mục đã tiêu huỷ, 422.
        using var replay = await SendAsync(HttpMethod.Post, $"/admin/retention-due-items/{itemId:D}/confirm-destruction", TestData.Leader, ConfirmBody(), idem);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.True(replay.Headers.Contains("Idempotent-Replay"));
        using var again = await SendAsync(HttpMethod.Post, $"/admin/retention-due-items/{itemId:D}/confirm-destruction", TestData.Leader, ConfirmBody(), Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, again.StatusCode);
    }

    [Fact]
    public async Task Destruction_is_refused_while_obligation_or_legal_hold_applies()
    {
        // Hồ sơ còn đang xử lý: giấy tờ vẫn có nghĩa vụ giữ.
        var (caseId, _, open) = await DueItemAsync(CaseState.Registering);
        using var active = await SendAsync(HttpMethod.Post, $"/admin/retention-due-items/{open:D}/confirm-destruction", TestData.Leader, ConfirmBody(), Guid.NewGuid().ToString("N"));
        var activeBody = await active.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, active.StatusCode);
        OpenApiContract.AssertResponse("/admin/retention-due-items/{id}/confirm-destruction", "post", 422, activeBody);
        Assert.Contains("retention_obligation_active", activeBody, StringComparison.Ordinal);
        app.Cases.SetState(caseId, CaseState.Completed);

        // Cờ giữ lại vì lý do pháp lý thắng mọi chính sách.
        await Db.ScalarAsync<int?>(app, """
            UPDATE document.retention_due_item SET legal_hold = true, status = 'on_hold', legal_hold_reason = 'Đang có khiếu nại (giả lập)',
                   legal_hold_set_by = @by, legal_hold_set_at = now() WHERE id = @id
            """, ("by", TestData.Leader), ("id", open));
        using var hold = await SendAsync(HttpMethod.Post, $"/admin/retention-due-items/{open:D}/confirm-destruction", TestData.Leader, ConfirmBody(), Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, hold.StatusCode);
        Assert.Contains("legal_hold", await hold.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("on_hold", await Db.ScalarAsync<string>(app, "SELECT status::text FROM document.retention_due_item WHERE id = @id", ("id", open)));

        // Chưa đến hạn.
        var (_, _, notDue) = await DueItemAsync();
        await Db.ScalarAsync<int?>(app, "UPDATE document.retention_due_item SET retention_expired_at = CURRENT_DATE + 30 WHERE id = @id", ("id", notDue));
        using var early = await SendAsync(HttpMethod.Post, $"/admin/retention-due-items/{notDue:D}/confirm-destruction", TestData.Leader, ConfirmBody(), Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, early.StatusCode);
        Assert.Contains("not_due", await early.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(0L, await Db.ScalarAsync<long>(app,
            "SELECT count(*) FROM document.outbox_event WHERE payload->>'action_code' = 'retention.destroy_confirm' AND payload->>'target_id' IN (@a, @b)",
            ("a", open.ToString("D")), ("b", notDue.ToString("D"))));
    }

    [Fact]
    public async Task Confirmation_checks_permission_scope_and_required_fields()
    {
        var (_, _, itemId) = await DueItemAsync();
        var path = $"/admin/retention-due-items/{itemId:D}/confirm-destruction";

        using var noKey = await SendAsync(HttpMethod.Post, path, TestData.Leader, ConfirmBody());
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        OpenApiContract.AssertError(await noKey.Content.ReadAsStringAsync(Ct), "IDEMPOTENCY_KEY_REQUIRED");

        using var noDecision = await SendAsync(HttpMethod.Post, path, TestData.Leader, new JsonObject { ["reason"] = "Lý do giả lập" }.ToJsonString(), Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.BadRequest, noDecision.StatusCode);
        OpenApiContract.AssertResponse(path.Replace(itemId.ToString("D"), "{id}", StringComparison.Ordinal), "post", 400, await noDecision.Content.ReadAsStringAsync(Ct));

        // Quản trị hệ thống và cán bộ thẩm định không có retention.destroy.confirm (chỉ lãnh đạo, bước duyệt).
        using var admin = await SendAsync(HttpMethod.Post, path, TestData.ContentAdmin, ConfirmBody(), Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Forbidden, admin.StatusCode);
        using var verifier = await SendAsync(HttpMethod.Post, path, TestData.Verifier, ConfirmBody(), Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Forbidden, verifier.StatusCode);

        // Lãnh đạo phường khác: mục ngoài phạm vi như không có (ràng buộc 10, tầng truy vấn).
        using var far = await SendAsync(HttpMethod.Post, path, TestData.FarLeader, ConfirmBody(), Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.NotFound, far.StatusCode);
        using var farList = await SendAsync(HttpMethod.Get, "/admin/retention-due-items?page_size=100", TestData.FarLeader);
        Assert.DoesNotContain(itemId.ToString("D"), await farList.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // Quản trị hệ thống có retention.read nhưng nhận danh sách rỗng (ràng buộc 9, QT-RT12, CC-227).
        using var adminList = await SendAsync(HttpMethod.Get, "/admin/retention-due-items?page_size=100", TestData.ContentAdmin);
        var adminBody = await adminList.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, adminList.StatusCode);
        Assert.Equal(0, JsonNode.Parse(adminBody)!["meta"]!["total_items"]!.GetValue<int>());

        Assert.Equal("due", await Db.ScalarAsync<string>(app, "SELECT status::text FROM document.retention_due_item WHERE id = @id", ("id", itemId)));
    }

    [Fact]
    public async Task Registrar_keeps_computed_expiry_and_never_destroys_by_itself()
    {
        var (_, documentId, itemId) = await DueItemAsync();
        var expiry = await Db.ScalarAsync<string>(app, "SELECT retention_expired_at::text FROM document.retention_due_item WHERE id = @id", ("id", itemId));
        // Lượt sau không lập trùng, không đổi thời hạn, không xoá gì (QT-RT1, QT-RT5).
        await Worker.RunOnceAsync(Ct);
        Assert.Equal(1L, await Db.ScalarAsync<long>(app, "SELECT count(*) FROM document.retention_due_item WHERE target_id = @id", ("id", documentId)));
        Assert.Equal(expiry, await Db.ScalarAsync<string>(app, "SELECT retention_expired_at::text FROM document.retention_due_item WHERE id = @id", ("id", itemId)));
        Assert.Equal("due", await Db.ScalarAsync<string>(app, "SELECT status::text FROM document.retention_due_item WHERE id = @id", ("id", itemId)));
    }
}
