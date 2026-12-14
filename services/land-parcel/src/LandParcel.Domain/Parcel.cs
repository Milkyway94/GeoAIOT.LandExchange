using Gddd.DataScope;
using Gddd.Errors;
using NetTopologySuite.Geometries;

namespace LandParcel.Domain;

/// <summary>Giá trị của cột text land_parcel.address_resolution_status (chk_parcel_addr_status).</summary>
public static class AddressResolutionStatus
{
    /// <summary>pending</summary>
    public const string Pending = "pending";

    /// <summary>auto_matched</summary>
    public const string AutoMatched = "auto_matched";

    /// <summary>needs_manual</summary>
    public const string NeedsManual = "needs_manual";

    /// <summary>unresolved</summary>
    public const string Unresolved = "unresolved";

    /// <summary>confirmed</summary>
    public const string Confirmed = "confirmed";

    /// <summary>Năm giá trị của CHECK.</summary>
    public static IReadOnlyList<string> All { get; } = [Pending, AutoMatched, NeedsManual, Unresolved, Confirmed];
}

/// <summary>
/// Thửa đất (bảng shared.land_parcel, chủ ghi: land-parcel-service, ADR-001 hệ quả 2). Bản sao đọc từ
/// VNPT iLIS, trừ các cột trạng thái do sàn tính. Sàn không ghi về iLIS và không tự hoà giải khi lệch
/// (CLAUDE.md ràng buộc 3): lệch thì tạm khoá giao dịch (<see cref="ApplySyncError"/>).
/// </summary>
public sealed partial class Parcel : IAdminUnitScoped
{
    private Parcel()
    {
        ParcelCode = string.Empty;
        MapSheetNo = string.Empty;
        ParcelNo = string.Empty;
        AdminUnitCode = string.Empty;
        AddressResolutionStatus = Domain.AddressResolutionStatus.Pending;
        LandTypeCode = string.Empty;
    }

    /// <summary>land_parcel.id.</summary>
    public Guid Id { get; private set; }

    /// <summary>land_parcel.parcel_code.</summary>
    public string ParcelCode { get; private set; }

    /// <summary>land_parcel.ilis_parcel_id.</summary>
    public string? IlisParcelId { get; private set; }

    /// <summary>land_parcel.map_sheet_no.</summary>
    public string MapSheetNo { get; private set; }

    /// <summary>land_parcel.parcel_no.</summary>
    public string ParcelNo { get; private set; }

    /// <summary>land_parcel.admin_unit_code: phường, xã hiện hành.</summary>
    public string AdminUnitCode { get; private set; }

    /// <summary>land_parcel.address_text.</summary>
    public string? AddressText { get; private set; }

    /// <summary>land_parcel.legacy_address_text: nguyên văn trên Giấy chứng nhận cấp trước 01/7/2025.</summary>
    public string? LegacyAddressText { get; private set; }

    /// <summary>land_parcel.legacy_admin_unit_code.</summary>
    public string? LegacyAdminUnitCode { get; private set; }

    /// <summary>land_parcel.address_resolution_status.</summary>
    public string AddressResolutionStatus { get; private set; }

    /// <summary>land_parcel.address_confirmed_by (identity.officer.id).</summary>
    public Guid? AddressConfirmedBy { get; private set; }

    /// <summary>land_parcel.address_confirmed_at.</summary>
    public DateTimeOffset? AddressConfirmedAt { get; private set; }

    /// <summary>land_parcel.land_type_code.</summary>
    public string LandTypeCode { get; private set; }

    /// <summary>land_parcel.area_m2.</summary>
    public decimal AreaM2 { get; private set; }

    /// <summary>land_parcel.area_m2_cadastral.</summary>
    public decimal? AreaM2Cadastral { get; private set; }

    /// <summary>land_parcel.ownership_form.</summary>
    public OwnershipForm? OwnershipForm { get; private set; }

    /// <summary>land_parcel.use_origin.</summary>
    public string? UseOrigin { get; private set; }

    /// <summary>land_parcel.term_type.</summary>
    public LandUseTermType TermType { get; private set; }

    /// <summary>land_parcel.term_end_date.</summary>
    public DateOnly? TermEndDate { get; private set; }

    /// <summary>land_parcel.planning_status.</summary>
    public string? PlanningStatus { get; private set; }

    /// <summary>land_parcel.planning_affected_area_m2.</summary>
    public decimal? PlanningAffectedAreaM2 { get; private set; }

