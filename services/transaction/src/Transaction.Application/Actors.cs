using System.Net;
using Gddd.Errors;
using Gddd.Outbox;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Mã quyền của nhóm hồ sơ giao dịch (docs/06 mục 2.1, 2.2).</summary>
public static class Permissions
{
    /// <summary>Xem danh sách hồ sơ.</summary>
    public const string CaseList = "case.list";

    /// <summary>Xem chi tiết hồ sơ.</summary>
    public const string CaseRead = "case.read";

    /// <summary>Tiếp nhận hồ sơ (bước 2).</summary>
    public const string CaseIntake = "case.intake";

    /// <summary>Nhận việc xác thực (bước 3).</summary>
    public const string CaseVerifyClaim = "case.verify.claim";

    /// <summary>Kết luận điều kiện Điều 55.</summary>
    public const string CaseEligibilityDecide = "case.eligibility.decide";

    /// <summary>Duyệt hồ sơ.</summary>
    public const string CaseApprove = "case.approve";

    /// <summary>Duyệt hồ sơ vượt ngưỡng giá trị.</summary>
    public const string CaseApproveDual = "case.approve.dual";

    /// <summary>Từ chối hồ sơ.</summary>
    public const string CaseReject = "case.reject";

    /// <summary>Yêu cầu bổ sung.</summary>
    public const string CaseRequestSupplement = "case.request_supplement";

    /// <summary>Chuyển cán bộ khác.</summary>
    public const string CaseReassign = "case.reassign";

    /// <summary>Phân công hàng loạt, cân đối tải (chỉ unit_leader, docs/06 mục 2.1).</summary>
    public const string CaseBulkAssign = "case.bulk_assign";

    /// <summary>Ghi chú nội bộ.</summary>
    public const string CaseInternalNote = "case.internal_note";

    /// <summary>Tạm dừng và gỡ tạm dừng.</summary>
    public const string CaseSuspend = "case.suspend";

    /// <summary>Bắt đầu và hoàn tất đăng ký biến động, bước 7 (identity V005; CẦN CHỐT: CC-198).</summary>
    public const string CaseRegister = "case.register";
}

/// <summary>Loại người gọi.</summary>
public enum ActorKind
{
    /// <summary>Chưa đặt.</summary>
    None,

    /// <summary>Cán bộ (realm officers).</summary>
    Officer,

    /// <summary>Công dân (realm citizens, VNeID).</summary>
    Citizen,

    /// <summary>Không đăng nhập.</summary>
    Public,

    /// <summary>Tiến trình nền hoặc lời gọi gRPC nội bộ.</summary>
    System,
}

/// <summary>Người gọi của yêu cầu hiện tại. Đặt một lần ở tầng Api (hoặc tiến trình nền), đọc ở Application.</summary>
public sealed class ActorContext
{
    private HashSet<string> _permissions = new(StringComparer.Ordinal);
    private HashSet<CaseType> _assignedCaseTypes = [];
    private IReadOnlyList<OfficerRoleGrant> _roleGrants = [];

    /// <summary>Loại.</summary>
    public ActorKind Kind { get; private set; }

    /// <summary>Mã cán bộ hoặc công dân.</summary>
    public Guid? Id { get; private set; }

    /// <summary>Vai trò của cán bộ.</summary>
    public IReadOnlyList<string> Roles { get; private set; } = [];

    /// <summary>Nhãn ghi vào sự kiện (không chứa dữ liệu cá nhân).</summary>
    public string Label { get; private set; } = "none";

    /// <summary>X-Request-Id.</summary>
    public string? RequestId { get; set; }

    /// <summary>IP nguồn.</summary>
    public IPAddress? ClientIp { get; set; }

    /// <summary>User-Agent.</summary>
    public string? UserAgent { get; set; }

    /// <summary>Claim sid của token (cán bộ: đã kiểm còn hiệu lực ở identity-service), ghi vào nhật ký kiểm toán.</summary>
    public string? SessionId { get; set; }

    /// <summary>Có mã quyền.</summary>
    public bool Has(string permission) => _permissions.Contains(permission);

    /// <summary>Có vai trò (role_code của identity-service).</summary>
    public bool HasRole(string roleCode) => Roles.Contains(roleCode, StringComparer.Ordinal);

    /// <summary>Mã quyền chặng 2 đã kiểm cho thao tác đang chạy (lần <see cref="Require"/> gần nhất), dùng chọn vai trò AC-060.</summary>
    public string? AuthorityPermission { get; private set; }

