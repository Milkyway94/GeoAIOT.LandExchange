using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Time;
using Identity.Domain;

namespace Identity.Application;

/// <summary>Cán bộ đã qua chặng 1 (docs/06 mục 7.1) trong service.</summary>
public sealed record OfficerPrincipal(Officer Officer, OfficerAccess Access, OfficerSession Session, RequestMeta Meta)
{
    /// <summary>
    /// Tác nhân ghi vào outbox. Nhãn hiển thị "&lt;họ tên&gt; (&lt;tên vai trò&gt;)" theo docs/04 QT-AA1 (task T3.C1), thiếu họ tên
    /// thì tên vai trò; định danh nằm ở actor_officer_id.
    /// </summary>
    public EventActor Actor => EventActor.Officer(Officer.Id, ActorLabels.Officer(Officer.FullName, Access.PrimaryRole));
}

/// <summary>Ngữ cảnh phân quyền của cán bộ, đọc mới ở mỗi lời gọi (AC-005).</summary>
public sealed class OfficerAccessService(IIdentityStore store, TimeProvider time)
{
    /// <summary>Ngày hiện tại theo giờ Việt Nam.</summary>
    public DateOnly Today => DateOnly.FromDateTime(VietnamTime.ToDisplay(time.GetUtcNow()).DateTime);

    /// <summary>Ngữ cảnh của cán bộ; null khi không có cán bộ.</summary>
    public async Task<OfficerAccess?> GetAsync(Guid officerId, CancellationToken cancellationToken)
    {
        var officer = await store.FindOfficerAsync(officerId, cancellationToken).ConfigureAwait(false);
        return officer is null ? null : await BuildAsync(officer, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Dựng ngữ cảnh cho một cán bộ đã đọc.</summary>
    public async Task<OfficerAccess> BuildAsync(Officer officer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(officer);
        var data = await store.LoadAccessDataAsync(officer.Id, cancellationToken).ConfigureAwait(false);
        return OfficerAccessBuilder.Build(officer, data, Today);
    }

    /// <summary>
    /// admin_unit_code của security.alert_raised v2 (task T2.C5, đề xuất, docs/09 mục 9.5 "Địa bàn của cảnh báo"): phường,
    /// xã trong phạm vi đang hiệu lực của cán bộ bị ảnh hưởng nếu chỉ có đúng một; toàn thành phố, nhiều hoặc không có thì
    /// null. Tính theo dòng phạm vi, không theo trạng thái tài khoản (tài khoản đang khoá vẫn có địa bàn).
    /// </summary>
    public async Task<string?> AlertAdminUnitAsync(Guid officerId, CancellationToken cancellationToken)
    {
        var data = await store.LoadAccessDataAsync(officerId, cancellationToken).ConfigureAwait(false);
        var (cityWide, units) = OfficerAccessBuilder.ScopeUnits(officerId, data, Today);
        return !cityWide && units.Count == 1 ? units[0] : null;
    }

    /// <summary>
    /// Ngữ cảnh theo claim sub (officer.external_id, nguồn keycloak) kèm trạng thái phiên khi có sid
    /// (AccessService.GetOfficerAccessContextByExternalId, CC-106, QT-SS7, KC-03). Không có cán bộ: NOT_FOUND.
    /// Chỉ đọc: không mở phiên, không gia hạn idle (việc của identity-service ở chặng 1 của chính nó).
    /// </summary>
    public async Task<(OfficerAccess Access, bool? SessionActive)> GetByExternalIdAsync(string? externalId, string? sid, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(externalId))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("external_id", "required")]);
        }

        var officer = await store.FindOfficerByExternalIdAsync(externalId, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var access = await BuildAsync(officer, cancellationToken).ConfigureAwait(false);
        if (sid is null)
        {
            return (access, null);
        }

        var session = string.IsNullOrWhiteSpace(sid) ? null : await store.FindSessionAsync(sid, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        var active = session is not null
            && session.OfficerId == officer.Id
            && session.IsOpen
            && now < session.IdleExpiresAt
            && now < session.ExpiresAt;
        return (access, active);
    }

    /// <summary>Kiểm phạm vi (AccessService.CheckDataScope). Mã quyền không thuộc bảng permission trả VALIDATION_FAILED.</summary>
    public async Task<ScopeDecision> CheckAsync(
        Guid officerId,
        string permissionCode,
        string adminUnitCode,
        IReadOnlyCollection<string> provisional,
        CaseType? caseType,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(permissionCode) || !await store.PermissionExistsAsync(permissionCode, cancellationToken).ConfigureAwait(false))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("permission_code", "unknown_permission")]);
        }

        if (string.IsNullOrWhiteSpace(adminUnitCode))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("admin_unit_code", "required")]);
        }

        var access = await GetAsync(officerId, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        return ScopeCheck.Evaluate(access, permissionCode, adminUnitCode, provisional, caseType);
    }
}

