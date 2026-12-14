using System.Text.Json.Nodes;
using Gddd.Errors;
using Identity.Api.Security;
using Identity.Application;
using Identity.Domain;

namespace Identity.Api.Endpoints;

/// <summary>
/// Đường dẫn của cổng quản trị (realm cán bộ). Mọi đường dẫn kiểm token, phiên, dải IP và mã quyền trong service
/// (không trông vào gateway). /admin/privacy-requests/** ở <see cref="PrivacyEndpoints"/> (task T4.2).
/// </summary>
public static class AdminEndpoints
{
    /// <summary>Gắn đường dẫn quản trị dưới <paramref name="api"/>.</summary>
    public static RouteGroupBuilder MapAdminEndpoints(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var admin = api.MapGroup("/admin");
        admin.MapGet("/me", MeAsync).RequireOfficer();
        admin.MapGet("/me/sessions", OwnSessionsAsync).RequireOfficer(Permissions.SessionReadOwn);
        admin.MapPost("/me/sessions/{sid}/revoke", RevokeOwnAsync).RequireOfficer(Permissions.SessionRevokeOwn);
        // docs/04 QT-SS10 (task T3.C0, đề xuất): đăng xuất phiên hiện tại, chỉ cần phiên hợp lệ, không cần mã quyền riêng.
        admin.MapPost("/auth/logout", LogoutAsync).RequireOfficer();

        // docs/06 mục 2.7: danh sách người dùng là user.list; danh mục vai trò cũng dùng mã này (đề xuất của service).
        admin.MapGet("/roles", RolesAsync).RequireOfficer(Permissions.UserList);
        // Danh mục chi nhánh không chứa dữ liệu cá nhân hay nội dung hồ sơ: mọi cán bộ đã đăng nhập (đề xuất).
        admin.MapGet("/registry-branches", BranchesAsync).RequireOfficer();

        // AC-034, task T2.C3: GET dùng cùng mã quyền với POST (contracts/openapi).
        admin.MapGet("/access-reviews", ListAccessReviewsAsync).RequireOfficer(Permissions.UserReviewOpen);
        admin.MapPost("/access-reviews", OpenAccessReviewAsync).RequireOfficer(Permissions.UserReviewOpen);
        // Task T2.C5 (đề xuất): đóng đợt và đánh dấu từng tài khoản dùng cùng mã quyền user.review.open.
        admin.MapPost("/access-reviews/{id:guid}/close", CloseAccessReviewAsync).RequireOfficer(Permissions.UserReviewOpen);
        admin.MapPost("/users/{id:guid}/access-review", MarkAccessReviewAsync).RequireOfficer(Permissions.UserReviewOpen);

        admin.MapGet("/users", ListUsersAsync).RequireOfficer(Permissions.UserList);
        admin.MapPost("/users", CreateUserAsync).RequireOfficer(Permissions.UserManage);
        admin.MapGet("/users/{id:guid}", GetUserAsync).RequireOfficer(Permissions.UserList);
        admin.MapPatch("/users/{id:guid}", UpdateUserAsync).RequireOfficer(Permissions.UserManage);
        admin.MapPost("/users/{id:guid}/lock", LockAsync).RequireOfficer(Permissions.UserManage);
        admin.MapPost("/users/{id:guid}/unlock", UnlockAsync).RequireOfficer(Permissions.UserManage);
        admin.MapPost("/users/{id:guid}/reset-password", ResetPasswordAsync).RequireOfficer(Permissions.UserManage);
        admin.MapPost("/users/{id:guid}/second-factor/reset", ResetSecondFactorAsync).RequireOfficer(Permissions.UserManage);
        // CẦN CHỐT: T2.2-CASE-TYPE-PERMISSION — không có mã quyền riêng; kiểm vai trò unit_leader trong service.
        admin.MapPut("/users/{id:guid}/assigned-case-types", AssignCaseTypesAsync).RequireOfficer();

        admin.MapGet("/users/{id:guid}/sessions", AnySessionsAsync).RequireOfficer(Permissions.SessionReadAny);
        admin.MapPost("/users/{id:guid}/sessions/{sid}/revoke", RevokeAnyAsync).RequireOfficer(Permissions.SessionRevokeAny);
        admin.MapPost("/users/{id:guid}/sessions/revoke-all", RevokeAllAsync).RequireOfficer(Permissions.SessionRevokeAny);
        return api;
    }

