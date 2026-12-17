using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Gddd.Document.Integration.Tests;

/// <summary>
/// Task T4.13: đường REST <c>/admin/document-templates/**</c> (docs/04 mục 3.19, QT-TP1–QT-TP9), nối TemplateCommands.
/// Biểu mẫu là dữ liệu giả lập.
/// </summary>
[Collection(DocumentAppGroup.Name)]
public sealed class T413TemplateTests(DocumentAppFixture app)
{
    private const string Base = "/admin/document-templates";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(HttpStatusCode Status, string Body)> SendAsync(HttpMethod method, string path, Guid officer, JsonObject? json = null, string? ifMatch = null)
    {
        using var request = new HttpRequestMessage(method, "/api/v1" + path);
        request.Headers.Authorization = app.Officer(officer);
        if (json is not null)
        {
            request.Content = new StringContent(json.ToJsonString(), Encoding.UTF8, "application/json");
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        using var response = await app.Client.SendAsync(request, Ct);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Drafting_and_publishing_go_through_rest_with_separate_people_and_permissions()
    {
        var code = "bm_rest_" + Guid.NewGuid().ToString("N")[..8];
        var (denied, _) = await SendAsync(HttpMethod.Post, Base, TestData.Leader, new JsonObject { ["code"] = code, ["name"] = "Biểu mẫu giả lập" });
        Assert.Equal(HttpStatusCode.Forbidden, denied);

        var (created, createdBody) = await SendAsync(HttpMethod.Post, Base, TestData.ContentAdmin, new JsonObject { ["code"] = code, ["name"] = "Biểu mẫu giả lập" });
        Assert.True(created == HttpStatusCode.Created, createdBody);
        OpenApiContract.AssertResponse(Base, "post", 201, createdBody);
        var (dup, _) = await SendAsync(HttpMethod.Post, Base, TestData.ContentAdmin, new JsonObject { ["code"] = code, ["name"] = "Trùng" });
        Assert.Equal(HttpStatusCode.Conflict, dup);

        var (drafted, draftBody) = await SendAsync(HttpMethod.Post, $"{Base}/{code}/drafts", TestData.ContentAdmin,
            new JsonObject { ["body"] = "<p>Nội dung <strong>giả lập</strong></p>", ["change_note"] = "Bản đầu" });
        Assert.True(drafted == HttpStatusCode.Created, draftBody);
        OpenApiContract.AssertResponse(Base + "/{code}/drafts", "post", 201, draftBody);
        var draft = JsonNode.Parse(draftBody)!["data"]!;
        var draftId = draft["id"]!.GetValue<string>();

        var (noIfMatch, _) = await SendAsync(HttpMethod.Patch, $"{Base}/{code}/drafts/{draftId}", TestData.ContentAdmin, new JsonObject { ["change_note"] = "Sửa" });
        Assert.Equal(HttpStatusCode.BadRequest, noIfMatch);
        var (patched, patchBody) = await SendAsync(HttpMethod.Patch, $"{Base}/{code}/drafts/{draftId}", TestData.ContentAdmin,
            new JsonObject { ["change_note"] = "Sửa ghi chú" }, "\"1\"");
        Assert.True(patched == HttpStatusCode.OK, patchBody);
        OpenApiContract.AssertResponse(Base + "/{code}/drafts/{draft_id}", "patch", 200, patchBody);
        var patchedDraft = JsonNode.Parse(patchBody)!["data"]!;
        Assert.Equal("<p>Nội dung <strong>giả lập</strong></p>", patchedDraft["body"]!.GetValue<string>());
        Assert.Equal("Sửa ghi chú", patchedDraft["change_note"]!.GetValue<string>());
        var (stale, _) = await SendAsync(HttpMethod.Patch, $"{Base}/{code}/drafts/{draftId}", TestData.ContentAdmin, new JsonObject { ["change_note"] = "x" }, "\"1\"");
        Assert.Equal(HttpStatusCode.Conflict, stale);

        var (previewed, previewBody) = await SendAsync(HttpMethod.Post, $"{Base}/{code}/drafts/{draftId}/preview", TestData.ContentAdmin, new JsonObject { ["sample_data"] = new JsonObject() });
        Assert.True(previewed == HttpStatusCode.OK, previewBody);
        OpenApiContract.AssertResponse(Base + "/{code}/drafts/{draft_id}/preview", "post", 200, previewBody);

        // QT-TP2: người soạn có cả hai quyền vẫn không tự phát hành.
        var (self, selfBody) = await SendAsync(HttpMethod.Post, $"{Base}/{code}/drafts/{draftId}/publish", TestData.ContentAdmin);
        Assert.Equal(HttpStatusCode.Forbidden, self);
        OpenApiContract.AssertError(selfBody, "PUBLISH_SELF_APPROVAL_FORBIDDEN");
        OpenApiContract.AssertResponse(Base + "/{code}/drafts/{draft_id}/publish", "post", 403, selfBody);
        // docs/04 mục 1.5, QT-TP2 (T4.C3): details [{"field": "drafted_by", "issue": "same_as_drafter"}].
        var selfDetail = Assert.Single(JsonNode.Parse(selfBody)!["error"]!["details"]!.AsArray())!;
        Assert.Equal("drafted_by", selfDetail["field"]!.GetValue<string>());
        Assert.Equal("same_as_drafter", selfDetail["issue"]!.GetValue<string>());
        var (verifierPublish, _) = await SendAsync(HttpMethod.Post, $"{Base}/{code}/drafts/{draftId}/publish", TestData.Verifier);
        Assert.Equal(HttpStatusCode.Forbidden, verifierPublish);

        var (published, publishBody) = await SendAsync(HttpMethod.Post, $"{Base}/{code}/drafts/{draftId}/publish", TestData.Leader);
        Assert.True(published == HttpStatusCode.OK, publishBody);
        OpenApiContract.AssertResponse(Base + "/{code}/drafts/{draft_id}/publish", "post", 200, publishBody);
        var version = JsonNode.Parse(publishBody)!["data"]!;
        Assert.Equal("published", version["status"]!.GetValue<string>());
        Assert.Equal(TestData.Leader.ToString("D"), version["published_by"]!["id"]!.GetValue<string>());
        Assert.Equal(TestData.ContentAdmin.ToString("D"), version["drafted_by"]!["id"]!.GetValue<string>());

        // QT-TP4: phiên bản đã phát hành không sửa trực tiếp.
        var (closed, _) = await SendAsync(HttpMethod.Patch, $"{Base}/{code}/drafts/{draftId}", TestData.ContentAdmin, new JsonObject { ["change_note"] = "x" }, "\"3\"");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, closed);

        var (detail, detailBody) = await SendAsync(HttpMethod.Get, $"{Base}/{code}", TestData.Verifier);
        Assert.Equal(HttpStatusCode.OK, detail);
        OpenApiContract.AssertResponse(Base + "/{code}", "get", 200, detailBody);
        Assert.Equal(1, JsonNode.Parse(detailBody)!["data"]!["published_version_no"]!.GetValue<int>());

        var (list, listBody) = await SendAsync(HttpMethod.Get, Base + "?page_size=100", TestData.Verifier);
        Assert.Equal(HttpStatusCode.OK, list);
        OpenApiContract.AssertResponse(Base, "get", 200, listBody);
        Assert.Contains(code, listBody, StringComparison.Ordinal);

        var (noReason, _) = await SendAsync(HttpMethod.Post, $"{Base}/{code}/versions/1/withdraw", TestData.Leader, new JsonObject { ["reason"] = " " });
        Assert.Equal(HttpStatusCode.BadRequest, noReason);
        var (withdrawn, withdrawBody) = await SendAsync(HttpMethod.Post, $"{Base}/{code}/versions/1/withdraw", TestData.Leader, new JsonObject { ["reason"] = "Thay mẫu mới (giả lập)" });
        Assert.True(withdrawn == HttpStatusCode.OK, withdrawBody);
        OpenApiContract.AssertResponse(Base + "/{code}/versions/{version_no}/withdraw", "post", 200, withdrawBody);

        Assert.Equal(1L, await Db.ScalarAsync<long>(app,
            "SELECT count(*) FROM document.outbox_event WHERE payload->>'action_code' = 'template.publish' AND payload->>'target_label' = @c AND payload->'details'->>'drafted_by' IS NOT NULL AND payload->'details'->>'published_by' IS NOT NULL",
            ("c", code)));
    }

    [Fact]
    public async Task Notification_template_rows_are_not_served_and_unknown_codes_are_404()
    {
        var code = "mtb_gia_lap_" + Guid.NewGuid().ToString("N")[..6];
        await Db.ScalarAsync<int?>(app, "INSERT INTO document.document_template (code, name, kind) VALUES (@c, 'Mẫu thông báo (giả lập)', 'notification_template')", ("c", code));
        var (get, _) = await SendAsync(HttpMethod.Get, $"{Base}/{code}", TestData.Verifier);
        Assert.Equal(HttpStatusCode.NotFound, get);
        var (draft, _) = await SendAsync(HttpMethod.Post, $"{Base}/{code}/drafts", TestData.ContentAdmin, new JsonObject { ["body"] = "<p>x</p>" });
        Assert.Equal(HttpStatusCode.NotFound, draft);
        var (list, listBody) = await SendAsync(HttpMethod.Get, Base + "?page_size=100", TestData.Verifier);
        Assert.Equal(HttpStatusCode.OK, list);
        Assert.DoesNotContain(code, listBody, StringComparison.Ordinal);
        var (receiver, _) = await SendAsync(HttpMethod.Get, Base, TestData.Receiver);
        Assert.Equal(HttpStatusCode.Forbidden, receiver);
    }
}
