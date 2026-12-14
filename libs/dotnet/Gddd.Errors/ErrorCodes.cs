namespace Gddd.Errors;

/// <summary>
/// Mã lỗi lấy nguyên văn từ docs/04-api.md mục 1.5 (55 mã). Client phân nhánh theo mã, không theo
/// message. Không thêm mã ở đây trước khi chương 04 có mã đó.
/// Bảy mã của luồng đăng nhập cán bộ bằng mật khẩu đã bỏ theo D-08 và không có ở đây.
/// </summary>
public static class ErrorCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string ValidationUnknownFilter = "VALIDATION_UNKNOWN_FILTER";
    public const string ValidationSortNotAllowed = "VALIDATION_SORT_NOT_ALLOWED";
    public const string ValidationInvalidCursor = "VALIDATION_INVALID_CURSOR";
    public const string AuthRequired = "AUTH_REQUIRED";
    public const string AuthTokenInvalid = "AUTH_TOKEN_INVALID";
    public const string AuthPasswordPolicyViolation = "AUTH_PASSWORD_POLICY_VIOLATION";
    public const string AuthIdentityLevelInsufficient = "AUTH_IDENTITY_LEVEL_INSUFFICIENT";
    public const string AuthSignatureRequired = "AUTH_SIGNATURE_REQUIRED";
    public const string AuthSignatureInvalid = "AUTH_SIGNATURE_INVALID";
    public const string SignerCertificateNotRegistered = "SIGNER_CERTIFICATE_NOT_REGISTERED";
    public const string PermissionDenied = "PERMISSION_DENIED";
    public const string DataScopeDenied = "DATA_SCOPE_DENIED";
    public const string IpNotAllowed = "IP_NOT_ALLOWED";
    public const string CaseTypeNotAssigned = "CASE_TYPE_NOT_ASSIGNED";
    public const string PublishSelfApprovalForbidden = "PUBLISH_SELF_APPROVAL_FORBIDDEN";
    public const string SessionRevokeReasonRequired = "SESSION_REVOKE_REASON_REQUIRED";
    public const string ConsentRequired = "CONSENT_REQUIRED";
    public const string PrivacyRequestInvalidTransition = "PRIVACY_REQUEST_INVALID_TRANSITION";
    public const string DocumentDestroyed = "DOCUMENT_DESTROYED";
    public const string NotFound = "NOT_FOUND";
    public const string ConflictStaleVersion = "CONFLICT_STALE_VERSION";
    public const string ConflictDuplicate = "CONFLICT_DUPLICATE";
    public const string IdempotencyKeyRequired = "IDEMPOTENCY_KEY_REQUIRED";
    public const string IdempotencyKeyReused = "IDEMPOTENCY_KEY_REUSED";
    public const string CaseInvalidTransition = "CASE_INVALID_TRANSITION";
    public const string CaseArticle55Failed = "CASE_ARTICLE55_FAILED";
    public const string CaseRejectReasonRequired = "CASE_REJECT_REASON_REQUIRED";
    public const string CaseSupplementExpired = "CASE_SUPPLEMENT_EXPIRED";
    public const string CaseTwoLevelApprovalRequired = "CASE_TWO_LEVEL_APPROVAL_REQUIRED";
    public const string CaseTypeIncompatible = "CASE_TYPE_INCOMPATIBLE";
    public const string CasePartialScopeRequired = "CASE_PARTIAL_SCOPE_REQUIRED";
    public const string CasePartialScopeUndefined = "CASE_PARTIAL_SCOPE_UNDEFINED";
    public const string CasePartialAreaExceeded = "CASE_PARTIAL_AREA_EXCEEDED";
    public const string CaseLeaseTermExceedsLandTerm = "CASE_LEASE_TERM_EXCEEDS_LAND_TERM";
    public const string CaseInheritanceShareInvalid = "CASE_INHERITANCE_SHARE_INVALID";
    public const string CasePartyRoleMissing = "CASE_PARTY_ROLE_MISSING";
    public const string CaseTypeDetailMissing = "CASE_TYPE_DETAIL_MISSING";
    public const string CompatibilityMatrixNotLoaded = "COMPATIBILITY_MATRIX_NOT_LOADED";
    public const string ParcelNotTradable = "PARCEL_NOT_TRADABLE";
    public const string ParcelDataLocked = "PARCEL_DATA_LOCKED";
    public const string RestrictionActive = "RESTRICTION_ACTIVE";
    public const string RestrictionInvalidTransition = "RESTRICTION_INVALID_TRANSITION";
    public const string PriceReferenceUnavailable = "PRICE_REFERENCE_UNAVAILABLE";
    public const string PaymentAmountMismatch = "PAYMENT_AMOUNT_MISMATCH";
    public const string PaymentAlreadySettled = "PAYMENT_ALREADY_SETTLED";
    public const string EscrowDisputed = "ESCROW_DISPUTED";
    public const string ExportApprovalRequired = "EXPORT_APPROVAL_REQUIRED";
    public const string LedgerCutoverNotReady = "LEDGER_CUTOVER_NOT_READY";
    public const string LedgerRecordNotApplicable = "LEDGER_RECORD_NOT_APPLICABLE";
    public const string ComplaintAppealWindowClosed = "COMPLAINT_APPEAL_WINDOW_CLOSED";
    public const string RateLimited = "RATE_LIMITED";
    public const string IntegrationUnavailable = "INTEGRATION_UNAVAILABLE";
    public const string IntegrationNotConnected = "INTEGRATION_NOT_CONNECTED";
    public const string InternalError = "INTERNAL_ERROR";
}