    /// <summary>land_parcel.trade_status (sàn tính, không sao từ iLIS).</summary>
    public ParcelTradeStatus TradeStatus { get; private set; }

    /// <summary>land_parcel.trade_status_reason.</summary>
    public string? TradeStatusReason { get; private set; }

    /// <summary>land_parcel.sync_status.</summary>
    public ParcelSyncStatus SyncStatus { get; private set; }

    /// <summary>land_parcel.synced_at.</summary>
    public DateTimeOffset? SyncedAt { get; private set; }

    /// <summary>
    /// land_parcel.source_updated_at: thời điểm VNPT iLIS cập nhật bản ghi (docs/05 mục 5.11 nguyên tắc 4);
    /// null khi iLIS không trả (CC-08). So thứ tự ảnh dữ liệu theo cột này, không theo synced_at.
    /// </summary>
    public DateTimeOffset? SourceUpdatedAt { get; private set; }

    /// <summary>land_parcel.is_digitized.</summary>
    public bool IsDigitized { get; private set; }

    /// <summary>land_parcel.created_at.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>land_parcel.updated_at.</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>land_parcel.version (khoá lạc quan).</summary>
    public int Version { get; private set; }

    /// <summary>Hình học (land_parcel.parcel_geometry); có thể chưa có.</summary>
    public ParcelGeometry? Geometry { get; private set; }

    /// <summary>Giấy chứng nhận của thửa.</summary>
    public ICollection<Certificate> Certificates { get; private set; } = [];

    /// <summary>Chủ sử dụng (dữ liệu cá nhân).</summary>
    public ICollection<ParcelOwner> Owners { get; private set; } = [];

    /// <summary>Văn bản ngăn chặn và hạn chế quyền.</summary>
    public ICollection<ParcelRestriction> Restrictions { get; private set; } = [];

    /// <summary>
    /// Ghi nhận một lỗi đồng bộ iLIS loại lệch dữ liệu: đặt sync_status theo mã lỗi và tạm khoá giao
    /// dịch. Không đổi dữ liệu nguồn iLIS nào (không tự hoà giải). Thứ tự ưu tiên của docs/01 mục 5:
    /// not_digitized &gt; restricted &gt; locked, nên thửa chưa số hoá hoặc đang bị ngăn chặn giữ nguyên
    /// trade_status (vẫn không giao dịch được) nhưng sync_status vẫn ghi lệch.
    /// </summary>
    /// <returns>Thay đổi đã áp; <see cref="ParcelLockOutcome.None"/> khi mã lỗi không khoá thửa hoặc đã ghi nhận trước đó.</returns>
    public ParcelLockOutcome ApplySyncError(SyncErrorCode errorCode)
    {
        if (!ParcelLockPolicy.TryGetSyncStatus(errorCode, out var syncStatus))
        {
            return ParcelLockOutcome.None;
        }

        var reason = ParcelLockPolicy.ReasonText(errorCode);
        var newTradeStatus = TradeStatus is ParcelTradeStatus.NotDigitized or ParcelTradeStatus.Restricted
            ? TradeStatus
            : ParcelTradeStatus.Locked;

        if (SyncStatus == syncStatus && TradeStatus == newTradeStatus
            && (newTradeStatus != ParcelTradeStatus.Locked || TradeStatusReason == reason))
        {
            return ParcelLockOutcome.None; // giao lại cùng sự kiện: không ghi lần hai
        }

        var previous = TradeStatus;
        SyncStatus = syncStatus;
        TradeStatus = newTradeStatus;
        if (newTradeStatus == ParcelTradeStatus.Locked)
        {
            TradeStatusReason = reason;
        }

        Version++;
        return new ParcelLockOutcome(true, previous, newTradeStatus, syncStatus);
    }