    /// <summary>
    /// Giá trị ghi vào actor_role_code (case_state_history, audit_log) theo docs/06 AC-060 (task T2.C10): cán bộ thì vai trò
    /// thẩm quyền của thao tác (<see cref="AuthorityRoles.Choose"/>); công dân <c>citizen</c>; tiến trình nền
    /// <c>service_account</c> (docs/06 mục 1.3).
    /// </summary>
    public string? ActorRoleCode => Kind switch
    {
        ActorKind.Officer => AuthorityPermission is { } permission ? AuthorityRoles.Choose(_roleGrants, permission) : null,
        // organization_rep khi nhân danh tổ chức (AC-060, task T2.C11): xem ActForOrganizationParty.
        ActorKind.Citizen => ActingOrganizationId is null ? AuthorityRoles.Citizen : AuthorityRoles.OrganizationRep,
        ActorKind.System => AuthorityRoles.ServiceAccount,
        _ => null,
    };

    /// <summary>Chặng 1: mã quyền. Không phải cán bộ hoặc thiếu quyền thì PERMISSION_DENIED.</summary>
    public void Require(string permission)
    {
        if (Kind != ActorKind.Officer || !Has(permission))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }

        AuthorityPermission = permission;
    }

    /// <summary>
    /// Chặng 2 (docs/06 mục 1, QT-AC10): hình thức giao dịch được giao, chỉ cho hành động quyết định.
    /// </summary>
    public void RequireCaseType(CaseType caseType)
    {
        if (!_assignedCaseTypes.Contains(caseType))
        {
            throw new GdddException(ErrorCodes.CaseTypeNotAssigned, details: [Errors.Detail("case_type", "not_assigned", EnumText.Of(caseType))]);
        }
    }

    /// <summary>Mã cán bộ; không phải cán bộ thì AUTH_REQUIRED.</summary>
    public Guid RequireOfficerId() =>
        Kind == ActorKind.Officer && Id is { } id ? id : throw new GdddException(ErrorCodes.AuthRequired);

    /// <summary>Mã công dân; không phải công dân thì AUTH_REQUIRED.</summary>
    public Guid RequireCitizenId() =>
        Kind == ActorKind.Citizen && Id is { } id ? id : throw new GdddException(ErrorCodes.AuthRequired);

    /// <summary>Họ tên cán bộ từ identity-service (BatchGetOfficerNames), chỉ dùng cho nhãn hiển thị; null khi chưa tra được.</summary>
    public string? OfficerFullName { get; private set; }

    /// <summary>Đặt họ tên cán bộ cho nhãn hiển thị (QT-AA1).</summary>
    public void SetOfficerFullName(string? fullName) =>
        OfficerFullName = Kind == ActorKind.Officer && !string.IsNullOrWhiteSpace(fullName) ? fullName.Trim() : null;

    /// <summary>
    /// Nhãn hiển thị ghi vào actor_label và actor.label (docs/04 QT-AA1): cán bộ "&lt;họ tên&gt; (&lt;tên vai trò thẩm quyền&gt;)",
    /// thiếu họ tên thì tên vai trò; hệ thống là tên tác vụ nền; công dân giữ dạng che (CẦN CHỐT: EV-03).
    /// <see cref="Label"/> vẫn là khoá kỹ thuật cho phạm vi idempotency, không ghi vào nhật ký.
    /// </summary>
    public string DisplayLabel => Kind switch
    {
        ActorKind.Officer => ActorLabels.Officer(OfficerFullName, ActorRoleCode ?? (Roles.Count == 1 ? Roles[0] : null)),
        _ => Label,
    };

    /// <summary>Tác nhân ghi vào vỏ sự kiện.</summary>
    public EventActor ToEventActor() => Kind switch
    {
        ActorKind.Officer when Id is { } id => EventActor.Officer(id, DisplayLabel),
        ActorKind.Citizen when Id is { } id => EventActor.Citizen(id, Label),
        ActorKind.System => EventActor.System(Label),
        _ => EventActor.Unknown(),
    };

    /// <summary>actor_kind của case_state_history.</summary>
    public string HistoryKind => Kind switch
    {
        ActorKind.Officer => "officer",
        ActorKind.Citizen => "citizen",
        _ => "system",
    };

    /// <summary>Đặt cán bộ khi không có mã quyền theo từng vai trò (vai trò thẩm quyền chỉ chọn được khi có đúng một vai trò).</summary>
    public void SetOfficer(Guid officerId, IEnumerable<string> roles, IEnumerable<string> permissions, IEnumerable<CaseType> assignedCaseTypes) =>
        SetOfficer(officerId, roles.Select(r => new OfficerRoleGrant(r, [])), permissions, assignedCaseTypes);

    /// <summary>Đặt cán bộ từ AccessService.GetOfficerAccessContext (OfficerRole.permission_codes, task T2.C10).</summary>
    public void SetOfficer(Guid officerId, IEnumerable<OfficerRoleGrant> roles, IEnumerable<string> permissions, IEnumerable<CaseType> assignedCaseTypes)
    {
        ArgumentNullException.ThrowIfNull(roles);
        EnsureUnset();
        Kind = ActorKind.Officer;
        Id = officerId;
        _roleGrants = [.. roles];
        Roles = [.. _roleGrants.Select(r => r.RoleCode).Order(StringComparer.Ordinal)];
        _permissions = new HashSet<string>(permissions, StringComparer.Ordinal);
        _assignedCaseTypes = [.. assignedCaseTypes];
        Label = "officer:" + officerId.ToString("D");
    }

    /// <summary>citizen.represented_organization_id của công dân (AccessService.ResolveCitizenBySubject, task T2.C11).</summary>
    public Guid? RepresentedOrganizationId { get; private set; }

    /// <summary>Tổ chức mà công dân đang nhân danh trong thao tác hiện tại (đã đối chiếu với case_party); null nếu không.</summary>
    public Guid? ActingOrganizationId { get; private set; }

    /// <summary>citizen.national_id_hash của công dân đang đăng nhập (ResolveCitizenBySubject); không ghi nhật ký.</summary>
    public byte[]? NationalIdHash { get; private set; }

    /// <summary>citizen.full_name từ dữ liệu VNeID (ResolveCitizenBySubject trường 5, T3.C3); không ghi nhật ký.</summary>
    public string? CitizenFullName { get; private set; }

    /// <summary>citizen.national_id_masked (ResolveCitizenBySubject trường 6, T3.C3).</summary>
    public string? CitizenNationalIdMasked { get; private set; }

    /// <summary>
    /// Họ tên và số định danh đã che của công dân đang đăng nhập (docs/04 QT-C2a, T3.C3): ghi vào dòng heir của người lập hồ
    /// sơ thừa kế. Chỉ đặt được sau <see cref="SetCitizen"/>.
    /// </summary>
    public void SetCitizenVneidData(string? fullName, string? nationalIdMasked)
    {
        if (Kind != ActorKind.Citizen)
        {
            throw new InvalidOperationException("Chỉ đặt dữ liệu VNeID cho công dân.");
        }

        CitizenFullName = string.IsNullOrWhiteSpace(fullName) ? null : fullName.Trim();
        CitizenNationalIdMasked = string.IsNullOrWhiteSpace(nationalIdMasked) ? null : nationalIdMasked.Trim();
    }

    /// <summary>Đặt công dân (đăng nhập VNeID).</summary>
    public void SetCitizen(Guid citizenId, Guid? representedOrganizationId = null, byte[]? nationalIdHash = null)
    {
        EnsureUnset();
        Kind = ActorKind.Citizen;
        Id = citizenId;
        RepresentedOrganizationId = representedOrganizationId;
        NationalIdHash = nationalIdHash is { Length: 32 } ? nationalIdHash : null;
        Label = "citizen:" + citizenId.ToString("D")[..8] + "…";
    }

    /// <summary>
    /// docs/06 AC-060 (task T2.C11): công dân thao tác nhân danh tổ chức khi identity-service trả represented_organization_id
    /// <b>và</b> bên tham gia hồ sơ là tổ chức (case_party.party_kind = organization) có organization_id bằng giá trị đó;
    /// thiếu một trong hai thì ghi citizen. <paramref name="organizationPartyIds"/> là organization_id của các bên tổ chức
    /// trong hồ sơ của thao tác. Trả true khi ghi organization_rep.
    /// </summary>
    public bool ActForOrganizationParty(IEnumerable<Guid> organizationPartyIds)
    {
        ArgumentNullException.ThrowIfNull(organizationPartyIds);
        ActingOrganizationId = Kind == ActorKind.Citizen && RepresentedOrganizationId is { } org && organizationPartyIds.Contains(org) ? org : null;
        return ActingOrganizationId is not null;
    }

    /// <summary>Đặt người xem không đăng nhập.</summary>
    public void SetPublic()
    {
        EnsureUnset();
        Kind = ActorKind.Public;
        Label = "public";
    }

    /// <summary>Đặt tiến trình hệ thống.</summary>
    public void SetSystem(string processName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(processName);
        EnsureUnset();
        Kind = ActorKind.System;
        Label = processName;
    }

    private void EnsureUnset()
    {
        if (Kind != ActorKind.None)
        {
            throw new InvalidOperationException("Người gọi đã đặt cho yêu cầu này.");
        }
    }
}

/// <summary>Nguồn của bản ghi kiểm toán (payload source_service của audit.entry_recorded).</summary>
public static class AuditSource
{
    /// <summary>Tên service, đúng một phần tử của Gddd.Outbox.EventCatalog.Services.</summary>
    public const string ServiceName = "transaction-service";
}
