using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Identity.Domain;

namespace Identity.Application;

/// <summary>Một dòng phạm vi dữ liệu gửi lên.</summary>
public sealed record ScopeInput(string ScopeKind, string? AdminUnitCode, Guid? RegistryBranchId, bool AllowPersonalData = true);

/// <summary>Tạo tài khoản cán bộ (POST /admin/users).</summary>
public sealed record CreateOfficerCommand(
    string? Username,
    string? FullName,
    string? Email,
    string? Phone,
    Guid? RegistryBranchId,
    string? UnitName,
    DateOnly? AccountValidTo,
    IReadOnlyList<string>? Roles,
    IReadOnlyList<ScopeInput>? DataScopes,
    string? Reason);

/// <summary>Sửa thông tin, vai trò, phạm vi (PATCH /admin/users/{id}). Trường null là không đổi.</summary>
public sealed record UpdateOfficerCommand(
    string? FullName,
    string? Email,
    string? Phone,
    Guid? RegistryBranchId,
    string? UnitName,
    DateOnly? AccountValidTo,
    IReadOnlyList<string>? Roles,
    IReadOnlyList<ScopeInput>? DataScopes,
    string? Reason);

/// <summary>Kết quả tạo cán bộ: mật khẩu tạm trả về một lần, không lưu ở sàn (QT-AU23).</summary>
public sealed record OfficerCreated(Officer Officer, IReadOnlyList<string> Roles, string OneTimePassword, DateTimeOffset? OneTimePasswordExpiresAt);

/// <summary>Kết quả đặt lại mật khẩu.</summary>
public sealed record PasswordReset(Guid OfficerId, string OneTimePassword, DateTimeOffset? ExpiresAt, int SessionsRevoked);

/// <summary>Kết quả đặt lại yếu tố thứ hai.</summary>
public sealed record SecondFactorReset(Guid OfficerId, int SessionsRevoked, int CredentialsRemoved);

/// <summary>Tuỳ chọn vòng đời tài khoản.</summary>
public sealed record AccountPolicy
{
    /// <summary>
    /// Số tháng hiệu lực mặc định của tài khoản mới: theo chu kỳ rà soát quyền 6 tháng (AC-034, AC-070).
    /// </summary>
    public int DefaultValidityMonths { get; init; } = 6;
}

/// <summary>Kết quả khoá, mở khoá (OfficerAccountStatusResult).</summary>
public sealed record OfficerStatusChanged(Officer Officer, int SessionsRevoked);

