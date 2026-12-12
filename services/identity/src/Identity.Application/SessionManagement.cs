using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Identity.Domain;

namespace Identity.Application;

/// <summary>Kết quả thu hồi phiên.</summary>
/// <param name="RevokedCount">Số phiên đã thu hồi.</param>
/// <param name="RevokedAt">Thời điểm thu hồi.</param>
/// <param name="OwnerNotified">
/// Đã gửi thông báo cho chủ tài khoản (QT-SS8). Luôn false ở bản này: chưa có hợp đồng sự kiện hay hàng đợi
/// thông báo cho tài khoản cán bộ (ghi ở "Cần sửa hợp đồng" của báo cáo T2.2); không báo đã gửi khi chưa gửi.
/// </param>
public sealed record RevokeResult(int RevokedCount, DateTimeOffset RevokedAt, bool OwnerNotified);

/// <summary>
/// Phiên và thiết bị cán bộ (docs/04 mục 3.20). Hai bộ quyền tách rời (QT-SS1); quyền session.*_any là quyền
/// theo phạm vi với lãnh đạo đơn vị (QT-SS5) và mỗi lần dùng ghi kiểm toán ở mức bản ghi (QT-SS4, AC-009).
/// </summary>
public sealed class SessionManagementService(IIdentityStore store, KeycloakSync keycloak, TimeProvider time)
{
    /// <summary>Phiên đang mở của chính mình.</summary>
    public Task<IReadOnlyList<OfficerSession>> ListOwnAsync(OfficerPrincipal principal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return store.OpenSessionsAsync(principal.Officer.Id, cancellationToken);
    }

