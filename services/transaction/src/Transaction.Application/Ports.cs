using Transaction.Domain;

namespace Transaction.Application;

// Cổng ra tới các service khác. Hiện thực ở Infrastructure bằng client gRPC có thời hạn (deadline); lỗi đọc lại
// bằng GrpcErrors.FromRpcException (contracts/proto/LOI.md), không phản hồi thì INTEGRATION_UNAVAILABLE.

/// <summary>Giấy chứng nhận (land_parcel.certificate). Bốn trường sau thêm ở task T4.5 cho OfficerCaseParcelDetail (QT-CD2).</summary>
public sealed record CertificateInfo(
    Guid Id,
    string CertificateNo,
    string Status,
    DateOnly? IssuedDate,
    string? IssuedBy = null,
    string? IssuedAddressText = null,
    string? IssuedAdminUnitCode = null,
    decimal? AreaM2 = null);

/// <summary>Văn bản ngăn chặn (land_parcel.parcel_restriction).</summary>
public sealed record RestrictionInfo(
    Guid Id,
    string DocumentNo,
    string RestrictionType,
    string IssuingAuthority,
    DateOnly? IssuedDate,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string Status,
    string Impact,
    decimal? AffectedAreaM2,
    IReadOnlyList<VerificationConditionCode> AffectsCondition,
    string Source,
    DateTimeOffset? LastCheckedAt)
{
    /// <summary>Đổi sang dữ liệu đầu vào của phép kiểm Điều 55.</summary>
    public RestrictionFact ToFact() => new(Id, RestrictionType, Impact, AffectsCondition, DocumentNo, IssuingAuthority);
}

/// <summary>Chủ sử dụng đang đứng tên (land_parcel.parcel_owner). Dữ liệu cá nhân, không ghi nhật ký.</summary>
public sealed record OwnerInfo(Guid Id, string OwnerKind, string FullName, byte[]? NationalIdHash, string? NationalIdMasked, Guid? CitizenId, Guid? OrganizationId, bool IsPrimary, bool IsCurrent);

/// <summary>Đơn vị hành chính (land_parcel.admin_unit).</summary>
public sealed record AdminUnitInfo(string Code, string Name, string? ShortCode, string Level, string? LegacyProvinceCode);

/// <summary>Thửa đất đọc trực tiếp từ land-parcel-service tại thời điểm kiểm.</summary>
public sealed record ParcelInfo(
    Guid Id,
    string ParcelCode,
    string MapSheetNo,
    string ParcelNo,
    string AdminUnitCode,
    string? AddressText,
    string LandTypeCode,
    decimal AreaM2,
    LandUseTermType TermType,
    DateOnly? TermEndDate,
    ParcelTradeStatus TradeStatus,
    ParcelSyncStatus SyncStatus,
    bool IsDigitized,
    IReadOnlyList<CertificateInfo> Certificates,
    string AddressResolutionStatus = "confirmed",
    string? LegacyAddressText = null,
    string? LegacyAdminUnitCode = null,
    string? TradeStatusReason = null,
    int Version = 1);

/// <summary>Thông tin một uỷ quyền công dân (AccessService.GetDelegation).</summary>
/// <param name="Id">delegation.id.</param>
/// <param name="PrincipalCitizenId">citizen.id người uỷ quyền.</param>
/// <param name="AgentCitizenId">citizen.id người được uỷ quyền.</param>
/// <param name="ScopeActions">delegation.scope_actions.</param>
/// <param name="ScopeParcelId">delegation.scope_parcel_id; null là mọi thửa.</param>
/// <param name="Status">delegation.status snake_case.</param>
/// <param name="ValidFrom">valid_from.</param>
/// <param name="ValidTo">valid_to.</param>
/// <param name="PrincipalFullName">Họ tên người uỷ quyền (VNeID).</param>
/// <param name="PrincipalNationalIdHash">Băm số định danh người uỷ quyền (32 byte).</param>
/// <param name="PrincipalNationalIdMasked">Số định danh đã che của người uỷ quyền.</param>
public sealed record DelegationDetails(
    Guid Id, Guid PrincipalCitizenId, Guid AgentCitizenId, IReadOnlyList<string> ScopeActions, Guid? ScopeParcelId,
    string Status, DateOnly ValidFrom, DateOnly ValidTo, string PrincipalFullName, byte[] PrincipalNationalIdHash, string PrincipalNationalIdMasked);

