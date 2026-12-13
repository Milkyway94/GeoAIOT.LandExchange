using System.Net;
using System.Text.Json.Nodes;
using Gddd.Outbox;
using Gddd.Time;
using Identity.Domain;

namespace Identity.Application;

/// <summary>
/// Băm địa chỉ IP cho client_ip_hash của security.alert_raised v2: HMAC-SHA256 hex với muối hệ thống của
/// identity-service (QT-VC6, QT-E3). Không bao giờ trả IP dạng rõ.
/// </summary>
public interface IClientIpHasher
{
    /// <summary>HMAC-SHA256 dạng hex chữ thường; null khi không có IP.</summary>
    string? Hash(IPAddress? clientIp);
}

/// <summary>
/// Ghi hai sự kiện bảo mật vào outbox, cùng giao dịch với thay đổi nghiệp vụ (lưu ở lần
/// <see cref="IIdentityStore.SaveChangesAsync"/> kế tiếp của bên gọi):
/// <list type="bullet">
/// <item>security.session_revoked v1 cho mỗi phiên cán bộ bị thu hồi (docs/04 mục 2.3, QT-SS7, QT-SS8);</item>
/// <item>security.alert_raised v2 với client_ip_hash thay IP dạng rõ (docs/04 mục 4.2).</item>
/// </list>
/// </summary>
public sealed class SecurityEventWriter(IIdentityStore store, SessionPolicy policy, IClientIpHasher ipHasher)
{
    /// <summary>Tên sự kiện thu hồi phiên (contracts/events/catalog.yaml).</summary>
    public const string SessionRevokedEvent = "security.session_revoked";

    /// <summary>Tên sự kiện cảnh báo bảo mật (contracts/events/catalog.yaml, v2).</summary>
    public const string AlertRaisedEvent = "security.alert_raised";

    /// <summary>
    /// Một sự kiện security.session_revoked cho mỗi phiên vừa kết thúc. <paramref name="reason"/> là lý do người
    /// thu hồi ghi (null khi tự thu hồi, QT-SS3). <paramref name="revokedBy"/> là officer.id của người thu hồi; trường
    /// revoked_by của sự kiện (task T2.C3) là null khi tự thu hồi hoặc do hệ thống (<paramref name="revokedBy"/> null).
    /// </summary>
    public void SessionsRevoked(
        IEnumerable<OfficerSession> ended, bool revokedBySelf, string? reason, Guid? revokedBy, EventActor actor, string? requestId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(ended);
        ArgumentNullException.ThrowIfNull(actor);
        var why = revokedBySelf || string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        var by = revokedBySelf ? null : revokedBy?.ToString("D");
        foreach (var session in ended)
        {
            store.Enqueue(SessionRevokedEvent, session.Sid, actor, requestId, now, new JsonObject
            {
                ["sid"] = session.Sid,
                ["officer_id"] = session.OfficerId.ToString("D"),
                ["revoked_until"] = VietnamTime.ToUtcRfc3339(policy.RevokedUntil(session.ExpiresAt, now)),
                ["revoked_by_self"] = revokedBySelf,
                ["reason"] = why,
                ["revoked_by"] = by,
            });
        }
    }

    /// <summary>
    /// security.alert_raised v2. <paramref name="auditId"/> là bản ghi kiểm toán đi kèm (aggregate_type audit_log);
    /// IP chỉ đi dưới dạng băm HMAC. <paramref name="adminUnitCode"/>: mã phường, xã khi cảnh báo gắn với đúng một
    /// phường, xã (trường tuỳ chọn thêm ở task T2.C5, tương thích ngược trong v2); null khi không biết.
    /// </summary>
    public void AlertRaised(
        Guid auditId, string alertCode, string actorLabel, IPAddress? clientIp, JsonObject details, string? adminUnitCode,
        EventActor actor, string? requestId, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alertCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorLabel);
        ArgumentNullException.ThrowIfNull(details);
        store.Enqueue(AlertRaisedEvent, OutboxWriter.FormatAggregateId(auditId), actor, requestId, now, new JsonObject
        {
            ["alert_code"] = alertCode,
            ["actor_label"] = actorLabel,
            ["client_ip_hash"] = ipHasher.Hash(clientIp),
            ["details"] = details,
            ["admin_unit_code"] = string.IsNullOrWhiteSpace(adminUnitCode) ? null : adminUnitCode,
        });
    }
}