    /// <summary>Thu hồi một phiên của chính mình; không bắt buộc lý do (QT-SS3).</summary>
    public async Task<DateTimeOffset> RevokeOwnAsync(OfficerPrincipal principal, string sid, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var now = time.GetUtcNow();
        var session = await store.FindSessionAsync(sid, cancellationToken).ConfigureAwait(false);
        if (session is null || session.OfficerId != principal.Officer.Id || !session.IsOpen)
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        session.End(OfficerSessionEndReason.RevokedSelf, now);
        Audit(principal, "session.revoke_own", "Cán bộ đăng xuất từ xa phiên của chính mình", AuditCategory.Auth, principal.Officer, false,
            new JsonObject { ["sid"] = sid }, now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await keycloak.RunAsync(k => k.DeleteSessionAsync(sid, cancellationToken), "delete_session").ConfigureAwait(false);
        return now;
    }

    /// <summary>Phiên của tài khoản khác; ghi kiểm toán category data_access (QT-SS4).</summary>
    public async Task<IReadOnlyList<OfficerSession>> ListAnyAsync(OfficerPrincipal principal, Guid targetId, CancellationToken cancellationToken)
    {
        var target = await LoadTargetInScopeAsync(principal, targetId, cancellationToken).ConfigureAwait(false);
        var sessions = await store.OpenSessionsAsync(target.Id, cancellationToken).ConfigureAwait(false);
        Audit(principal, "session.read_any", "Xem phiên và thiết bị của tài khoản cán bộ khác", AuditCategory.DataAccess, target, true,
            new JsonObject { ["session_count"] = sessions.Count }, time.GetUtcNow());
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return sessions;
    }

    /// <summary>Buộc đăng xuất một phiên của tài khoản khác; lý do bắt buộc (QT-SS2).</summary>
    public async Task<RevokeResult> RevokeAnyAsync(OfficerPrincipal principal, Guid targetId, string sid, string? reason, CancellationToken cancellationToken)
    {
        var why = RequireReason(reason);
        var target = await LoadTargetInScopeAsync(principal, targetId, cancellationToken).ConfigureAwait(false);
        var session = await store.FindSessionAsync(sid, cancellationToken).ConfigureAwait(false);
        if (session is null || session.OfficerId != target.Id || !session.IsOpen)
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        var now = time.GetUtcNow();
        session.End(OfficerSessionEndReason.RevokedByOther, now, principal.Officer.Id, why);
        Audit(principal, "session.revoke_any", "Buộc đăng xuất phiên của tài khoản cán bộ khác", AuditCategory.PermissionChange, target, true,
            new JsonObject { ["sid"] = sid, ["reason"] = why }, now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await keycloak.RunAsync(k => k.DeleteSessionAsync(sid, cancellationToken), "delete_session").ConfigureAwait(false);
        return new RevokeResult(1, now, false);
    }

    /// <summary>Buộc đăng xuất toàn bộ phiên của tài khoản khác; lý do bắt buộc (QT-SS2, QT-SS9).</summary>
    public async Task<RevokeResult> RevokeAllAsync(OfficerPrincipal principal, Guid targetId, string? reason, CancellationToken cancellationToken)
    {
        var why = RequireReason(reason);
        var target = await LoadTargetInScopeAsync(principal, targetId, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        var count = await EndAllAsync(store, target.Id, OfficerSessionEndReason.RevokedByOther, now, principal.Officer.Id, why, cancellationToken)
            .ConfigureAwait(false);
        Audit(principal, "session.revoke_all", "Buộc đăng xuất toàn bộ phiên của tài khoản cán bộ khác", AuditCategory.PermissionChange, target, true,
            new JsonObject { ["revoked_count"] = count, ["reason"] = why }, now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await keycloak.RunAsync(k => k.LogoutUserAsync(target.ExternalId, cancellationToken), "logout_user").ConfigureAwait(false);
        return new RevokeResult(count, now, false);
    }

    /// <summary>Kết thúc mọi phiên đang mở của một cán bộ (chưa lưu).</summary>
    internal static async Task<int> EndAllAsync(
        IIdentityStore store, Guid officerId, OfficerSessionEndReason reason, DateTimeOffset now, Guid? by, string? why, CancellationToken cancellationToken)
    {
        var sessions = await store.OpenSessionsAsync(officerId, cancellationToken).ConfigureAwait(false);
        return sessions.Count(s => s.End(reason, now, by, why));
    }

    private static string RequireReason(string? reason) =>
        string.IsNullOrWhiteSpace(reason) ? throw new GdddException(ErrorCodes.SessionRevokeReasonRequired) : reason.Trim();

    private async Task<Officer> LoadTargetInScopeAsync(OfficerPrincipal principal, Guid targetId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var target = await store.FindOfficerAsync(targetId, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        if (!await store.IsOfficerInScopeAsync(targetId, OfficerListScope.From(principal.Access), cancellationToken).ConfigureAwait(false))
        {
            // QT-SS5: ngoài phạm vi trả DATA_SCOPE_DENIED.
            throw new GdddException(ErrorCodes.DataScopeDenied);
        }

        return target;
    }

    private void Audit(OfficerPrincipal principal, string code, string label, AuditCategory category, Officer target, bool sensitive, JsonObject details, DateTimeOffset at) =>
        store.RecordAudit(AuditFactory.ForOfficerTarget(principal, code, label, category, target, sensitive, details), principal.Actor, principal.Meta.RequestId, at);
}

/// <summary>Dựng bản ghi kiểm toán có đối tượng là tài khoản cán bộ (AC-059: kèm người thực hiện và căn cứ).</summary>
internal static class AuditFactory
{
    public static AuditEntry ForOfficerTarget(
        OfficerPrincipal principal, string code, string label, AuditCategory category, Officer target, bool sensitive, JsonObject details) => new()
        {
            Category = category,
            ActionCode = code,
            ActionLabel = label,
            ActorRoleCode = principal.Access.PrimaryRole,
            TargetType = "officer",
            TargetId = target.Id,
            TargetLabel = target.Username,
            Result = AuditResult.Success,
            ClientIp = principal.Meta.ClientIp,
            UserAgent = principal.Meta.UserAgent,
            SessionId = principal.Meta.SessionId,
            Details = details,
            IsSensitive = sensitive,
        };
}
