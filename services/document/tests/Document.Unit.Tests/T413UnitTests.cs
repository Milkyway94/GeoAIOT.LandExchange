using System.Text.Json.Nodes;
using Gddd.Document.Application.Retention;
using Gddd.Document.Application.Templates;
using Gddd.Document.Domain;
using Gddd.Errors;

namespace Gddd.Document.Unit.Tests;

/// <summary>Task T4.13: cờ giữ lại mức hồ sơ, giấy tờ đã tiêu huỷ, xem trước biểu mẫu. Dữ liệu giả lập.</summary>
public sealed class T413UnitTests
{
    private static readonly DateOnly Today = new(2026, 12, 14);
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 3, 0, 0, TimeSpan.Zero);
    private static readonly Guid Leader = Guid.CreateVersion7();
    private static readonly Guid OtherLeader = Guid.CreateVersion7();

    private static RetentionPolicy Policy() =>
        RetentionPolicy.Create("p_gia_lap", "Giả lập", "nhom", 12, false, RetentionStartEvent.RecordCreated, RetentionExpiryAction.Destroy, "Căn cứ giả lập", new DateOnly(2020, 1, 1));

    private static RetentionLegalHold Hold() =>
        RetentionLegalHold.Place(Guid.CreateVersion7(), "HS-GIA-LAP-01", "99001", " Đang có khiếu nại (giả lập) ", "TB-GIA-LAP", Leader, Now);

    private static RetentionDueItem Item(RetentionLegalHold? hold = null) =>
        RetentionDueItem.Propose(Policy(), RetentionDueItem.CaseDocumentTarget, Guid.CreateVersion7(), "HS / x v1", "99001", new DateOnly(2020, 1, 1), hold);

    [Fact]
    public void Hold_requires_reason_and_releases_once_with_reason()
    {
        Assert.Equal("reason", Assert.Throws<GdddException>(() =>
            RetentionLegalHold.Place(Guid.CreateVersion7(), "HS", "99001", "  ", null, Leader, Now)).Details![0].Field);
        Assert.Equal("basis_document_no", Assert.Throws<GdddException>(() =>
            RetentionLegalHold.Place(Guid.CreateVersion7(), "HS", "99001", "Lý do", " ", Leader, Now)).Details![0].Field);

        var hold = Hold();
        Assert.Equal("Đang có khiếu nại (giả lập)", hold.Reason);
        Assert.True(hold.IsActive);
        Assert.Equal("reason", Assert.Throws<GdddException>(() => hold.Release(OtherLeader, null, Now)).Details![0].Field);
        hold.Release(OtherLeader, "Đã có quyết định giải quyết (giả lập)", Now.AddHours(1));
        Assert.False(hold.IsActive);
        Assert.Equal(2, hold.Version);
        var again = Assert.Throws<GdddException>(() => hold.Release(OtherLeader, "Lần hai", Now.AddHours(2)));
        Assert.Equal(ErrorCodes.CaseInvalidTransition, again.Code);
        Assert.Equal("already_released", again.Details![0].Issue);
    }

    [Fact]
    public void Hold_moves_due_items_on_hold_blocks_destruction_and_release_returns_them_to_due()
    {
        var hold = Hold();
        var item = Item();
        Assert.Equal(1, item.PolicyVersion);
        Assert.True(item.PlaceOnHold(hold));
        Assert.False(item.PlaceOnHold(hold));
        Assert.Equal(RetentionDueStatus.OnHold, item.Status);
        Assert.Equal(hold.Id, item.LegalHoldId);
        Assert.Equal("legal_hold", Assert.Throws<GdddException>(() =>
            item.ConfirmDestruction(Policy(), Leader, "QĐ", "Lý do", Today, Now)).Details![0].Issue);

        // Chưa gỡ cờ thì không trở lại due.
        Assert.False(item.ReleaseHold(hold));
        hold.Release(OtherLeader, "Gỡ (giả lập)", Now.AddHours(1));
        Assert.True(item.ReleaseHold(hold));
        Assert.Equal(RetentionDueStatus.Due, item.Status);
        Assert.False(item.LegalHold);
        Assert.Equal(OtherLeader, item.LegalHoldReleasedBy);
        Assert.Equal("Gỡ (giả lập)", item.LegalHoldReleaseReason);

        // Người gỡ cờ không tự xác nhận tiêu huỷ; người khác thì được.
        Assert.Equal(ErrorCodes.PermissionDenied, Assert.Throws<GdddException>(() =>
            item.ConfirmDestruction(Policy(), OtherLeader, "QĐ", "Lý do", Today, Now)).Code);
        item.ConfirmDestruction(Policy(), Leader, "QĐ", "Lý do", Today, Now);
        Assert.Equal(RetentionDueStatus.Confirmed, item.Status);
    }

    [Fact]
    public void Item_registered_while_case_is_held_starts_on_hold_and_confirmed_items_are_not_held()
    {
        var hold = Hold();
        var held = Item(hold);
        Assert.Equal(RetentionDueStatus.OnHold, held.Status);
        Assert.True(held.LegalHold);

        var confirmed = Item();
        confirmed.ConfirmDestruction(Policy(), Leader, "QĐ", "Lý do", Today, Now);
        Assert.False(confirmed.PlaceOnHold(hold));
        Assert.Equal(RetentionDueStatus.Confirmed, confirmed.Status);
    }

    [Fact]
    public void Legal_hold_hash_is_lowercase_sha256_and_changes_on_release()
    {
        var hold = Hold();
        var before = LegalHoldCommands.Hash(hold);
        Assert.Matches("^[0-9a-f]{64}$", before);
        hold.Release(OtherLeader, "Gỡ", Now.AddHours(1));
        Assert.NotEqual(before, LegalHoldCommands.Hash(hold));
    }

    [Fact]
    public void Preview_encodes_values_and_lists_every_missing_placeholder()
    {
        var rendered = TemplateRenderer.Render("<p>{{a}} - {{ b }}</p>", ["a", "b"], new JsonObject { ["a"] = "<b>x</b>", ["b"] = 3 });
        Assert.Equal("<p>&lt;b&gt;x&lt;/b&gt; - 3</p>", rendered);

        var ex = Assert.Throws<GdddException>(() => TemplateRenderer.Render("{{a}}{{b}}", ["a", "b"], new JsonObject { ["a"] = new JsonObject() }));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        Assert.Equal(["sample_data.a", "sample_data.b"], ex.Details!.Select(d => d.Field));
    }

    [Fact]
    public void Destroyed_document_cannot_be_withdrawn_and_marking_is_idempotent()
    {
        var citizen = Guid.CreateVersion7();
        var id = Guid.CreateVersion7();
        var doc = CaseDocument.UploadByCitizen(id, Guid.CreateVersion7(), Gddd.Document.Tests.DomainTests.Type("partial_area_sketch"), VersionHead.Empty,
            new StoredFile("ban-ve.pdf", "case-documents/x/" + id, "application/pdf", 100, new byte[32]), SignatureCheck.NotApplicable, null, citizen, Now);
        var due = Guid.CreateVersion7();
        doc.MarkDestroyed(due, Now);
        var version = doc.Version;
        doc.MarkDestroyed(due, Now.AddHours(1));
        Assert.Equal(version, doc.Version);
        Assert.Equal(Now, doc.DestroyedAt);
        Assert.Equal(due, doc.DestroyedByDueItemId);
        var ex = Assert.Throws<GdddException>(() => doc.Withdraw(citizen, Now.AddHours(2)));
        Assert.Equal(ErrorCodes.DocumentDestroyed, ex.Code);
        Assert.Equal(410, ex.Definition.HttpStatus);
    }
}
