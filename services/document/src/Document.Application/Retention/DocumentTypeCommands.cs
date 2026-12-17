using System.Text.Json.Nodes;
using Gddd.Document.Application.Retention;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Outbox;

namespace Gddd.Document.Application.Retention;

/// <summary>
/// Gắn hoặc gỡ dòng danh mục thời hạn lưu trữ cho một loại giấy tờ (docs/04 mục 3.22 QT-RT6b, task T4.39 theo
/// hợp đồng T4.C6). Quyền <c>retention.policy.update</c> kiểm trong service; <c>If-Match</c> là version của
/// <c>document_type</c>; ghi nhật ký kiểm toán <c>config_change</c> nhạy cảm với giá trị trước/sau trong cùng
/// giao dịch. Gắn, đổi hay gỡ không đổi hạn của mục đã lập (QT-RT5).
/// </summary>
public sealed class DocumentTypeCommands(IDocumentStore store, ActorContext actor, TimeProvider time)
{
    /// <summary>Mã hành động ghi nhật ký kiểm toán (QT-RT6b).</summary>
    public const string RetentionPolicyAction = "document_type.retention_policy";

    /// <summary>
    /// Gắn (<paramref name="retentionPolicyCode"/> khác null) hoặc gỡ (null) ánh xạ
    /// <c>document_type.retention_policy_code</c>. Mã loại giấy tờ không có: NOT_FOUND. Lệch version: 409
    /// CONFLICT_STALE_VERSION. Mã danh mục không có: 400 VALIDATION_FAILED với
    /// <c>details[0] = {field: retention_policy_code, issue: unknown_policy}</c>.
    /// </summary>
    public async Task<DocumentType> AssignRetentionPolicyAsync(
        string documentTypeCode, string? retentionPolicyCode, int expectedVersion, CancellationToken cancellationToken)
    {
        RetentionCommands.RequireOfficerPermission(actor, RetentionPermissions.PolicyUpdate);
        var officerId = actor.RequireOfficerId();
        var type = await store.FindDocumentTypeForUpdateAsync(documentTypeCode, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        if (type.Version != expectedVersion)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion);
        }

        if (retentionPolicyCode is not null
            && !await store.RetentionPolicyExistsAsync(retentionPolicyCode, cancellationToken).ConfigureAwait(false))
        {
            throw new GdddException(ErrorCodes.ValidationFailed,
                details: [new ErrorDetail("retention_policy_code", "unknown_policy")]);
        }

        var before = type.RetentionPolicyCode;
        type.SetRetentionPolicy(retentionPolicyCode, expectedVersion);
        var now = time.GetUtcNow();
        store.RecordAudit(new AuditEntry
        {
            Category = AuditCategory.ConfigChange,
            ActionCode = RetentionPolicyAction,
            ActionLabel = "Gắn hoặc gỡ dòng danh mục thời hạn lưu trữ cho loại giấy tờ",
            ActorRoleCode = actor.PrimaryRole,
            TargetType = "document_type",
            TargetLabel = type.Code,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = AuditSource.ServiceName,
            IsSensitive = true,
            Details = new JsonObject
            {
                ["code"] = type.Code,
                ["before"] = new JsonObject { ["retention_policy_code"] = before },
                ["after"] = new JsonObject { ["retention_policy_code"] = type.RetentionPolicyCode },
                ["officer_id"] = officerId.ToString("D"),
            },
        }, actor.ToEventActor(), actor.RequestId, now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return type;
    }
}
