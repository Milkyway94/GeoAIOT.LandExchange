using System.Text.Json.Nodes;
using Gddd.DataScope;
using Gddd.Document.Application;
using Gddd.Document.Application.Templates;
using Gddd.Document.Domain;
using Gddd.Errors;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Gddd.Document.Integration.Tests;

/// <summary>
/// Task T4.3: biểu mẫu hành chính, soạn và phát hành tách người (QT-TP1–QT-TP6, AC-006, AC-007), chạy lệnh trên CSDL
/// thật bằng svc_document. Chưa có đường REST (CC-152), nên gọi lệnh qua phạm vi DI với người gọi giả lập.
/// </summary>
[Collection(DocumentAppGroup.Name)]
public sealed class T43TemplateTests(DocumentAppFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<T> AsOfficerAsync<T>(Guid officer, string role, string[] permissions, Func<TemplateCommands, Task<T>> action)
    {
        await using var scope = app.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<DataScopeAccessor>()
            .Set(DataScopeContext.ForOfficer(officer, [role], isCityWide: true, [], canViewCaseContent: role != "system_admin"));
        scope.ServiceProvider.GetRequiredService<ActorContext>().SetOfficer(officer, [role], permissions);
        return await action(scope.ServiceProvider.GetRequiredService<TemplateCommands>());
    }

    private static readonly string[] AdminPerms = ["template.read", "template.draft", "template.publish"];
    private static readonly string[] LeaderPerms = ["template.read", "template.publish"];

    [Fact]
    public async Task Drafter_cannot_publish_own_draft_even_with_both_permissions_and_leader_can()
    {
        var code = "bm_gia_lap_" + Guid.NewGuid().ToString("N")[..8];
        await AsOfficerAsync(TestData.ContentAdmin, "system_admin", AdminPerms, c => c.CreateTemplateAsync(code, "Biểu mẫu giả lập", null, Ct));
        var draft = await AsOfficerAsync(TestData.ContentAdmin, "system_admin", AdminPerms,
            c => c.CreateDraftAsync(code, "<p>Nội dung <strong>giả lập</strong></p>", new JsonObject(), "Bản đầu", Ct));
        Assert.Equal(1, draft.VersionNo);

        // QT-TP6: bản nháp thứ hai khi bản đầu còn mở.
        var dup = await Assert.ThrowsAsync<GdddException>(() => AsOfficerAsync(TestData.ContentAdmin, "system_admin", AdminPerms,
            c => c.CreateDraftAsync(code, "<p>Khác</p>", null, null, Ct)));
        Assert.Equal(ErrorCodes.ConflictDuplicate, dup.Code);
        Assert.Contains(dup.Details!, d => d.Field == "draft_id" && d.Issue == draft.Id.ToString("D"));

        // QT-TP2: cùng người soạn, có cả hai quyền, vẫn bị chặn.
        var self = await Assert.ThrowsAsync<GdddException>(() => AsOfficerAsync(TestData.ContentAdmin, "system_admin", AdminPerms,
            c => c.PublishAsync(code, draft.Id, null, Ct)));
        Assert.Equal(ErrorCodes.PublishSelfApprovalForbidden, self.Code);
        Assert.Contains(self.Details!, d => d.Field == "drafted_by" && d.Issue == "same_as_drafter");

        // Người soạn không có template.publish (cán bộ thẩm định chỉ xem).
        var denied = await Assert.ThrowsAsync<GdddException>(() => AsOfficerAsync(TestData.Verifier, "verification_officer", ["template.read"],
            c => c.PublishAsync(code, draft.Id, null, Ct)));
        Assert.Equal(ErrorCodes.PermissionDenied, denied.Code);

        var published = await AsOfficerAsync(TestData.Leader, "unit_leader", LeaderPerms, c => c.PublishAsync(code, draft.Id, null, Ct));
        Assert.Equal(PublishableContentStatus.Published, published.Status);
        Assert.Equal("published", await Db.ScalarAsync<string>(app, "SELECT status::text FROM document.document_template WHERE code = @c", ("c", code)));
        Assert.Equal(1, await Db.ScalarAsync<int>(app, "SELECT published_version_no FROM document.document_template WHERE code = @c", ("c", code)));
        // QT-TP5: nhật ký phát hành ghi cả người soạn và người phát hành.
        Assert.Equal(1L, await Db.ScalarAsync<long>(app, """
            SELECT count(*) FROM document.outbox_event WHERE payload->>'action_code' = 'template.publish'
               AND payload->'details'->>'template_code' = @c AND payload->'details'->>'drafted_by' = @d AND payload->'details'->>'published_by' = @p
            """, ("c", code), ("d", TestData.ContentAdmin.ToString("D")), ("p", TestData.Leader.ToString("D"))));

        // QT-TP4: phiên bản đã phát hành không sửa trực tiếp.
        var frozen = await Assert.ThrowsAsync<GdddException>(() => AsOfficerAsync(TestData.ContentAdmin, "system_admin", AdminPerms,
            c => c.UpdateDraftAsync(code, draft.Id, "<p>Sửa</p>", null, null, published.Version, Ct)));
        Assert.Equal(ErrorCodes.CaseInvalidTransition, frozen.Code);

        // Thu hồi: bắt buộc lý do; đầu mục chuyển withdrawn khi không còn phiên bản phát hành.
        var noReason = await Assert.ThrowsAsync<GdddException>(() => AsOfficerAsync(TestData.Leader, "unit_leader", LeaderPerms,
            c => c.WithdrawAsync(code, 1, " ", Ct)));
        Assert.Equal(ErrorCodes.ValidationFailed, noReason.Code);
        await AsOfficerAsync(TestData.Leader, "unit_leader", LeaderPerms, c => c.WithdrawAsync(code, 1, "Thay mẫu mới (giả lập)", Ct));
        Assert.Equal("withdrawn", await Db.ScalarAsync<string>(app, "SELECT status::text FROM document.document_template WHERE code = @c", ("c", code)));
    }

    [Fact]
    public async Task Editor_of_draft_becomes_drafter_and_content_rules_are_enforced()
    {
        var code = "bm_gia_lap_" + Guid.NewGuid().ToString("N")[..8];
        await AsOfficerAsync(TestData.ContentAdmin, "system_admin", AdminPerms, c => c.CreateTemplateAsync(code, "Biểu mẫu giả lập", null, Ct));

        var script = await Assert.ThrowsAsync<GdddException>(() => AsOfficerAsync(TestData.ContentAdmin, "system_admin", AdminPerms,
            c => c.CreateDraftAsync(code, "<p onclick=\"x\">a</p><script>alert(1)</script>", null, null, Ct)));
        Assert.Equal(ErrorCodes.ValidationFailed, script.Code);
        var variable = await Assert.ThrowsAsync<GdddException>(() => AsOfficerAsync(TestData.ContentAdmin, "system_admin", AdminPerms,
            c => c.CreateDraftAsync(code, "<p>{{national_id}}</p>", null, null, Ct)));
        Assert.Equal(ErrorCodes.ValidationFailed, variable.Code);

        var draft = await AsOfficerAsync(TestData.ContentAdmin, "system_admin", AdminPerms, c => c.CreateDraftAsync(code, "<p>Bản đầu</p>", null, null, Ct));
        // Lãnh đạo có cả template.draft (giả lập) sửa bản nháp: thành người soạn, không tự phát hành được bản mình sửa.
        string[] leaderBoth = ["template.read", "template.draft", "template.publish"];
        var edited = await AsOfficerAsync(TestData.Leader, "unit_leader", leaderBoth, c => c.UpdateDraftAsync(code, draft.Id, "<p>Đã sửa</p>", null, null, draft.Version, Ct));
        var self = await Assert.ThrowsAsync<GdddException>(() => AsOfficerAsync(TestData.Leader, "unit_leader", leaderBoth, c => c.PublishAsync(code, draft.Id, null, Ct)));
        Assert.Equal(ErrorCodes.PublishSelfApprovalForbidden, self.Code);
        Assert.Contains(self.Details!, d => d.Field == "drafted_by" && d.Issue == "same_as_drafter");
        var stale = await Assert.ThrowsAsync<GdddException>(() => AsOfficerAsync(TestData.ContentAdmin, "system_admin", AdminPerms,
            c => c.UpdateDraftAsync(code, draft.Id, "<p>Cũ</p>", null, null, draft.Version, Ct)));
        Assert.Equal(ErrorCodes.ConflictStaleVersion, stale.Code);

        // Người sửa khác (quản trị) phát hành được bản do lãnh đạo sửa.
        var published = await AsOfficerAsync(TestData.ContentAdmin, "system_admin", AdminPerms, c => c.PublishAsync(code, draft.Id, null, Ct));
        Assert.Equal(edited.Id, published.Id);
    }

    [Fact]
    public async Task Database_rejects_self_publish_even_if_application_check_is_bypassed()
    {
        var code = "bm_gia_lap_" + Guid.NewGuid().ToString("N")[..8];
        await AsOfficerAsync(TestData.ContentAdmin, "system_admin", AdminPerms, c => c.CreateTemplateAsync(code, "Biểu mẫu giả lập", null, Ct));
        var draft = await AsOfficerAsync(TestData.ContentAdmin, "system_admin", AdminPerms, c => c.CreateDraftAsync(code, "<p>Bản đầu</p>", null, null, Ct));
        var ex = await Assert.ThrowsAsync<PostgresException>(() => Db.ScalarAsync<int?>(app, """
            UPDATE document.document_template_version SET status = 'published', published_by_officer_id = drafted_by_officer_id, published_at = now()
             WHERE id = @id
            """, ("id", draft.Id)));
        Assert.Equal("chk_dtv_no_self_publish", ex.ConstraintName);
    }
}
