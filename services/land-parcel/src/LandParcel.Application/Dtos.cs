namespace LandParcel.Application;

// Mô hình phản hồi theo contracts/openapi (common.yaml và land-parcel-service.openapi.yaml). Tên
// thuộc tính PascalCase, tầng API tuần tự hoá snake_case; giá trị null không ghi ra.
// Enum ghi bằng chuỗi giá trị Postgres (EnumText).

/// <summary>AdminUnitRef.</summary>
public sealed record AdminUnitRefDto(string Code, string Name, string? Level, string? LegacyProvinceCode);

/// <summary>LandTypeRef.</summary>
public sealed record LandTypeRefDto(string Code, string Name);

/// <summary>OfficerRef (chỉ mã; họ tên do identity-service giữ).</summary>
public sealed record OfficerRefDto(Guid Id);

/// <summary>PageMeta.</summary>
public sealed record PageMetaDto(int Page, int PageSize, int TotalItems, int TotalPages, string? Sort = null, bool? ScopeFiltered = null);

/// <summary>Một trang kết quả.</summary>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, PageMetaDto Meta);

/// <summary>Point (common.yaml): kinh độ, vĩ độ EPSG:4326.</summary>
public sealed record PointDto(double Lon, double Lat);

/// <summary>
/// Thông tin công khai của thửa (PublicParcel), chỉ từ cột của view shared.public_land_parcel và tâm thửa
/// của view land_parcel.public_parcel_geometry. Trường schema cho phép mà view không có (term_end_date,
/// certificate_no, certificate_issued_date, ownership_form, use_origin, article55) không trả:
/// CẦN CHỐT: T1.C1-PUBLIC-COLUMNS.
/// </summary>
public sealed record PublicParcelDto(
    string ParcelCode,
    string MapSheetNo,
    string ParcelNo,
    string? AddressText,
    AdminUnitRefDto? AdminUnit,
    LandTypeRefDto? LandType,
    decimal AreaM2,
    string TermType,
    string? PlanningStatus,
    string TradeStatus,
    PointDto? Centroid);

/// <summary>LandTypePublic (GET /land-types).</summary>
public sealed record LandTypePublicDto(string Code, string Name, string GroupCode, bool IsTradable);

/// <summary>GeocodeResult (GET /map/geocode).</summary>
public sealed record GeocodeResultDto(string Kind, string Label, AdminUnitRefDto? AdminUnit, string? ParcelCode, PointDto Point, int Zoom, string? Bbox);

/// <summary>
/// ParcelPlanning (GET /map/parcels/{parcel_code}/planning). Đường công khai chỉ đọc view công khai
/// shared.public_land_parcel: planning_status và planning_affected_area_m2 (cột thêm ở db/shared V004, task
/// T2.C1). is_affected null khi chưa có dữ liệu diện tích (không được hiển thị thành "không vướng quy
/// hoạch"). CẦN CHỐT: T1.C1-PUBLIC-COLUMNS, T1.9-PLANNING-LAYER.
/// </summary>
public sealed record ParcelPlanningDto(string ParcelCode, string? PlanningStatus, decimal? PlanningAffectedAreaM2, bool? IsAffected);

/// <summary>Certificate.</summary>
public sealed record CertificateDto(
    Guid Id,
    string CertificateNo,
    DateOnly? IssuedDate,
    string? IssuedBy,
    string Status,
    string? IssuedAddressText,
    AdminUnitRefDto? IssuedAdminUnit,
    decimal? AreaM2,
    string? TermType,
    DateOnly? TermEndDate);

/// <summary>Thửa của một văn bản ngăn chặn.</summary>
public sealed record RestrictionParcelDto(string ParcelCode, AdminUnitRefDto? AdminUnit);

