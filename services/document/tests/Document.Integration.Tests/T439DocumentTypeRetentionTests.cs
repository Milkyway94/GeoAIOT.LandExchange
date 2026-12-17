using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Gddd.Common.V1;
using Gddd.Document.Infrastructure.Retention;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Gddd.Document.Integration.Tests;

/// <summary>
/// Task T4.39 theo hợp đồng T4.C6: PUT /admin/document-types/{code}/retention-policy (docs/04 QT-RT6b).
/// Dòng danh mục thời hạn và hồ sơ là dữ liệu giả lập tạo trong kiểm thử.
/// </summary>
[Collection(DocumentAppGroup.Name)]
public sealed class T439DocumentTypeRetentionTests(DocumentAppFixture app)
{
    private const string DocumentType = "delegation_deed";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private RetentionWorker Worker => app.Services.GetServices<IHostedService>().OfType<RetentionWorker>().Single();

    private static string Today => DateTime.UtcNow.AddHours(7).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, Guid officer, string? json = null, string? ifMatch = null, string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(method, "/api/v1" + path);
        request.Headers.Authorization = app.Officer(officer);
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return await app.Client.SendAsync(request, Ct);
    }

    private static JsonObject PolicyBody(string code) => new()
    {
        ["code"] = code,
        ["name"] = "Danh mục thử T4.39 (giả lập)",
        ["document_group"] = "nhom_t439_gia_lap",
        ["retention_months"] = 1,
        ["is_permanent"] = false,
        ["start_event"] = "record_created",
        ["action_on_expiry"] = "destroy",
        ["legal_basis"] = "Căn cứ giả lập cho kiểm thử T4.39",
        ["effective_from"] = "2000-01-01",
        ["effective_to"] = null,
    };

    private async Task<string> CreatePolicyAsync()
    {
        var code = "t439_" + Guid.NewGuid().ToString("N")[..10];
        using var response = await SendAsync(HttpMethod.Post, "/admin/retention-policies", TestData.ContentAdmin, PolicyBody(code).ToJsonString());
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, body);
        return code;
    }

    private Task<int> DocumentTypeVersionAsync() =>
        Db.ScalarAsync<int>(app, "SELECT version FROM document.document_type WHERE code = @c", ("c", DocumentType));

    private async Task CleanupMappingAsync() =>
        await Db.ScalarAsync<int?>(app, "UPDATE document.document_type SET retention_policy_code = NULL WHERE code = @c", ("c", DocumentType));

    [Fact]
    public async Task Put_document_type_retention_policy_validates_and_audits_with_version_and_etag()
    {
        var policy = await CreatePolicyAsync();
        var version = await DocumentTypeVersionAsync();
        var bindBody = new JsonObject { ["retention_policy_code"] = policy }.ToJsonString();
        try
        {
            // Quyền retention.policy.update trong service, không trông vào gateway.
            using var leader = await SendAsync(HttpMethod.Put, $"/admin/document-types/{DocumentType}/retention-policy", TestData.Leader, bindBody, $"\"{version}\"");
            Assert.Equal(HttpStatusCode.Forbidden, leader.StatusCode);
            using var verifier = await SendAsync(HttpMethod.Put, $"/admin/document-types/{DocumentType}/retention-policy", TestData.Verifier, bindBody, $"\"{version}\"");
            Assert.Equal(HttpStatusCode.Forbidden, verifier.StatusCode);

            using var noIfMatch = await SendAsync(HttpMethod.Put, $"/admin/document-types/{DocumentType}/retention-policy", TestData.ContentAdmin, bindBody);
            Assert.Equal(HttpStatusCode.BadRequest, noIfMatch.StatusCode);
            OpenApiContract.AssertError(await noIfMatch.Content.ReadAsStringAsync(Ct), "VALIDATION_FAILED");

            using var missingField = await SendAsync(HttpMethod.Put, $"/admin/document-types/{DocumentType}/retention-policy", TestData.ContentAdmin, "{}", $"\"{version}\"");
            Assert.Equal(HttpStatusCode.BadRequest, missingField.StatusCode);
            Assert.Contains("retention_policy_code", await missingField.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

            using var extraField = await SendAsync(HttpMethod.Put, $"/admin/document-types/{DocumentType}/retention-policy", TestData.ContentAdmin,
                new JsonObject { ["retention_policy_code"] = policy, ["khac"] = true }.ToJsonString(), $"\"{version}\"");
            Assert.Equal(HttpStatusCode.BadRequest, extraField.StatusCode);
            Assert.Contains("unknown_field", await extraField.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

            using var unknownType = await SendAsync(HttpMethod.Put, "/admin/document-types/khong_co/retention-policy", TestData.ContentAdmin, bindBody, "\"1\"");
            Assert.Equal(HttpStatusCode.NotFound, unknownType.StatusCode);

            var unknownPolicyBody = new JsonObject { ["retention_policy_code"] = "khong_co_" + Guid.NewGuid().ToString("N")[..8] }.ToJsonString();
            using var badPolicy = await SendAsync(HttpMethod.Put, $"/admin/document-types/{DocumentType}/retention-policy", TestData.ContentAdmin, unknownPolicyBody, $"\"{version}\"");
            var badPolicyBody = await badPolicy.Content.ReadAsStringAsync(Ct);
            Assert.Equal(HttpStatusCode.BadRequest, badPolicy.StatusCode);
            OpenApiContract.AssertError(badPolicyBody, "VALIDATION_FAILED");
            var detail = Assert.Single(JsonNode.Parse(badPolicyBody)!["error"]!["details"]!.AsArray())!;
            Assert.Equal("retention_policy_code", detail["field"]!.GetValue<string>());
            Assert.Equal("unknown_policy", detail["issue"]!.GetValue<string>());

            using var stale = await SendAsync(HttpMethod.Put, $"/admin/document-types/{DocumentType}/retention-policy", TestData.ContentAdmin, bindBody, $"\"{version + 5}\"");
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            OpenApiContract.AssertError(await stale.Content.ReadAsStringAsync(Ct), "CONFLICT_STALE_VERSION");

            using var bound = await SendAsync(HttpMethod.Put, $"/admin/document-types/{DocumentType}/retention-policy", TestData.ContentAdmin, bindBody, $"\"{version}\"");
            var boundBody = await bound.Content.ReadAsStringAsync(Ct);
            Assert.True(bound.StatusCode == HttpStatusCode.OK, boundBody);
            OpenApiContract.AssertResponse("/admin/document-types/{code}/retention-policy", "put", 200, boundBody);
            Assert.Equal($"\"{version + 1}\"", bound.Headers.ETag!.ToString());
            var boundData = JsonNode.Parse(boundBody)!["data"]!;
            Assert.Equal(policy, boundData["retention_policy_code"]!.GetValue<string>());
            Assert.Equal(version + 1, boundData["version"]!.GetValue<int>());

            using var list = await SendAsync(HttpMethod.Get, "/admin/document-types?page_size=100", TestData.Verifier);
            var listBody = await list.Content.ReadAsStringAsync(Ct);
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            OpenApiContract.AssertResponse("/admin/document-types", "get", 200, listBody);
            var listed = JsonNode.Parse(listBody)!["data"]!.AsArray().Single(t => t!["code"]!.GetValue<string>() == DocumentType)!;
            Assert.Equal(policy, listed["retention_policy_code"]!.GetValue<string>());
            Assert.Equal(version + 1, listed["version"]!.GetValue<int>());

            // audit_log qua outbox trong cùng giao dịch: config_change, nhạy cảm, người thực hiện, trước/sau.
            Assert.Equal(1L, await Db.ScalarAsync<long>(app, """
                SELECT count(*) FROM document.outbox_event
                 WHERE event_name = 'audit.entry_recorded'
                   AND payload->>'action_code' = 'document_type.retention_policy'
                   AND payload->>'category' = 'config_change' AND (payload->>'is_sensitive')::boolean
                   AND payload->>'target_type' = 'document_type' AND payload->>'target_label' = @c
                   AND payload->>'actor_role_code' IS NOT NULL
                   AND payload->'details'->'before'->>'retention_policy_code' IS NULL
                   AND payload->'details'->'after'->>'retention_policy_code' = @p
                   AND payload->'details'->>'officer_id' = @officer
                """, ("c", DocumentType), ("p", policy), ("officer", TestData.ContentAdmin.ToString("D"))));

            // Thao tác lặp mang ETag cũ: 409 CONFLICT_STALE_VERSION.
            using var replayStale = await SendAsync(HttpMethod.Put, $"/admin/document-types/{DocumentType}/retention-policy", TestData.ContentAdmin, bindBody, $"\"{version}\"");
            Assert.Equal(HttpStatusCode.Conflict, replayStale.StatusCode);

            using var unbound = await SendAsync(HttpMethod.Put, $"/admin/document-types/{DocumentType}/retention-policy", TestData.ContentAdmin,
                new JsonObject { ["retention_policy_code"] = null }.ToJsonString(), $"\"{version + 1}\"");
            var unboundBody = await unbound.Content.ReadAsStringAsync(Ct);
            Assert.True(unbound.StatusCode == HttpStatusCode.OK, unboundBody);
            OpenApiContract.AssertResponse("/admin/document-types/{code}/retention-policy", "put", 200, unboundBody);
            Assert.Equal($"\"{version + 2}\"", unbound.Headers.ETag!.ToString());
            var unboundData = JsonNode.Parse(unboundBody)!["data"]!.AsObject();
            Assert.True(unboundData.ContainsKey("retention_policy_code"));
            Assert.Null(unboundData["retention_policy_code"]);
            Assert.Equal(version + 2, unboundData["version"]!.GetValue<int>());

            Assert.Equal(1L, await Db.ScalarAsync<long>(app, """
                SELECT count(*) FROM document.outbox_event
                 WHERE event_name = 'audit.entry_recorded'
                   AND payload->>'action_code' = 'document_type.retention_policy'
                   AND payload->>'category' = 'config_change' AND (payload->>'is_sensitive')::boolean
                   AND payload->>'target_label' = @c
                   AND payload->'details'->'before'->>'retention_policy_code' = @p
                   AND payload->'details'->'after'->>'retention_policy_code' IS NULL
                """, ("c", DocumentType), ("p", policy)));
        }
        finally
        {
            await CleanupMappingAsync();
        }
    }

    [Fact]
    public async Task Bind_and_unbind_do_not_change_deadlines_of_registered_items()
    {
        var policy = await CreatePolicyAsync();
        var version = await DocumentTypeVersionAsync();
        try
        {
            using var bound = await SendAsync(HttpMethod.Put, $"/admin/document-types/{DocumentType}/retention-policy", TestData.ContentAdmin,
                new JsonObject { ["retention_policy_code"] = policy }.ToJsonString(), $"\"{version}\"");
            var boundBody = await bound.Content.ReadAsStringAsync(Ct);
            Assert.True(bound.StatusCode == HttpStatusCode.OK, boundBody);

            var citizen = Guid.CreateVersion7();
            var caseId = app.Cases.Create(citizen, CaseType.Mortgage);
            using var upload = await Upload.SendAsync(app, citizen, caseId, DocumentType, TestPdf.Create("van ban uy quyen t439 " + caseId.ToString("N")));
            var documentId = Guid.Parse((await Upload.CreatedAsync(upload))["id"]!.GetValue<string>());
            await Db.ScalarAsync<int?>(app, "UPDATE document.case_document SET uploaded_at = now() - interval '3 months' WHERE id = @id", ("id", documentId));
            app.Cases.SetState(caseId, CaseState.Completed);
            await Worker.RunOnceAsync(Ct);

            const string SnapshotSql = """
                SELECT retention_started_at::text || '|' || retention_expired_at::text || '|' || coalesce(policy_version::text, '')
                  FROM document.retention_due_item WHERE target_type = 'case_document' AND target_id = @id AND policy_code = @p
                """;
            var snapshot = await Db.ScalarAsync<string>(app, SnapshotSql, ("id", documentId), ("p", policy));
            Assert.False(string.IsNullOrEmpty(snapshot));
            Assert.Equal(1L, await Db.ScalarAsync<long>(app,
                "SELECT count(*) FROM document.retention_due_item WHERE target_type = 'case_document' AND target_id = @id", ("id", documentId)));

            var currentVersion = await DocumentTypeVersionAsync();
            using var unbound = await SendAsync(HttpMethod.Put, $"/admin/document-types/{DocumentType}/retention-policy", TestData.ContentAdmin,
                new JsonObject { ["retention_policy_code"] = null }.ToJsonString(), $"\"{currentVersion}\"");
            var unboundBody = await unbound.Content.ReadAsStringAsync(Ct);
            Assert.True(unbound.StatusCode == HttpStatusCode.OK, unboundBody);
            await Worker.RunOnceAsync(Ct);

            Assert.Equal(snapshot, await Db.ScalarAsync<string>(app, SnapshotSql, ("id", documentId), ("p", policy)));
            Assert.Equal(1L, await Db.ScalarAsync<long>(app,
                "SELECT count(*) FROM document.retention_due_item WHERE target_type = 'case_document' AND target_id = @id", ("id", documentId)));
        }
        finally
        {
            await CleanupMappingAsync();
        }
    }
}