/// <summary>
/// Chặng 1 của docs/06 mục 7.1 ở identity-service: tìm cán bộ theo external_id = sub, kiểm dải IP (QT-A18),
/// trạng thái phiên theo sid (KC-03, QT-A19), thời hạn phiên (QT-A16), trạng thái tài khoản. Phiên mới ghi
/// officer_session và nhật ký đăng nhập (audit category auth, AC-058, AC-036).
/// </summary>
public sealed class OfficerSessionService(
    IIdentityStore store,
    OfficerAccessService accessService,
    KeycloakSync keycloak,
    SecurityEventWriter events,
    SessionPolicy policy,
    TimeProvider time)
{
    /// <summary>Mã hành động nhật ký đăng nhập thành công.</summary>
    public const string LoginActionCode = "login.succeeded";

    /// <summary>Tên tiến trình ghi vào tác nhân system khi service tự khoá phiên.</summary>
    public const string SystemProcess = "identity-service";

    /// <summary>Lý do ghi vào security.session_revoked khi khoá phiên vì IP ngoài dải (QT-A18).</summary>
    public const string IpOutOfRangeReason = "Địa chỉ IP ngoài dải mạng cơ quan (QT-A18)";

    /// <summary>Xác thực một yêu cầu cán bộ đã có token hợp lệ.</summary>
    public async Task<OfficerPrincipal> AuthenticateAsync(string subject, string? sid, DateTimeOffset? authTime, RequestMeta meta, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(meta);
        var now = time.GetUtcNow();
        var officer = await store.FindOfficerByExternalIdAsync(subject, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.AuthTokenInvalid);
        if (string.IsNullOrWhiteSpace(sid))
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid);
        }

        var session = await store.FindSessionAsync(sid, cancellationToken).ConfigureAwait(false);
        if (session is not null && session.OfficerId != officer.Id)
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid);
        }

        var allowlist = await store.ActiveIpAllowlistAsync(now, cancellationToken).ConfigureAwait(false);
        // CẦN CHỐT: T2.2-IP-ALLOWLIST-EMPTY — chưa nạp dải nào thì lớp ứng dụng không chặn (gateway cụm quản trị
        // vẫn chặn theo GATEWAY_ADMIN_ALLOW_CIDR_*). Có dải thì mọi yêu cầu phải thuộc dải (QT-A18).
        var inAllowlist = allowlist.Count == 0 || IpRanges.Contains(allowlist, meta.ClientIp);
        if (!inAllowlist)
        {
            if (session?.End(OfficerSessionEndReason.IpOutOfRange, now) == true)
            {
                // QT-A18: khoá phiên ở cả sàn và Keycloak, sinh cảnh báo; service khác giữ sid trong danh sách thu hồi.
                var system = EventActor.System(SystemProcess);
                events.SessionsRevoked([session], false, IpOutOfRangeReason, null, system, meta.RequestId, now);
                var auditId = store.RecordAudit(
                    new AuditEntry
                    {
                        Category = AuditCategory.Auth,
                        ActionCode = "session.ip_out_of_range",
                        ActionLabel = "Khoá phiên cán bộ vì địa chỉ IP ngoài dải mạng cơ quan",
                        TargetType = "officer",
                        TargetId = officer.Id,
                        TargetLabel = officer.Username,
                        Result = AuditResult.Failure,
                        ClientIp = meta.ClientIp,
                        UserAgent = meta.UserAgent,
                        SessionId = sid,
                        Details = new JsonObject { ["sid"] = sid, ["client_ip_masked"] = Masking.IpAddress(meta.ClientIp) },
                        IsSensitive = true,
                    },
                    system,
                    meta.RequestId,
                    now);
                var alertUnit = await accessService.AlertAdminUnitAsync(officer.Id, cancellationToken).ConfigureAwait(false);
                events.AlertRaised(auditId, "ip_out_of_range", officer.Username, meta.ClientIp,
                    new JsonObject { ["officer_id"] = officer.Id.ToString("D"), ["sid"] = sid }, alertUnit, system, meta.RequestId, now);
                await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await keycloak.RunAsync(k => k.DeleteSessionAsync(sid, cancellationToken), "delete_session").ConfigureAwait(false);
            }

            throw new GdddException(ErrorCodes.IpNotAllowed);
        }

        if (session is not null)
        {
            await CheckOpenSessionAsync(session, now, cancellationToken).ConfigureAwait(false);
        }

        var access = await accessService.BuildAsync(officer, cancellationToken).ConfigureAwait(false);
        if (access.AccountStatus != AccountStatus.Active)
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid);
        }

        if (session is null)
        {
            session = await OpenSessionAsync(officer, access, sid, authTime, meta, now, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            session.LastSeenAt = now;
            var idle = now.AddMinutes(policy.IdleMinutes);
            session.IdleExpiresAt = idle < session.ExpiresAt ? idle : session.ExpiresAt;
        }

        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new OfficerPrincipal(officer, access, session, meta);
    }

    private async Task CheckOpenSessionAsync(OfficerSession session, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!session.IsOpen)
        {
            throw new GdddException(ErrorCodes.AuthTokenInvalid);
        }

        var reason = now >= session.ExpiresAt ? OfficerSessionEndReason.AbsoluteTimeout
            : now >= session.IdleExpiresAt ? OfficerSessionEndReason.IdleTimeout
            : (OfficerSessionEndReason?)null;
        if (reason is { } r)
        {
            session.End(r, now);
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await keycloak.RunAsync(k => k.DeleteSessionAsync(session.Sid, cancellationToken), "delete_session").ConfigureAwait(false);
            throw new GdddException(ErrorCodes.AuthRequired);
        }
    }

    private async Task<OfficerSession> OpenSessionAsync(
        Officer officer, OfficerAccess access, string sid, DateTimeOffset? authTime, RequestMeta meta, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var masked = Masking.IpAddress(meta.ClientIp);
        var seen = await store.HasSeenIpAsync(officer.Id, masked, cancellationToken).ConfigureAwait(false);
        var outside = policy.IsOutsideOfficeHours(VietnamTime.ToDisplay(now));
        var needsReview = outside || !seen;
        var expires = now.AddHours(policy.AbsoluteHours);
        var idle = now.AddMinutes(policy.IdleMinutes);
        var session = new OfficerSession
        {
            Sid = sid,
            OfficerId = officer.Id,
            DeviceLabel = DeviceLabel(meta.UserAgent),
            UserAgentHash = meta.UserAgent is null ? null : SHA256.HashData(Encoding.UTF8.GetBytes(meta.UserAgent)),
            ClientIpMasked = masked,
            ClientIpInAllowlist = true,
            SecondFactorAt = authTime is { } at && at <= now ? at : now,
            StartedAt = now,
            LastSeenAt = now,
            IdleExpiresAt = idle < expires ? idle : expires,
            ExpiresAt = expires,
            NeedsReview = needsReview,
        };
        store.AddSession(session);
        officer.LastLoginAt = now;

        var details = new JsonObject
        {
            ["sid"] = sid,
            ["client_ip_masked"] = masked,
            ["outside_office_hours"] = outside,
            ["new_ip"] = !seen,
        };
        store.RecordAudit(
            new AuditEntry
            {
                Category = AuditCategory.Auth,
                ActionCode = LoginActionCode,
                ActionLabel = "Cán bộ đăng nhập",
                ActorRoleCode = access.PrimaryRole,
                TargetType = "officer",
                TargetId = officer.Id,
                TargetLabel = officer.Username,
                Result = needsReview ? AuditResult.NeedsReview : AuditResult.Success,
                ClientIp = meta.ClientIp,
                UserAgent = meta.UserAgent,
                SessionId = sid,
                Details = details,
            },
            EventActor.Officer(officer.Id, ActorLabels.Officer(officer.FullName, access.PrimaryRole)),
            meta.RequestId,
            now);
        return session;
    }

    /// <summary>Nhãn thiết bị từ User-Agent, cắt ngắn; không có thì ghi "Không xác định".</summary>
    internal static string DeviceLabel(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return "Không xác định";
        }

        var trimmed = userAgent.Trim();
        return trimmed.Length <= 120 ? trimmed : trimmed[..120];
    }
}
