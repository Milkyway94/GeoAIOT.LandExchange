using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Gddd.Common.V1;
using Gddd.Document.Infrastructure.Retention;
using Gddd.Document.V1;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Gddd.Document.Integration.Tests;

/// <summary>
/// Task T4.13 theo hợp đồng T4.C1: thêm dòng danh mục và lịch sử phiên bản, cờ giữ lại mức hồ sơ, mốc bắt đầu từ
/// CaseAccessService, dấu tiêu huỷ trên giấy tờ (410). Dòng danh mục, hồ sơ, số văn bản là dữ liệu giả lập.
/// </summary>
[Collection(DocumentAppGroup.Name)]
public sealed class T413RetentionTests(DocumentAppFixture app)
{
    private const string HoldPolicy = "kiem_thu_t413_ban_ve";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private RetentionWorker Worker => app.Services.GetServices<IHostedService>().OfType<RetentionWorker>().Single();

    private static string Today => DateTime.UtcNow.AddHours(7).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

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

    private static JsonObject PolicyBody(string? code, string basis, string from, string start = "record_created") => new()
    {
        ["code"] = code,
        ["name"] = "Dòng thử T4.13 (giả lập)",
        ["document_group"] = "nhom_gia_lap",
        ["retention_months"] = 1,
        ["is_permanent"] = false,
        ["start_event"] = start,
        ["action_on_expiry"] = "destroy",
        ["legal_basis"] = basis,
        ["effective_from"] = from,
        ["effective_to"] = null,
    };

    private async Task EnsureHoldPolicyAsync()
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

    private async Task<(Guid CaseId, Guid DocumentId)> UploadAsync(Guid citizen, Guid caseId)
    {
        using var upload = await Upload.SendAsync(app, citizen, caseId, "partial_area_sketch", TestPdf.Create("ban ve t413 " + Guid.NewGuid().ToString("N")));
        var documentId = Guid.Parse((await Upload.CreatedAsync(upload))["id"]!.GetValue<string>());
        await Db.ScalarAsync<int?>(app, "UPDATE document.case_document SET uploaded_at = now() - interval '3 months' WHERE id = @id", ("id", documentId));
        return (caseId, documentId);
    }

    private Task<Guid> ItemOfAsync(Guid documentId) =>
        Db.ScalarAsync<Guid>(app, "SELECT id FROM document.retention_due_item WHERE target_type = 'case_document' AND target_id = @id", ("id", documentId));

