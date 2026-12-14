using System.Text.Json.Nodes;
using Identity.Application;
using Identity.Domain;

namespace Identity.Api.Endpoints;

/// <summary>Chuyển thực thể sang JSON theo lược đồ của identity-service.openapi.yaml.</summary>
internal static class Mappers
{
    /// <summary>common.yaml RegistryBranchRef.</summary>
    public static JsonObject BranchRef(RegistryBranch branch) => new()
    {
        ["id"] = branch.Id,
        ["branch_code"] = branch.BranchCode,
        ["name"] = branch.Name,
    };

    /// <summary>Một tài khoản cán bộ (danh sách và thân phản hồi tạo, sửa).</summary>
    public static JsonObject Officer(Officer officer, IReadOnlyList<string> roles, RegistryBranch? branch = null)
    {
        var o = OfficerCore(officer, roles);
        if (branch is not null)
        {
            // OfficerSelf.registry_branch (RegistryBranchRef).
            o["registry_branch"] = BranchRef(branch);
        }

        return o;
    }

    private static JsonObject OfficerCore(Officer officer, IReadOnlyList<string> roles) => new()
    {
        ["id"] = officer.Id,
        ["username"] = officer.Username,
        ["full_name"] = officer.FullName,
        ["email"] = officer.Email,
        ["phone"] = officer.Phone,
        ["unit_name"] = officer.UnitName,
        ["registry_branch_id"] = officer.RegistryBranchId,
        ["roles"] = Http.Array(roles),
        ["account_status"] = EnumText.Of(officer.AccountStatus),
        ["account_valid_to"] = Http.Day(officer.AccountValidTo),
        ["mfa_enabled"] = officer.MfaEnabled,
        ["last_login_at"] = Http.Time(officer.LastLoginAt),
        // OfficerSelf.last_access_review_at (task T2.C8): ngày, null khi chưa rà soát. Dữ liệu tài khoản, không phải hồ sơ.
        ["last_access_review_at"] = Http.Day(officer.LastAccessReviewAt),
        ["version"] = officer.Version,
    };

    /// <summary>AccessReview (task T2.C3).</summary>
    public static JsonObject AccessReview(AccessReviewView view)
    {
        var r = view.Review;
        var openedBy = OfficerRef(r.OpenedBy, view.OpenedBy);

        return new JsonObject
        {
            ["id"] = r.Id,
            ["scope_kind"] = r.ScopeKind,
            ["registry_branch"] = view.Branch is null ? null : BranchRef(view.Branch),
            ["status"] = r.Status,
            ["opened_by"] = openedBy,
            ["opened_at"] = Http.Time(r.OpenedAt),
            ["due_date"] = Http.Day(r.DueDate),
            ["closed_at"] = Http.Time(r.ClosedAt),
            ["closed_by"] = r.ClosedBy is { } closer ? OfficerRef(closer, view.ClosedBy) : null,
            ["note"] = r.Note,
            ["account_count"] = view.AccountCount,
            ["reviewed_count"] = view.ReviewedCount,
            ["version"] = r.Version,
        };
    }

    /// <summary>common.yaml OfficerRef: id, kèm họ tên và đơn vị khi tra được.</summary>
    private static JsonObject OfficerRef(Guid id, Officer? officer)
    {
        var o = new JsonObject { ["id"] = id };
        if (officer is not null)
        {
            o["full_name"] = officer.FullName;
            o["unit_name"] = officer.UnitName;
        }

        return o;
    }

    /// <summary>
    /// CitizenSession: không có token, IP chỉ ở dạng che. device_label luôn null (task T2.C5): API quản trị phiên của
    /// Keycloak không trả user agent, sàn không có bảng phiên công dân (CC-155); không tự suy từ nguồn khác.
    /// </summary>
    public static JsonObject CitizenSession(CitizenSessionInfo session, string? currentSid) => new()
    {
        ["sid"] = session.Sid,
        ["is_current"] = currentSid is not null && session.Sid == currentSid,
        ["device_label"] = null,
        ["client_ip_masked"] = session.ClientIpMasked,
        ["started_at"] = Http.Time(session.StartedAt),
        ["last_seen_at"] = Http.Time(session.LastSeenAt),
    };

    /// <summary>OfficerSession. Không chứa token, IP dạng rõ hay nội dung công việc (QT-SS6).</summary>
    public static JsonObject Session(OfficerSession session, string currentSid)
    {
        var o = new JsonObject
        {
            ["sid"] = session.Sid,
            ["is_current"] = session.Sid == currentSid,
            ["device_label"] = session.DeviceLabel,
            ["client_ip_masked"] = session.ClientIpMasked,
            ["started_at"] = Http.Time(session.StartedAt),
            ["last_seen_at"] = Http.Time(session.LastSeenAt),
            ["expires_at"] = Http.Time(session.ExpiresAt),
            ["needs_review"] = session.NeedsReview,
        };
        if (session.SecondFactorMethod is { } method)
        {
            o["second_factor_method"] = EnumText.Of(method);
        }

        return o;
    }

