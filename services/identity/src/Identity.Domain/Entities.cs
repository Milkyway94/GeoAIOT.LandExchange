namespace Identity.Domain;

// Thực thể ánh xạ một-một với bảng của schema identity (db/identity/migrations/V001__init.sql).
// Không sinh migration; ánh xạ cột ở Identity.Infrastructure.

/// <summary>registry_branch: chi nhánh Văn phòng Đăng ký đất đai.</summary>
public sealed class RegistryBranch
{
    /// <summary>id.</summary>
    public Guid Id { get; set; }

    /// <summary>branch_code.</summary>
    public string BranchCode { get; set; } = string.Empty;

    /// <summary>name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>region_no.</summary>
    public int RegionNo { get; set; }

    /// <summary>address.</summary>
    public string? Address { get; set; }

    /// <summary>phone (số liên hệ của cơ quan, không phải dữ liệu cá nhân).</summary>
    public string? Phone { get; set; }

    /// <summary>email (của cơ quan).</summary>
    public string? Email { get; set; }

    /// <summary>is_active.</summary>
    public bool IsActive { get; set; } = true;
}

/// <summary>registry_branch_coverage: địa bàn chi nhánh phụ trách.</summary>
public sealed class RegistryBranchCoverage
{
    /// <summary>branch_id.</summary>
    public Guid BranchId { get; set; }

    /// <summary>admin_unit_code.</summary>
    public string AdminUnitCode { get; set; } = string.Empty;

    /// <summary>valid_from.</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>valid_to.</summary>
    public DateOnly? ValidTo { get; set; }
}

/// <summary>role: vai trò cán bộ.</summary>
public sealed class Role
{
    /// <summary>code.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>description.</summary>
    public string? Description { get; set; }

    /// <summary>can_view_case_content; false với system_admin (ràng buộc 9).</summary>
    public bool CanViewCaseContent { get; set; }

    /// <summary>requires_data_scope.</summary>
    public bool RequiresDataScope { get; set; }

    /// <summary>is_system.</summary>
    public bool IsSystem { get; set; }
}

/// <summary>permission: một trong 90 mã quyền.</summary>
public sealed class PermissionDefinition
{
    /// <summary>code.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>module.</summary>
    public string Module { get; set; } = string.Empty;

    /// <summary>is_sensitive.</summary>
    public bool IsSensitive { get; set; }
}

/// <summary>role_permission.</summary>
public sealed class RoleGrant
{
    /// <summary>role_code.</summary>
    public string RoleCode { get; set; } = string.Empty;

    /// <summary>permission_code.</summary>
    public string PermissionCode { get; set; } = string.Empty;
}

/// <summary>organization (chỉ phần identity-service cần đọc).</summary>
public sealed class Organization
{
    /// <summary>id.</summary>
    public Guid Id { get; set; }

    /// <summary>name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>tax_code_masked.</summary>
    public string TaxCodeMasked { get; set; } = string.Empty;

    /// <summary>org_identity_level.</summary>
    public IdentityLevel OrgIdentityLevel { get; set; } = IdentityLevel.Level2;

    /// <summary>vneid_org_id.</summary>
    public string? VneidOrgId { get; set; }
}

/// <summary>
/// citizen: công dân. Danh tính lấy từ VNeID mức 2 (ràng buộc 4, 8): không có mật khẩu, không có ô tải giấy tờ.
/// Số định danh, ngày sinh, điện thoại, thư điện tử lưu mã hoá kèm băm và dạng che (ADR-011).
/// </summary>
public sealed class Citizen
{
    /// <summary>id.</summary>
    public Guid Id { get; set; }

    /// <summary>vneid_subject_id.</summary>
    public string VneidSubjectId { get; set; } = string.Empty;

    /// <summary>full_name (VNeID, chỉ đọc).</summary>
    public string FullName { get; set; } = string.Empty;

    /// <summary>national_id_enc.</summary>
    public byte[] NationalIdEnc { get; set; } = [];

    /// <summary>national_id_hash.</summary>
    public byte[] NationalIdHash { get; set; } = [];

    /// <summary>national_id_masked.</summary>
    public string NationalIdMasked { get; set; } = string.Empty;

    /// <summary>date_of_birth_enc.</summary>
    public byte[]? DateOfBirthEnc { get; set; }

    /// <summary>residence_admin_unit_code.</summary>
    public string? ResidenceAdminUnitCode { get; set; }

    /// <summary>identity_level.</summary>
    public IdentityLevel IdentityLevel { get; set; } = IdentityLevel.Level2;

    /// <summary>phone_enc.</summary>
    public byte[]? PhoneEnc { get; set; }

