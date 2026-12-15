using Gddd.Document.Application;
using Gddd.Document.Application.Retention;
using Gddd.Document.Domain;
using Gddd.Errors;

namespace Gddd.Document.Unit.Tests;

/// <summary>Task T4.3: quy tắc miền của thời hạn lưu trữ và biểu mẫu. Số tháng là dữ liệu giả lập.</summary>
public sealed class T43RetentionDomainTests
{
    private static readonly DateOnly Today = new(2026, 12, 14);
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 3, 0, 0, TimeSpan.Zero);
    private static readonly Guid Leader = Guid.CreateVersion7();

    private static RetentionPolicy Policy(int? months = 12, bool permanent = false, RetentionExpiryAction action = RetentionExpiryAction.Destroy) =>
        RetentionPolicy.Create("p_gia_lap", "Giả lập", "nhom_gia_lap", months, permanent, RetentionStartEvent.RecordCreated, action, "Căn cứ giả lập", new DateOnly(2020, 1, 1));

    private static RetentionDueItem Item(RetentionPolicy policy, DateOnly start) =>
        RetentionDueItem.Propose(policy, RetentionDueItem.CaseDocumentTarget, Guid.CreateVersion7(), "HS-GIA-LAP / x v1", "99001", start);

    [Fact]
    public void Expiry_is_computed_once_from_start_date()
    {
        var item = Item(Policy(months: 12), new DateOnly(2024, 2, 29));
        Assert.Equal(new DateOnly(2025, 2, 28), item.RetentionExpiredAt);
        Assert.Equal(RetentionDueStatus.Due, item.Status);
    }

    [Fact]
    public void Permanent_policy_never_allows_destruction_and_requires_archive()
    {
        Assert.Equal("action_on_expiry", Assert.Throws<GdddException>(() =>
            Policy(months: null, permanent: true, action: RetentionExpiryAction.Review)).Details![0].Field);
        var policy = Policy(months: null, permanent: true, action: RetentionExpiryAction.Archive);
        Assert.Equal(RetentionExpiryAction.Archive, policy.ActionOnExpiry);
        Assert.False(policy.AllowsDestruction);
        Assert.Null(policy.ExpiryFor(Today));
        Assert.Throws<InvalidOperationException>(() => Item(policy, Today));
    }

    [Fact]
    public void Archive_policy_refuses_confirmation()
    {
        var policy = Policy(action: RetentionExpiryAction.Archive);
        var item = Item(policy, new DateOnly(2020, 1, 1));
        var ex = Assert.Throws<GdddException>(() => item.ConfirmDestruction(policy, Leader, "QĐ-01", "Lý do", Today, Now));
        Assert.Equal(ErrorCodes.CaseInvalidTransition, ex.Code);
        Assert.Equal(RetentionDueStatus.Due, item.Status);
    }

    [Theory]
    [InlineData(null, "Lý do", "decision_document_no")]
    [InlineData("QĐ-01", "  ", "reason")]
    public void Confirmation_requires_decision_number_and_reason(string? decision, string reason, string field)
    {
        var policy = Policy();
        var item = Item(policy, new DateOnly(2020, 1, 1));
        var ex = Assert.Throws<GdddException>(() => item.ConfirmDestruction(policy, Leader, decision, reason, Today, Now));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        Assert.Equal(field, ex.Details![0].Field);
    }

    [Fact]
    public void Not_yet_due_is_refused_and_confirmed_item_cannot_be_confirmed_again()
    {
        var policy = Policy(months: 12);
        var early = Item(policy, Today.AddMonths(-6));
        Assert.Equal("not_due", Assert.Throws<GdddException>(() => early.ConfirmDestruction(policy, Leader, "QĐ", "Lý do", Today, Now)).Details![0].Issue);

        var due = Item(policy, Today.AddMonths(-13));
        due.ConfirmDestruction(policy, Leader, " QĐ-02 ", "Lý do", Today, Now);
        Assert.Equal(RetentionDueStatus.Confirmed, due.Status);
        Assert.Equal("QĐ-02", due.DecisionDocumentNo);
        Assert.Equal("already_decided", Assert.Throws<GdddException>(() => due.ConfirmDestruction(policy, Leader, "QĐ", "Lý do", Today, Now)).Details![0].Issue);
        due.MarkDestroyed(Now);
        Assert.Equal(RetentionDueStatus.Destroyed, due.Status);
        Assert.Throws<InvalidOperationException>(() => due.MarkDestroyed(Now));
    }

    private static RetentionPolicyWrite Write(string basis, DateOnly from, bool permanent = false, int? months = 6, DateOnly? to = null) =>
        new("Nhóm giả lập", "nhom", months, permanent, RetentionStartEvent.RecordCreated,
            permanent ? RetentionExpiryAction.Archive : RetentionExpiryAction.Destroy, basis, from, to);

    [Fact]
    public void Revision_requires_legal_basis_is_not_retroactive_and_replaces_whole_row()
    {
        var policy = Policy();
        var officer = Guid.CreateVersion7();
        Assert.Equal("legal_basis", Assert.Throws<GdddException>(() =>
            policy.Revise(Write(" ", Today), officer, Today, policy.Version)).Details![0].Field);
        Assert.Equal("retroactive", Assert.Throws<GdddException>(() =>
            policy.Revise(Write("Căn cứ", Today.AddDays(-1)), officer, Today, policy.Version)).Details![0].Issue);
        Assert.Equal(ErrorCodes.ConflictStaleVersion, Assert.Throws<GdddException>(() =>
            policy.Revise(Write("Căn cứ", Today), officer, Today, policy.Version + 1)).Code);
        Assert.Equal("retention_months", Assert.Throws<GdddException>(() =>
            policy.Revise(Write("Căn cứ", Today, permanent: true), officer, Today, policy.Version)).Details![0].Field);
        Assert.Equal("effective_to", Assert.Throws<GdddException>(() =>
            policy.Revise(Write("Căn cứ", Today, to: Today), officer, Today, policy.Version)).Details![0].Field);

        policy.Revise(Write("Căn cứ mới", Today, to: Today.AddYears(1)), officer, Today, policy.Version);
        Assert.Equal(2, policy.Version);
        Assert.Equal("Nhóm giả lập", policy.Name);
        Assert.Equal(Today.AddYears(1), policy.EffectiveTo);
        Assert.Equal(officer, policy.UpdatedBy);
        Assert.False(policy.AppliesTo(Today.AddDays(-1)));
        Assert.True(policy.AppliesTo(Today));
        Assert.False(policy.AppliesTo(Today.AddYears(1)));
    }

    [Theory]
    [InlineData(null, "required")]
    [InlineData("Ma_Hoa", "invalid_value")]
    [InlineData("1abc", "invalid_value")]
    public void Created_policy_code_must_be_snake_case(string? code, string issue)
    {
        var ex = Assert.Throws<GdddException>(() => RetentionPolicy.Create(code, Write("Căn cứ", Today), Leader));
        Assert.Equal("code", ex.Details![0].Field);
        Assert.Equal(issue, ex.Details![0].Issue);
    }

    [Fact]
    public void Start_date_comes_from_case_facts_in_vietnam_time()
    {
        var doc = new RetentionCandidate(Guid.CreateVersion7(), Guid.CreateVersion7(), "x", 1, new DateTimeOffset(2025, 12, 31, 18, 0, 0, TimeSpan.Zero), "a");
        CaseAccess Access(DateTimeOffset? completedAt = null, DateTimeOffset? decidedAt = null) =>
            new(doc.CaseId, "HS-GIA-LAP", CaseType.Transfer, CaseState.Completed, "99001", null, [], completedAt, decidedAt);
        RetentionPolicy P(RetentionStartEvent start) =>
            RetentionPolicy.Create("a", "a", "g", 12, false, start, RetentionExpiryAction.Destroy, "c", new DateOnly(2000, 1, 1));

        // 18 giờ UTC ngày 31/12 là 01 giờ ngày 01/01 giờ Việt Nam.
        Assert.Equal(new DateOnly(2026, 1, 1), RetentionCommands.StartDate(P(RetentionStartEvent.RecordCreated), doc, Access()));
        Assert.Equal(new DateOnly(2026, 12, 31), RetentionCommands.StartDate(P(RetentionStartEvent.FiscalYearEnd), doc, Access()));
        // Mốc hồ sơ vắng (chưa hoàn tất, chưa có quyết định): chưa lập mục (QT-RT8), kể cả khi trạng thái đã completed.
        Assert.Null(RetentionCommands.StartDate(P(RetentionStartEvent.CaseCompleted), doc, Access()));
        Assert.Null(RetentionCommands.StartDate(P(RetentionStartEvent.DecisionIssued), doc, Access()));
        var completed = new DateTimeOffset(2026, 3, 1, 20, 0, 0, TimeSpan.Zero);
        var decided = new DateTimeOffset(2026, 2, 10, 2, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateOnly(2026, 3, 2), RetentionCommands.StartDate(P(RetentionStartEvent.CaseCompleted), doc, Access(completed, decided)));
        Assert.Equal(new DateOnly(2026, 2, 10), RetentionCommands.StartDate(P(RetentionStartEvent.DecisionIssued), doc, Access(completed, decided)));
    }

    [Fact]
    public void Decision_hash_is_stable_lowercase_sha256_and_changes_with_decision()
    {
        var policy = Policy();
        var item = Item(policy, new DateOnly(2020, 1, 1));
        item.ConfirmDestruction(policy, Leader, "QĐ-01", "Lý do", Today, Now);
        var hash = RetentionCommands.DecisionHash(item);
        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.Equal(hash, RetentionCommands.DecisionHash(item));
        var other = Item(policy, new DateOnly(2020, 1, 1));
        other.ConfirmDestruction(policy, Leader, "QĐ-02", "Lý do", Today, Now);
        Assert.NotEqual(hash, RetentionCommands.DecisionHash(other));
    }
}