    private static async Task<IResult> MeAsync(HttpContext http, IIdentityStore store)
    {
        var p = RequestContext.Officer(http);
        var access = p.Access;
        var branch = p.Officer.RegistryBranchId is { } b ? await store.FindBranchAsync(b, http.RequestAborted).ConfigureAwait(false) : null;
        var factors = await store.ActiveSecondFactorsAsync(p.Officer.Id, http.RequestAborted).ConfigureAwait(false);
        var data = new JsonObject
        {
            ["id"] = p.Officer.Id,
            ["username"] = p.Officer.Username,
            ["full_name"] = p.Officer.FullName,
            ["unit_name"] = p.Officer.UnitName,
            ["registry_branch"] = branch is null ? null : Mappers.BranchRef(branch),
            ["account_status"] = EnumText.Of(access.AccountStatus),
            ["roles"] = Http.Array(access.RoleCodes),
            ["permissions"] = Http.Array(access.PermissionCodes),
            ["scope_kind"] = ScopeKindOf(access),
            ["scope_units"] = Http.Array(access.EffectiveAdminUnitCodes),
            ["allow_personal_data"] = access.AllowPersonalData,
            ["can_view_case_content"] = access.CanViewCaseContent,
            ["assigned_case_types"] = Http.Array(access.AssignedCaseTypes.Select(EnumText.Of)),
            ["second_factor_enrolled"] = factors.Count > 0,
            ["account_valid_to"] = Http.Day(p.Officer.AccountValidTo),
            ["signing_certificate_valid_to"] = Http.Day(p.Officer.SigningCertificateValidTo),
            ["last_login_at"] = Http.Time(p.Officer.LastLoginAt),
            // Task T2.C8: cùng lược đồ OfficerSelf với GET /admin/users.
            ["last_access_review_at"] = Http.Day(p.Officer.LastAccessReviewAt),
            // OfficerSelf.version (task T3.C4): giá trị If-Match của các thao tác ghi trên tài khoản.
            ["version"] = p.Officer.Version,
        };
        if (factors.Count > 0)
        {
            data["second_factor_method"] = EnumText.Of(factors[0].Method);
        }

        return Http.Data(data);
    }

    private static async Task<IResult> OwnSessionsAsync(HttpContext http, SessionManagementService sessions)
    {
        var p = RequestContext.Officer(http);
        var (page, size) = Http.Paging(http);
        var items = await sessions.ListOwnAsync(p, http.RequestAborted).ConfigureAwait(false);
        return SessionPage(items, p.Session.Sid, page, size);
    }