/// <summary>ParcelRestriction.</summary>
public sealed record RestrictionDto(
    Guid Id,
    string DocumentNo,
    string RestrictionType,
    string IssuingAuthority,
    RestrictionParcelDto? Parcel,
    DateOnly? IssuedDate,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string? EffectiveToNote,
    string Status,
    string Impact,
    decimal? AffectedAreaM2,
    IReadOnlyList<string> AffectsCondition,
    string Source,
    OfficerRefDto? EnteredBy,
    OfficerRefDto? ReleasedBy,
    DateTimeOffset? ReleasedAt,
    string? ReleaseNote,
    DateTimeOffset? LastCheckedAt,
    int Version);

/// <summary>Chủ sử dụng trong AdminParcel.owners (đã che số định danh).</summary>
public sealed record ParcelOwnerDto(string FullName, string? NationalIdMasked, string OwnerKind, decimal? ShareRatio, string MatchStatus);

/// <summary>Ứng viên đơn vị hiện hành (AdminParcelDetail.admin_unit_candidates).</summary>
public sealed record AdminUnitCandidateDto(AdminUnitRefDto AdminUnit, string? ResolutionHint);

/// <summary>
/// Thửa đất cho công dân (MyParcel) và cán bộ (AdminParcel, AdminParcelDetail). Phần của cán bộ để null
/// ở phản hồi công dân. reference_price (pricing-service) và case_history (transaction-service) không thuộc dữ
/// liệu của service này nên không có ở đây. open_case chỉ có ở MyParcel, lấy từ bản chiếu parcel_open_case (QT-P7).
/// </summary>
public sealed record ParcelDto(
    Guid Id,
    string ParcelCode,
    string MapSheetNo,
    string ParcelNo,
    string? AddressText,
    AdminUnitRefDto? AdminUnit,
    LandTypeRefDto? LandType,
    decimal AreaM2,
    string TermType,
    DateOnly? TermEndDate,
    CertificateDto? Certificate,
    string TradeStatus,
    string? TradeStatusReason,
    IReadOnlyList<RestrictionDto>? Restrictions,
    string? PlanningStatus,
    decimal? PlanningAffectedAreaM2,
    string SyncStatus,
    DateTimeOffset? SyncedAt,
    int Version,
    IReadOnlyList<ParcelOwnerDto>? Owners = null,
    string? AddressResolutionStatus = null,
    string? LegacyAddressText = null,
    AdminUnitRefDto? LegacyAdminUnit = null,
    IReadOnlyList<CertificateDto>? Certificates = null,
    IReadOnlyList<AdminUnitCandidateDto>? AdminUnitCandidates = null,
    OpenCaseDto? OpenCase = null);

/// <summary>
/// MyParcel.open_case (docs/04 QT-P7, task T4.C0): hồ sơ đang mở có held_at mới nhất của thửa. Chỉ case_id, case_code;
/// land-parcel-service không giữ state, step_no, citizen_action_required.
/// </summary>
public sealed record OpenCaseDto(Guid CaseId, string CaseCode);

/// <summary>Một đơn vị hành chính trong danh mục (kể cả bản ghi lịch sử).</summary>
public sealed record AdminUnitDto(
    string Code,
    string Name,
    string? ShortCode,
    string Level,
    string? ParentCode,
    string Status,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    string? PreviousCode,
    string? LegalBasis,
    string? LegacyProvinceCode,
    int Version);

/// <summary>
/// AdminUnitMapping (land-parcel-service.openapi.yaml). Sáu cột thật của admin_unit_mapping đi trước; các
/// trường cũ (legacy_address_text, mapping_version, effective_from, confidence) giữ theo hợp đồng nhưng
/// không phải cột db: CẦN CHỐT: CC-137.
/// </summary>
public sealed record AdminUnitMappingDto(
    Guid Id,
    string OldUnitCode,
    string NewUnitCode,
    bool IsAmbiguous,
    string? ResolutionHint,
    DateOnly EffectiveDate,
    string? LegalBasis,
    string LegacyAddressText,
    string? LegacyUnitCode,
    string? LegacyProvinceCode,
    AdminUnitRefDto? CurrentUnit,
    string Confidence,
    string MappingVersion,
    DateOnly EffectiveFrom,
    string? Note,
    int Version);