/// <summary>Kết quả kiểm uỷ quyền cho một hành động.</summary>
/// <param name="Allowed">Có uỷ quyền đang hiệu lực.</param>
/// <param name="DelegationId">Dòng uỷ quyền thoả; null khi không cho phép.</param>
public sealed record DelegationCheck(bool Allowed, Guid? DelegationId);

/// <summary>Đọc và kiểm uỷ quyền công dân qua AccessService (identity-service).</summary>
public interface IDelegationDirectory
{
    /// <summary>Một uỷ quyền theo id; null khi không có.</summary>
    Task<DelegationDetails?> GetAsync(Guid delegationId, CancellationToken cancellationToken);

    /// <summary>Kiểm uỷ quyền đang hiệu lực cho hành động (submit_case, upload_document hoặc pay_fee).</summary>
    Task<DelegationCheck> CheckAsync(
        Guid principalCitizenId, Guid agentCitizenId, string action, Guid? parcelId, CancellationToken cancellationToken);
}

/// <summary>Đọc thửa đất, ngăn chặn, chủ sử dụng, đơn vị hành chính (LandParcelService).</summary>
public interface IParcelDirectory
{
    /// <summary>GetParcel; không có thì null.</summary>
    Task<ParcelInfo?> GetParcelAsync(Guid parcelId, CancellationToken cancellationToken);

    /// <summary>GetParcelByCode; không có thì null.</summary>
    Task<ParcelInfo?> GetParcelByCodeAsync(string parcelCode, CancellationToken cancellationToken);

    /// <summary>ListActiveRestrictions.</summary>
    Task<IReadOnlyList<RestrictionInfo>> ListActiveRestrictionsAsync(Guid parcelId, CancellationToken cancellationToken);

    /// <summary>ListParcelOwners.</summary>
    Task<IReadOnlyList<OwnerInfo>> ListOwnersAsync(Guid parcelId, CancellationToken cancellationToken);

    /// <summary>GetAdminUnit; không có thì null.</summary>
    Task<AdminUnitInfo?> GetAdminUnitAsync(string code, CancellationToken cancellationToken);
}

/// <summary>Giá tham chiếu (PricingService.GetParcelReferencePrice).</summary>
public sealed record ReferencePrice(Guid PeriodId, long ReferencePriceVnd, decimal? PriceDeviationPct);

/// <summary>Đọc giá tham chiếu từ pricing-service.</summary>
public interface IReferencePriceSource
{
    /// <summary>Giá bảng nhân hệ số K của thửa tại ngày <paramref name="effectiveOn"/>; không có bảng giá thì PRICE_REFERENCE_UNAVAILABLE.</summary>
    Task<ReferencePrice> GetAsync(Guid parcelId, DateOnly effectiveOn, long? declaredPriceVnd, CancellationToken cancellationToken);
}

/// <summary>Giấy tờ của hồ sơ (document.case_document).</summary>
public sealed record CaseDocumentInfo(
    Guid Id,
    string DocumentTypeCode,
    string FileName,
    int VersionNo,
    long SizeBytes,
    string MimeType,
    string SignatureStatus,
    string ReviewStatus,
    string? ReviewNote,
    DateTimeOffset UploadedAt,
    int Version,
    DateTimeOffset? DestroyedAt = null);

/// <summary>Loại giấy tờ (document.document_type).</summary>
public sealed record DocumentTypeInfo(string Code, string Name, bool IsRequired);

/// <summary>Đọc giấy tờ hồ sơ từ document-service.</summary>
public interface IDocumentDirectory
{
    /// <summary>ListCaseDocuments (bản hiện hành).</summary>
    Task<IReadOnlyList<CaseDocumentInfo>> ListCaseDocumentsAsync(Guid caseId, CancellationToken cancellationToken);

    /// <summary>ListDocumentTypes theo hình thức.</summary>
    Task<IReadOnlyList<DocumentTypeInfo>> ListDocumentTypesAsync(CaseType caseType, CancellationToken cancellationToken);