/// <summary>Task T4.3: biểu mẫu, soạn và phát hành tách người.</summary>
public sealed class T43TemplateDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 3, 0, 0, TimeSpan.Zero);

    private static DocumentTemplateVersion Draft(Guid drafter, string body = "<p>Nội dung</p>") =>
        DocumentTemplateVersion.Draft("bm", 1, new TemplateDraftContent(body, "{}", null), drafter, Now);

    [Fact]
    public void Drafter_cannot_publish_own_draft()
    {
        var drafter = Guid.CreateVersion7();
        var draft = Draft(drafter);
        var self = Assert.Throws<GdddException>(() => draft.Publish(drafter, Now, null));
        Assert.Equal(ErrorCodes.PublishSelfApprovalForbidden, self.Code);
        // docs/04 mục 1.5, QT-TP2 (T4.C3): details trỏ drafted_by, same_as_drafter.
        var detail = Assert.Single(self.Details!);
        Assert.Equal(("drafted_by", "same_as_drafter"), (detail.Field, detail.Issue));
        draft.Publish(Guid.CreateVersion7(), Now, null);
        Assert.Equal(PublishableContentStatus.Published, draft.Status);
        Assert.Equal(ErrorCodes.CaseInvalidTransition, Assert.Throws<GdddException>(() => draft.Publish(Guid.CreateVersion7(), Now, null)).Code);
    }

    [Fact]
    public void Database_layer_self_publish_error_has_same_details()
    {
        // Lớp 2 (chk_dtv_no_self_publish) dùng cùng dạng lỗi với lớp miền.
        var inner = new InvalidOperationException("giả lập lỗi CSDL");
        var ex = DocumentTemplateVersion.SelfPublishForbidden(inner);
        Assert.Equal(ErrorCodes.PublishSelfApprovalForbidden, ex.Code);
        Assert.Equal(403, ex.Definition.HttpStatus);
        Assert.Same(inner, ex.InnerException);
        var detail = Assert.Single(ex.Details!);
        Assert.Equal(("drafted_by", "same_as_drafter"), (detail.Field, detail.Issue));
    }

    [Fact]
    public void Published_version_is_frozen_and_withdraw_needs_reason()
    {
        var draft = Draft(Guid.CreateVersion7());
        draft.Publish(Guid.CreateVersion7(), Now, null);
        Assert.Equal(ErrorCodes.CaseInvalidTransition, Assert.Throws<GdddException>(() =>
            draft.Revise(new TemplateDraftContent("<p>Sửa</p>", "{}", null), Guid.CreateVersion7(), draft.Version, Now)).Code);
        Assert.Equal(ErrorCodes.ValidationFailed, Assert.Throws<GdddException>(() => draft.Withdraw(Guid.CreateVersion7(), "", Now)).Code);
        draft.Withdraw(Guid.CreateVersion7(), "Thay mẫu", Now);
        Assert.Equal(PublishableContentStatus.Withdrawn, draft.Status);
    }

    [Fact]
    public void Editing_a_draft_makes_the_editor_the_drafter()
    {
        var first = Guid.CreateVersion7();
        var editor = Guid.CreateVersion7();
        var draft = Draft(first);
        draft.Revise(new TemplateDraftContent("<p>Sửa</p>", "{}", null), editor, draft.Version, Now);
        var self = Assert.Throws<GdddException>(() => draft.Publish(editor, Now, null));
        Assert.Equal(ErrorCodes.PublishSelfApprovalForbidden, self.Code);
        Assert.Contains(self.Details!, d => d.Field == "drafted_by" && d.Issue == "same_as_drafter");
        draft.Publish(first, Now, null);
    }

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<p onclick=\"x\">a</p>")]
    [InlineData("<a href=\"https://vi-du.invalid\">a</a>")]
    [InlineData("<p>a <script</p>")]
    [InlineData("<p>{{national_id}}</p>")]
    [InlineData("{{ case.owner.full_name }}")]
    [InlineData("   ")]
    public void Unsafe_markup_and_unlisted_placeholders_are_rejected(string body) =>
        Assert.Equal(ErrorCodes.ValidationFailed, Assert.Throws<GdddException>(() => FormTemplateRules.Validate(body)).Code);

    [Fact]
    public void Allowed_markup_passes()
    {
        Assert.Empty(FormTemplateRules.Validate("<h2>Tiêu đề</h2><p>Đoạn <strong>đậm</strong><br/></p><table><tr><td>1</td></tr></table>"));
    }

    [Fact]
    public void Notification_templates_are_not_served_by_document_service()
    {
        var form = DocumentTemplate.CreateForm("bm_hop_le", "Tên", null);
        form.EnsureAdministrativeForm();
        Assert.Equal(ErrorCodes.ValidationFailed, Assert.Throws<GdddException>(() => DocumentTemplate.CreateForm("Sai Ma", "Tên", null)).Code);
    }
}