/// <summary>
/// Vòng đời tài khoản cán bộ: tạo, sửa, đổi vai trò và phạm vi, khoá, mở khoá, đặt lại mật khẩu, đặt lại yếu tố
/// thứ hai, hình thức giao dịch được giao. Mỗi thao tác ghi kiểm toán qua outbox trong cùng giao dịch (AC-059,
/// AC-053). Các thao tác này không thuộc danh sách đóng bắt buộc ghi mốc (docs/09 mục 9.6, enum
/// ledger_record_type) nên ledger_record để trống; bản ghi kiểm toán vẫn vào chuỗi băm của blockchain-service.
/// </summary>
public sealed partial class OfficerAccountService(
    IIdentityStore store,
    IDirectoryQueries queries,
    OfficerAccessService accessService,
    KeycloakSync keycloak,
    SecurityEventWriter events,
    AccountPolicy policy,
    ISystemSettings settings,
    TimeProvider time)
{
    /// <summary>
    /// Danh sách cán bộ đã lọc theo phạm vi của người xem ở tầng truy vấn, kèm số tổng hợp. Danh sách có thư điện tử,
    /// điện thoại của cán bộ nên mỗi lần đọc ghi kiểm toán nhóm data_access, mã user.list (docs/09 mục 9.5, AC-056).
    /// </summary>
    public async Task<OfficerListResult> ListAsync(OfficerPrincipal principal, OfficerListFilter filter, int page, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(filter);
        if (filter.Query is { } q && q.Trim().Length < 2)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("q", "min_length")]);
        }

        var today = accessService.Today;
        // Chu kỳ rà soát (AC-034) đọc qua SettingService của transaction-service, có đệm (task T2.C5).
        var reviewMonths = await settings.AccessReviewMonthsAsync(cancellationToken).ConfigureAwait(false);
        var result = await queries.ListOfficersAsync(
            OfficerListScope.From(principal.Access), filter, today, today.AddMonths(-reviewMonths), page, pageSize, cancellationToken).ConfigureAwait(false);
        store.RecordAudit(
            new AuditEntry
            {
                Category = AuditCategory.DataAccess,
                ActionCode = Permissions.UserList,
                ActionLabel = "Xem danh sách tài khoản cán bộ",
                ActorRoleCode = principal.Access.PrimaryRole,
                TargetType = "officer",
                ClientIp = principal.Meta.ClientIp,
                UserAgent = principal.Meta.UserAgent,
                SessionId = principal.Meta.SessionId,
                // Không ghi chuỗi tìm kiếm (có thể là họ tên, thư điện tử): chỉ ghi có lọc hay không.
                Details = new JsonObject
                {
                    ["has_query"] = !string.IsNullOrWhiteSpace(filter.Query),
                    ["account_status"] = ToArray((filter.Statuses ?? []).Select(EnumText.Of)),
                    ["role_code"] = ToArray(filter.RoleCodes ?? []),
                    ["registry_branch_id"] = filter.RegistryBranchId?.ToString("D"),
                    ["access_review_overdue"] = filter.AccessReviewOverdue,
                    ["page"] = page,
                    ["result_count"] = result.Items.Count,
                },
            },
            principal.Actor,
            principal.Meta.RequestId,
            time.GetUtcNow());
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// Một tài khoản cán bộ (GET /admin/users/{id}, task T4.2 theo hợp đồng T3.C4): cùng mã quyền user.list và cùng phạm
    /// vi với danh sách, lọc ở tầng truy vấn; ngoài phạm vi trả NOT_FOUND như không tồn tại. Chỉ bảng officer, không bao
    /// giờ trả công dân (ràng buộc 9). Có thư điện tử, điện thoại nên ghi kiểm toán data_access như danh sách.
    /// </summary>
    public async Task<(Officer Officer, IReadOnlyList<string> Roles)> GetAsync(OfficerPrincipal principal, Guid officerId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        RequirePermission(principal, Permissions.UserList);
        if (!await store.IsOfficerInScopeAsync(officerId, OfficerListScope.From(principal.Access), cancellationToken).ConfigureAwait(false))
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        var officer = await store.FindOfficerAsync(officerId, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var today = accessService.Today;
        var roles = (await store.OpenRolesAsync(officerId, cancellationToken).ConfigureAwait(false))
            .Where(r => r.IsEffectiveOn(today))
            .Select(r => r.RoleCode)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        store.RecordAudit(
            AuditFactory.ForOfficerTarget(principal, "user.read", "Xem một tài khoản cán bộ", AuditCategory.DataAccess, officer, false, new JsonObject()),
            principal.Actor,
            principal.Meta.RequestId,
            time.GetUtcNow());
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return (officer, roles);
    }

    /// <summary>Tạo tài khoản cán bộ trong sàn và realm cán bộ.</summary>
    public async Task<OfficerCreated> CreateAsync(OfficerPrincipal principal, CreateOfficerCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<ErrorDetail>();
        Require(errors, "username", command.Username);
        Require(errors, "full_name", command.FullName);
        Require(errors, "unit_name", command.UnitName);
        if (!IsEmail(command.Email))
        {
            errors.Add(new ErrorDetail("email", "invalid"));
        }

        Require(errors, "reason", command.Reason);
        // OfficerAccountCreate: roles (ít nhất một) và data_scopes là trường bắt buộc.
        if (command.Roles is not { Count: > 0 })
        {
            errors.Add(new ErrorDetail("roles", "required"));
        }

        if (command.DataScopes is null)
        {
            errors.Add(new ErrorDetail("data_scopes", "required"));
        }

        var roles = command.Roles ?? [];
        var scopes = command.DataScopes ?? [];
        RequirePermission(principal, Permissions.UserScopeAssign);

        await ValidateRolesAndScopesAsync(errors, roles, scopes, command.RegistryBranchId, cancellationToken).ConfigureAwait(false);
        ThrowIfAny(errors);
        if (await store.OfficerExistsAsync(command.Username!.Trim(), command.Email!.Trim(), cancellationToken).ConfigureAwait(false))
        {
            throw new GdddException(ErrorCodes.ConflictDuplicate);
        }

        var created = await keycloak.Admin.CreateUserAsync(command.Username.Trim(), command.Email.Trim(), command.FullName!.Trim(), cancellationToken)
            .ConfigureAwait(false);
        var now = time.GetUtcNow();
        var today = accessService.Today;
        var officer = new Officer
        {
            Id = Guid.CreateVersion7(),
            Username = command.Username.Trim(),
            FullName = command.FullName.Trim(),
            Email = command.Email.Trim(),
            Phone = string.IsNullOrWhiteSpace(command.Phone) ? null : command.Phone.Trim(),
            RegistryBranchId = command.RegistryBranchId,
            UnitName = command.UnitName!.Trim(),
            ExternalId = created.ExternalId,
            AccountValidTo = command.AccountValidTo ?? today.AddMonths(policy.DefaultValidityMonths),
        };
        store.AddOfficer(officer);
        foreach (var role in roles.Distinct(StringComparer.Ordinal))
        {
            store.AddOfficerRole(new OfficerRole { Id = Guid.CreateVersion7(), OfficerId = officer.Id, RoleCode = role, ValidFrom = today, AssignedBy = principal.Officer.Id });
        }

        foreach (var scope in scopes)
        {
            store.AddDataScope(ToScope(officer.Id, scope, today));
        }

        // docs/06 mục 1.4: mặc định khi tạo tài khoản là đủ năm hình thức giao dịch.
        foreach (var caseType in Enum.GetValues<CaseType>())
        {
            store.AddAssignedCaseType(new OfficerAssignedCaseType { OfficerId = officer.Id, CaseType = caseType, AssignedBy = principal.Officer.Id, AssignedAt = now });
        }

        store.RecordAudit(
            AuditFactory.ForOfficerTarget(principal, "user.create", "Tạo tài khoản cán bộ", AuditCategory.PermissionChange, officer, true, new JsonObject
            {
                ["reason"] = command.Reason!.Trim(),
                ["roles"] = ToArray(roles),
                ["data_scopes"] = ScopesJson(scopes),
                ["account_valid_to"] = officer.AccountValidTo?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            }),
            principal.Actor,
            principal.Meta.RequestId,
            now);
        try
        {
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Không để lại người dùng Keycloak dùng được khi sàn không ghi được tài khoản (AC-069).
            await keycloak.RunAsync(k => k.SetEnabledAsync(created.ExternalId, false, cancellationToken), "disable_orphan").ConfigureAwait(false);
            throw;
        }

        await keycloak.RunAsync(k => k.SetRealmRolesAsync(created.ExternalId, roles.ToList(), cancellationToken), "set_roles").ConfigureAwait(false);
        return new OfficerCreated(officer, roles.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList(), created.TemporaryPassword, created.TemporaryPasswordExpiresAt);
    }

    /// <summary>Sửa thông tin, vai trò, phạm vi dữ liệu. Đổi vai trò hoặc phạm vi thu hồi mọi phiên (KC-03, AC-005).</summary>
    public async Task<(Officer Officer, IReadOnlyList<string> Roles)> UpdateAsync(
        OfficerPrincipal principal, Guid officerId, int expectedVersion, UpdateOfficerCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(command);
        var officer = await LoadForChangeAsync(officerId, expectedVersion, cancellationToken).ConfigureAwait(false);
        var errors = new List<ErrorDetail>();
        Require(errors, "reason", command.Reason);
        var changesAccess = command.Roles is not null || command.DataScopes is not null;
        if (changesAccess)
        {
            RequirePermission(principal, Permissions.UserScopeAssign);
        }

        var openRoles = await store.OpenRolesAsync(officer.Id, cancellationToken).ConfigureAwait(false);
        var newRoles = command.Roles ?? openRoles.Select(r => r.RoleCode).ToList();
        var openScopes = await store.OpenScopesAsync(officer.Id, cancellationToken).ConfigureAwait(false);
        var newScopes = command.DataScopes
            ?? openScopes.Select(s => new ScopeInput(s.ScopeKind, s.AdminUnitCode, s.RegistryBranchId, s.AllowPersonalData)).ToList();
        if (command.Email is not null && !IsEmail(command.Email))
        {
            errors.Add(new ErrorDetail("email", "invalid"));
        }

        await ValidateRolesAndScopesAsync(errors, newRoles, newScopes, command.RegistryBranchId ?? officer.RegistryBranchId, cancellationToken).ConfigureAwait(false);
        ThrowIfAny(errors);

        var now = time.GetUtcNow();
        var today = accessService.Today;
        var changed = ApplyInfo(officer, command);
        if (command.Roles is not null)
        {
            ReplaceRoles(officer.Id, openRoles, command.Roles, today, principal.Officer.Id);
        }

        if (command.DataScopes is not null)
        {
            ReplaceScopes(officer.Id, openScopes, command.DataScopes, today);
        }

        var ended = changesAccess
            ? await SessionManagementService.EndAllAsync(store, officer.Id, OfficerSessionEndReason.PermissionChanged, now, null, null, cancellationToken).ConfigureAwait(false)
            : [];
        var revoked = ended.Count;
        events.SessionsRevoked(ended, officer.Id == principal.Officer.Id, command.Reason, principal.Officer.Id, principal.Actor, principal.Meta.RequestId, now);
        officer.Version++;
        var details = new JsonObject
        {
            ["reason"] = command.Reason!.Trim(),
            ["changed_fields"] = ToArray(changed),
            ["sessions_revoked"] = revoked,
        };
        if (command.Roles is not null)
        {
            details["roles_before"] = ToArray(openRoles.Select(r => r.RoleCode));
            details["roles_after"] = ToArray(command.Roles);
        }

        if (command.DataScopes is not null)
        {
            details["data_scopes_after"] = ScopesJson(command.DataScopes);
        }

        store.RecordAudit(
            AuditFactory.ForOfficerTarget(principal, changesAccess ? "user.scope.assign" : "user.update",
                changesAccess ? "Đổi vai trò, phạm vi dữ liệu của tài khoản cán bộ" : "Sửa thông tin tài khoản cán bộ",
                changesAccess ? AuditCategory.PermissionChange : AuditCategory.DataEdit, officer, true, details),
            principal.Actor,
            principal.Meta.RequestId,
            now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (changesAccess)
        {
            await keycloak.RunAsync(k => k.SetRealmRolesAsync(officer.ExternalId, newRoles.ToList(), cancellationToken), "set_roles").ConfigureAwait(false);
            await keycloak.RunAsync(k => k.LogoutUserAsync(officer.ExternalId, cancellationToken), "logout_user").ConfigureAwait(false);
        }

        return (officer, newRoles.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList());
    }

    /// <summary>Khoá tài khoản: không xoá tài khoản, không xoá nhật ký (AC-072); vô hiệu trong Keycloak. If-Match bắt buộc.</summary>
    public Task<OfficerStatusChanged> LockAsync(OfficerPrincipal principal, Guid officerId, int expectedVersion, string? reason, CancellationToken cancellationToken) =>
        ChangeStatusAsync(principal, officerId, expectedVersion, reason, true, cancellationToken);

    /// <summary>Mở khoá tài khoản đang locked. If-Match bắt buộc.</summary>
    public Task<OfficerStatusChanged> UnlockAsync(OfficerPrincipal principal, Guid officerId, int expectedVersion, string? reason, CancellationToken cancellationToken) =>
        ChangeStatusAsync(principal, officerId, expectedVersion, reason, false, cancellationToken);

    /// <summary>Đặt lại mật khẩu qua Keycloak (QT-AU20..QT-AU24). Không đặt lại yếu tố thứ hai.</summary>
    public async Task<PasswordReset> ResetPasswordAsync(OfficerPrincipal principal, Guid officerId, string? reason, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var why = RequireReasonField(reason);
        var officer = await store.FindOfficerAsync(officerId, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var (password, expiresAt) = await keycloak.Admin.ResetPasswordAsync(officer.ExternalId, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        var ended = await SessionManagementService.EndAllAsync(store, officer.Id, OfficerSessionEndReason.RevokedByOther, now, principal.Officer.Id, why, cancellationToken)
            .ConfigureAwait(false);
        var revoked = ended.Count;
        events.SessionsRevoked(ended, false, why, principal.Officer.Id, principal.Actor, principal.Meta.RequestId, now);
        store.RecordAudit(
            AuditFactory.ForOfficerTarget(principal, "user.password_reset", "Đặt lại mật khẩu tài khoản cán bộ", AuditCategory.PermissionChange, officer, true,
                new JsonObject { ["reason"] = why, ["sessions_revoked"] = revoked }),
            principal.Actor,
            principal.Meta.RequestId,
            now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await keycloak.RunAsync(k => k.LogoutUserAsync(officer.ExternalId, cancellationToken), "logout_user").ConfigureAwait(false);
        return new PasswordReset(officer.Id, password, expiresAt, revoked);
    }

    /// <summary>
    /// Đặt lại yếu tố thứ hai: ghi xác nhận của lãnh đạo đơn vị vào officer_second_factor trước (chk_osf_reset_confirmed),
    /// rồi mới gọi Keycloak xoá credential (QT-AU24). Ghi kiểm toán nhạy cảm và sinh cảnh báo bảo mật.
    /// </summary>
    public async Task<SecondFactorReset> ResetSecondFactorAsync(
        OfficerPrincipal principal, Guid officerId, string? reason, Guid? approvedBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var why = RequireReasonField(reason);
        if (approvedBy is null || approvedBy == Guid.Empty)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("approved_by_officer_id", "required")]);
        }

        if (approvedBy == principal.Officer.Id)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("approved_by_officer_id", "must_differ_from_actor")]);
        }

        var officer = await store.FindOfficerAsync(officerId, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        await EnsureLeaderOfAsync(approvedBy.Value, officer, cancellationToken).ConfigureAwait(false);

        var now = time.GetUtcNow();
        var factors = await store.ActiveSecondFactorsAsync(officer.Id, cancellationToken).ConfigureAwait(false);
        foreach (var factor in factors)
        {
            factor.Status = SecondFactorStatus.Revoked;
            factor.RevokedAt = now;
            factor.RevokedByOfficerId = principal.Officer.Id;
            factor.RevokeReason = why;
            factor.LeaderConfirmedBy = approvedBy;
            factor.LeaderConfirmedAt = now;
        }

        var ended = await SessionManagementService.EndAllAsync(store, officer.Id, OfficerSessionEndReason.RevokedByOther, now, principal.Officer.Id, why, cancellationToken)
            .ConfigureAwait(false);
        var revoked = ended.Count;
        events.SessionsRevoked(ended, false, why, principal.Officer.Id, principal.Actor, principal.Meta.RequestId, now);
        var auditId = store.RecordAudit(
            AuditFactory.ForOfficerTarget(principal, "user.second_factor_reset", "Đặt lại yếu tố thứ hai của tài khoản cán bộ", AuditCategory.PermissionChange, officer, true,
                new JsonObject
                {
                    ["reason"] = why,
                    ["approved_by_officer_id"] = approvedBy.Value.ToString("D"),
                    ["factors_revoked_in_platform"] = factors.Count,
                    ["sessions_revoked"] = revoked,
                }),
            principal.Actor,
            principal.Meta.RequestId,
            now);
        // security.alert_raised v2: IP chỉ đi dưới dạng HMAC (client_ip_hash), aggregate là bản ghi kiểm toán vừa ghi;
        // admin_unit_code là địa bàn của cán bộ bị đặt lại khi chỉ có một phường, xã (task T2.C5).
        var alertUnit = await accessService.AlertAdminUnitAsync(officer.Id, cancellationToken).ConfigureAwait(false);
        events.AlertRaised(
            auditId,
            "second_factor_reset",
            principal.Officer.Username,
            principal.Meta.ClientIp,
            new JsonObject { ["target_officer_id"] = officer.Id.ToString("D"), ["approved_by_officer_id"] = approvedBy.Value.ToString("D") },
            alertUnit,
            principal.Actor,
            principal.Meta.RequestId,
            now);

        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        var removed = await keycloak.Admin.RemoveSecondFactorsAsync(officer.ExternalId, cancellationToken).ConfigureAwait(false);
        await keycloak.RunAsync(k => k.LogoutUserAsync(officer.ExternalId, cancellationToken), "logout_user").ConfigureAwait(false);
        return new SecondFactorReset(officer.Id, revoked, removed);
    }

    /// <summary>
    /// Đặt hình thức giao dịch được giao (docs/06 mục 1.4). Người đặt là lãnh đạo đơn vị có phạm vi chứa tài khoản.
    /// CẦN CHỐT: T2.2-CASE-TYPE-PERMISSION — bảng permission không có mã quyền cho thao tác này; tạm kiểm theo vai
    /// trò unit_leader cộng phạm vi.
    /// </summary>
    public async Task<(Officer Officer, IReadOnlyList<CaseType> CaseTypes)> SetAssignedCaseTypesAsync(
        OfficerPrincipal principal, Guid officerId, int expectedVersion, IReadOnlyList<CaseType>? caseTypes, string? note, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (!principal.Access.RoleCodes.Contains(RoleCodes.UnitLeader, StringComparer.Ordinal))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }

        if (caseTypes is null || caseTypes.Count == 0 || caseTypes.Distinct().Count() != caseTypes.Count)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("assigned_case_types", "min_one_unique")]);
        }

        var officer = await LoadForChangeAsync(officerId, expectedVersion, cancellationToken).ConfigureAwait(false);
        if (!await store.IsOfficerInScopeAsync(officer.Id, OfficerListScope.From(principal.Access), cancellationToken).ConfigureAwait(false))
        {
            throw new GdddException(ErrorCodes.DataScopeDenied);
        }

        var now = time.GetUtcNow();
        var current = await store.AssignedCaseTypesAsync(officer.Id, cancellationToken).ConfigureAwait(false);
        foreach (var row in current.Where(r => !caseTypes.Contains(r.CaseType)))
        {
            store.RemoveAssignedCaseType(row);
        }

        foreach (var caseType in caseTypes.Where(t => current.All(r => r.CaseType != t)))
        {
            store.AddAssignedCaseType(new OfficerAssignedCaseType
            {
                OfficerId = officer.Id,
                CaseType = caseType,
                AssignedBy = principal.Officer.Id,
                AssignedAt = now,
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            });
        }

        officer.Version++;
        store.RecordAudit(
            AuditFactory.ForOfficerTarget(principal, "user.case_type.assign", "Đặt hình thức giao dịch được giao", AuditCategory.PermissionChange, officer, true,
                new JsonObject
                {
                    ["before"] = ToArray(current.Select(r => EnumText.Of(r.CaseType))),
                    ["after"] = ToArray(caseTypes.Select(EnumText.Of)),
                    ["change_note"] = note,
                }),
            principal.Actor,
            principal.Meta.RequestId,
            now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return (officer, caseTypes.Order().ToList());
    }

    private async Task<OfficerStatusChanged> ChangeStatusAsync(
        OfficerPrincipal principal, Guid officerId, int expectedVersion, string? reason, bool locking, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var why = RequireReasonField(reason);
        var officer = await LoadForChangeAsync(officerId, expectedVersion, cancellationToken).ConfigureAwait(false);
        if (locking && officer.Id == principal.Officer.Id)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("id", "cannot_lock_self")]);
        }

        var before = officer.AccountStatus;
        if (!(locking ? officer.Lock() : officer.Unlock()))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("account_status", "transition_not_allowed")]);
        }

        var now = time.GetUtcNow();
        var ended = locking
            ? await SessionManagementService.EndAllAsync(store, officer.Id, OfficerSessionEndReason.PermissionChanged, now, null, null, cancellationToken).ConfigureAwait(false)
            : [];
        var revoked = ended.Count;
        events.SessionsRevoked(ended, false, why, principal.Officer.Id, principal.Actor, principal.Meta.RequestId, now);
        officer.Version++;
        store.RecordAudit(
            AuditFactory.ForOfficerTarget(principal, locking ? "user.lock" : "user.unlock", locking ? "Khoá tài khoản cán bộ" : "Mở khoá tài khoản cán bộ",
                AuditCategory.PermissionChange, officer, true, new JsonObject
                {
                    ["reason"] = why,
                    ["account_status_before"] = EnumText.Of(before),
                    ["account_status_after"] = EnumText.Of(officer.AccountStatus),
                    ["sessions_revoked"] = revoked,
                }),
            principal.Actor,
            principal.Meta.RequestId,
            now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await keycloak.RunAsync(k => k.SetEnabledAsync(officer.ExternalId, !locking, cancellationToken), "set_enabled").ConfigureAwait(false);
        if (locking)
        {
            await keycloak.RunAsync(k => k.LogoutUserAsync(officer.ExternalId, cancellationToken), "logout_user").ConfigureAwait(false);
        }

        return new OfficerStatusChanged(officer, revoked);
    }

    private async Task EnsureLeaderOfAsync(Guid leaderId, Officer target, CancellationToken cancellationToken)
    {
        var leader = await store.FindOfficerAsync(leaderId, cancellationToken).ConfigureAwait(false);
        var access = leader is null ? null : await accessService.BuildAsync(leader, cancellationToken).ConfigureAwait(false);
        if (access is null || access.AccountStatus != AccountStatus.Active
            || !access.RoleCodes.Contains(RoleCodes.UnitLeader, StringComparer.Ordinal)
            || !await store.IsOfficerInScopeAsync(target.Id, OfficerListScope.From(access), cancellationToken).ConfigureAwait(false))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("approved_by_officer_id", "not_unit_leader_of_officer")]);
        }
    }

    private async Task<Officer> LoadForChangeAsync(Guid officerId, int expectedVersion, CancellationToken cancellationToken)
    {
        var officer = await store.FindOfficerAsync(officerId, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        if (officer.Version != expectedVersion)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion);
        }

        return officer;
    }

    private async Task ValidateRolesAndScopesAsync(
        List<ErrorDetail> errors, IReadOnlyList<string> roles, IReadOnlyList<ScopeInput> scopes, Guid? branchId, CancellationToken cancellationToken)
    {
        var known = await store.ExistingRoleCodesAsync(cancellationToken).ConfigureAwait(false);
        if (roles.Any(r => !known.Contains(r, StringComparer.Ordinal)))
        {
            errors.Add(new ErrorDetail("roles", "unknown_role"));
        }

        if (RoleRules.HasConflict(roles))
        {
            // AC-012: không giữ đồng thời system_admin và vai trò nghiệp vụ.
            errors.Add(new ErrorDetail("roles", "system_admin_with_business_role"));
        }

        if (roles.Any(r => r != RoleCodes.SystemAdmin) && scopes.Count == 0)
        {
            // Bắt buộc phạm vi dữ liệu với vai trò nghiệp vụ (docs/06 mục 3.1; role.requires_data_scope).
            errors.Add(new ErrorDetail("data_scopes", "required_for_business_role"));
        }

        for (var i = 0; i < scopes.Count; i++)
        {
            var s = scopes[i];
            var field = $"data_scopes[{i}]";
            if (!ScopeKinds.All.Contains(s.ScopeKind ?? string.Empty))
            {
                errors.Add(new ErrorDetail(field + ".scope_kind", "invalid"));
            }
            else if (s.ScopeKind == ScopeKinds.AdminUnit && string.IsNullOrWhiteSpace(s.AdminUnitCode))
            {
                errors.Add(new ErrorDetail(field + ".admin_unit_code", "required"));
            }
            else if (s.ScopeKind == ScopeKinds.Branch
                && (s.RegistryBranchId is null || !await store.BranchExistsAsync(s.RegistryBranchId.Value, cancellationToken).ConfigureAwait(false)))
            {
                errors.Add(new ErrorDetail(field + ".registry_branch_id", "unknown_branch"));
            }
        }

        if (branchId is { } b && !await store.BranchExistsAsync(b, cancellationToken).ConfigureAwait(false))
        {
            errors.Add(new ErrorDetail("registry_branch_id", "unknown_branch"));
        }
    }

    private void ReplaceRoles(Guid officerId, IReadOnlyList<OfficerRole> open, IReadOnlyList<string> wanted, DateOnly today, Guid by)
    {
        foreach (var row in open.Where(r => !wanted.Contains(r.RoleCode, StringComparer.Ordinal)))
        {
            // identity V003: valid_to = valid_from là khoảng rỗng (gán rồi bỏ cùng ngày, vai trò không hiệu lực ngày
            // nào); không sửa valid_from để giữ đúng lịch sử gán. Vai trò gán cho ngày sau (valid_from > hôm nay) thì
            // đóng tại chính valid_from.
            row.ValidTo = row.ValidFrom > today ? row.ValidFrom : today;
        }

        foreach (var code in wanted.Distinct(StringComparer.Ordinal).Where(c => open.All(r => r.RoleCode != c)))
        {
            store.AddOfficerRole(new OfficerRole { Id = Guid.CreateVersion7(), OfficerId = officerId, RoleCode = code, ValidFrom = today, AssignedBy = by });
        }
    }

    private void ReplaceScopes(Guid officerId, IReadOnlyList<OfficerDataScope> open, IReadOnlyList<ScopeInput> wanted, DateOnly today)
    {
        foreach (var row in open)
        {
            if (row.ValidFrom >= today)
            {
                store.RemoveDataScope(row);
            }
            else
            {
                row.ValidTo = today;
            }
        }

        foreach (var scope in wanted)
        {
            store.AddDataScope(ToScope(officerId, scope, today));
        }
    }

    private static OfficerDataScope ToScope(Guid officerId, ScopeInput scope, DateOnly today) => new()
    {
        Id = Guid.CreateVersion7(),
        OfficerId = officerId,
        ScopeKind = scope.ScopeKind,
        AdminUnitCode = scope.ScopeKind == ScopeKinds.AdminUnit ? scope.AdminUnitCode!.Trim() : null,
        RegistryBranchId = scope.ScopeKind == ScopeKinds.Branch ? scope.RegistryBranchId : null,
        AllowPersonalData = scope.AllowPersonalData,
        ValidFrom = today,
    };

    private static List<string> ApplyInfo(Officer officer, UpdateOfficerCommand command)
    {
        var changed = new List<string>();
        if (command.FullName is { } name && name.Trim() != officer.FullName)
        {
            officer.FullName = name.Trim();
            changed.Add("full_name");
        }

        if (command.Email is { } email && email.Trim() != officer.Email)
        {
            officer.Email = email.Trim();
            changed.Add("email");
        }

        if (command.Phone is { } phone && phone.Trim() != officer.Phone)
        {
            officer.Phone = phone.Trim();
            changed.Add("phone");
        }

        if (command.UnitName is { } unit && unit.Trim() != officer.UnitName)
        {
            officer.UnitName = unit.Trim();
            changed.Add("unit_name");
        }

        if (command.RegistryBranchId is { } branch && branch != officer.RegistryBranchId)
        {
            officer.RegistryBranchId = branch;
            changed.Add("registry_branch_id");
        }

        if (command.AccountValidTo is { } validTo && validTo != officer.AccountValidTo)
        {
            officer.AccountValidTo = validTo;
            changed.Add("account_valid_to");
        }

        return changed;
    }

    private static void RequirePermission(OfficerPrincipal principal, string permission)
    {
        if (!principal.Access.Has(permission))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }
    }

    private static string RequireReasonField(string? reason) =>
        string.IsNullOrWhiteSpace(reason)
            ? throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("reason", "required")])
            : reason.Trim();

    /// <summary>Thư điện tử hợp lệ (format email, minLength 3 của OfficerAccountCreate).</summary>
    internal static bool IsEmail(string? value) => value is not null && value.Trim().Length >= 3 && EmailPattern().IsMatch(value.Trim());

    [System.Text.RegularExpressions.GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex EmailPattern();

    private static void Require(List<ErrorDetail> errors, string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(new ErrorDetail(field, "required"));
        }
    }

    private static void ThrowIfAny(List<ErrorDetail> errors)
    {
        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }
    }

    private static JsonArray ToArray(IEnumerable<string> values) => new([.. values.Select(v => (JsonNode?)JsonValue.Create(v))]);

    private static JsonArray ScopesJson(IEnumerable<ScopeInput> scopes) => new([.. scopes.Select(s => (JsonNode?)new JsonObject
    {
        ["scope_kind"] = s.ScopeKind,
        ["admin_unit_code"] = s.AdminUnitCode,
        ["registry_branch_id"] = s.RegistryBranchId?.ToString("D"),
        ["allow_personal_data"] = s.AllowPersonalData,
    })]);
}