    /// <summary>
    /// GetDownloadUrl (task T2.C5): đổi khoá lưu do document-service cấp thành presigned URL ngắn hạn. Khoá không có hoặc không
    /// thuộc hồ sơ thì null; document-service không phản hồi thì INTEGRATION_UNAVAILABLE. Bên gọi kiểm quyền trước khi gọi.
    /// </summary>
    Task<DocumentDownloadInfo?> GetDownloadUrlAsync(Guid caseId, string storageKey, CancellationToken cancellationToken);
}

/// <summary>Đường tải ngắn hạn (DocumentService.GetDownloadUrl); khoá lưu không rời service (QT-C11).</summary>
public sealed record DocumentDownloadInfo(string DownloadUrl, DateTimeOffset ExpiresAt, string? FileName, DateTimeOffset? SignedAt);

/// <summary>
/// Trạng thái ghi mốc của một bản ghi trên lớp sổ cái primary (RecordAnchorStatus). Anchors là mọi lô chứa bản ghi
/// (LedgerAnchor, gồm cả lớp secondary, archive); rỗng khi bản ghi còn trong hàng đợi, chưa thuộc lô nào.
/// </summary>
public sealed record AnchorStatusInfo(string Status, string? VerificationCode, DateTimeOffset? AnchoredAt)
{
    /// <summary>Các lô chứa bản ghi (task T3.14 — V3 G-09: dựng AnchorRef đủ trường khi đã có lô).</summary>
    public IReadOnlyList<AnchorLayerInfo> Anchors { get; init; } = [];
}

/// <summary>
/// Một lô ghi mốc trên một lớp (LedgerAnchor của gddd.blockchain.v1). Giá trị chuỗi là snake_case của enum Postgres. Trường
/// lớp sổ cái không trả về thì null, không giả (CLAUDE.md ràng buộc 6).
/// </summary>
public sealed record AnchorLayerInfo(
    Guid Id,
    Guid AnchorGroupId,
    string AnchorMode,
    string Network,
    string AnchorRole,
    string Status,
    string CrossCheckStatus,
    string? MerkleRootHex,
    int? EventCount,
    string? ChainId,
    string? TxHash,
    long? BlockNumber,
    DateTimeOffset? SubmittedAt,
    DateTimeOffset? ConfirmedAt,
    int? RetryCount);

/// <summary>Đọc trạng thái ghi mốc từ blockchain-service (AnchorService.GetRecordAnchorStatus).</summary>
public interface IAnchorStatusSource
{
    /// <summary>Không có bản ghi hoặc không gọi được thì null (giao diện hiển thị "đang chờ ghi mốc", không mã giả).</summary>
    Task<AnchorStatusInfo?> GetAsync(string ledgerRecordType, Guid recordId, CancellationToken cancellationToken);
}

/// <summary>Kiểm cán bộ được phân công có quyền và phạm vi trên hồ sơ (AccessService.CheckDataScope).</summary>
public interface IOfficerScopeChecker
{
    /// <summary>true khi cán bộ đang hoạt động, có mã quyền, phạm vi phủ đơn vị và được giao hình thức.</summary>
    Task<bool> IsAllowedAsync(Guid officerId, string permissionCode, string adminUnitCode, CaseType caseType, CancellationToken cancellationToken);
}

/// <summary>
/// Chạy một việc trong phạm vi DI riêng của tài khoản dịch vụ (DataScopeContext.ForServiceAccount): dùng sau khi
/// giao dịch của công dân đã chốt, cho phần việc chính sách hàng chỉ cho người đọc nội dung hồ sơ (phân công, cờ
/// rủi ro) và cho tra ma trận tương thích trên mọi hồ sơ mở của thửa đất.
/// </summary>
public interface ISystemScope
{
    /// <summary>Chạy <paramref name="work"/> với người gọi là tiến trình <paramref name="processName"/>.</summary>
    Task<T> RunAsync<T>(string processName, Func<IServiceProvider, Task<T>> work);
}

/// <summary>Băm số định danh có muối, cùng cách với identity-service và land-parcel-service.</summary>
public interface INationalIdHasher
{
    /// <summary>SHA-256(số định danh + muối).</summary>
    byte[] Hash(string nationalId);
}