/// <summary>Một ứng viên trong AdminUnitResolveResult.</summary>
public sealed record ResolveCandidateDto(AdminUnitRefDto CurrentUnit, string Confidence, string? MatchedLegacyAddressText, Guid? MappingId);

/// <summary>AdminUnitResolveResult.</summary>
public sealed record AdminUnitResolveResultDto(string Query, IReadOnlyList<ResolveCandidateDto> Candidates, bool RequiresOfficerConfirmation);

/// <summary>
/// MapCluster: cụm theo phường, xã (không trả vị trí từng thửa). Không có status, status_counts: hai trường
/// đã đánh dấu deprecated ở hợp đồng (task T2.C1, CC-147), listing_status là dữ liệu của transaction-service.
/// </summary>
public sealed record MapClusterDto(
    double Lon,
    double Lat,
    int ParcelCount,
    long? PriceMinVnd,
    long? PriceMaxVnd,
    double? RadiusM,
    string AdminUnitCode);

/// <summary>Meta của /map/clusters.</summary>
public sealed record MapClusterMetaDto(int Zoom, string Bbox, int TotalInViewport);

/// <summary>Hàng chờ đối chiếu địa chỉ (GET /admin/parcels/address-resolution).</summary>
public sealed record AddressResolutionQueueDto(IReadOnlyList<ParcelDto> Items, IReadOnlyDictionary<string, int> CountByStatus);

/// <summary>
/// RestrictionCreateResult.side_effects. Chỉ ghi điều service này biết chắc: trade_status vừa đặt.
/// suspended_cases, notified_officers không trả: hồ sơ mở do transaction-service tự tìm và tạm dừng khi nhận
/// restriction.created, thông báo do notification-service gửi (không bịa danh sách).
/// </summary>
public sealed record RestrictionSideEffectsDto(string? ParcelTradeStatusSetTo);

/// <summary>RestrictionCreateResult = ParcelRestriction + side_effects.</summary>
public sealed record RestrictionCreateResultDto(RestrictionDto Restriction, RestrictionSideEffectsDto SideEffects);

/// <summary>Số liệu tổng hợp văn bản trong phạm vi (RestrictionListMeta, GET /admin/restrictions/summary).</summary>
/// <param name="ActiveCount">Văn bản đang hiệu lực (active, expiring).</param>
/// <param name="AffectedParcelCount">Số thửa có văn bản đang hiệu lực.</param>
/// <param name="NewLast7d">Văn bản ghi nhận trong 7 ngày gần nhất.</param>
/// <param name="ExpiringIn30d">Văn bản đang hiệu lực hết hiệu lực trong 30 ngày tới (BR-034).</param>
/// <param name="BySource">Văn bản đang hiệu lực theo nguồn.</param>
/// <param name="ByType">Văn bản đang hiệu lực theo restriction_type (task T2.C3); loại không có văn bản thì vắng.</param>
public sealed record RestrictionSummaryDto(
    int ActiveCount, int AffectedParcelCount, int NewLast7d, int ExpiringIn30d, IReadOnlyDictionary<string, int> BySource, IReadOnlyDictionary<string, int> ByType);

/// <summary>Một nguồn tiếp nhận văn bản (GET /admin/restrictions/sources).</summary>
/// <param name="Source">restriction_source.</param>
/// <param name="Label">Tên hiển thị.</param>
/// <param name="Mechanism">manual (nhập tay kèm bản scan) hoặc automatic (đầu nối).</param>
/// <param name="ActiveCount">Văn bản đang hiệu lực.</param>
/// <param name="PendingReviewCount">Văn bản chờ cán bộ rà.</param>
/// <param name="TotalCount">Mọi văn bản của nguồn trong phạm vi.</param>
public sealed record RestrictionSourceDto(string Source, string Label, string Mechanism, int ActiveCount, int PendingReviewCount, int TotalCount);
