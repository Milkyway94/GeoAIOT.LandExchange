using System.Net;
using System.Text.Json.Nodes;
using Gddd.Identity.V1;

namespace Identity.Integration.Tests;

/// <summary>
/// Task T2.5f theo hợp đồng T2.C10: OfficerRole.permission_codes (proto identity trường 6) lấy từ role_permission;
/// POST /admin/users/{id}/access-review gọi lại trong cùng đợt cho tài khoản đã rà soát (docs/04). Dữ liệu giả lập.
/// </summary>
[Collection(IdentityAppGroup.Name)]
public sealed class RolePermissionAndReMarkTests(IdentityAppFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string AdminToken => IdentityAppFixture.OfficerToken(TestData.Admin.ExternalId);

    private AccessService.AccessServiceClient Client => new(app.Channel);

    private async Task<string[]> RolePermissionsAsync(string roleCode) =>
        ((string?)await app.ScalarAsync(
            "SELECT string_agg(permission_code, ',' ORDER BY permission_code COLLATE \"C\") FROM identity.role_permission WHERE role_code = @r",
            ("r", roleCode)) ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public async Task OfficerRole_CarriesPermissionCodesOfThatRole_InBothAccessContextRpcs()
    {
        foreach (var officer in new[] { TestData.VerifierA, TestData.LeaderA, TestData.Admin })
        {
            var byId = await Client.GetOfficerAccessContextAsync(
                new GetOfficerAccessContextRequest { OfficerId = officer.Id.ToString("D") }, cancellationToken: Ct);
            var byExternal = (await Client.GetOfficerAccessContextByExternalIdAsync(
                new GetOfficerAccessContextByExternalIdRequest { ExternalId = officer.ExternalId }, cancellationToken: Ct)).AccessContext;

            foreach (var context in new[] { byId, byExternal })
            {
                Assert.NotEmpty(context.Roles);
                foreach (var role in context.Roles)
                {
                    var expected = await RolePermissionsAsync(role.RoleCode);
                    Assert.NotEmpty(expected);
                    Assert.Equal(expected, role.PermissionCodes);
                }

                Assert.Equal(
                    context.Roles.SelectMany(r => r.PermissionCodes).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
                    context.PermissionCodes.Order(StringComparer.Ordinal));
            }
        }
    }

    [Fact]
    public async Task ReMark_SameReview_Returns200_RecordsNewAudit_AndDoesNotRaiseReviewedCount()
    {
        // Mỗi phạm vi chỉ một đợt mở (uq_access_review_open): lớp khác có thể đã mở đợt của chi nhánh A thì dùng lại.
        var (reviewId, openedHere) = await OpenBranchAReviewAsync();
        try
        {
            await app.ScalarAsync("UPDATE identity.officer SET last_access_review_at = NULL WHERE id = @id", ("id", TestData.VerifierA.Id));
            var before = await ReviewedCountAsync(reviewId);
            var markPath = $"/api/v1/admin/users/{TestData.VerifierA.Id}/access-review";

            using (var first = await app.SendAsync(HttpMethod.Post, markPath, AdminToken,
                new JsonObject { ["access_review_id"] = reviewId, ["outcome"] = "confirmed" }))
            {
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            }

            Assert.Equal(before + 1, await ReviewedCountAsync(reviewId));

            using var second = await app.SendAsync(HttpMethod.Post, markPath, AdminToken,
                new JsonObject { ["access_review_id"] = reviewId, ["outcome"] = "adjusted", ["note"] = "Phát hiện vai trò thừa sau khi đã xác nhận (giả lập)" });
            var secondText = await second.Content.ReadAsStringAsync(Ct);
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            OpenApiContract.AssertResponse("/admin/users/{id}/access-review", "post", 200, secondText);
            var today = (string)(await app.ScalarAsync("SELECT to_char((now() AT TIME ZONE 'Asia/Ho_Chi_Minh')::date, 'YYYY-MM-DD')"))!;
            Assert.Equal(today, JsonNode.Parse(secondText)!["data"]!["last_access_review_at"]!.GetValue<string>());

            // Số tài khoản đã rà soát không tăng; mỗi lần đánh dấu một dòng audit, dòng mới nhất mang outcome hiệu lực.
            Assert.Equal(before + 1, await ReviewedCountAsync(reviewId));
            Assert.Equal(2L, await app.ScalarAsync(
                "SELECT count(*) FROM identity.outbox_event WHERE payload->>'action_code' = 'user.review.mark' AND payload->'details'->>'access_review_id' = @r",
                ("r", reviewId)));
            Assert.Equal("adjusted", await app.ScalarAsync(
                """
                SELECT payload->'details'->>'outcome' FROM identity.outbox_event
                 WHERE payload->>'action_code' = 'user.review.mark' AND payload->'details'->>'access_review_id' = @r
                 ORDER BY occurred_at DESC, id DESC LIMIT 1
                """,
                ("r", reviewId)));
        }
        finally
        {
            if (openedHere)
            {
                using var closed = await app.SendAsync(HttpMethod.Post, $"/api/v1/admin/access-reviews/{reviewId}/close", AdminToken,
                    new JsonObject { ["note"] = "Đóng sau kiểm thử (giả lập)" }, r => r.Headers.TryAddWithoutValidation("If-Match", "\"1\""));
                Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
            }
        }
    }

    private async Task<(string Id, bool OpenedHere)> OpenBranchAReviewAsync()
    {
        using var opened = await app.SendAsync(HttpMethod.Post, "/api/v1/admin/access-reviews", AdminToken,
            new JsonObject
            {
                ["scope_kind"] = "branch",
                ["registry_branch_id"] = TestData.BranchA.ToString("D"),
                ["due_date"] = DateTime.UtcNow.AddDays(30).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            });
        if (opened.StatusCode == HttpStatusCode.Created)
        {
            return (JsonNode.Parse(await opened.Content.ReadAsStringAsync(Ct))!["data"]!["id"]!.GetValue<string>(), true);
        }

        Assert.Equal(HttpStatusCode.Conflict, opened.StatusCode);
        var existing = (string?)await app.ScalarAsync(
            "SELECT id::text FROM identity.access_review WHERE status = 'open' AND scope_kind = 'branch' AND registry_branch_id = @b",
            ("b", TestData.BranchA));
        Assert.NotNull(existing);
        return (existing, false);
    }

    private async Task<int> ReviewedCountAsync(string reviewId)
    {
        using var listed = await app.SendAsync(HttpMethod.Get, "/api/v1/admin/access-reviews?status=open", AdminToken);
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        var items = JsonNode.Parse(await listed.Content.ReadAsStringAsync(Ct))!["data"]!.AsArray();
        return items.Single(i => i!["id"]!.GetValue<string>() == reviewId)!["reviewed_count"]!.GetValue<int>();
    }
}
