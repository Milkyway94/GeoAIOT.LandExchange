using System.Net;
using Gddd.DataScope;

namespace Transaction.Domain;

// Thực thể ánh xạ vào db/shared và db/transaction (không sinh migration). Tên cột là snake_case của tên thuộc tính.
// transaction_case và các bảng con là nội dung hồ sơ (ICaseContent): quản trị hệ thống không đọc được ở lớp truy
// vấn (ràng buộc 9); transaction_case còn lọc theo đơn vị hành chính (ràng buộc 10).

/// <summary>shared.transaction_case.</summary>
public sealed class TransactionCase : IAdminUnitScoped, ICaseContent
{
    public Guid Id { get; set; }

    public string CaseCode { get; set; } = string.Empty;

    public CaseType CaseType { get; set; }

    public CaseState State { get; set; }

    public short StepNo { get; set; } = 1;

    public Guid ParcelId { get; set; }

    public string AdminUnitCode { get; set; } = string.Empty;

    public bool AdminUnitProvisional { get; set; }

    public string[]? AdminUnitCandidateCodes { get; set; }

    public Guid? RegistryBranchId { get; set; }

    public decimal? DeclaredPriceVnd { get; set; }

    public decimal? DeclaredPricePerM2 { get; set; }

    public decimal? ReferencePriceVnd { get; set; }

    public Guid? ReferencePricePeriodId { get; set; }

    public decimal? PriceDeviationPct { get; set; }

    public string? PaymentMode { get; set; }

    public bool PublishListing { get; set; }

    public bool AllowPricePublication { get; set; }

    public bool ShowPhoneOnListing { get; set; }

    public DateTimeOffset? SubmittedAt { get; set; }

    public DateTimeOffset? ReceivedAt { get; set; }

    public DateTimeOffset? VerifiedAt { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public DateTimeOffset? RejectedAt { get; set; }

    public DateTimeOffset? CurrentStepDueAt { get; set; }

    public long SlaPausedSeconds { get; set; }

    public bool SlaBreached { get; set; }

    public int? SlaBreachDays { get; set; }

    public int? TotalElapsedDays { get; set; }

    public bool RequiresTwoLevelApproval { get; set; }

    public Guid? LeaderApprovedBy { get; set; }

    public DateTimeOffset? LeaderApprovedAt { get; set; }

    public string? NotaryOrganizationName { get; set; }

    /// <summary>Số hợp đồng công chứng (bước 6).</summary>
    public string? NotarizedContractNo { get; set; }

    /// <summary>Thời điểm công chứng (bước 6); release_out chỉ được ghi khi đã có (QT-F12).</summary>
    public DateTimeOffset? NotarizedAt { get; set; }

    /// <summary>Giấy chứng nhận mới do iLIS cấp ở bước 7 (land_parcel.certificate.id).</summary>
    public Guid? NewCertificateId { get; set; }

    /// <summary>
    /// Giấy chứng nhận hiện có (status issued) của thửa lúc lập hồ sơ (shared V005, T3.C3); null khi thửa không có đúng một
    /// giấy issued hoặc hồ sơ lập trước V005. Ghi một lần ở POST /cases, CSDL chặn sửa (trg_case_current_certificate_immutable_upd).
    /// </summary>
    public Guid? CurrentCertificateId { get; set; }

    public bool IsPartial { get; set; }

    public decimal? PartialAreaM2 { get; set; }

    public string? PartialDescription { get; set; }

    public Guid? CreatedByCitizenId { get; set; }

    public Guid? CreatedViaDelegationId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public int Version { get; set; } = 1;
}

/// <summary>transaction.case_party.</summary>
public sealed class CaseParty : ICaseContent
{
    public Guid Id { get; set; }

    public Guid CaseId { get; set; }

    public CasePartyRole Role { get; set; }

    public PartyKind PartyKind { get; set; }

    public Guid? CitizenId { get; set; }

    public Guid? OrganizationId { get; set; }

    public string FullName { get; set; } = string.Empty;

    public byte[]? NationalIdHash { get; set; }

    public string? NationalIdMasked { get; set; }

    public string? ResidenceAdminUnitCode { get; set; }

    public string? PhoneMasked { get; set; }

    public bool VneidVerified { get; set; }

    public DateTimeOffset? VneidVerifiedAt { get; set; }

    public string OwnerMatchStatus { get; set; } = "pending";

    public decimal? SharePct { get; set; }

    public decimal? ShareAreaM2 { get; set; }

    public string? RelationToSubject { get; set; }

    public Guid? DelegationId { get; set; }

    public DateTimeOffset? SignedAt { get; set; }

    /// <summary>Thời điểm gắn citizen_id (transaction V008, docs/04 QT-C19).</summary>
    public DateTimeOffset? CitizenLinkedAt { get; set; }