    /// <summary>
    /// Cán bộ xác nhận phường, xã hiện hành cho thửa có địa chỉ cũ tách nhiều nơi (docs/04 mục 3.17,
    /// <c>parcel.admin_unit.resolve</c>). Đơn vị chọn phải nằm trong danh sách ứng viên. Không mở khoá
    /// thửa: lỗi đồng bộ đóng ở hàng đợi của integration-gateway (parcel.sync.resolve).
    /// </summary>
    public void ConfirmAdminUnit(string adminUnitCode, IReadOnlyCollection<string> candidateCodes, Guid officerId, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(candidateCodes);
        if (!candidateCodes.Contains(adminUnitCode, StringComparer.Ordinal))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, "Đơn vị hành chính không thuộc danh sách ứng viên.",
                details: [new ErrorDetail("admin_unit_code", "not_a_candidate")]);
        }

        if (AddressResolutionStatus == Domain.AddressResolutionStatus.Confirmed
            && string.Equals(AdminUnitCode, adminUnitCode, StringComparison.Ordinal))
        {
            throw new GdddException(ErrorCodes.ConflictDuplicate, "Đơn vị hành chính của thửa đã được xác nhận.");
        }

        AdminUnitCode = adminUnitCode;
        AddressResolutionStatus = Domain.AddressResolutionStatus.Confirmed;
        AddressConfirmedBy = officerId;
        AddressConfirmedAt = at;
        Version++;
    }

    /// <summary>Dựng thửa (dữ liệu giả lập trong kiểm thử, hoặc nạp từ bản sao iLIS).</summary>
    public static Parcel Create(
        Guid id,
        string parcelCode,
        string mapSheetNo,
        string parcelNo,
        string adminUnitCode,
        string landTypeCode,
        decimal areaM2,
        LandUseTermType termType,
        DateOnly? termEndDate = null,
        string? addressText = null,
        string? legacyAddressText = null,
        string? legacyAdminUnitCode = null,
        ParcelTradeStatus tradeStatus = ParcelTradeStatus.NotDigitized,
        ParcelSyncStatus syncStatus = ParcelSyncStatus.Syncing,
        string addressResolutionStatus = Domain.AddressResolutionStatus.Pending)
    {
        if (areaM2 <= 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("area_m2", "must_be_positive")]);
        }

        if (termType == LandUseTermType.FixedTerm && termEndDate is null)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("term_end_date", "required_for_fixed_term")]);
        }

        return new Parcel
        {
            Id = id,
            ParcelCode = parcelCode,
            MapSheetNo = mapSheetNo,
            ParcelNo = parcelNo,
            AdminUnitCode = adminUnitCode,
            LandTypeCode = landTypeCode,
            AreaM2 = decimal.Round(areaM2, 2),
            TermType = termType,
            TermEndDate = termEndDate,
            AddressText = addressText,
            LegacyAddressText = legacyAddressText,
            LegacyAdminUnitCode = legacyAdminUnitCode,
            TradeStatus = tradeStatus,
            SyncStatus = syncStatus,
            AddressResolutionStatus = addressResolutionStatus,
            Version = 1,
        };
    }
}

/// <summary>Kết quả của <see cref="Parcel.ApplySyncError"/>.</summary>
/// <param name="Changed">Có thay đổi.</param>
/// <param name="PreviousTradeStatus">trade_status trước.</param>
/// <param name="TradeStatus">trade_status sau.</param>
/// <param name="SyncStatus">sync_status sau.</param>
public sealed record ParcelLockOutcome(bool Changed, ParcelTradeStatus PreviousTradeStatus, ParcelTradeStatus TradeStatus, ParcelSyncStatus SyncStatus)
{
    /// <summary>Không thay đổi.</summary>
    public static ParcelLockOutcome None { get; } = new(false, default, default, default);
}

/// <summary>
/// Mã lỗi đồng bộ nào khoá thửa và đổi sync_status thành gì (docs/01 mục 5 dòng locked: ba mã
/// e_mismatch_owner, e_area_diff, e_addr_unresolved).
/// </summary>
public static class ParcelLockPolicy
{
    // CẦN CHỐT: T1.6-LOCK-ERROR-CODES — e_cert_not_found và e_other có khoá thửa không. docs/01 mục 5 chỉ
    // nêu ba mã; mặc định ở đây theo đúng ba mã đó, hai mã còn lại chỉ nằm ở hàng đợi cán bộ.
    // e_treasury_ref không gắn với thửa.

    /// <summary>sync_status ứng với mã lỗi; false nếu mã lỗi không khoá thửa.</summary>
    public static bool TryGetSyncStatus(SyncErrorCode code, out ParcelSyncStatus status)
    {
        switch (code)
        {
            case SyncErrorCode.MismatchOwner:
                status = ParcelSyncStatus.MismatchedOwner;
                return true;
            case SyncErrorCode.AreaDiff:
                status = ParcelSyncStatus.MismatchedArea;
                return true;
            case SyncErrorCode.AddrUnresolved:
                status = ParcelSyncStatus.MismatchedAddress;
                return true;
            default:
                status = default;
                return false;
        }
    }