/// <summary>Mã quyền identity-service dùng (bảng identity.permission, docs/06 mục 2.5, 2.7).</summary>
public static class Permissions
{
    /// <summary>Xem danh sách người dùng.</summary>
    public const string UserList = "user.list";

    /// <summary>Tạo, sửa, khoá tài khoản cán bộ.</summary>
    public const string UserManage = "user.manage";

    /// <summary>Mở đợt rà soát quyền định kỳ (AC-034).</summary>
    public const string UserReviewOpen = "user.review.open";

    /// <summary>Gán vai trò và phạm vi dữ liệu.</summary>
    public const string UserScopeAssign = "user.scope.assign";

    /// <summary>Xem phiên của chính mình.</summary>
    public const string SessionReadOwn = "session.read_own";

    /// <summary>Thu hồi phiên của chính mình.</summary>
    public const string SessionRevokeOwn = "session.revoke_own";

    /// <summary>Xem phiên của tài khoản khác.</summary>
    public const string SessionReadAny = "session.read_any";

    /// <summary>Thu hồi phiên của tài khoản khác.</summary>
    public const string SessionRevokeAny = "session.revoke_any";

    /// <summary>Xem danh sách yêu cầu của chủ thể dữ liệu (lãnh đạo đơn vị; không cấp cho quản trị hệ thống, AC-008a).</summary>
    public const string PrivacyRequestList = "privacy.request.list";

    /// <summary>Xử lý và trả lời một yêu cầu của chủ thể dữ liệu (AC-009).</summary>
    public const string PrivacyRequestHandle = "privacy.request.handle";

    /// <summary>Từ chối yêu cầu xoá vì thuộc diện lưu trữ nhà nước.</summary>
    public const string PrivacyRequestRefuse = "privacy.request.refuse";

    /// <summary>Xác nhận văn bản công chứng của uỷ quyền công dân (QT-ID8, đề xuất mới).</summary>
    public const string DelegationVerify = "delegation.verify";
}