    /// <summary>phone_hash.</summary>
    public byte[]? PhoneHash { get; set; }

    /// <summary>phone_masked.</summary>
    public string? PhoneMasked { get; set; }

    /// <summary>email_enc.</summary>
    public byte[]? EmailEnc { get; set; }

    /// <summary>email_hash.</summary>
    public byte[]? EmailHash { get; set; }

    /// <summary>notification_channels.</summary>
    public NotificationChannel[] NotificationChannels { get; set; } = [NotificationChannel.InApp];

    /// <summary>notification_topics; luôn chứa supplement (chk_citizen_supplement_topic, QT-ID3).</summary>
    public string[] NotificationTopics { get; set; } = ["case_state", "supplement", "financial"];

    /// <summary>has_personal_signature.</summary>
    public bool HasPersonalSignature { get; set; }

    /// <summary>represented_organization_id.</summary>
    public Guid? RepresentedOrganizationId { get; set; }

    /// <summary>onboarding_completed_at.</summary>
    public DateTimeOffset? OnboardingCompletedAt { get; set; }

    /// <summary>account_status.</summary>
    public AccountStatus AccountStatus { get; set; } = AccountStatus.Active;

    /// <summary>last_login_at.</summary>
    public DateTimeOffset? LastLoginAt { get; set; }

    /// <summary>version (khoá lạc quan).</summary>
    public int Version { get; set; } = 1;
}

/// <summary>consent: đồng ý xử lý dữ liệu cá nhân (Nghị định 13/2023/NĐ-CP).</summary>
public sealed class Consent
{
    /// <summary>id.</summary>
    public Guid Id { get; set; }

    /// <summary>citizen_id.</summary>
    public Guid? CitizenId { get; set; }

    /// <summary>purpose.</summary>
    public ConsentPurpose Purpose { get; set; }

    /// <summary>purpose_text.</summary>
    public string PurposeText { get; set; } = string.Empty;

    /// <summary>is_mandatory.</summary>
    public bool IsMandatory { get; set; }

    /// <summary>policy_version.</summary>
    public string PolicyVersion { get; set; } = string.Empty;

    /// <summary>status.</summary>
    public ConsentStatus Status { get; set; } = ConsentStatus.Granted;

    /// <summary>granted_at.</summary>
    public DateTimeOffset GrantedAt { get; set; }

    /// <summary>withdrawn_at.</summary>
    public DateTimeOffset? WithdrawnAt { get; set; }

    /// <summary>withdraw_reason.</summary>
    public string? WithdrawReason { get; set; }

    /// <summary>version.</summary>
    public int Version { get; set; } = 1;
}

/// <summary>officer: tài khoản cán bộ. Không có cột mật khẩu (D-08).</summary>
public sealed class Officer
{
    /// <summary>id.</summary>
    public Guid Id { get; set; }

    /// <summary>username.</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>full_name.</summary>
    public string FullName { get; set; } = string.Empty;

    /// <summary>email.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>phone.</summary>
    public string? Phone { get; set; }

    /// <summary>registry_branch_id.</summary>
    public Guid? RegistryBranchId { get; set; }

    /// <summary>unit_name.</summary>
    public string UnitName { get; set; } = string.Empty;

    /// <summary>external_id: claim sub của token realm cán bộ (AC-063).</summary>
    public string ExternalId { get; set; } = string.Empty;

    /// <summary>identity_source; luôn keycloak (D-08).</summary>
    public OfficerIdentitySource IdentitySource { get; set; } = OfficerIdentitySource.Keycloak;

    /// <summary>account_valid_to (AC-070).</summary>
    public DateOnly? AccountValidTo { get; set; }

    /// <summary>mfa_enabled; luôn true (chk_officer_mfa).</summary>
    public bool MfaEnabled { get; set; } = true;

    /// <summary>signing_certificate_valid_to.</summary>
    public DateOnly? SigningCertificateValidTo { get; set; }

    /// <summary>account_status.</summary>
    public AccountStatus AccountStatus { get; set; } = AccountStatus.Active;

    /// <summary>last_login_at.</summary>
    public DateTimeOffset? LastLoginAt { get; set; }

    /// <summary>last_access_review_at (AC-034).</summary>
    public DateOnly? LastAccessReviewAt { get; set; }

    /// <summary>version.</summary>
    public int Version { get; set; } = 1;

    /// <summary>Tài khoản dùng được ở ngày <paramref name="today"/>: đang active và chưa quá hạn hiệu lực.</summary>
    public bool IsUsableOn(DateOnly today) =>
        AccountStatus == AccountStatus.Active && (AccountValidTo is null || AccountValidTo.Value >= today);