    /// <summary>Mã lỗi đồng bộ ứng với sync_status đang báo lệch; false khi không lệch.</summary>
    public static bool TryGetErrorCode(ParcelSyncStatus status, out SyncErrorCode code)
    {
        switch (status)
        {
            case ParcelSyncStatus.MismatchedOwner:
                code = SyncErrorCode.MismatchOwner;
                return true;
            case ParcelSyncStatus.MismatchedArea:
                code = SyncErrorCode.AreaDiff;
                return true;
            case ParcelSyncStatus.MismatchedAddress:
                code = SyncErrorCode.AddrUnresolved;
                return true;
            default:
                code = default;
                return false;
        }
    }

    /// <summary>Lý do hiển thị (trade_status_reason).</summary>
    public static string ReasonText(SyncErrorCode code) => code switch
    {
        SyncErrorCode.MismatchOwner => "Tạm khoá giao dịch: tên chủ sử dụng trên sàn khác hồ sơ địa chính, chờ cán bộ địa chính xử lý.",
        SyncErrorCode.AreaDiff => "Tạm khoá giao dịch: diện tích lệch giữa trích lục bản đồ và Giấy chứng nhận, chờ cán bộ địa chính xử lý.",
        SyncErrorCode.AddrUnresolved => "Tạm khoá giao dịch: địa chỉ cũ chưa xác định được phường, xã mới, chờ cán bộ địa chính xử lý.",
        _ => "Tạm khoá giao dịch: lệch dữ liệu với hệ thống đăng ký đất đai, chờ cán bộ địa chính xử lý.",
    };

    /// <summary>Đổi chuỗi enum sync_error_code sang giá trị; false nếu không có trong enum.</summary>
    public static bool TryParseErrorCode(string? text, out SyncErrorCode code)
    {
        switch (text)
        {
            case "e_mismatch_owner": code = SyncErrorCode.MismatchOwner; return true;
            case "e_area_diff": code = SyncErrorCode.AreaDiff; return true;
            case "e_addr_unresolved": code = SyncErrorCode.AddrUnresolved; return true;
            case "e_treasury_ref": code = SyncErrorCode.TreasuryRef; return true;
            case "e_cert_not_found": code = SyncErrorCode.CertNotFound; return true;
            case "e_other": code = SyncErrorCode.Other; return true;
            default: code = default; return false;
        }
    }
}

/// <summary>Hình học thửa (bảng land_parcel.parcel_geometry), SRID theo cột của db.</summary>
public sealed class ParcelGeometry
{
    private ParcelGeometry()
    {
        Geom = MultiPolygon.Empty;
    }

    /// <summary>parcel_geometry.parcel_id.</summary>
    public Guid ParcelId { get; private set; }

    /// <summary>parcel_geometry.geom.</summary>
    public MultiPolygon Geom { get; private set; }

    /// <summary>parcel_geometry.centroid.</summary>
    public Point? Centroid { get; private set; }

    /// <summary>parcel_geometry.computed_area_m2.</summary>
    public decimal? ComputedAreaM2 { get; private set; }

    /// <summary>parcel_geometry.source_srid.</summary>
    public int? SourceSrid { get; private set; }

    /// <summary>parcel_geometry.synced_at.</summary>
    public DateTimeOffset? SyncedAt { get; private set; }

    /// <summary>parcel_geometry.version.</summary>
    public int Version { get; private set; }
}

/// <summary>Giấy chứng nhận (bảng land_parcel.certificate).</summary>
public sealed partial class Certificate
{
    private Certificate()
    {
        CertificateNo = string.Empty;
    }

    /// <summary>certificate.id.</summary>
    public Guid Id { get; private set; }

    /// <summary>certificate.parcel_id.</summary>
    public Guid ParcelId { get; private set; }

    /// <summary>certificate.certificate_no.</summary>
    public string CertificateNo { get; private set; }

    /// <summary>certificate.issued_date.</summary>
    public DateOnly? IssuedDate { get; private set; }

    /// <summary>certificate.issued_by.</summary>
    public string? IssuedBy { get; private set; }

    /// <summary>certificate.status.</summary>
    public CertificateStatus Status { get; private set; }

    /// <summary>certificate.issued_address_text: nguyên văn trên giấy, không chuẩn hoá.</summary>
    public string? IssuedAddressText { get; private set; }

    /// <summary>certificate.issued_admin_unit_code (có thể là mã cũ).</summary>
    public string? IssuedAdminUnitCode { get; private set; }