    /// <summary>creator hoặc national_id_hash_match (chk_party_link_method). CẦN CHỐT: CC-204.</summary>
    public string? CitizenLinkMethod { get; set; }

    /// <summary>Chưa đủ 18 tuổi (nguồn dữ liệu dân cư; null là chưa biết). transaction V009, QT-ID6b.</summary>
    public bool? IsMinor { get; set; }

    /// <summary>Đang ở nước ngoài, công dân khai. transaction V009.</summary>
    public bool? ResidesAbroad { get; set; }

    /// <summary>Mã số doanh nghiệp, chỉ bên là tổ chức (chk_party_org_fields).</summary>
    public string? TaxCode { get; set; }

    /// <summary>Người đại diện theo pháp luật của bên là tổ chức.</summary>
    public string? RepresentativeName { get; set; }

    /// <summary>Địa chỉ trụ sở của bên là tổ chức.</summary>
    public string? HeadOfficeAddress { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public int Version { get; set; } = 1;
}

/// <summary>transaction.supplement_request.</summary>
public sealed class SupplementRequest : ICaseContent
{
    public Guid Id { get; set; }

    public Guid CaseId { get; set; }

    public Guid RequestedBy { get; set; }

    public string[] RequestedDocumentTypes { get; set; } = [];

    public string ReasonText { get; set; } = string.Empty;

    public DateTimeOffset RequestedAt { get; set; }

    public DateTimeOffset DueAt { get; set; }

    public SupplementStatus Status { get; set; }

    public DateTimeOffset? FulfilledAt { get; set; }

    public DateTimeOffset? SlaPauseStartedAt { get; set; }

    public long? SlaPauseSeconds { get; set; }

    public int Version { get; set; } = 1;
}

/// <summary>transaction.case_state_history (bất biến: chỉ INSERT và SELECT).</summary>
public sealed class CaseStateHistory : ICaseContent
{
    public Guid Id { get; set; }

    public Guid CaseId { get; set; }

    public CaseState? FromState { get; set; }

    public CaseState ToState { get; set; }

    public string ActionCode { get; set; } = string.Empty;

    public string ActorKind { get; set; } = string.Empty;

    public Guid? ActorOfficerId { get; set; }

    public Guid? ActorCitizenId { get; set; }

    public string? ActorRoleCode { get; set; }

    public string? RejectReasonCode { get; set; }

    public string? ReasonText { get; set; }

    public string? LegalBasisSnapshot { get; set; }

    public string? SignatureId { get; set; }

    public string? SignedDocumentKey { get; set; }

    public string? ChangedFields { get; set; }

    public bool IsInternalNote { get; set; }

    public bool VisibleToCitizen { get; set; } = true;

    public IPAddress? ClientIp { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>Thứ tự ghi do CSDL cấp (transaction V014, docs/03 mục 2.8): "mới nhất" là seq lớn nhất. Không ghi từ ứng dụng.</summary>
    public long Seq { get; set; }
}

/// <summary>transaction.case_assignment.</summary>
public sealed class CaseAssignment : ICaseContent
{
    public Guid Id { get; set; }

    public Guid CaseId { get; set; }

    public Guid OfficerId { get; set; }

    public string RoleCode { get; set; } = string.Empty;

    public string AssignmentReason { get; set; } = "manual";

    public Guid? AssignedBy { get; set; }

    public DateTimeOffset AssignedAt { get; set; }

    public DateTimeOffset? ReleasedAt { get; set; }

    public string? Note { get; set; }

    public int Version { get; set; } = 1;

    /// <summary>Thứ tự ghi do CSDL cấp (transaction V014, docs/03 mục 2.8): "mới nhất" là seq lớn nhất. Không ghi từ ứng dụng.</summary>
    public long Seq { get; set; }
}

/// <summary>transaction.verification_check.</summary>
public sealed class VerificationCheck : ICaseContent
{
    public Guid Id { get; set; }

    public Guid CaseId { get; set; }

    public VerificationConditionCode ConditionCode { get; set; }

    public string LegalClause { get; set; } = string.Empty;

    public VerificationResult Result { get; set; }

    public bool IsPreliminary { get; set; }

    public VerificationDataSource DataSource { get; set; }

    public string? SourceReference { get; set; }

    public string? EvidenceNote { get; set; }

    public Guid? RelatedRestrictionId { get; set; }

    public Guid? CheckedBy { get; set; }

    public DateTimeOffset? CheckedAt { get; set; }

    /// <summary>Thời điểm bị lần kiểm mới thay (BR-015, V005). Null là bản hiện hành.</summary>
    public DateTimeOffset? SupersededAt { get; set; }

    /// <summary>Bản ghi thay thế (BR-015, V005).</summary>
    public Guid? SupersededBy { get; set; }