    /// <summary>Khoá tài khoản. Chỉ khoá được tài khoản đang active hoặc tạm ngưng.</summary>
    public bool Lock()
    {
        if (AccountStatus is not (AccountStatus.Active or AccountStatus.Suspended))
        {
            return false;
        }

        AccountStatus = AccountStatus.Locked;
        return true;
    }

    /// <summary>Mở khoá: chỉ tài khoản đang locked. Tài khoản revoked không mở lại được (AC-038).</summary>
    public bool Unlock()
    {
        if (AccountStatus != AccountStatus.Locked)
        {
            return false;
        }

        AccountStatus = AccountStatus.Active;
        return true;
    }
}

/// <summary>officer_role: gán vai trò cho cán bộ, có hiệu lực theo ngày.</summary>
public sealed class OfficerRole
{
    /// <summary>id.</summary>
    public Guid Id { get; set; }

    /// <summary>officer_id.</summary>
    public Guid OfficerId { get; set; }

    /// <summary>role_code.</summary>
    public string RoleCode { get; set; } = string.Empty;

    /// <summary>valid_from.</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>valid_to.</summary>
    public DateOnly? ValidTo { get; set; }

    /// <summary>assigned_by.</summary>
    public Guid? AssignedBy { get; set; }

    /// <summary>Đang hiệu lực ở ngày <paramref name="today"/>.</summary>
    public bool IsEffectiveOn(DateOnly today) => ValidFrom <= today && (ValidTo is null || ValidTo.Value > today);
}

/// <summary>officer_data_scope: phạm vi dữ liệu theo đơn vị hành chính (ràng buộc 10).</summary>
public sealed class OfficerDataScope
{
    /// <summary>id.</summary>
    public Guid Id { get; set; }

    /// <summary>officer_id.</summary>
    public Guid OfficerId { get; set; }

    /// <summary>scope_kind (city, branch, admin_unit, self).</summary>
    public string ScopeKind { get; set; } = ScopeKinds.Self;

    /// <summary>admin_unit_code.</summary>
    public string? AdminUnitCode { get; set; }

    /// <summary>registry_branch_id.</summary>
    public Guid? RegistryBranchId { get; set; }

    /// <summary>allow_personal_data.</summary>
    public bool AllowPersonalData { get; set; } = true;

    /// <summary>valid_from.</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>valid_to.</summary>
    public DateOnly? ValidTo { get; set; }

    /// <summary>Đang hiệu lực ở ngày <paramref name="today"/>.</summary>
    public bool IsEffectiveOn(DateOnly today) => ValidFrom <= today && (ValidTo is null || ValidTo.Value > today);
}

/// <summary>officer_assigned_case_type (docs/06 mục 1.4).</summary>
public sealed class OfficerAssignedCaseType
{
    /// <summary>officer_id.</summary>
    public Guid OfficerId { get; set; }

    /// <summary>case_type.</summary>
    public CaseType CaseType { get; set; }

    /// <summary>assigned_by.</summary>
    public Guid? AssignedBy { get; set; }

    /// <summary>assigned_at.</summary>
    public DateTimeOffset AssignedAt { get; set; }

    /// <summary>note.</summary>
    public string? Note { get; set; }
}

/// <summary>officer_session: phiên theo sid của Keycloak. Không lưu token, không lưu IP dạng rõ.</summary>
public sealed class OfficerSession
{
    /// <summary>sid.</summary>
    public string Sid { get; set; } = string.Empty;

    /// <summary>officer_id.</summary>
    public Guid OfficerId { get; set; }

    /// <summary>device_label.</summary>
    public string DeviceLabel { get; set; } = string.Empty;

    /// <summary>user_agent_hash.</summary>
    public byte[]? UserAgentHash { get; set; }

    /// <summary>client_ip_masked.</summary>
    public string ClientIpMasked { get; set; } = string.Empty;

    /// <summary>client_ip_in_allowlist.</summary>
    public bool ClientIpInAllowlist { get; set; } = true;

    /// <summary>second_factor_method.</summary>
    public SecondFactorMethod? SecondFactorMethod { get; set; }

    /// <summary>second_factor_at.</summary>
    public DateTimeOffset SecondFactorAt { get; set; }

    /// <summary>started_at.</summary>
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>last_seen_at.</summary>
    public DateTimeOffset LastSeenAt { get; set; }

    /// <summary>idle_expires_at.</summary>
    public DateTimeOffset IdleExpiresAt { get; set; }

    /// <summary>expires_at.</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>needs_review (AC-036).</summary>
    public bool NeedsReview { get; set; }

