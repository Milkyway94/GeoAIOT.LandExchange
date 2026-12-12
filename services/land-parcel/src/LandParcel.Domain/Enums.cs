namespace LandParcel.Domain;

// Mọi enum ở đây ánh xạ 1-1 với enum Postgres trong db/ (tên giá trị đổi sang snake_case khi ghi).
// Không thêm giá trị ngoài migration.

/// <summary>land_parcel.admin_unit_level. Không có cấp huyện (Nghị quyết 1668/NQ-UBTVQH15, từ 01/7/2025).</summary>
public enum AdminUnitLevel
{
    /// <summary>city</summary>
    City,

    /// <summary>ward</summary>
    Ward,

    /// <summary>commune</summary>
    Commune,
}

/// <summary>land_parcel.admin_unit_status.</summary>
public enum AdminUnitStatus
{
    /// <summary>active</summary>
    Active,

    /// <summary>merged</summary>
    Merged,

    /// <summary>dissolved</summary>
    Dissolved,
}

/// <summary>land_parcel.certificate_status.</summary>
public enum CertificateStatus
{
    /// <summary>issued</summary>
    Issued,

    /// <summary>processing</summary>
    Processing,

    /// <summary>not_issued</summary>
    NotIssued,

    /// <summary>revoked</summary>
    Revoked,

    /// <summary>replaced</summary>
    Replaced,
}

/// <summary>land_parcel.restriction_type.</summary>
public enum RestrictionType
{
    /// <summary>seizure</summary>
    Seizure,

    /// <summary>mortgage</summary>
    Mortgage,

    /// <summary>planning_recovery</summary>
    PlanningRecovery,

    /// <summary>court_order</summary>
    CourtOrder,

    /// <summary>other</summary>
    Other,
}

/// <summary>land_parcel.restriction_status.</summary>
public enum RestrictionStatus
{
    /// <summary>active</summary>
    Active,

    /// <summary>expiring</summary>
    Expiring,

    /// <summary>expired</summary>
    Expired,

    /// <summary>released</summary>
    Released,

    /// <summary>pending_review</summary>
    PendingReview,
}

/// <summary>land_parcel.restriction_source.</summary>
public enum RestrictionSource
{
    /// <summary>ilis_sync</summary>
    IlisSync,

    /// <summary>enforcement_agency</summary>
    EnforcementAgency,

    /// <summary>planning_db</summary>
    PlanningDb,

    /// <summary>court_manual</summary>
    CourtManual,

    /// <summary>bank_manual</summary>
    BankManual,

    /// <summary>officer_manual</summary>
    OfficerManual,
}

/// <summary>land_parcel.restriction_impact.</summary>
public enum RestrictionImpact
{
    /// <summary>block_all</summary>
    BlockAll,

    /// <summary>partial_limit</summary>
    PartialLimit,

    /// <summary>informational</summary>
    Informational,
}

/// <summary>shared.ownership_form.</summary>
public enum OwnershipForm
{
    /// <summary>sole</summary>
    Sole,

    /// <summary>joint_household</summary>
    JointHousehold,

    /// <summary>co_owned</summary>
    CoOwned,
}

/// <summary>shared.parcel_sync_status.</summary>
public enum ParcelSyncStatus
{
    /// <summary>matched</summary>
    Matched,

    /// <summary>syncing</summary>
    Syncing,

    /// <summary>mismatched_owner</summary>
    MismatchedOwner,

    /// <summary>mismatched_area</summary>
    MismatchedArea,

    /// <summary>mismatched_address</summary>
    MismatchedAddress,

    /// <summary>not_found</summary>
    NotFound,
}

/// <summary>shared.parcel_trade_status (docs/01 mục 5).</summary>
public enum ParcelTradeStatus
{
    /// <summary>tradable</summary>
    Tradable,

    /// <summary>restricted</summary>
    Restricted,

    /// <summary>in_case</summary>
    InCase,

    /// <summary>locked</summary>
    Locked,

    /// <summary>not_digitized</summary>
    NotDigitized,
}

/// <summary>common.land_use_term_type.</summary>
public enum LandUseTermType
{
    /// <summary>indefinite</summary>
    Indefinite,

    /// <summary>fixed_term</summary>
    FixedTerm,
}

/// <summary>common.party_kind.</summary>
public enum PartyKind
{
    /// <summary>citizen</summary>
    Citizen,

    /// <summary>organization</summary>
    Organization,
}

/// <summary>common.verification_condition_code: đúng bốn khoản Điều 55.</summary>
public enum VerificationConditionCode
{
    /// <summary>has_certificate</summary>
    HasCertificate,

    /// <summary>no_dispute</summary>
    NoDispute,

    /// <summary>no_seizure</summary>
    NoSeizure,

    /// <summary>within_term</summary>
    WithinTerm,
}

/// <summary>common.sync_error_code.</summary>
public enum SyncErrorCode
{
    /// <summary>e_mismatch_owner</summary>
    MismatchOwner,

    /// <summary>e_area_diff</summary>
    AreaDiff,

    /// <summary>e_addr_unresolved</summary>
    AddrUnresolved,

    /// <summary>e_treasury_ref</summary>
    TreasuryRef,

    /// <summary>e_cert_not_found</summary>
    CertNotFound,

    /// <summary>e_other</summary>
    Other,
}