    /// <summary>certificate.area_m2.</summary>
    public decimal? AreaM2 { get; private set; }

    /// <summary>certificate.term_type.</summary>
    public LandUseTermType? TermType { get; private set; }

    /// <summary>certificate.term_end_date.</summary>
    public DateOnly? TermEndDate { get; private set; }

    /// <summary>certificate.replaced_by_id.</summary>
    public Guid? ReplacedById { get; private set; }

    /// <summary>certificate.synced_at.</summary>
    public DateTimeOffset? SyncedAt { get; private set; }

    /// <summary>certificate.version.</summary>
    public int Version { get; private set; }
}

/// <summary>
/// Chủ sử dụng (bảng land_parcel.parcel_owner). Dữ liệu cá nhân: chỉ ngữ cảnh được xem nội dung hồ sơ
/// mới đọc được (docs/06 RLS-03, AC-003), nên là <see cref="ICaseContent"/>.
/// </summary>
public sealed partial class ParcelOwner : ICaseContent
{
    private ParcelOwner()
    {
        FullName = string.Empty;
        MatchStatus = "matched";
    }

    /// <summary>parcel_owner.id.</summary>
    public Guid Id { get; private set; }

    /// <summary>parcel_owner.parcel_id.</summary>
    public Guid ParcelId { get; private set; }

    /// <summary>parcel_owner.certificate_id.</summary>
    public Guid? CertificateId { get; private set; }

    /// <summary>parcel_owner.owner_kind.</summary>
    public PartyKind OwnerKind { get; private set; }

    /// <summary>parcel_owner.full_name.</summary>
    public string FullName { get; private set; }

    /// <summary>parcel_owner.national_id_hash.</summary>
    public byte[]? NationalIdHash { get; private set; }

    /// <summary>parcel_owner.national_id_masked.</summary>
    public string? NationalIdMasked { get; private set; }

    /// <summary>parcel_owner.citizen_id.</summary>
    public Guid? CitizenId { get; private set; }

    /// <summary>parcel_owner.organization_id.</summary>
    public Guid? OrganizationId { get; private set; }

    /// <summary>parcel_owner.share_ratio.</summary>
    public decimal? ShareRatio { get; private set; }

    /// <summary>parcel_owner.is_primary.</summary>
    public bool IsPrimary { get; private set; }

    /// <summary>parcel_owner.valid_from.</summary>
    public DateOnly? ValidFrom { get; private set; }

    /// <summary>parcel_owner.valid_to.</summary>
    public DateOnly? ValidTo { get; private set; }

    /// <summary>parcel_owner.match_status.</summary>
    public string MatchStatus { get; private set; }
}

/// <summary>Văn bản ngăn chặn hoặc hạn chế quyền (bảng land_parcel.parcel_restriction).</summary>
public sealed partial class ParcelRestriction
{
    private ParcelRestriction()
    {
        DocumentNo = string.Empty;
        IssuingAuthority = string.Empty;
        AffectsCondition = [];
    }

    /// <summary>parcel_restriction.id.</summary>
    public Guid Id { get; private set; }

    /// <summary>parcel_restriction.parcel_id.</summary>
    public Guid ParcelId { get; private set; }

    /// <summary>Thửa của văn bản (để lọc phạm vi qua thửa).</summary>
    public Parcel? Parcel { get; private set; }

    /// <summary>parcel_restriction.document_no.</summary>
    public string DocumentNo { get; private set; }

    /// <summary>parcel_restriction.restriction_type.</summary>
    public RestrictionType RestrictionType { get; private set; }

    /// <summary>parcel_restriction.issuing_authority.</summary>
    public string IssuingAuthority { get; private set; }

    /// <summary>parcel_restriction.issued_date.</summary>
    public DateOnly? IssuedDate { get; private set; }

    /// <summary>parcel_restriction.effective_from.</summary>
    public DateOnly EffectiveFrom { get; private set; }

    /// <summary>parcel_restriction.effective_to.</summary>
    public DateOnly? EffectiveTo { get; private set; }

    /// <summary>parcel_restriction.effective_to_note.</summary>
    public string? EffectiveToNote { get; private set; }

    /// <summary>parcel_restriction.status.</summary>
    public RestrictionStatus Status { get; private set; }

    /// <summary>parcel_restriction.impact.</summary>
    public RestrictionImpact Impact { get; private set; }

    /// <summary>parcel_restriction.affected_area_m2.</summary>
    public decimal? AffectedAreaM2 { get; private set; }