    /// <summary>ended_at.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>end_reason.</summary>
    public OfficerSessionEndReason? EndReason { get; set; }

    /// <summary>revoked_by_officer_id.</summary>
    public Guid? RevokedByOfficerId { get; set; }

    /// <summary>revoke_reason.</summary>
    public string? RevokeReason { get; set; }

    /// <summary>Phiên đang mở.</summary>
    public bool IsOpen => EndedAt is null;

    /// <summary>
    /// Kết thúc phiên. <see cref="OfficerSessionEndReason.RevokedByOther"/> bắt buộc người thực hiện và lý do
    /// không rỗng (chk_os_revoke_reason, QT-SS2). Phiên đã kết thúc thì không đổi.
    /// </summary>
    public bool End(OfficerSessionEndReason reason, DateTimeOffset at, Guid? revokedBy = null, string? revokeReason = null)
    {
        if (!IsOpen)
        {
            return false;
        }

        if (reason == OfficerSessionEndReason.RevokedByOther && (revokedBy is null || string.IsNullOrWhiteSpace(revokeReason)))
        {
            throw new ArgumentException("Buộc đăng xuất phiên của người khác bắt buộc có người thực hiện và lý do.", nameof(revokeReason));
        }

        EndedAt = at;
        EndReason = reason;
        RevokedByOfficerId = revokedBy;
        RevokeReason = string.IsNullOrWhiteSpace(revokeReason) ? null : revokeReason.Trim();
        return true;
    }
}

/// <summary>officer_second_factor: siêu dữ liệu yếu tố thứ hai đồng bộ từ Keycloak (D-08).</summary>
public sealed class OfficerSecondFactor
{
    /// <summary>id.</summary>
    public Guid Id { get; set; }

    /// <summary>officer_id.</summary>
    public Guid OfficerId { get; set; }

    /// <summary>method.</summary>
    public SecondFactorMethod Method { get; set; }

    /// <summary>status.</summary>
    public SecondFactorStatus Status { get; set; }

    /// <summary>credential_ref.</summary>
    public string? CredentialRef { get; set; }

    /// <summary>enrolled_at.</summary>
    public DateTimeOffset? EnrolledAt { get; set; }

    /// <summary>revoked_at.</summary>
    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>revoked_by_officer_id.</summary>
    public Guid? RevokedByOfficerId { get; set; }

    /// <summary>revoke_reason.</summary>
    public string? RevokeReason { get; set; }

    /// <summary>leader_confirmed_by.</summary>
    public Guid? LeaderConfirmedBy { get; set; }

    /// <summary>leader_confirmed_at.</summary>
    public DateTimeOffset? LeaderConfirmedAt { get; set; }
}

/// <summary>admin_ip_allowlist (chỉ đọc ở identity-service trong task này).</summary>
public sealed class AdminIpAllowlistEntry
{
    /// <summary>id.</summary>
    public Guid Id { get; set; }

    /// <summary>cidr_range dạng chuỗi (ví dụ 10.80.0.0/16).</summary>
    public string CidrRange { get; set; } = string.Empty;

    /// <summary>is_active.</summary>
    public bool IsActive { get; set; }

    /// <summary>effective_from.</summary>
    public DateTimeOffset EffectiveFrom { get; set; }

    /// <summary>effective_to.</summary>
    public DateTimeOffset? EffectiveTo { get; set; }
}

/// <summary>
/// access_review (db/identity/migrations/V004__access_review.sql): một đợt rà soát quyền định kỳ (AC-034). Tài khoản
/// đã rà soát trong đợt là tài khoản trong phạm vi có officer.last_access_review_at từ ngày mở đợt trở đi.
/// </summary>
public sealed class AccessReview
{
    /// <summary>Giá trị scope_kind: toàn thành phố (CHECK chk_ar_scope).</summary>
    public const string ScopeCity = "city";

    /// <summary>Giá trị scope_kind: một chi nhánh.</summary>
    public const string ScopeBranch = "branch";

    /// <summary>Giá trị status: đang mở (CHECK chk_ar_status).</summary>
    public const string StatusOpen = "open";

    /// <summary>Giá trị status: đã đóng.</summary>
    public const string StatusClosed = "closed";

    /// <summary>id.</summary>
    public Guid Id { get; set; }

    /// <summary>scope_kind: city hoặc branch.</summary>
    public string ScopeKind { get; set; } = ScopeCity;

    /// <summary>registry_branch_id; có khi và chỉ khi scope_kind = branch.</summary>
    public Guid? RegistryBranchId { get; set; }

    /// <summary>opened_by.</summary>
    public Guid OpenedBy { get; set; }