    public int Version { get; set; } = 1;
}

/// <summary>
/// transaction.supplementary_check (V005, task T2.C3): kiểm bổ sung thứ năm "không bị hạn chế quyền", lưu riêng khỏi
/// verification_check, không cộng vào số điều kiện Điều 55 đạt (QT-V55-1, QT-V55-2). Chỉ thêm, không ghi đè (BR-015).
/// </summary>
public sealed class SupplementaryCheck : ICaseContent
{
    public Guid Id { get; set; }

    public Guid CaseId { get; set; }

    public SupplementaryCheckCode CheckCode { get; set; }

    public string LegalClause { get; set; } = string.Empty;

    public VerificationResult Result { get; set; }

    public bool IsPreliminary { get; set; } = true;

    public VerificationDataSource DataSource { get; set; }

    public string? SourceReference { get; set; }

    public string? EvidenceNote { get; set; }

    public Guid? RelatedRestrictionId { get; set; }

    public Guid? CheckedBy { get; set; }

    public DateTimeOffset? CheckedAt { get; set; }

    public DateTimeOffset? SupersededAt { get; set; }

    public Guid? SupersededBy { get; set; }

    public int Version { get; set; } = 1;
}

/// <summary>transaction.case_risk_flag.</summary>
public sealed class CaseRiskFlag : ICaseContent
{
    public Guid Id { get; set; }

    public Guid CaseId { get; set; }

    public RiskFlagCode FlagCode { get; set; }

    public string Severity { get; set; } = "warning";

    public string DetectedValue { get; set; } = "{}";

    public string ThresholdValue { get; set; } = "{}";

    public string Message { get; set; } = string.Empty;

    public RiskFlagStatus Status { get; set; }

    public Guid? ReviewedBy { get; set; }

    public DateTimeOffset? ReviewedAt { get; set; }

    public string? ReviewNote { get; set; }

    public DateTimeOffset DetectedAt { get; set; }

    public int Version { get; set; } = 1;
}

/// <summary>transaction.listing (tin rao bán, chỉ sinh từ hồ sơ chuyển nhượng ở bước công bố).</summary>
public sealed class Listing : IAdminUnitScoped
{
    public Guid Id { get; set; }

    public Guid CaseId { get; set; }

    public Guid ParcelId { get; set; }

    public string AdminUnitCode { get; set; } = string.Empty;