    /// <summary>Citizen. Định danh từ VNeID chỉ đọc, dữ liệu cá nhân ở dạng che.</summary>
    public static async Task<JsonObject> CitizenAsync(
        Citizen citizen, CitizenService service, IAdminUnitDirectory units, IIdentityStore store, CancellationToken cancellationToken)
    {
        var (email, dob) = await service.MasksAsync(citizen, cancellationToken).ConfigureAwait(false);
        var o = new JsonObject
        {
            ["citizen_id"] = citizen.Id,
            ["full_name"] = citizen.FullName,
            ["national_id_masked"] = citizen.NationalIdMasked,
            ["date_of_birth_masked"] = dob,
            ["identity_level"] = EnumText.Of(citizen.IdentityLevel),
            ["phone_masked"] = citizen.PhoneMasked,
            ["email_masked"] = email,
            ["notification_channels"] = Http.Array(citizen.NotificationChannels.Select(EnumText.Of)),
            ["notification_topics"] = Http.Array(citizen.NotificationTopics),
            ["has_personal_signature"] = citizen.HasPersonalSignature,
            ["onboarding_completed_at"] = Http.Time(citizen.OnboardingCompletedAt),
            ["version"] = citizen.Version,
        };
        if (citizen.ResidenceAdminUnitCode is { } code && await units.FindNameAsync(code, cancellationToken).ConfigureAwait(false) is { } name)
        {
            o["residence_admin_unit"] = new JsonObject { ["code"] = code, ["name"] = name };
        }

        if (citizen.RepresentedOrganizationId is { } orgId)
        {
            var org = await store.FindOrganizationAsync(orgId, cancellationToken).ConfigureAwait(false);
            o["represented_organization"] = org is null
                ? null
                : new JsonObject
                {
                    ["id"] = org.Id,
                    ["name"] = org.Name,
                    ["tax_code_masked"] = org.TaxCodeMasked,
                    ["org_identity_level"] = EnumText.Of(org.OrgIdentityLevel),
                };
        }
        else
        {
            o["represented_organization"] = null;
        }

        return o;
    }

    /// <summary>
    /// PrivacyRequest (docs/04 mục 3.21). deadline_hours, deadline_counts_calendar_hours đọc từ bản ghi (CSDL giữ cố định
    /// 72 và true). assigned_officer chỉ có khi đã phân công và người xem là cán bộ. related_case_id từ bản ghi,
    /// related_case_code lấy bằng gRPC lúc đọc (null khi không gọi được, QT-PR14). subject_full_name,
    /// subject_national_id_masked chỉ có ở /admin/privacy-requests** (<paramref name="officerView"/>); số định danh luôn
    /// ở dạng đã che.
    /// </summary>
    public static JsonObject PrivacyRequest(PrivacyRequestView view, bool officerView)
    {
        ArgumentNullException.ThrowIfNull(view);
        var r = view.Request;
        var o = new JsonObject
        {
            ["id"] = r.Id,
            ["request_code"] = r.RequestCode,
            ["request_type"] = EnumText.Of(r.RequestType),
            ["status"] = EnumText.Of(r.Status),
            ["subject_scope"] = r.SubjectScope,
            ["request_text"] = r.RequestText,
            ["related_case_id"] = r.RelatedCaseId,
            ["related_case_code"] = r.RelatedCaseId is null ? null : view.RelatedCaseCode,
            ["received_at"] = Http.Time(r.ReceivedAt),
            ["due_at"] = Http.Time(r.DueAt),
            ["due_basis"] = EnumText.Of(r.DueBasis),
            ["deadline_hours"] = (int)r.DeadlineHours,
            ["deadline_counts_calendar_hours"] = r.DeadlineCountsCalendarHours,
            ["reminder_before_hours"] = view.ReminderBeforeHours,
            ["answered_at"] = Http.Time(r.AnsweredAt),
            ["response_text"] = r.ResponseText,
            ["refusal_legal_basis"] = r.RefusalLegalBasis,
            ["is_overdue"] = r.IsOverdueAt(view.Now),
            ["version"] = r.Version,
        };
        if (officerView)
        {
            o["subject_full_name"] = view.Subject?.FullName;
            o["subject_national_id_masked"] = view.Subject?.NationalIdMasked;
        }

        if (view.AssignedOfficer is { } officer)
        {
            o["assigned_officer"] = new JsonObject { ["id"] = officer.Id, ["full_name"] = officer.FullName, ["unit_name"] = officer.UnitName };
        }

        return o;
    }

    /// <summary>Consent.</summary>
    public static JsonObject Consent(Consent consent) => new()
    {
        ["id"] = consent.Id,
        ["purpose"] = EnumText.Of(consent.Purpose),
        ["purpose_text"] = consent.PurposeText,
        ["is_mandatory"] = consent.IsMandatory,
        ["policy_version"] = consent.PolicyVersion,
        ["status"] = EnumText.Of(consent.Status),
        ["granted_at"] = Http.Time(consent.GrantedAt),
        ["withdrawn_at"] = Http.Time(consent.WithdrawnAt),
    };
}