    /// <summary>opened_at.</summary>
    public DateTimeOffset OpenedAt { get; set; }

    /// <summary>due_date.</summary>
    public DateOnly DueDate { get; set; }

    /// <summary>note.</summary>
    public string? Note { get; set; }

    /// <summary>status: open hoặc closed.</summary>
    public string Status { get; set; } = StatusOpen;

    /// <summary>closed_by.</summary>
    public Guid? ClosedBy { get; set; }

    /// <summary>closed_at.</summary>
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>version.</summary>
    public int Version { get; set; } = 1;
}

/// <summary>
/// Một dòng identity.personal_data_field_catalog (docs/03 mục 10.13); chỉ ánh xạ hai cột identity-service cần để kiểm
/// subject_scope (task T2.C5, CC-178). Chỉ đọc.
/// </summary>
public sealed class PersonalDataField
{
    /// <summary>code.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>shown_to_subject.</summary>
    public bool ShownToSubject { get; set; }
}


/// <summary>
/// Uỷ quyền công dân (bảng <c>identity.delegation</c>, docs/06 mục 6). Người uỷ quyền (principal) cho
/// người được uỷ quyền (agent) thực hiện tập hành động trong phạm vi thời hạn; chỉ có hiệu lực sau khi
/// cán bộ xác nhận văn bản công chứng (verified_by/verified_at, QT-ID8).
/// </summary>
public sealed class Delegation
{
    /// <summary>id.</summary>
    public Guid Id { get; set; }

    /// <summary>principal_citizen_id.</summary>
    public Guid PrincipalCitizenId { get; set; }

    /// <summary>agent_citizen_id.</summary>
    public Guid AgentCitizenId { get; set; }

    /// <summary>relationship (quan hệ tự khai).</summary>
    public string? Relationship { get; set; }

    /// <summary>scope_parcel_id (tham chiếu shared.land_parcel.id; null là mọi thửa).</summary>
    public Guid? ScopeParcelId { get; set; }

    /// <summary>scope_actions (text[]): tập con submit_case, upload_document, pay_fee.</summary>
    public string[] ScopeActions { get; set; } = [];

    /// <summary>deed_document_key (khoá lưu trong document-service, không lộ ra API).</summary>
    public string DeedDocumentKey { get; set; } = string.Empty;

    /// <summary>deed_notary_org.</summary>
    public string? DeedNotaryOrg { get; set; }

    /// <summary>deed_signature_status.</summary>
    public DocumentSignatureStatus DeedSignatureStatus { get; set; } = DocumentSignatureStatus.NotApplicable;

    /// <summary>valid_from.</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>valid_to.</summary>
    public DateOnly ValidTo { get; set; }

    /// <summary>status.</summary>
    public DelegationStatus Status { get; set; } = DelegationStatus.PendingVerification;

    /// <summary>verified_by (cán bộ xác nhận; null khi chờ xác nhận).</summary>
    public Guid? VerifiedBy { get; set; }

    /// <summary>verified_at (thời điểm cán bộ xác nhận).</summary>
    public DateTimeOffset? VerifiedAt { get; set; }

    /// <summary>revoked_at.</summary>
    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>revoke_reason.</summary>
    public string? RevokeReason { get; set; }

    /// <summary>created_at.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>updated_at.</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>version (khoá lạc quan).</summary>
    public int Version { get; set; } = 1;

    /// <summary>Cán bộ xác nhận văn bản công chứng: pending_verification → active (QT-ID8).</summary>
    public void Activate(Guid officerId, DateTimeOffset now)
    {
        if (Status == DelegationStatus.Active)
        {
            return;
        }

        if (Status != DelegationStatus.PendingVerification)
        {
            throw new InvalidOperationException("Chỉ xác nhận được uỷ quyền đang chờ xác nhận.");
        }

        Status = DelegationStatus.Active;
        VerifiedBy = officerId;
        VerifiedAt = now;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>Thu hồi ngay (AC-043); gọi lại không đổi gì.</summary>
    public void Revoke(DateTimeOffset now)
    {
        if (Status == DelegationStatus.Revoked)
        {
            return;
        }

        Status = DelegationStatus.Revoked;
        RevokedAt = now;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>Đánh dấu hết hiệu lực theo ngày (AC-042), trừ khi đã thu hồi.</summary>
    public void MarkExpired(DateOnly today, DateTimeOffset now)
    {
        if (Status is DelegationStatus.Revoked or DelegationStatus.Expired || ValidTo > today)
        {
            return;
        }

        Status = DelegationStatus.Expired;
        UpdatedAt = now;
        Version++;
    }
}