/// <summary>
/// Báo land-parcel-service thửa còn hay hết hồ sơ mở (LandParcelService.SetParcelCaseHold, QT-R8). land-parcel-service
/// tự đặt trade_status theo thứ tự ưu tiên; lời gọi idempotent.
/// </summary>
public interface IParcelCaseHold
{
    /// <summary>Trả trade_status sau lời gọi (null khi phản hồi không mang giá trị).</summary>
    Task<ParcelTradeStatus?> SetAsync(ParcelCaseHoldRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Thân SetParcelCaseHoldRequest (task T4.C0): có hồ sơ thì luôn gửi kèm <paramref name="CaseCode"/> và
/// <paramref name="CaseEnded"/> để land-parcel-service ghi trade_status_reason và bản chiếu parcel_open_case (QT-P7, QT-R8).
/// </summary>
/// <param name="ParcelId">shared.land_parcel.id.</param>
/// <param name="HasOpenCase">Thửa còn ít nhất một hồ sơ chưa kết thúc.</param>
/// <param name="CaseId">Hồ sơ gây ra lời gọi; null khi không gắn hồ sơ nào.</param>
/// <param name="CaseCode">transaction_case.case_code của <paramref name="CaseId"/>.</param>
/// <param name="CaseEnded">false: hồ sơ đang mở; true: hồ sơ vừa kết thúc; null: không đổi bản chiếu.</param>
public sealed record ParcelCaseHoldRequest(Guid ParcelId, bool HasOpenCase, Guid? CaseId = null, string? CaseCode = null, bool? CaseEnded = null);

/// <summary>Trạng thái một lớp sổ cái (GET /admin/ledger/status của blockchain-service).</summary>
/// <param name="Network">anchor_network.</param>
/// <param name="Status">healthy, degraded, down hoặc not_connected.</param>
/// <param name="PendingCount">Số bản ghi chờ ghi mốc trên lớp.</param>
public sealed record LedgerLayerStatus(string Network, string Status, long PendingCount);

/// <summary>
/// Đọc trạng thái lớp sổ cái để kiểm điều kiện cutover (docs/04 QT-S2a, QT-S2c) qua gRPC AnchorService.GetLedgerStatus
/// (QT-AL8). Không đọc được thì null, nghĩa là không xác nhận được điều kiện, và yêu cầu đổi lớp primary bị từ chối
/// LEDGER_CUTOVER_NOT_READY (thà không cutover còn hơn cutover mù).
/// </summary>
public interface ILedgerStatusSource
{
    /// <summary>Trạng thái của lớp; null khi không đọc được.</summary>
    Task<LedgerLayerStatus?> GetAsync(string network, CancellationToken cancellationToken);
}

/// <summary>Cán bộ nhận được phân công (AccessService.OfficerName).</summary>
public sealed record OfficerNameInfo(Guid Id, string FullName, string? UnitName, Guid? RegistryBranchId);

/// <summary>Chi nhánh Văn phòng Đăng ký đất đai (AccessService.ResolveRegistryBranch; phone thêm ở task T4.C2).</summary>
public sealed record RegistryBranchInfo(Guid Id, string BranchCode, string Name, string? Address, string? Phone = null);

/// <summary>Danh bạ cán bộ và chi nhánh của identity-service (AccessService, task T2.C3).</summary>
public interface IOfficerDirectory
{
    /// <summary>ListOfficersForAssignment: cán bộ đang hoạt động có vai trò, phạm vi phủ phường xã, được giao hình thức.</summary>
    Task<IReadOnlyList<OfficerNameInfo>> ListForAssignmentAsync(string roleCode, string adminUnitCode, CaseType caseType, CancellationToken cancellationToken);

    /// <summary>ResolveRegistryBranch; phường, xã chưa gán chi nhánh thì null.</summary>
    Task<RegistryBranchInfo?> ResolveRegistryBranchAsync(string adminUnitCode, CancellationToken cancellationToken);

    /// <summary>BatchGetOfficerNames cho một cán bộ (nhãn actor_label theo QT-AA1); không có thì null.</summary>
    Task<string?> GetOfficerNameAsync(Guid officerId, CancellationToken cancellationToken);

    /// <summary>BatchGetOfficerNames cho nhiều cán bộ (tối đa 200 mỗi lời gọi; chia lô ở hiện thực); id không có thì vắng mặt.</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetOfficerNamesAsync(IReadOnlyCollection<Guid> officerIds, CancellationToken cancellationToken);
}