    [Fact]
    public async Task Admin_creates_policy_then_history_tracks_every_version()
    {
        var code = "t413_" + Guid.NewGuid().ToString("N")[..10];
        using var leader = await SendAsync(HttpMethod.Post, "/admin/retention-policies", TestData.Leader, PolicyBody(code, "Căn cứ giả lập", Today).ToJsonString());
        Assert.Equal(HttpStatusCode.Forbidden, leader.StatusCode);

        using var created = await SendAsync(HttpMethod.Post, "/admin/retention-policies", TestData.ContentAdmin, PolicyBody(code, "Căn cứ giả lập", "2001-01-01").ToJsonString());
        var createdBody = await created.Content.ReadAsStringAsync(Ct);
        Assert.True(created.StatusCode == HttpStatusCode.Created, createdBody);
        OpenApiContract.AssertResponse("/admin/retention-policies", "post", 201, createdBody);
        Assert.Equal("Dòng thử T4.13 (giả lập)", JsonNode.Parse(createdBody)!["data"]!["name"]!.GetValue<string>());

        using var dup = await SendAsync(HttpMethod.Post, "/admin/retention-policies", TestData.ContentAdmin, PolicyBody(code, "Căn cứ", Today).ToJsonString());
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
        OpenApiContract.AssertError(await dup.Content.ReadAsStringAsync(Ct), "CONFLICT_DUPLICATE");

        var permanent = PolicyBody("t413_vv_" + Guid.NewGuid().ToString("N")[..6], "Căn cứ", Today);
        permanent["is_permanent"] = true;
        permanent["retention_months"] = null;
        using var badPermanent = await SendAsync(HttpMethod.Post, "/admin/retention-policies", TestData.ContentAdmin, permanent.ToJsonString());
        Assert.Equal(HttpStatusCode.BadRequest, badPermanent.StatusCode);
        Assert.Contains("must_be_archive_when_permanent", await badPermanent.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        var missing = PolicyBody(code, "Căn cứ", Today);
        missing.Remove("effective_to");
        missing.Remove("code");
        using var incomplete = await SendAsync(HttpMethod.Put, "/admin/retention-policies/" + code, TestData.ContentAdmin, missing.ToJsonString(), ifMatch: "\"1\"");
        Assert.Equal(HttpStatusCode.BadRequest, incomplete.StatusCode);

        var revised = PolicyBody(null, "Căn cứ giả lập, sửa lần một", Today, "case_completed");
        revised.Remove("code");
        using var put = await SendAsync(HttpMethod.Put, "/admin/retention-policies/" + code, TestData.ContentAdmin, revised.ToJsonString(), ifMatch: "\"1\"");
        var putBody = await put.Content.ReadAsStringAsync(Ct);
        Assert.True(put.StatusCode == HttpStatusCode.OK, putBody);
        OpenApiContract.AssertResponse("/admin/retention-policies/{code}", "put", 200, putBody);
        Assert.Equal("case_completed", JsonNode.Parse(putBody)!["data"]!["start_event"]!.GetValue<string>());

        using var history = await SendAsync(HttpMethod.Get, $"/admin/retention-policies/{code}/history", TestData.Verifier);
        var historyBody = await history.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        OpenApiContract.AssertResponse("/admin/retention-policies/{code}/history", "get", 200, historyBody);
        var versions = JsonNode.Parse(historyBody)!["data"]!.AsArray();
        Assert.Equal([2, 1], versions.Select(v => v!["policy_version"]!.GetValue<int>()));
        Assert.Equal(["update", "insert"], versions.Select(v => v!["operation"]!.GetValue<string>()));
        Assert.Equal(TestData.ContentAdmin.ToString("D"), versions[0]!["changed_by"]!["id"]!.GetValue<string>());

        using var noHistory = await SendAsync(HttpMethod.Get, "/admin/retention-policies/khong_co/history", TestData.Verifier);
        Assert.Equal(HttpStatusCode.NotFound, noHistory.StatusCode);
        Assert.Equal(1L, await Db.ScalarAsync<long>(app,
            "SELECT count(*) FROM document.outbox_event WHERE payload->>'action_code' = 'retention_policy.create' AND payload->'details'->>'code' = @c", ("c", code)));
    }

    [Fact]
    public async Task Registrar_uses_document_type_mapping_policy_version_and_case_completed_at()
    {
        var code = "t413_ht_" + Guid.NewGuid().ToString("N")[..8];
        await Db.ScalarAsync<int?>(app, $"""
            INSERT INTO document.retention_policy
              (code, name, document_group, retention_months, is_permanent, start_event, action_on_expiry, legal_basis, effective_from)
            VALUES ('{code}', 'Hoàn tất (giả lập)', 'nhom', 12, false, 'case_completed', 'destroy', 'Căn cứ giả lập', DATE '2000-01-01');
            UPDATE document.retention_policy SET version = 2, legal_basis = 'Căn cứ giả lập 2' WHERE code = '{code}';
            UPDATE document.document_type SET retention_policy_code = '{code}' WHERE code = 'death_certificate';
            """);
        try
        {
            var citizen = Guid.CreateVersion7();
            var caseId = app.Cases.Create(citizen, CaseType.Inheritance);
            using var upload = await Upload.SendAsync(app, citizen, caseId, "death_certificate", TestPdf.Create("chung tu t413 " + caseId.ToString("N")));
            var documentId = Guid.Parse((await Upload.CreatedAsync(upload))["id"]!.GetValue<string>());

            // Chưa có completed_at: chưa lập mục (QT-RT8), kể cả khi trạng thái đã completed.
            app.Cases.SetState(caseId, CaseState.Completed);
            await Worker.RunOnceAsync(Ct);
            Assert.Equal(0L, await Db.ScalarAsync<long>(app, "SELECT count(*) FROM document.retention_due_item WHERE target_id = @id", ("id", documentId)));

            // 20 giờ UTC ngày 01/03/2026 là ngày 02/03/2026 giờ Việt Nam.
            app.Cases.SetFacts(caseId, new DateTimeOffset(2026, 3, 1, 20, 0, 0, TimeSpan.Zero), null);
            await Worker.RunOnceAsync(Ct);
            Assert.Equal("2026-03-02|2027-03-02|2", await Db.ScalarAsync<string>(app,
                "SELECT retention_started_at::text || '|' || retention_expired_at::text || '|' || policy_version FROM document.retention_due_item WHERE target_id = @id",
                ("id", documentId)));
        }
        finally
        {
            await Db.ScalarAsync<int?>(app, "UPDATE document.document_type SET retention_policy_code = NULL WHERE code = 'death_certificate'");
        }
    }

    [Fact]
    public async Task Legal_hold_on_case_holds_items_blocks_destruction_and_release_returns_them_with_audit_and_ledger()
    {
        await EnsureHoldPolicyAsync();
        var citizen = Guid.CreateVersion7();
        var caseId = app.Cases.Create(citizen, CaseType.Mortgage);
        var (_, doc1) = await UploadAsync(citizen, caseId);
        app.Cases.SetState(caseId, CaseState.Completed);
        await Worker.RunOnceAsync(Ct);
        var item1 = await ItemOfAsync(doc1);

        var setBody = new JsonObject { ["case_id"] = caseId.ToString("D"), ["reason"] = "Đang có khiếu nại (giả lập)", ["basis_document_no"] = "TB-GIA-LAP-01" }.ToJsonString();
        using var noKey = await SendAsync(HttpMethod.Post, "/admin/retention-legal-holds", TestData.Leader, setBody);
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        using var verifier = await SendAsync(HttpMethod.Post, "/admin/retention-legal-holds", TestData.Verifier, setBody, Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Forbidden, verifier.StatusCode);
        using var far = await SendAsync(HttpMethod.Post, "/admin/retention-legal-holds", TestData.FarLeader, setBody, Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.NotFound, far.StatusCode);

        using var set = await SendAsync(HttpMethod.Post, "/admin/retention-legal-holds", TestData.Leader, setBody, Guid.NewGuid().ToString("N"));
        var setResponse = await set.Content.ReadAsStringAsync(Ct);
        Assert.True(set.StatusCode == HttpStatusCode.Created, setResponse);
        OpenApiContract.AssertResponse("/admin/retention-legal-holds", "post", 201, setResponse);
        var hold = JsonNode.Parse(setResponse)!["data"]!;
        var holdId = Guid.Parse(hold["id"]!.GetValue<string>());
        Assert.Equal(1, hold["held_item_count"]!.GetValue<int>());
        Assert.Equal("on_hold", await Db.ScalarAsync<string>(app, "SELECT status::text FROM document.retention_due_item WHERE id = @id", ("id", item1)));

        using var dup = await SendAsync(HttpMethod.Post, "/admin/retention-legal-holds", TestData.Leader, setBody, Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
        Assert.Contains(holdId.ToString("D"), await dup.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // Giấy tờ tải sau khi đặt cờ (giả lập hồ sơ quay về nháp để tải được): mục lập vào thẳng on_hold.
        app.Cases.SetState(caseId, CaseState.Draft);
        var (_, doc2) = await UploadAsync(citizen, caseId);
        app.Cases.SetState(caseId, CaseState.Completed);
        await Worker.RunOnceAsync(Ct);
        var item2 = await ItemOfAsync(doc2);
        Assert.Equal("on_hold|" + holdId.ToString("D"), await Db.ScalarAsync<string>(app,
            "SELECT status::text || '|' || legal_hold_id::text FROM document.retention_due_item WHERE id = @id", ("id", item2)));

        using var confirm = await SendAsync(HttpMethod.Post, $"/admin/retention-due-items/{item1:D}/confirm-destruction", TestData.Leader,
            new JsonObject { ["reason"] = "Hết hạn (giả lập)", ["decision_document_no"] = "QĐ-GIA-LAP" }.ToJsonString(), Guid.NewGuid().ToString("N"));
        var confirmBody = await confirm.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, confirm.StatusCode);
        Assert.Equal("target", JsonNode.Parse(confirmBody)!["error"]!["details"]![0]!["field"]!.GetValue<string>());
        Assert.Equal("legal_hold", JsonNode.Parse(confirmBody)!["error"]!["details"]![0]!["issue"]!.GetValue<string>());

        using var list = await SendAsync(HttpMethod.Get, $"/admin/retention-legal-holds?case_id={caseId:D}", TestData.Verifier);
        var listBody = await list.Content.ReadAsStringAsync(Ct);
        OpenApiContract.AssertResponse("/admin/retention-legal-holds", "get", 200, listBody);
        Assert.Equal(2, JsonNode.Parse(listBody)!["data"]![0]!["held_item_count"]!.GetValue<int>());
        using var adminList = await SendAsync(HttpMethod.Get, "/admin/retention-legal-holds", TestData.ContentAdmin);
        Assert.Equal(0, JsonNode.Parse(await adminList.Content.ReadAsStringAsync(Ct))!["meta"]!["total_items"]!.GetValue<int>());
        using var farList = await SendAsync(HttpMethod.Get, "/admin/retention-legal-holds", TestData.FarLeader);
        Assert.DoesNotContain(holdId.ToString("D"), await farList.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        using var noReason = await SendAsync(HttpMethod.Post, $"/admin/retention-legal-holds/{holdId:D}/release", TestData.Leader, "{}", Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        var releaseBody = new JsonObject { ["reason"] = "Đã có quyết định giải quyết (giả lập)" }.ToJsonString();
        using var release = await SendAsync(HttpMethod.Post, $"/admin/retention-legal-holds/{holdId:D}/release", TestData.Leader, releaseBody, Guid.NewGuid().ToString("N"));
        var releaseResponse = await release.Content.ReadAsStringAsync(Ct);
        Assert.True(release.StatusCode == HttpStatusCode.OK, releaseResponse);
        OpenApiContract.AssertResponse("/admin/retention-legal-holds/{id}/release", "post", 200, releaseResponse);
        Assert.Equal(2L, await Db.ScalarAsync<long>(app,
            "SELECT count(*) FROM document.retention_due_item WHERE id IN (@a, @b) AND status = 'due' AND NOT legal_hold AND legal_hold_release_reason IS NOT NULL",
            ("a", item1), ("b", item2)));

        using var again = await SendAsync(HttpMethod.Post, $"/admin/retention-legal-holds/{holdId:D}/release", TestData.Leader, releaseBody, Guid.NewGuid().ToString("N"));
        var againBody = await again.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, again.StatusCode);
        Assert.Contains("already_released", againBody, StringComparison.Ordinal);

        // Nhật ký nhạy cảm kèm ghi mốc retention_legal_hold cho cả đặt và gỡ, cùng giao dịch (outbox).
        // docs/09 mục 9.6: mỗi quyết định một record_id riêng, không dùng retention_legal_hold.id cho cả hai.
        var decisionIds = new List<string>();
        var decisionHashes = new List<string>();
        foreach (var action in new[] { "retention.legal_hold.set", "retention.legal_hold.release" })
        {
            var record = await Db.ScalarAsync<string>(app, """
                SELECT count(*)::text || '|' || min(payload->'ledger_record'->>'record_id') || '|' || min(payload->'ledger_record'->>'record_hash')
                  FROM document.outbox_event
                 WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = @a
                   AND payload->>'category' = 'data_edit' AND (payload->>'is_sensitive')::boolean
                   AND payload->'ledger_record'->>'record_type' = 'retention_legal_hold'
                   AND payload->>'actor_role_code' IS NOT NULL
                """, ("a", action));
            var parts = record!.Split('|');
            Assert.Equal("1", parts[0]);
            Assert.True(Guid.TryParse(parts[1], out _), parts[1]);
            Assert.NotEqual(holdId.ToString("D"), parts[1]);
            Assert.Matches("^[0-9a-f]{64}$", parts[2]);
            decisionIds.Add(parts[1]);
            decisionHashes.Add(parts[2]);
        }
        Assert.Equal(2, decisionIds.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(2, decisionHashes.Distinct(StringComparer.Ordinal).Count());

        OutboundEventProbe? published = null;
        for (var i = 0; i < 50 && published is null; i++)
        {
            published = app.Events.Published
                .Select(e => new OutboundEventProbe(e.Value, Encoding.UTF8.GetString(e.Value.Span)))
                .FirstOrDefault(p => p.Text.Contains("retention.legal_hold.set", StringComparison.Ordinal) && p.Text.Contains(holdId.ToString("D"), StringComparison.Ordinal));
            await Task.Delay(200, Ct);
        }

        Assert.NotNull(published);
        EventSchemas.AssertValid("schemas/audit.entry_recorded.v1.schema.json", published.Value);
    }

    [Fact]
    public async Task Destroyed_document_keeps_row_returns_410_and_exposes_destroyed_at_over_grpc()
    {
        await EnsureHoldPolicyAsync();
        var citizen = Guid.CreateVersion7();
        var caseId = app.Cases.Create(citizen, CaseType.Mortgage);
        var (_, documentId) = await UploadAsync(citizen, caseId);
        app.Cases.SetState(caseId, CaseState.Completed);
        await Worker.RunOnceAsync(Ct);
        var itemId = await ItemOfAsync(documentId);

        using var confirm = await SendAsync(HttpMethod.Post, $"/admin/retention-due-items/{itemId:D}/confirm-destruction", TestData.Leader,
            new JsonObject { ["reason"] = "Hết hạn (giả lập)", ["decision_document_no"] = "QĐ-GIA-LAP-410" }.ToJsonString(), Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        Assert.Equal(itemId, await Db.ScalarAsync<Guid>(app,
            "SELECT destroyed_by_due_item_id FROM document.case_document WHERE id = @id AND destroyed_at IS NOT NULL", ("id", documentId)));

        var grpc = new DocumentService.DocumentServiceClient(app.Channel);
        var listed = await grpc.ListCaseDocumentsAsync(new ListCaseDocumentsRequest { CaseId = caseId.ToString("D") }, cancellationToken: Ct);
        Assert.NotNull(Assert.Single(listed.Documents, d => d.Id == documentId.ToString("D")).DestroyedAt);

        // Thao tác trên tệp đã tiêu huỷ: 410 DOCUMENT_DESTROYED (QT-RT11), kể cả khi hồ sơ quay lại trạng thái cho rút.
        app.Cases.SetState(caseId, CaseState.Draft);
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/cases/{caseId:D}/documents/{documentId:D}");
        request.Headers.Authorization = app.Citizen(citizen);
        using var delete = await app.Client.SendAsync(request, Ct);
        var deleteBody = await delete.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.Gone, delete.StatusCode);
        OpenApiContract.AssertResponse("/cases/{id}/documents/{doc_id}", "delete", 410, deleteBody);
        Assert.Equal("DOCUMENT_DESTROYED", JsonNode.Parse(deleteBody)!["error"]!["code"]!.GetValue<string>());
    }

    private sealed record OutboundEventProbe(ReadOnlyMemory<byte> Value, string Text);
}