    public string LandTypeCode { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string AddressDisplay { get; set; } = string.Empty;

    public decimal AreaM2 { get; set; }

    public decimal PriceVnd { get; set; }

    public decimal PricePerM2 { get; set; }

    public ListingStatus Status { get; set; }

    public short Article55PassedCount { get; set; }

    public string? VerifiedByAgency { get; set; }

    public DateTimeOffset? VerifiedAt { get; set; }

    public bool ShowContactPhone { get; set; }

    public string? ContactPhoneMasked { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTimeOffset? DelistedAt { get; set; }

    public string? DelistReason { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public int Version { get; set; } = 1;
}

/// <summary>transaction.reject_reason: mẫu lý do từ chối kèm căn cứ pháp lý.</summary>
public sealed class RejectReason
{
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string LegalBasis { get; set; } = string.Empty;

    public VerificationConditionCode? RelatedCondition { get; set; }

    public bool IsAppealable { get; set; }

    public int AppealDays { get; set; }

    public string? RemediationHint { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; }
}

/// <summary>shared.transaction_type_compatibility.</summary>
public sealed class TransactionTypeCompatibility
{
    public CaseType TypeA { get; set; }

    public CaseType TypeB { get; set; }

    public bool IsCompatible { get; set; }

    public bool RequiresDisjointArea { get; set; }

    public string Reason { get; set; } = string.Empty;

    public string? LegalBasis { get; set; }

    public string? ApprovedByLabel { get; set; }

    public DateOnly? ApprovedAt { get; set; }

    public int Version { get; set; }
}

/// <summary>
/// transaction.system_setting (task T4.5: đọc, sửa qua /admin/settings). Không có khoá nào bật tắt việc ghi mốc
/// (ràng buộc 6); trigger guard_system_setting và các CHECK ở db/transaction giữ điều đó ở tầng cơ sở dữ liệu.
/// </summary>
public sealed class SystemSetting
{
    public string Key { get; set; } = string.Empty;

    /// <summary>Giá trị jsonb dạng văn bản JSON.</summary>
    public string Value { get; set; } = "null";

    public string ValueType { get; set; } = string.Empty;

    public string GroupCode { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string? Unit { get; set; }

    public decimal? MinValue { get; set; }

    public decimal? MaxValue { get; set; }

    public bool RequiresLeaderApproval { get; set; }

    public bool IsEditable { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }

    public int Version { get; set; } = 1;

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>transaction.system_setting_history (chỉ INSERT; trigger forbid_update_delete).</summary>
public sealed class SystemSettingHistory
{
    public Guid Id { get; set; }

    public string SettingKey { get; set; } = string.Empty;

    /// <summary>Giá trị cũ dạng văn bản JSON; null với lần khởi tạo.</summary>
    public string? OldValue { get; set; }

    public string NewValue { get; set; } = "null";

    public string? ChangeNote { get; set; }

    public Guid? ChangedByOfficerId { get; set; }

    public string ChangedByLabel { get; set; } = string.Empty;

    public Guid? ApprovedByOfficerId { get; set; }

    /// <summary>change_kind (transaction V012, chk_ssh_change_kind): applied, proposed, approved, rejected.</summary>
    public string ChangeKind { get; set; } = SettingChangeKinds.Applied;

    /// <summary>Dòng proposed mà dòng approved, rejected quyết định (V012).</summary>
    public Guid? ProposalId { get; set; }

    /// <summary>Lãnh đạo từ chối đề nghị (V012).</summary>
    public Guid? RejectedByOfficerId { get; set; }

    /// <summary>Ghi chú phê duyệt hoặc lý do từ chối (V012; bắt buộc với rejected).</summary>
    public string? DecisionNote { get; set; }

    public DateTimeOffset EffectiveFrom { get; set; }

    public Guid? AuditLogId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Thứ tự ghi do CSDL cấp (transaction V014, docs/03 mục 2.8): "mới nhất" là seq lớn nhất. Không ghi từ ứng dụng.</summary>
    public long Seq { get; set; }
}

/// <summary>shared.land_parcel (svc_transaction chỉ SELECT; chính sách hàng p_land_parcel_scope, p_land_parcel_public).</summary>
public sealed class LandParcelRow : IAdminUnitScoped
{
    public Guid Id { get; set; }

    public string ParcelCode { get; set; } = string.Empty;

    public string MapSheetNo { get; set; } = string.Empty;

    public string ParcelNo { get; set; } = string.Empty;

    public string AdminUnitCode { get; set; } = string.Empty;

    public string? AddressText { get; set; }

    public string LandTypeCode { get; set; } = string.Empty;

    public decimal AreaM2 { get; set; }

    public LandUseTermType TermType { get; set; }

    public DateOnly? TermEndDate { get; set; }

    public string? PlanningStatus { get; set; }

    public decimal? PlanningAffectedAreaM2 { get; set; }

    public ParcelTradeStatus TradeStatus { get; set; }

    public string? TradeStatusReason { get; set; }

    public ParcelSyncStatus SyncStatus { get; set; }

    public DateTimeOffset? SyncedAt { get; set; }

    public bool IsDigitized { get; set; }

    public int Version { get; set; }
}

/// <summary>transaction.public_listing: view công khai, đọc dưới vai trò gddd_public_read.</summary>
public sealed class PublicListingRow
{
    public Guid Id { get; set; }

    public Guid ParcelId { get; set; }

    public string AdminUnitCode { get; set; } = string.Empty;

    public string LandTypeCode { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string AddressDisplay { get; set; } = string.Empty;

    public decimal AreaM2 { get; set; }

    public decimal PriceVnd { get; set; }

    public decimal PricePerM2 { get; set; }

    public short Article55PassedCount { get; set; }

    public string? VerifiedByAgency { get; set; }

    public DateTimeOffset? VerifiedAt { get; set; }

    public string? ContactPhoneMasked { get; set; }

    public int ViewCount { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }
}

/// <summary>shared.public_land_parcel: cột thửa đất công khai.</summary>
public sealed class PublicLandParcelRow
{
    public Guid Id { get; set; }

    public string ParcelCode { get; set; } = string.Empty;

    public string MapSheetNo { get; set; } = string.Empty;

    public string ParcelNo { get; set; } = string.Empty;

    public string AdminUnitCode { get; set; } = string.Empty;

    public string? AddressText { get; set; }

    public string LandTypeCode { get; set; } = string.Empty;

    public decimal AreaM2 { get; set; }

    public LandUseTermType TermType { get; set; }

    public string? PlanningStatus { get; set; }

    public ParcelTradeStatus TradeStatus { get; set; }
}

/// <summary>Bốn giá trị system_setting_history.change_kind (transaction V012, chk_ssh_change_kind; docs/04 QT-S6).</summary>
public static class SettingChangeKinds
{
    /// <summary>Thay đổi có hiệu lực ngay.</summary>
    public const string Applied = "applied";

    /// <summary>Đề nghị chờ lãnh đạo duyệt, giá trị chưa đổi.</summary>
    public const string Proposed = "proposed";

    /// <summary>Lãnh đạo phê duyệt một đề nghị, giá trị được áp dụng.</summary>
    public const string Approved = "approved";

    /// <summary>Lãnh đạo từ chối một đề nghị, giá trị không đổi.</summary>
    public const string Rejected = "rejected";
}
