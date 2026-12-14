using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Time;
using Identity.Domain;

namespace Identity.Application;

/// <summary>Thân POST /admin/privacy-requests/{id}/assign.</summary>
public sealed record AssignPrivacyRequestCommand(Guid? AssignedOfficerId, string? Note, int? ExpectedVersion);

/// <summary>Thân POST /admin/privacy-requests/{id}/respond.</summary>
public sealed record RespondPrivacyRequestCommand(string? ResponseText, string? ResponseDocumentKey, int? ExpectedVersion);

/// <summary>Thân POST /admin/privacy-requests/{id}/refuse.</summary>
public sealed record RefusePrivacyRequestCommand(string? RefusalLegalBasis, string? ResponseText, string? ResponseDocumentKey, int? ExpectedVersion);

/// <summary>
/// Xử lý yêu cầu của chủ thể dữ liệu ở cổng quản trị (docs/04 mục 3.21, docs/06 mục 2.7, docs/09 mục 9.11). Kiểm quyền
/// chi tiết trong service, phạm vi ở tầng truy vấn:
/// <list type="bullet">
/// <item>privacy.request.list (lãnh đạo đơn vị): yêu cầu có địa bàn trong phạm vi; phân công.</item>
/// <item>privacy.request.handle: lãnh đạo trong phạm vi; cán bộ xác thực chỉ yêu cầu được phân công cho mình.</item>
/// <item>privacy.request.refuse (lãnh đạo): từ chối yêu cầu xoá vì thuộc diện lưu trữ nhà nước, bắt buộc căn cứ.</item>
/// <item>Quản trị hệ thống không đọc được yêu cầu của người cụ thể (ràng buộc 9, AC-008a) dù vai trò có mã quyền gì.</item>
/// </list>
/// Mỗi lượt xem chi tiết ghi data_subject_request_action personal_data_viewed và audit nhóm data_access nêu chủ thể được
/// xem (AC-009). Trả lời và từ chối là quyết định hành chính: ghi kiểm toán kèm người quyết định và bản ghi ghi mốc
/// (ràng buộc 6), cùng giao dịch với thay đổi.
/// </summary>
public sealed class PrivacyRequestHandlingService(
    IIdentityStore store,
    IPrivacyRequestStore requests,
    OfficerAccessService accessService,
    ISystemSettings settings,
    TimeProvider time)
{
    /// <summary>Danh sách yêu cầu trong phạm vi, hạn gần nhất trước.</summary>
    public async Task<(IReadOnlyList<PrivacyRequestView> Items, int Total)> ListAsync(
        OfficerPrincipal principal, PrivacyRequestFilter filter, int page, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(filter);
        var scope = ScopeOf(principal);
        var now = time.GetUtcNow();
        var (items, total) = await requests.ListAsync(scope, filter, now, page, pageSize, cancellationToken).ConfigureAwait(false);
        store.RecordAudit(
            Audit(principal, AuditCategory.DataAccess, "privacy.request.list", "Xem danh sách yêu cầu của chủ thể dữ liệu", null, new JsonObject
            {
                ["assigned_only"] = scope.AssignedOnly,
                ["request_type"] = new JsonArray([.. (filter.Types ?? []).Select(t => (JsonNode?)EnumText.Of(t))]),
                ["status"] = new JsonArray([.. (filter.Statuses ?? []).Select(s => (JsonNode?)EnumText.Of(s))]),
                ["overdue"] = filter.Overdue,
                ["page"] = page,
                ["result_count"] = items.Count,
            }),
            principal.Actor,
            principal.Meta.RequestId,
            now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return (await ViewsAsync(items, now, cancellationToken).ConfigureAwait(false), total);
    }

    /// <summary>
    /// Chi tiết một yêu cầu (privacy.request.handle). Ngoài phạm vi trả NOT_FOUND. Ghi personal_data_viewed kèm chủ thể
    /// (AC-009); cán bộ được phân công mở lần đầu thì yêu cầu chuyển processing.
    /// </summary>
    public async Task<PrivacyRequestView> GetAsync(OfficerPrincipal principal, Guid requestId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        RequirePermission(principal, Permissions.PrivacyRequestHandle);
        var request = await LoadVisibleAsync(principal, requestId, null, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        request.StartProcessing(principal.Officer.Id);
        var action = NewAction(request, DataSubjectRequestActionCode.PersonalDataViewed, principal, now, null);
        action.AuditLogId = store.RecordAudit(
            SubjectAudit(principal, request, AuditCategory.DataAccess, "privacy.request.view", "Xem yêu cầu và dữ liệu của chủ thể dữ liệu", new JsonObject
            {
                ["request_id"] = request.Id.ToString("D"),
                ["request_code"] = request.RequestCode,
            }),
            principal.Actor,
            principal.Meta.RequestId,
            now);
        requests.AddAction(action);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return await ViewAsync(request, now, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Phân công (privacy.request.list, theo docs/04 mục 3.21). Người được giao phải đang hoạt động, có
    /// privacy.request.handle, không phải quản trị hệ thống, và có phạm vi chứa địa bàn của yêu cầu.
    /// </summary>
    public async Task<PrivacyRequestView> AssignAsync(OfficerPrincipal principal, Guid requestId, AssignPrivacyRequestCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(command);
        RequirePermission(principal, Permissions.PrivacyRequestList);
        if (command.AssignedOfficerId is not { } assigneeId)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("assigned_officer_id", "required")]);
        }

        var request = await LoadVisibleAsync(principal, requestId, command.ExpectedVersion, cancellationToken, requireScope: true).ConfigureAwait(false);
        EnsureOpen(request);
        var assignee = await store.FindOfficerAsync(assigneeId, cancellationToken).ConfigureAwait(false);
        var assigneeAccess = assignee is null ? null : await accessService.BuildAsync(assignee, cancellationToken).ConfigureAwait(false);
        if (assignee is null || assigneeAccess is null || !CanHandle(assigneeAccess) || !assigneeAccess.Covers(request.AdminUnitCode))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("assigned_officer_id", "not_eligible")]);
        }

        var now = time.GetUtcNow();
        var reassigned = request.Assign(assignee.Id, principal.Officer.Id, now);
        var note = string.IsNullOrWhiteSpace(command.Note) ? null : command.Note.Trim();
        var action = NewAction(
            request, reassigned ? DataSubjectRequestActionCode.Reassigned : DataSubjectRequestActionCode.Assigned, principal, now, note);
        action.AuditLogId = store.RecordAudit(
            Audit(principal, AuditCategory.DataEdit, "privacy.request.assign", reassigned ? "Phân công lại yêu cầu của chủ thể dữ liệu" : "Phân công yêu cầu của chủ thể dữ liệu", request, new JsonObject
            {
                ["request_code"] = request.RequestCode,
                ["assigned_officer_id"] = assignee.Id.ToString("D"),
                ["reassigned"] = reassigned,
                ["has_note"] = note is not null,
            }),
            principal.Actor,
            principal.Meta.RequestId,
            now);
        requests.AddAction(action);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return await ViewAsync(request, now, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Trả lời (privacy.request.handle): lãnh đạo trong phạm vi, hoặc cán bộ được phân công.</summary>
    public async Task<PrivacyRequestView> RespondAsync(OfficerPrincipal principal, Guid requestId, RespondPrivacyRequestCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(command);
        RequirePermission(principal, Permissions.PrivacyRequestHandle);
        var text = RequireText(command.ResponseText, "response_text");
        var request = await LoadVisibleAsync(principal, requestId, command.ExpectedVersion, cancellationToken).ConfigureAwait(false);
        EnsureOpen(request);
        var now = time.GetUtcNow();
        request.Answer(principal.Officer.Id, text, Blank(command.ResponseDocumentKey), now);
        RecordDecision(principal, request, DataSubjectRequestActionCode.Answered, "privacy.request.answer", "Trả lời yêu cầu của chủ thể dữ liệu", now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return await ViewAsync(request, now, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Từ chối yêu cầu xoá vì thuộc diện lưu trữ nhà nước (privacy.request.refuse, QT-PR7). Bắt buộc căn cứ pháp lý và
    /// văn bản trả lời. CẦN CHỐT: T4.2-DSR-REFUSAL-TEMPLATE — căn cứ là chữ tự do vì chưa có danh mục căn cứ từ chối của
    /// nhóm này (ràng buộc 7 nói về hồ sơ giao dịch).
    /// </summary>
    public async Task<PrivacyRequestView> RefuseAsync(OfficerPrincipal principal, Guid requestId, RefusePrivacyRequestCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(command);
        RequirePermission(principal, Permissions.PrivacyRequestRefuse);
        var errors = new List<ErrorDetail>();
        if (string.IsNullOrWhiteSpace(command.RefusalLegalBasis))
        {
            errors.Add(new ErrorDetail("refusal_legal_basis", "required"));
        }

        if (string.IsNullOrWhiteSpace(command.ResponseText))
        {
            errors.Add(new ErrorDetail("response_text", "required"));
        }

        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        var request = await LoadVisibleAsync(principal, requestId, command.ExpectedVersion, cancellationToken, requireScope: true).ConfigureAwait(false);
        EnsureOpen(request);
        if (request.RequestType != DataSubjectRequestType.Deletion)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("request_type", "refuse_only_deletion")]);
        }

        var now = time.GetUtcNow();
        request.Refuse(principal.Officer.Id, command.RefusalLegalBasis!.Trim(), command.ResponseText!.Trim(), Blank(command.ResponseDocumentKey), now);
        RecordDecision(principal, request, DataSubjectRequestActionCode.Refused, "privacy.request.refuse", "Từ chối yêu cầu xoá dữ liệu vì thuộc diện lưu trữ nhà nước", now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return await ViewAsync(request, now, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Phạm vi đọc của người gọi; không có quyền nào của nhóm thì PERMISSION_DENIED.</summary>
    internal static PrivacyRequestScope ScopeOf(OfficerPrincipal principal)
    {
        var access = principal.Access;
        DenySystemAdmin(access);
        if (access.Has(Permissions.PrivacyRequestList))
        {
            return new PrivacyRequestScope(access.IsCityWide, access.EffectiveAdminUnitCodes, principal.Officer.Id, false);
        }

        // CẦN CHỐT: T4.2-DSR-VERIF-LIST — docs/06 mục 2.7 không cấp privacy.request.list cho cán bộ xác thực nhưng màn
        // A-17 cho họ thấy yêu cầu "theo phân công": người chỉ có privacy.request.handle thấy đúng yêu cầu giao cho mình.
        if (access.Has(Permissions.PrivacyRequestHandle))
        {
            return new PrivacyRequestScope(false, [], principal.Officer.Id, true);
        }

        throw new GdddException(ErrorCodes.PermissionDenied);
    }

    private static bool CanHandle(OfficerAccess access) =>
        access.AccountStatus == AccountStatus.Active
        && access.Has(Permissions.PrivacyRequestHandle)
        && !access.RoleCodes.Contains(RoleCodes.SystemAdmin, StringComparer.Ordinal);

    private static void DenySystemAdmin(OfficerAccess access)
    {
        // Ràng buộc 9, AC-008a: quản trị hệ thống không xem yêu cầu của người cụ thể, kể cả khi dữ liệu vai trò bị sửa.
        if (access.RoleCodes.Contains(RoleCodes.SystemAdmin, StringComparer.Ordinal))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }
    }

    /// <summary>
    /// Yêu cầu mà người gọi được thao tác: lãnh đạo (privacy.request.list) khi địa bàn trong phạm vi; ngoài ra chỉ yêu
    /// cầu giao cho chính mình (trừ khi <paramref name="requireScope"/>). Không thấy thì NOT_FOUND như không tồn tại.
    /// </summary>
    private async Task<DataSubjectRequest> LoadVisibleAsync(
        OfficerPrincipal principal, Guid requestId, int? expectedVersion, CancellationToken cancellationToken, bool requireScope = false)
    {
        var access = principal.Access;
        DenySystemAdmin(access);
        var request = await requests.FindAsync(requestId, cancellationToken).ConfigureAwait(false);
        var inScope = request is not null && access.Has(Permissions.PrivacyRequestList) && access.Covers(request.AdminUnitCode);
        var assignedToSelf = request is not null && !requireScope && request.AssignedOfficerId == principal.Officer.Id;
        if (request is null || !(inScope || assignedToSelf))
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        if (expectedVersion is { } v && v != request.Version)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion);
        }

        return request;
    }

    private void RecordDecision(
        OfficerPrincipal principal, DataSubjectRequest request, DataSubjectRequestActionCode code, string actionCode, string label, DateTimeOffset now)
    {
        var action = NewAction(request, code, principal, now, null);
        var record = new JsonObject
        {
            ["action_id"] = action.Id.ToString("D"),
            ["action_code"] = EnumText.Of(code),
            ["request_id"] = request.Id.ToString("D"),
            ["request_code"] = request.RequestCode,
            ["request_type"] = EnumText.Of(request.RequestType),
            ["status"] = EnumText.Of(request.Status),
            ["received_at"] = VietnamTime.ToUtcRfc3339(request.ReceivedAt),
            ["due_at"] = VietnamTime.ToUtcRfc3339(request.DueAt),
            ["answered_at"] = VietnamTime.ToUtcRfc3339(request.AnsweredAt!.Value),
            ["answered_by_officer_id"] = principal.Officer.Id.ToString("D"),
            ["response_text_sha256"] = LedgerHash.OfText(request.ResponseText),
            ["refusal_legal_basis"] = request.RefusalLegalBasis,
            ["response_document_key"] = request.ResponseDocumentKey,
        };
        var entry = SubjectAudit(principal, request, AuditCategory.DataEdit, actionCode, label, new JsonObject
        {
            ["request_id"] = request.Id.ToString("D"),
            ["request_code"] = request.RequestCode,
            ["request_type"] = EnumText.Of(request.RequestType),
            ["status_after"] = EnumText.Of(request.Status),
            ["due_at"] = VietnamTime.ToUtcRfc3339(request.DueAt),
            ["answered_after_due"] = request.AnsweredAt > request.DueAt,
            ["refusal_legal_basis"] = request.RefusalLegalBasis,
        }) with
        {
            // Ràng buộc 6: trả lời, từ chối yêu cầu của chủ thể dữ liệu là quyết định hành chính, ghi mốc. Bản ghi nguồn là
            // dòng data_subject_request_action của quyết định (bảng bất biến).
            // CẦN CHỐT: T4.2-DSR-LEDGER-TYPE — enum ledger_record_type (danh sách đóng, docs/09 mục 9.6) chưa có loại
            // riêng cho nhóm này; tạm dùng legal_data_change (ghi mốc tức thời).
            LedgerRecord = new LedgerRecord(LedgerRecordType.LegalDataChange, action.Id, "data_subject_request_action", LedgerHash.Of(record)),
        };
        action.AuditLogId = store.RecordAudit(entry, principal.Actor, principal.Meta.RequestId, now);
        requests.AddAction(action);
    }

    private static DataSubjectRequestAction NewAction(
        DataSubjectRequest request, DataSubjectRequestActionCode code, OfficerPrincipal principal, DateTimeOffset now, string? note) => new()
        {
            Id = Guid.CreateVersion7(),
            RequestId = request.Id,
            ActionCode = code,
            OccurredAt = now,
            OfficerId = principal.Officer.Id,
            OfficerLabel = principal.Actor.Label,
            Note = note,
        };

    private static AuditEntry Audit(
        OfficerPrincipal principal, AuditCategory category, string code, string label, DataSubjectRequest? request, JsonObject details) => new()
        {
            Category = category,
            ActionCode = code,
            ActionLabel = label,
            ActorRoleCode = principal.Access.PrimaryRole,
            TargetType = "data_subject_request",
            TargetId = request?.Id,
            TargetLabel = request?.RequestCode,
            AdminUnitCode = request?.AdminUnitCode,
            ClientIp = principal.Meta.ClientIp,
            UserAgent = principal.Meta.UserAgent,
            SessionId = principal.Meta.SessionId,
            IsSensitive = true,
            Details = details,
        };

    /// <summary>Bản ghi kiểm toán nêu chủ thể dữ liệu (target là công dân, AC-009).</summary>
    private static AuditEntry SubjectAudit(
        OfficerPrincipal principal, DataSubjectRequest request, AuditCategory category, string code, string label, JsonObject details) =>
        Audit(principal, category, code, label, request, details) with
        {
            TargetType = request.CitizenId is null ? "organization" : "citizen",
            TargetId = request.CitizenId ?? request.OrganizationId,
            TargetLabel = request.RequestCode,
        };

    private async Task<IReadOnlyList<PrivacyRequestView>> ViewsAsync(IReadOnlyList<DataSubjectRequest> items, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var reminder = await settings.PrivacyRequestReminderHoursAsync(cancellationToken).ConfigureAwait(false);
        var names = new Dictionary<Guid, AssignedOfficerName?>();
        foreach (var id in items.Select(i => i.AssignedOfficerId).OfType<Guid>().Distinct())
        {
            names[id] = await NameAsync(id, cancellationToken).ConfigureAwait(false);
        }

        return items.Select(r => new PrivacyRequestView(r, reminder, r.AssignedOfficerId is { } a ? names.GetValueOrDefault(a) : null, now)).ToList();
    }

    private async Task<PrivacyRequestView> ViewAsync(DataSubjectRequest request, DateTimeOffset now, CancellationToken cancellationToken) =>
        (await ViewsAsync([request], now, cancellationToken).ConfigureAwait(false))[0];

    private async Task<AssignedOfficerName?> NameAsync(Guid officerId, CancellationToken cancellationToken) =>
        await store.FindOfficerAsync(officerId, cancellationToken).ConfigureAwait(false) is { } o ? new AssignedOfficerName(o.Id, o.FullName, o.UnitName) : null;

    private static void EnsureOpen(DataSubjectRequest request)
    {
        if (!request.IsOpen)
        {
            // Cần sửa hợp đồng: chưa có mã lỗi 422 riêng cho yêu cầu đã đóng.
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("status", "already_closed")]);
        }
    }

    private static void RequirePermission(OfficerPrincipal principal, string permission)
    {
        if (!principal.Access.Has(permission))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }
    }

    private static string RequireText(string? value, string field) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, "required")])
            : value.Trim();

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