    /// <summary>parcel_restriction.affects_condition.</summary>
    public VerificationConditionCode[] AffectsCondition { get; private set; }

    /// <summary>parcel_restriction.source.</summary>
    public RestrictionSource Source { get; private set; }

    /// <summary>parcel_restriction.entered_by.</summary>
    public Guid? EnteredBy { get; private set; }

    /// <summary>parcel_restriction.released_by.</summary>
    public Guid? ReleasedBy { get; private set; }

    /// <summary>parcel_restriction.released_at.</summary>
    public DateTimeOffset? ReleasedAt { get; private set; }

    /// <summary>parcel_restriction.release_note.</summary>
    public string? ReleaseNote { get; private set; }

    /// <summary>parcel_restriction.last_checked_at.</summary>
    public DateTimeOffset? LastCheckedAt { get; private set; }

    /// <summary>parcel_restriction.version.</summary>
    public int Version { get; private set; }

    /// <summary>Đang hiệu lực (active hoặc expiring).</summary>
    public bool IsInForce => Status is RestrictionStatus.Active or RestrictionStatus.Expiring;
}

/// <summary>
/// Một mục hàng đợi lỗi đồng bộ (land_parcel.sync_error_queue) do integration-gateway ghi. Service này
/// chỉ ĐỌC (db/land_parcel/migrations/V003__access.sql: S trên sync_error_queue), không tạo, không sửa.
/// </summary>
public sealed class SyncErrorQueueEntry
{
    /// <summary>sync_error_queue.id.</summary>
    public Guid Id { get; private set; }

    /// <summary>sync_error_queue.parcel_id.</summary>
    public Guid? ParcelId { get; private set; }

    /// <summary>sync_error_queue.locked_parcel.</summary>
    public bool LockedParcel { get; private set; }

    /// <summary>sync_error_queue.error_code (enum common.sync_error_code, đọc dạng chuỗi).</summary>
    public string ErrorCode { get; private set; } = string.Empty;

    /// <summary>sync_error_queue.status (enum land_parcel.sync_error_status, đọc dạng chuỗi).</summary>
    public string Status { get; private set; } = string.Empty;

    /// <summary>sync_error_queue.resolution_action.</summary>
    public string? ResolutionAction { get; private set; }

    /// <summary>sync_error_queue.external_value (jsonb): giá trị theo hệ thống ngoài, có thể chứa dữ liệu cá nhân.</summary>
    public string? ExternalValue { get; private set; }

    /// <summary>sync_error_queue.admin_unit_candidate_codes (db/land_parcel V008).</summary>
    public string[] AdminUnitCandidateCodes { get; private set; } = [];

    /// <summary>Còn mở (open hoặc investigating), chưa có quyết định của cán bộ.</summary>
    public bool IsOpen => Status is "open" or "investigating";
}

/// <summary>
/// Thửa qua view công khai shared.public_land_parcel (docs/06 AC-004), đọc dưới vai trò gddd_public_read.
/// Chỉ có cột của view. CẦN CHỐT: T1.C1-PUBLIC-COLUMNS — danh sách cột công khai.
/// </summary>
public sealed class PublicParcelRow
{
    /// <summary>id.</summary>
    public Guid Id { get; set; }

    /// <summary>parcel_code.</summary>
    public string ParcelCode { get; set; } = string.Empty;

    /// <summary>map_sheet_no.</summary>
    public string MapSheetNo { get; set; } = string.Empty;

    /// <summary>parcel_no.</summary>
    public string ParcelNo { get; set; } = string.Empty;

    /// <summary>admin_unit_code.</summary>
    public string AdminUnitCode { get; set; } = string.Empty;

    /// <summary>address_text.</summary>
    public string? AddressText { get; set; }

    /// <summary>land_type_code.</summary>
    public string LandTypeCode { get; set; } = string.Empty;

    /// <summary>area_m2.</summary>
    public decimal AreaM2 { get; set; }

    /// <summary>term_type.</summary>
    public LandUseTermType TermType { get; set; }

    /// <summary>planning_status.</summary>
    public string? PlanningStatus { get; set; }

    /// <summary>trade_status.</summary>
    public ParcelTradeStatus TradeStatus { get; set; }

    /// <summary>planning_affected_area_m2 (thêm vào view ở db/shared V004, task T2.C1).</summary>
    public decimal? PlanningAffectedAreaM2 { get; set; }
}
