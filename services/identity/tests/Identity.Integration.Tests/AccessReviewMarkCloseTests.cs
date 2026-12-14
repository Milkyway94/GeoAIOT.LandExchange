using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Identity.Application;
using Identity.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Identity.Integration.Tests;

/// <summary>
/// Hợp đồng task T2.C5 ở identity-service: đánh dấu, đóng đợt rà soát quyền; access_review_months qua SettingService
/// (bản giả) kèm setting.changed; kiểm subject_scope; device_label của phiên công dân luôn null. Dữ liệu giả lập.
/// </summary>
[Collection(IdentityAppGroup.Name)]
public sealed class AccessReviewMarkCloseTests(IdentityAppFixture app)
{
    private static string AdminToken => IdentityAppFixture.OfficerToken(TestData.Admin.ExternalId);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Due => DateTime.UtcNow.AddDays(30).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public async Task MarkAndClose_CityReview()
    {
        using var opened = await app.SendAsync(HttpMethod.Post, "/api/v1/admin/access-reviews", AdminToken,
            new JsonObject { ["scope_kind"] = "city", ["due_date"] = Due });
        Assert.Equal(HttpStatusCode.Created, opened.StatusCode);
        var review = JsonNode.Parse(await opened.Content.ReadAsStringAsync(Ct))!["data"]!;
        var reviewId = review["id"]!.GetValue<string>();
        Assert.Equal(1, review["version"]!.GetValue<int>());
        Assert.Null(review["closed_by"]);

        var markPath = $"/api/v1/admin/users/{TestData.VerifierB.Id}/access-review";

        // Không tự đánh dấu chính mình.
        using (var self = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{TestData.Admin.Id}/access-review", AdminToken,
            new JsonObject { ["access_review_id"] = reviewId, ["outcome"] = "confirmed" }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
            OpenApiContract.AssertError(await self.Content.ReadAsStringAsync(Ct), "PERMISSION_DENIED");
        }

        using (var badOutcome = await app.SendAsync(HttpMethod.Post, markPath, AdminToken,
            new JsonObject { ["access_review_id"] = reviewId, ["outcome"] = "da_ra_soat" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, badOutcome.StatusCode);
        }

        using (var unknownReview = await app.SendAsync(HttpMethod.Post, markPath, AdminToken,
            new JsonObject { ["access_review_id"] = Guid.NewGuid().ToString("D"), ["outcome"] = "confirmed" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, unknownReview.StatusCode);
            Assert.Contains("access_review_id", await unknownReview.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        // Lãnh đạo đơn vị không có user.review.open.
        using (var leader = await app.SendAsync(HttpMethod.Post, markPath, IdentityAppFixture.OfficerToken(TestData.LeaderA.ExternalId),
            new JsonObject { ["access_review_id"] = reviewId, ["outcome"] = "confirmed" }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, leader.StatusCode);
        }

        await app.ScalarAsync("UPDATE identity.officer SET last_access_review_at = NULL WHERE id = @id", ("id", TestData.VerifierB.Id));
        var versionBefore = (int)(await app.ScalarAsync("SELECT version FROM identity.officer WHERE id = @id", ("id", TestData.VerifierB.Id)))!;
        using var marked = await app.SendAsync(HttpMethod.Post, markPath, AdminToken,
            new JsonObject { ["access_review_id"] = reviewId, ["outcome"] = "adjusted", ["note"] = "Đã bỏ vai trò thừa (giả lập)" });
        var markedText = await marked.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, marked.StatusCode);
        OpenApiContract.AssertResponse("/admin/users/{id}/access-review", "post", 200, markedText);
        var today = (string)(await app.ScalarAsync("SELECT to_char((now() AT TIME ZONE 'Asia/Ho_Chi_Minh')::date, 'YYYY-MM-DD')"))!;
        Assert.Equal(today, JsonNode.Parse(markedText)!["data"]!["last_access_review_at"]!.GetValue<string>());
        Assert.Equal(today, await app.ScalarAsync(
            "SELECT to_char(last_access_review_at, 'YYYY-MM-DD') FROM identity.officer WHERE id = @id", ("id", TestData.VerifierB.Id)));
        Assert.Equal(versionBefore + 1, await app.ScalarAsync("SELECT version FROM identity.officer WHERE id = @id", ("id", TestData.VerifierB.Id)));

        // Đánh dấu lại cùng ngày không lỗi, không đổi version.
        using (var again = await app.SendAsync(HttpMethod.Post, markPath, AdminToken,
            new JsonObject { ["access_review_id"] = reviewId, ["outcome"] = "confirmed" }))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        Assert.Equal(versionBefore + 1, await app.ScalarAsync("SELECT version FROM identity.officer WHERE id = @id", ("id", TestData.VerifierB.Id)));

        var markAudit = await app.WaitForEventAsync("audit.entry_recorded", e => e["payload"]?["action_code"]?.GetValue<string>() == "user.review.mark"
            && e["payload"]?["details"]?["outcome"]?.GetValue<string>() == "adjusted"
            && e["payload"]?["details"]?["access_review_id"]?.GetValue<string>() == reviewId);
        Assert.Equal(reviewId, markAudit["payload"]!["details"]!["access_review_id"]!.GetValue<string>());
        Assert.Equal("permission_change", markAudit["payload"]!["category"]!.GetValue<string>());

        // Còn tài khoản chưa rà soát (quản trị hệ thống không tự đánh dấu được): đóng phải có ghi chú.
        await app.ScalarAsync("UPDATE identity.officer SET last_access_review_at = NULL WHERE id = @id", ("id", TestData.Admin.Id));
        var closePath = $"/api/v1/admin/access-reviews/{reviewId}/close";
        using (var stale = await app.SendAsync(HttpMethod.Post, closePath, AdminToken, new JsonObject { ["note"] = "x" }, r => r.Headers.TryAddWithoutValidation("If-Match", "\"7\"")))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            OpenApiContract.AssertError(await stale.Content.ReadAsStringAsync(Ct), "CONFLICT_STALE_VERSION");
        }

        using (var noNote = await app.SendAsync(HttpMethod.Post, closePath, AdminToken, new JsonObject { ["note"] = null }, IfMatch(1)))
        {
            Assert.Equal(HttpStatusCode.BadRequest, noNote.StatusCode);
            Assert.Contains("note", await noNote.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        using var closed = await app.SendAsync(HttpMethod.Post, closePath, AdminToken,
            new JsonObject { ["note"] = "Hai tài khoản chuyển công tác, xử lý ở đợt sau (giả lập)" }, IfMatch(1));
        var closedText = await closed.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        OpenApiContract.AssertResponse("/admin/access-reviews/{id}/close", "post", 200, closedText);
        var closedData = JsonNode.Parse(closedText)!["data"]!;
        Assert.Equal("closed", closedData["status"]!.GetValue<string>());
        Assert.Equal(TestData.Admin.Id.ToString("D"), closedData["closed_by"]!["id"]!.GetValue<string>());
        Assert.Equal(2, closedData["version"]!.GetValue<int>());
        Assert.NotNull(closedData["closed_at"]);
        Assert.Equal("\"2\"", closed.Headers.ETag?.Tag);

        var closeAudit = await app.WaitForEventAsync("audit.entry_recorded", e => e["payload"]?["action_code"]?.GetValue<string>() == "user.review.close"
            && e["payload"]?["target_id"]?.GetValue<string>() == reviewId);
        Assert.Contains("chuyển công tác", closeAudit["payload"]!["details"]!["note"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.True(closeAudit["payload"]!["details"]!["account_count"]!.GetValue<int>() > closeAudit["payload"]!["details"]!["reviewed_count"]!.GetValue<int>());

        // Gửi lại với version hiện hành: 200, không ghi lại. Version cũ: 409.
        using (var replay = await app.SendAsync(HttpMethod.Post, closePath, AdminToken, new JsonObject(), IfMatch(2)))
        {
            var replayData = JsonNode.Parse(await replay.Content.ReadAsStringAsync(Ct))!["data"]!;
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal(closedData["closed_at"]!.GetValue<string>(), replayData["closed_at"]!.GetValue<string>());
            Assert.Equal(2, replayData["version"]!.GetValue<int>());
        }

        using (var old = await app.SendAsync(HttpMethod.Post, closePath, AdminToken, new JsonObject { ["note"] = "x" }, IfMatch(1)))
        {
            Assert.Equal(HttpStatusCode.Conflict, old.StatusCode);
        }

        Assert.Equal(1L, await app.ScalarAsync(
            "SELECT count(*) FROM identity.outbox_event WHERE payload->>'action_code' = 'user.review.close' AND payload->>'target_id' = @id", ("id", reviewId)));

        // Đợt đã đóng không nhận đánh dấu.
        using (var afterClose = await app.SendAsync(HttpMethod.Post, markPath, AdminToken,
            new JsonObject { ["access_review_id"] = reviewId, ["outcome"] = "confirmed" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, afterClose.StatusCode);
            Assert.Contains("not_open", await afterClose.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        using (var missing = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/access-reviews/{Guid.NewGuid()}/close", AdminToken, new JsonObject(), IfMatch(1)))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }
    }

    [Fact]
    public async Task Mark_OfficerOutsideBranchReview_IsRejected()
    {
        using var opened = await app.SendAsync(HttpMethod.Post, "/api/v1/admin/access-reviews", AdminToken,
            new JsonObject { ["scope_kind"] = "branch", ["registry_branch_id"] = TestData.BranchB.ToString("D"), ["due_date"] = Due });
        Assert.Equal(HttpStatusCode.Created, opened.StatusCode);
        var reviewId = JsonNode.Parse(await opened.Content.ReadAsStringAsync(Ct))!["data"]!["id"]!.GetValue<string>();

        // VerifierA thuộc chi nhánh A, không thuộc đợt của chi nhánh B.
        using var outside = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{TestData.VerifierA.Id}/access-review", AdminToken,
            new JsonObject { ["access_review_id"] = reviewId, ["outcome"] = "confirmed" });
        Assert.Equal(HttpStatusCode.BadRequest, outside.StatusCode);
        Assert.Contains("officer_not_in_review", await outside.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        using var inside = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{TestData.VerifierB.Id}/access-review", AdminToken,
            new JsonObject { ["access_review_id"] = reviewId, ["outcome"] = "confirmed" });
        Assert.Equal(HttpStatusCode.OK, inside.StatusCode);

        using var extra = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{TestData.VerifierB.Id}/access-review", AdminToken,
            new JsonObject { ["access_review_id"] = reviewId, ["outcome"] = "confirmed", ["ly_do"] = "không có trong hợp đồng" });
        Assert.Equal(HttpStatusCode.BadRequest, extra.StatusCode);
    }

    [Fact]
    public async Task AccessReviewMonths_FromSettingService_WithEventRefreshAndStaleFallback()
    {
        var cache = app.Services.GetRequiredService<CachedSystemSettings>();
        try
        {
            using (var list = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/users", AdminToken))
            {
                Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            }

            // transaction-service không phản hồi: dùng giá trị mới nhất biết được (từ setting.changed), nghiệp vụ vẫn chạy.
            app.Settings.Failing = true;
            var envelope = new JsonObject
            {
                ["event_name"] = "setting.changed",
                ["event_version"] = 1,
                ["payload"] = new JsonObject
                {
                    ["setting_key"] = SettingKeys.AccessReviewMonths,
                    ["old_value"] = 6,
                    ["new_value"] = 3,
                    ["changed_by_officer_id"] = null,
                },
            };
            Assert.True(SettingChangedConsumer.Apply(cache, Encoding.UTF8.GetBytes(envelope.ToJsonString())));
            Assert.Equal(3, await cache.AccessReviewMonthsAsync(Ct));
            using (var list = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/users", AdminToken))
            {
                Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            }

            Assert.False(SettingChangedConsumer.Apply(cache, Encoding.UTF8.GetBytes("""{"event_name":"case.submitted","payload":{}}""")));
        }
        finally
        {
            app.Settings.Failing = false;
            app.Settings.Set(SettingKeys.AccessReviewMonths, "6");
            cache.OnSettingChanged(SettingKeys.AccessReviewMonths, "6");
        }

        Assert.Equal(6, await cache.AccessReviewMonthsAsync(Ct));
    }

    [Theory]
    [InlineData("all", true)]
    [InlineData("citizen_phone", true)]
    [InlineData(" citizen_email ", true)]
    [InlineData("complaint_reporter_phone", false)]
    [InlineData("notification_contact", false)]
    [InlineData("", false)]
    public async Task SubjectScope_AllOrCatalogCodeShownToSubject(string value, bool accepted)
    {
        using var scope = app.Services.CreateScope();
        var validator = scope.ServiceProvider.GetRequiredService<SubjectScopeValidator>();
        if (accepted)
        {
            Assert.Equal(value.Trim(), await validator.ValidateAsync(value, Ct));
            return;
        }

        var ex = await Assert.ThrowsAsync<GdddException>(() => validator.ValidateAsync(value, Ct));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        Assert.Equal("subject_scope", Assert.Single(ex.Details!).Field);
    }

    private static Action<HttpRequestMessage> IfMatch(int version) =>
        r => r.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
}
