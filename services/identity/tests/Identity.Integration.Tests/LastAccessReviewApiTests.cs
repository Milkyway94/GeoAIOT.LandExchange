using System.Net;
using System.Text.Json.Nodes;

namespace Identity.Integration.Tests;

/// <summary>
/// Hợp đồng task T2.C8 ở identity-service: OfficerSelf.last_access_review_at trên GET /admin/users và GET /admin/me
/// (ngày theo Asia/Ho_Chi_Minh, null khi chưa rà soát); 403 PERMISSION_DENIED khi tự đánh dấu rà soát chính mình.
/// Dữ liệu giả lập.
/// </summary>
[Collection(IdentityAppGroup.Name)]
public sealed class LastAccessReviewApiTests(IdentityAppFixture app)
{
    private static string AdminToken => IdentityAppFixture.OfficerToken(TestData.Admin.ExternalId);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Trường hồ sơ nghiệp vụ không được có trong danh sách tài khoản (ràng buộc 9).</summary>
    private static readonly string[] CaseContentFields = ["case_id", "case_code", "case_type", "applicant", "parcel", "documents"];

    [Fact]
    public async Task UsersAndMe_ReturnLastAccessReviewAt_DateOrNull()
    {
        var original = await app.ScalarAsync(
            "SELECT to_char(last_access_review_at, 'YYYY-MM-DD') FROM identity.officer WHERE id = @id", ("id", TestData.VerifierA.Id));
        try
        {
            // Đã rà soát: ngày cố định để so đúng định dạng date (không kèm giờ).
            await app.ScalarAsync(
                "UPDATE identity.officer SET last_access_review_at = DATE '2026-11-30' WHERE id = @id", ("id", TestData.VerifierA.Id));
            Assert.Equal("2026-11-30", await ListedValueAsync(TestData.VerifierA.Id));
            Assert.Equal("2026-11-30", await MeValueAsync(TestData.VerifierA.ExternalId));

            // Chưa rà soát lần nào: khoá có mặt với giá trị null, không bỏ khoá.
            await app.ScalarAsync("UPDATE identity.officer SET last_access_review_at = NULL WHERE id = @id", ("id", TestData.VerifierA.Id));
            Assert.Null(await ListedValueAsync(TestData.VerifierA.Id));
            Assert.Null(await MeValueAsync(TestData.VerifierA.ExternalId));
        }
        finally
        {
            await app.ScalarAsync(
                "UPDATE identity.officer SET last_access_review_at = CAST(@d AS date) WHERE id = @id",
                ("d", original as string ?? (object)DBNull.Value), ("id", TestData.VerifierA.Id));
        }
    }

    [Fact]
    public async Task MarkedReview_ShowsTodayInVietnam_OnUsersList()
    {
        var due = DateTime.UtcNow.AddDays(30).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var reviewId = await OpenCityReviewAsync(due);
        try
        {
            await app.ScalarAsync("UPDATE identity.officer SET last_access_review_at = NULL WHERE id = @id", ("id", TestData.LeaderA2.Id));
            using (var mark = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{TestData.LeaderA2.Id}/access-review", AdminToken,
                new JsonObject { ["access_review_id"] = reviewId, ["outcome"] = "confirmed" }))
            {
                Assert.Equal(HttpStatusCode.OK, mark.StatusCode);
            }

            var today = (string?)await app.ScalarAsync("SELECT to_char((now() AT TIME ZONE 'Asia/Ho_Chi_Minh')::date, 'YYYY-MM-DD')");
            Assert.Equal(today, await ListedValueAsync(TestData.LeaderA2.Id));

            // AC-034: không tự đánh dấu chính mình; mã lỗi đúng bảng mã lỗi (không phải FORBIDDEN).
            using var self = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{TestData.Admin.Id}/access-review", AdminToken,
                new JsonObject { ["access_review_id"] = reviewId, ["outcome"] = "confirmed" });
            Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
            var selfText = await self.Content.ReadAsStringAsync(Ct);
            OpenApiContract.AssertResponse("/admin/users/{id}/access-review", "post", 403, selfText);
            OpenApiContract.AssertError(selfText, "PERMISSION_DENIED");
        }
        finally
        {
            await CloseReviewAsync(reviewId);
        }
    }

    private async Task<string> OpenCityReviewAsync(string due)
    {
        // Mỗi phạm vi chỉ một đợt đang mở; test khác cũng mở đợt toàn thành phố nên test này đóng đợt của mình ở finally.
        using var opened = await app.SendAsync(HttpMethod.Post, "/api/v1/admin/access-reviews", AdminToken,
            new JsonObject { ["scope_kind"] = "city", ["due_date"] = due, ["note"] = "Rà soát giả lập T2.2f" });
        Assert.Equal(HttpStatusCode.Created, opened.StatusCode);
        return JsonNode.Parse(await opened.Content.ReadAsStringAsync(Ct))!["data"]!["id"]!.GetValue<string>();
    }

    private async Task CloseReviewAsync(string reviewId)
    {
        using var list = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/access-reviews?status=open&page_size=100", AdminToken);
        var version = JsonNode.Parse(await list.Content.ReadAsStringAsync(Ct))!["data"]!.AsArray()
            .Single(r => r!["id"]!.GetValue<string>() == reviewId)!["version"]!.GetValue<long>();
        using var close = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/access-reviews/{reviewId}/close", AdminToken,
            new JsonObject { ["note"] = "Đóng đợt giả lập T2.2f" },
            r => r.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\""));
        Assert.Equal(HttpStatusCode.OK, close.StatusCode);
    }

    /// <summary>GET /admin/users bởi system_admin: kiểm hợp đồng, không có trường hồ sơ, trả giá trị của tài khoản.</summary>
    private async Task<string?> ListedValueAsync(Guid officerId)
    {
        using var list = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/users?page_size=100", AdminToken);
        var text = await list.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        OpenApiContract.AssertResponse("/admin/users", "get", 200, text);
        var items = JsonNode.Parse(text)!["data"]!.AsArray();
        foreach (var item in items)
        {
            var obj = item!.AsObject();
            Assert.True(obj.ContainsKey("last_access_review_at"), "Thiếu khoá last_access_review_at: " + obj.ToJsonString());
            Assert.DoesNotContain(CaseContentFields, obj.ContainsKey);
        }

        var row = items.Single(i => i!["id"]!.GetValue<string>() == officerId.ToString("D"))!;
        return row["last_access_review_at"]?.GetValue<string>();
    }

    private async Task<string?> MeValueAsync(string externalId)
    {
        using var me = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/me", IdentityAppFixture.OfficerToken(externalId));
        var text = await me.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        OpenApiContract.AssertResponse("/admin/me", "get", 200, text);
        var data = JsonNode.Parse(text)!["data"]!.AsObject();
        Assert.True(data.ContainsKey("last_access_review_at"), "Thiếu khoá last_access_review_at: " + text);
        return data["last_access_review_at"]?.GetValue<string>();
    }
}