    /// <summary>
    /// POST /admin/auth/logout (QT-SS10): thu hồi phiên của chính token gọi theo sid, phát security.session_revoked, ghi
    /// nhật ký đăng nhập, rồi kết thúc phiên ở realm cán bộ của Keycloak. Thân LogoutRequest có thể rỗng; trả 204.
    /// </summary>
    private static async Task<IResult> LogoutAsync(HttpContext http, SessionManagementService sessions)
    {
        var body = Http.Only(await Http.BodyAsync(http, allowEmpty: true).ConfigureAwait(false), "refresh_token");
        var refreshToken = Http.Str(body, "refresh_token");
        await sessions.LogoutAsync(RequestContext.Officer(http), refreshToken, http.RequestAborted).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> RevokeOwnAsync(HttpContext http, string sid, SessionManagementService sessions)
    {
        var at = await sessions.RevokeOwnAsync(RequestContext.Officer(http), sid, http.RequestAborted).ConfigureAwait(false);
        return Http.Data(new JsonObject { ["sid"] = sid, ["revoked_at"] = Http.Time(at) });
    }

    private static async Task<IResult> AnySessionsAsync(HttpContext http, Guid id, SessionManagementService sessions)
    {
        var p = RequestContext.Officer(http);
        var (page, size) = Http.Paging(http);
        var items = await sessions.ListAnyAsync(p, id, http.RequestAborted).ConfigureAwait(false);
        return SessionPage(items, p.Session.Sid, page, size);
    }

    private static async Task<IResult> RevokeAnyAsync(HttpContext http, Guid id, string sid, SessionManagementService sessions)
    {
        var body = await Http.BodyAsync(http, allowEmpty: true).ConfigureAwait(false);
        var result = await sessions.RevokeAnyAsync(RequestContext.Officer(http), id, sid, ReasonOf(body), http.RequestAborted).ConfigureAwait(false);
        return Http.Data(new JsonObject { ["sid"] = sid, ["revoked_at"] = Http.Time(result.RevokedAt), ["owner_notified"] = result.OwnerNotified });
    }

    private static async Task<IResult> RevokeAllAsync(HttpContext http, Guid id, SessionManagementService sessions)
    {
        var body = await Http.BodyAsync(http, allowEmpty: true).ConfigureAwait(false);
        var result = await sessions.RevokeAllAsync(RequestContext.Officer(http), id, ReasonOf(body), http.RequestAborted).ConfigureAwait(false);
        return Http.Data(new JsonObject
        {
            ["revoked_count"] = result.RevokedCount,
            ["revoked_at"] = Http.Time(result.RevokedAt),
            ["owner_notified"] = result.OwnerNotified,
        });
    }

    private static async Task<IResult> RolesAsync(HttpContext http, IIdentityStore store, IDirectoryQueries queries, OfficerAccessService access)
    {
        var (page, size) = Http.Paging(http);
        var roles = await store.ListRolesAsync(http.RequestAborted).ConfigureAwait(false);
        var counts = await queries.ActiveOfficerCountByRoleAsync(access.Today, http.RequestAborted).ConfigureAwait(false);
        var items = new JsonArray([.. roles.Skip((page - 1) * size).Take(size).Select(r => (JsonNode?)new JsonObject
        {
            ["code"] = r.Role.Code,
            ["name"] = r.Role.Name,
            ["description"] = r.Role.Description,
            ["can_view_case_content"] = r.Role.CanViewCaseContent,
            ["requires_data_scope"] = r.Role.RequiresDataScope,
            ["is_system"] = r.Role.IsSystem,
            ["active_officer_count"] = counts.GetValueOrDefault(r.Role.Code),
            ["permissions"] = Http.Array(r.PermissionCodes),
        })]);
        return Http.Page(items, page, size, roles.Count);
    }

    private static async Task<IResult> BranchesAsync(HttpContext http, IIdentityStore store, OfficerAccessService access)
    {
        var (page, size) = Http.Paging(http);
        var (branches, total) = await store.ListBranchesAsync(access.Today, page, size, http.RequestAborted).ConfigureAwait(false);
        var items = new JsonArray([.. branches.Select(b =>
        {
            var o = Mappers.BranchRef(b.Branch);
            o["region_no"] = b.Branch.RegionNo;
            o["address"] = b.Branch.Address;
            o["phone"] = b.Branch.Phone;
            o["email"] = b.Branch.Email;
            o["is_active"] = b.Branch.IsActive;
            o["admin_unit_codes"] = Http.Array(b.AdminUnitCodes);
            return (JsonNode?)o;
        })]);
        return Http.Page(items, page, size, total);
    }

    private static async Task<IResult> ListUsersAsync(HttpContext http, OfficerAccountService accounts, IIdentityStore store)
    {
        // Chỉ tài khoản cán bộ (bảng identity.officer), lọc phạm vi ở tầng truy vấn; công dân không nằm trong danh sách
        // quản trị (ràng buộc 9).
        var (page, size) = Http.Paging(http);
        var filter = new OfficerListFilter(
            Http.QueryString(http, "q"),
            Http.QueryList(http, "account_status")?.Select(v => Http.Enum<AccountStatus>(v, "account_status")!.Value).ToList(),
            Http.QueryList(http, "role_code"),
            Http.QueryUuid(http, "registry_branch_id"),
            Http.QueryBool(http, "access_review_overdue"));
        var result = await accounts.ListAsync(RequestContext.Officer(http), filter, page, size, http.RequestAborted).ConfigureAwait(false);
        var branches = new Dictionary<Guid, RegistryBranch?>();
        foreach (var branchId in result.Items.Select(i => i.Officer.RegistryBranchId).OfType<Guid>().Distinct())
        {
            branches[branchId] = await store.FindBranchAsync(branchId, http.RequestAborted).ConfigureAwait(false);
        }

        var statusCounts = new JsonObject();
        foreach (var (status, count) in result.Stats.StatusCounts.OrderBy(p => p.Key))
        {
            statusCounts[EnumText.Of(status)] = count;
        }

        return Http.Page(
            new JsonArray([.. result.Items.Select(i => (JsonNode?)Mappers.Officer(
                i.Officer, i.RoleCodes, i.Officer.RegistryBranchId is { } b ? branches.GetValueOrDefault(b) : null))]),
            page,
            size,
            result.Total,
            new JsonObject { ["status_counts"] = statusCounts, ["access_review_overdue_count"] = result.Stats.AccessReviewOverdueCount });
    }

    private static async Task<IResult> ListAccessReviewsAsync(HttpContext http, AccessReviewService reviews)
    {
        var (page, size) = Http.Paging(http);
        var (items, total) = await reviews.ListAsync(RequestContext.Officer(http), Http.QueryString(http, "status"), page, size, http.RequestAborted)
            .ConfigureAwait(false);
        return Http.Page(new JsonArray([.. items.Select(i => (JsonNode?)Mappers.AccessReview(i))]), page, size, total);
    }

    private static async Task<IResult> OpenAccessReviewAsync(HttpContext http, AccessReviewService reviews)
    {
        // AccessReviewCreate: additionalProperties false.
        var body = Http.Only(await Http.BodyAsync(http).ConfigureAwait(false), "scope_kind", "registry_branch_id", "due_date", "note");
        var view = await reviews.OpenAsync(
            RequestContext.Officer(http),
            new OpenAccessReviewCommand(Http.Str(body, "scope_kind"), Http.Uuid(body, "registry_branch_id"), Http.Date(body, "due_date"), Http.Str(body, "note")),
            http.RequestAborted).ConfigureAwait(false);
        return Http.Data(Mappers.AccessReview(view), StatusCodes.Status201Created);
    }

    private static async Task<IResult> CloseAccessReviewAsync(HttpContext http, Guid id, AccessReviewService reviews)
    {
        var version = Http.IfMatch(http);
        var body = Http.Only(await Http.BodyAsync(http).ConfigureAwait(false), "note");
        var view = await reviews.CloseAsync(RequestContext.Officer(http), id, version, Http.Str(body, "note"), http.RequestAborted).ConfigureAwait(false);
        return Http.Data(Mappers.AccessReview(view), etagVersion: view.Review.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static async Task<IResult> MarkAccessReviewAsync(HttpContext http, Guid id, AccessReviewService reviews)
    {
        var body = Http.Only(await Http.BodyAsync(http).ConfigureAwait(false), "access_review_id", "outcome", "note");
        var marked = await reviews.MarkAsync(
            RequestContext.Officer(http),
            id,
            new MarkAccessReviewCommand(Http.Uuid(body, "access_review_id"), Http.Str(body, "outcome"), Http.Str(body, "note")),
            http.RequestAborted).ConfigureAwait(false);
        return Http.Data(new JsonObject
        {
            ["officer_id"] = marked.OfficerId,
            ["last_access_review_at"] = Http.Day(marked.LastAccessReviewAt),
            ["access_review_id"] = marked.AccessReviewId,
        });
    }

    private static async Task<IResult> CreateUserAsync(HttpContext http, OfficerAccountService accounts, IdempotencyGuard idempotency)
    {
        var body = Http.Only(
            await Http.BodyAsync(http).ConfigureAwait(false),
            "username", "full_name", "email", "phone", "registry_branch_id", "unit_name", "account_valid_to", "roles", "data_scopes", "reason");
        // Idempotency-Key bắt buộc (docs/04 mục 1.6, task T2.C3): bấm hai lần không tạo hai tài khoản.
        var key = IdempotencyGuard.RequireKey(http);
        var scope = $"create-officer:{RequestContext.Officer(http).Officer.Id:N}";
        if (await idempotency.ReplayAsync(http, scope, key, body, StatusCodes.Status201Created).ConfigureAwait(false) is { } replay)
        {
            return replay;
        }

        var command = new CreateOfficerCommand(
            Http.Str(body, "username"),
            Http.Str(body, "full_name"),
            Http.Str(body, "email"),
            Http.Str(body, "phone"),
            Http.Uuid(body, "registry_branch_id"),
            Http.Str(body, "unit_name"),
            Http.Date(body, "account_valid_to"),
            Http.Strings(body, "roles"),
            Scopes(body),
            Http.Str(body, "reason"));
        var created = await accounts.CreateAsync(RequestContext.Officer(http), command, http.RequestAborted).ConfigureAwait(false);
        var data = Mappers.Officer(created.Officer, created.Roles);
        // Mật khẩu tạm trả một lần trong phản hồi này, không lưu, không ghi nhật ký (QT-AU23).
        data["one_time_password"] = created.OneTimePassword;
        data["must_change_on_first_login"] = true;
        // true ở lần xử lý đầu; bản phát lại lưu false và không có mật khẩu (OfficerAccountCreateResult).
        data["one_time_password_redelivered"] = true;
        if (created.OneTimePasswordExpiresAt is { } createdExpiry)
        {
            data["one_time_password_expires_at"] = Http.Time(createdExpiry);
        }

        await idempotency.StoreAsync(http, scope, key, body, data, IdempotencyGuard.OneTimePasswordFields).ConfigureAwait(false);

        return Http.Data(data, StatusCodes.Status201Created, created.Officer.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static async Task<IResult> GetUserAsync(HttpContext http, Guid id, OfficerAccountService accounts, IIdentityStore store)
    {
        var (officer, roles) = await accounts.GetAsync(RequestContext.Officer(http), id, http.RequestAborted).ConfigureAwait(false);
        var branch = officer.RegistryBranchId is { } b ? await store.FindBranchAsync(b, http.RequestAborted).ConfigureAwait(false) : null;
        return Http.Data(Mappers.Officer(officer, roles, branch), etagVersion: officer.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static async Task<IResult> UpdateUserAsync(HttpContext http, Guid id, OfficerAccountService accounts)
    {
        var version = Http.IfMatch(http);
        var body = Http.Only(
            await Http.BodyAsync(http).ConfigureAwait(false),
            "full_name", "email", "phone", "registry_branch_id", "unit_name", "account_valid_to", "roles", "data_scopes", "reason");
        if (body.Count < 2)
        {
            // OfficerAccountUpdate: minProperties 2 (reason và ít nhất một trường thay đổi).
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "min_properties")]);
        }

        RejectNullOrEmpty(body, "email", "unit_name");

        var command = new UpdateOfficerCommand(
            Http.Str(body, "full_name"),
            Http.Str(body, "email"),
            Http.Str(body, "phone"),
            Http.Uuid(body, "registry_branch_id"),
            Http.Str(body, "unit_name"),
            Http.Date(body, "account_valid_to"),
            Http.Strings(body, "roles"),
            Scopes(body),
            Http.Str(body, "reason"));
        var (officer, roles) = await accounts.UpdateAsync(RequestContext.Officer(http), id, version, command, http.RequestAborted).ConfigureAwait(false);
        return Http.Data(Mappers.Officer(officer, roles), etagVersion: officer.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static async Task<IResult> LockAsync(HttpContext http, Guid id, OfficerAccountService accounts)
    {
        var version = Http.IfMatch(http);
        var body = Http.Only(await Http.BodyAsync(http).ConfigureAwait(false), "reason");
        var result = await accounts.LockAsync(RequestContext.Officer(http), id, version, Http.Str(body, "reason"), http.RequestAborted).ConfigureAwait(false);
        return StatusResult(result);
    }

    private static async Task<IResult> UnlockAsync(HttpContext http, Guid id, OfficerAccountService accounts)
    {
        var version = Http.IfMatch(http);
        var body = Http.Only(await Http.BodyAsync(http).ConfigureAwait(false), "reason");
        var result = await accounts.UnlockAsync(RequestContext.Officer(http), id, version, Http.Str(body, "reason"), http.RequestAborted).ConfigureAwait(false);
        return StatusResult(result);
    }

    private static async Task<IResult> ResetPasswordAsync(HttpContext http, Guid id, OfficerAccountService accounts, IdempotencyGuard idempotency)
    {
        var key = IdempotencyGuard.RequireKey(http);
        var body = await Http.BodyAsync(http).ConfigureAwait(false);
        var scope = $"reset-password:{RequestContext.Officer(http).Officer.Id:N}:{id:N}";
        if (await idempotency.ReplayAsync(http, scope, key, body).ConfigureAwait(false) is { } replay)
        {
            return replay;
        }

        var result = await accounts.ResetPasswordAsync(RequestContext.Officer(http), id, Http.Str(body, "reason"), http.RequestAborted).ConfigureAwait(false);
        var data = new JsonObject
        {
            ["officer_id"] = result.OfficerId,
            ["one_time_password"] = result.OneTimePassword,
            ["must_change_on_first_login"] = true,
            ["one_time_password_redelivered"] = true,
            ["sessions_revoked"] = result.SessionsRevoked,
        };
        if (result.ExpiresAt is { } expiry)
        {
            // CẦN CHỐT: T2.2-OTP-EXPIRY — chỉ trả khi đã cấu hình thời hạn.
            data["one_time_password_expires_at"] = Http.Time(expiry);
        }

        await idempotency.StoreAsync(http, scope, key, body, data, IdempotencyGuard.OneTimePasswordFields).ConfigureAwait(false);
        return Http.Data(data);
    }

    private static async Task<IResult> ResetSecondFactorAsync(HttpContext http, Guid id, OfficerAccountService accounts, IdempotencyGuard idempotency)
    {
        var key = IdempotencyGuard.RequireKey(http);
        var body = await Http.BodyAsync(http).ConfigureAwait(false);
        var scope = $"second-factor-reset:{RequestContext.Officer(http).Officer.Id:N}:{id:N}";
        if (await idempotency.ReplayAsync(http, scope, key, body).ConfigureAwait(false) is { } replay)
        {
            return replay;
        }

        var result = await accounts.ResetSecondFactorAsync(
            RequestContext.Officer(http), id, Http.Str(body, "reason"), Http.Uuid(body, "approved_by_officer_id"), http.RequestAborted).ConfigureAwait(false);
        var data = new JsonObject
        {
            ["officer_id"] = result.OfficerId,
            ["sessions_revoked"] = result.SessionsRevoked,
            ["credentials_removed"] = result.CredentialsRemoved,
        };
        await idempotency.StoreAsync(http, scope, key, body, data).ConfigureAwait(false);
        return Http.Data(data);
    }

    private static async Task<IResult> AssignCaseTypesAsync(HttpContext http, Guid id, OfficerAccountService accounts)
    {
        var version = Http.IfMatch(http);
        var body = await Http.BodyAsync(http).ConfigureAwait(false);
        var (officer, types) = await accounts.SetAssignedCaseTypesAsync(
                RequestContext.Officer(http), id, version, Http.Enums<CaseType>(body, "assigned_case_types"), Http.Str(body, "change_note"), http.RequestAborted)
            .ConfigureAwait(false);
        return Http.Data(
            new JsonObject
            {
                ["officer_id"] = officer.Id,
                ["assigned_case_types"] = Http.Array(types.Select(EnumText.Of)),
                ["version"] = officer.Version,
            },
            etagVersion: officer.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static IResult SessionPage(IReadOnlyList<OfficerSession> sessions, string currentSid, int page, int size) =>
        Http.Page(
            new JsonArray([.. sessions.Skip((page - 1) * size).Take(size).Select(s => (JsonNode?)Mappers.Session(s, currentSid))]),
            page,
            size,
            sessions.Count);

    private static string? ReasonOf(JsonObject body) => body["reason"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>OfficerAccountStatusResult kèm ETag phiên bản mới.</summary>
    private static IResult StatusResult(OfficerStatusChanged result) => Http.Data(
        new JsonObject
        {
            ["officer_id"] = result.Officer.Id,
            ["account_status"] = EnumText.Of(result.Officer.AccountStatus),
            ["sessions_revoked"] = result.SessionsRevoked,
            ["version"] = result.Officer.Version,
        },
        etagVersion: result.Officer.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Trường gửi lên mà là null hoặc chuỗi rỗng: VALIDATION_FAILED (cột NOT NULL, task T2.C3).</summary>
    private static void RejectNullOrEmpty(JsonObject body, params string[] fields)
    {
        foreach (var field in fields)
        {
            if (body.ContainsKey(field) && string.IsNullOrWhiteSpace(Http.Str(body, field)))
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, "required")]);
            }
        }
    }

    private static string ScopeKindOf(OfficerAccess access)
    {
        // Một giá trị cho giao diện: rộng nhất trong các dòng phạm vi đang hiệu lực.
        foreach (var kind in new[] { ScopeKinds.City, ScopeKinds.Branch, ScopeKinds.AdminUnit })
        {
            if (access.Scopes.Any(s => s.ScopeKind == kind))
            {
                return kind;
            }
        }

        return ScopeKinds.Self;
    }

    private static List<ScopeInput>? Scopes(JsonObject body)
    {
        if (body["data_scopes"] is null)
        {
            return null;
        }

        if (body["data_scopes"] is not JsonArray array)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("data_scopes", "invalid")]);
        }

        return array.Select(n => n is JsonObject o
                ? new ScopeInput(Http.Str(Http.Only(o, "scope_kind", "admin_unit_code", "registry_branch_id", "allow_personal_data"), "scope_kind") ?? string.Empty, Http.Str(o, "admin_unit_code"), Http.Uuid(o, "registry_branch_id"), Http.Bool(o, "allow_personal_data") ?? true)
                : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("data_scopes", "invalid")]))
            .ToList();
    }
}
