using System.Text.Json.Nodes;
using Gddd.Document.Application;
using Gddd.Document.Application.Retention;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Outbox;

namespace Gddd.Document.Tests;

/// <summary>
/// Task T4.39 theo hợp đồng T4.C6: gắn/gỡ document_type.retention_policy_code (docs/04 QT-RT6b) và record_id riêng
/// cho từng quyết định đặt/gỡ cờ giữ lại (docs/09 mục 9.6). Dữ liệu giả lập.
/// </summary>
public sealed class T439UnitTests
{
    private static readonly Guid Officer = Guid.CreateVersion7();

    private static DocumentType Type(string code = "delegation_deed") =>
        new(code, "Loại giấy tờ giả lập", [], true, false, false, 10, ["application/pdf"]);

    private static ActorContext Actor(params string[] permissions)
    {
        var actor = new ActorContext();
        actor.SetOfficer(Officer, ["system_admin"], permissions);
        actor.RequestId = "req-t439";
        return actor;
    }

    private static (FakeStore Store, DocumentTypeCommands Commands, DocumentType Type) Setup(params string[] permissions)
    {
        var store = new FakeStore();
        var type = Type();
        store.Types.Add(type);
        store.RetentionPolicies.Add("p_giay_ton");
        return (store, new DocumentTypeCommands(store, Actor(permissions), TimeProvider.System), type);
    }

    [Fact]
    public void Document_type_sets_and_clears_retention_policy_bumping_version()
    {
        var type = Type();
        Assert.Equal(1, type.Version);
        Assert.Null(type.RetentionPolicyCode);

        type.SetRetentionPolicy("p_giay_ton", expectedVersion: 1);
        Assert.Equal("p_giay_ton", type.RetentionPolicyCode);
        Assert.Equal(2, type.Version);

        type.SetRetentionPolicy(null, expectedVersion: 2);
        Assert.Null(type.RetentionPolicyCode);
        Assert.Equal(3, type.Version);

        var stale = Assert.Throws<GdddException>(() => type.SetRetentionPolicy("p_giay_ton", expectedVersion: 2));
        Assert.Equal(ErrorCodes.ConflictStaleVersion, stale.Code);

        var bad = Assert.Throws<GdddException>(() => type.SetRetentionPolicy("Mã-Sai", expectedVersion: 3));
        Assert.Equal(ErrorCodes.ValidationFailed, bad.Code);
        Assert.Equal("retention_policy_code", bad.Details![0].Field);
        Assert.Equal("invalid_value", bad.Details[0].Issue);
        Assert.Equal(3, type.Version);

        var tooLong = Assert.Throws<GdddException>(() => type.SetRetentionPolicy(new string('a', 65), expectedVersion: 3));
        Assert.Equal("max_length", tooLong.Details![0].Issue);
    }

    [Fact]
    public async Task Assign_requires_permission_and_document_type_exists()
    {
        var (store, denied, type) = Setup();
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            denied.AssignRetentionPolicyAsync(type.Code, "p_giay_ton", 1, CancellationToken.None));
        Assert.Equal(ErrorCodes.PermissionDenied, ex.Code);
        Assert.Empty(store.Audits);
        Assert.Equal(0, store.Saves);

        var (store2, commands, _) = Setup("retention.policy.update");
        var missing = await Assert.ThrowsAsync<GdddException>(() =>
            commands.AssignRetentionPolicyAsync("khong_co", "p_giay_ton", 1, CancellationToken.None));
        Assert.Equal(ErrorCodes.NotFound, missing.Code);
        Assert.Empty(store2.Audits);
    }

    [Fact]
    public async Task Assign_rejects_stale_version_and_unknown_policy_without_audit_or_save()
    {
        var (store, commands, type) = Setup("retention.policy.update");
        var stale = await Assert.ThrowsAsync<GdddException>(() =>
            commands.AssignRetentionPolicyAsync(type.Code, "p_giay_ton", 7, CancellationToken.None));
        Assert.Equal(ErrorCodes.ConflictStaleVersion, stale.Code);

        var unknown = await Assert.ThrowsAsync<GdddException>(() =>
            commands.AssignRetentionPolicyAsync(type.Code, "khong_co", 1, CancellationToken.None));
        Assert.Equal(ErrorCodes.ValidationFailed, unknown.Code);
        var detail = Assert.Single(unknown.Details!);
        Assert.Equal("retention_policy_code", detail.Field);
        Assert.Equal("unknown_policy", detail.Issue);
        Assert.Null(type.RetentionPolicyCode);
        Assert.Equal(1, type.Version);
        Assert.Empty(store.Audits);
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public async Task Assign_audits_config_change_with_before_and_after_and_bumps_version()
    {
        var (store, commands, type) = Setup("retention.policy.update");
        var updated = await commands.AssignRetentionPolicyAsync(type.Code, "p_giay_ton", 1, CancellationToken.None);

        Assert.Same(type, updated);
        Assert.Equal("p_giay_ton", updated.RetentionPolicyCode);
        Assert.Equal(2, updated.Version);
        Assert.Equal(1, store.Saves);
        var audit = Assert.Single(store.Audits);
        Assert.Equal(AuditCategory.ConfigChange, audit.Category);
        Assert.Equal(DocumentTypeCommands.RetentionPolicyAction, audit.ActionCode);
        Assert.Equal("document_type.retention_policy", audit.ActionCode);
        Assert.True(audit.IsSensitive);
        Assert.Equal("document_type", audit.TargetType);
        Assert.Equal(type.Code, audit.TargetLabel);
        Assert.Equal("system_admin", audit.ActorRoleCode);
        Assert.Equal(Officer.ToString("D"), audit.Details!["officer_id"]!.GetValue<string>());
        Assert.Null(audit.Details["before"]!["retention_policy_code"]);
        Assert.Equal("p_giay_ton", audit.Details["after"]!["retention_policy_code"]!.GetValue<string>());

        var cleared = await commands.AssignRetentionPolicyAsync(type.Code, null, 2, CancellationToken.None);
        Assert.Null(cleared.RetentionPolicyCode);
        Assert.Equal(3, cleared.Version);
        Assert.Equal(2, store.Saves);
        var second = store.Audits[1];
        Assert.Equal("p_giay_ton", second.Details!["before"]!["retention_policy_code"]!.GetValue<string>());
        Assert.Null(second.Details["after"]!["retention_policy_code"]);
    }
}
