using System.Net;
using Gddd.Pricing.Domain;
using Gddd.Time;

namespace Gddd.Pricing.Application;

/// <summary>Thông tin thửa đất pricing-service cần, lấy qua gRPC LandParcelService (không đọc chéo schema).</summary>
/// <param name="Id">shared.land_parcel.id.</param>
/// <param name="ParcelCode">land_parcel.parcel_code.</param>
/// <param name="AdminUnitCode">Phường, xã hiện hành.</param>
/// <param name="LandTypeCode">Loại đất.</param>
/// <param name="Area">Diện tích (land_parcel.area_m2).</param>
public sealed record ParcelSnapshot(Guid Id, string ParcelCode, string AdminUnitCode, string LandTypeCode, AreaM2 Area);

/// <summary>Đơn vị hành chính rút gọn (common.yaml AdminUnitRef), lấy từ land-parcel-service.</summary>
/// <param name="Code">admin_unit.code.</param>
/// <param name="Name">admin_unit.name.</param>
/// <param name="Level">admin_unit.level (city, ward, commune); null khi không rõ.</param>
/// <param name="LegacyProvinceCode">admin_unit.legacy_province_code.</param>
/// <param name="LegacyProvinceName">
/// Tên hiển thị của địa bàn cũ ứng với <paramref name="LegacyProvinceCode"/>, lấy từ cấu hình của bản triển khai
/// (common.yaml AdminUnitRef.legacy_province_name); null khi không có mã hoặc không có cấu hình. CẦN CHỐT: CC-99.
/// </param>
public sealed record AdminUnitInfo(string Code, string Name, string? Level, string? LegacyProvinceCode, string? LegacyProvinceName = null);

/// <summary>Tra thửa đất và đơn vị hành chính ở land-parcel-service.</summary>
public interface ILandParcelDirectory
{
    /// <summary>Thửa theo id; null khi land-parcel-service trả NOT_FOUND.</summary>
    Task<ParcelSnapshot?> FindParcelAsync(Guid parcelId, CancellationToken cancellationToken);

    /// <summary>Thửa theo land_parcel.parcel_code (RPC GetParcelByCode); null khi land-parcel-service trả NOT_FOUND.</summary>
    Task<ParcelSnapshot?> FindParcelByCodeAsync(string parcelCode, CancellationToken cancellationToken);

    /// <summary>Đơn vị hành chính theo mã; null khi không có.</summary>
    Task<AdminUnitInfo?> FindAdminUnitAsync(string adminUnitCode, CancellationToken cancellationToken);
}

/// <summary>Vùng giá trị và vị trí của một thửa trong một kỳ bảng giá.</summary>
/// <param name="ZoneCode">land_price_zone.zone_code.</param>
/// <param name="Position">Vị trí 1–4.</param>
public sealed record ParcelZoneAssignment(string ZoneCode, LandPricePosition Position);

/// <summary>
/// Xác định vùng giá trị và vị trí của một thửa.
/// CẦN CHỐT: CC-104 (T0.5-PRICE-POSITION) — quy tắc xác định vùng và vị trí chưa chốt, lược đồ chưa có
/// cột nối thửa với vùng giá. Hiện thực mặc định chỉ đọc khai báo tường minh, không suy đoán (không suy
/// từ hình học, tên đường hay địa chỉ). Không xác định được thì trả null; bên gọi không trả con số nào.
/// </summary>
public interface IParcelPriceZoneResolver
{
    /// <summary>Vùng và vị trí của thửa trong kỳ <paramref name="periodId"/>; null khi chưa xác định được.</summary>
    ValueTask<ParcelZoneAssignment?> ResolveAsync(ParcelSnapshot parcel, Guid periodId, CancellationToken cancellationToken);
}

/// <summary>Tóm tắt một kỳ bảng giá (gom các dòng land_price_table cùng period_id).</summary>
/// <param name="PeriodId">period_id.</param>
/// <param name="PeriodName">period_name.</param>
/// <param name="ValidFrom">Ngày bắt đầu áp dụng.</param>
/// <param name="ValidTo">Ngày hết áp dụng; null là đang áp dụng.</param>
/// <param name="LegalBasis">Căn cứ ban hành.</param>
/// <param name="PriceRowCount">Số dòng giá.</param>
public sealed record PricePeriodSummary(Guid PeriodId, string PeriodName, DateOnly ValidFrom, DateOnly? ValidTo, string? LegalBasis, int PriceRowCount);

/// <summary>Yêu cầu phân trang (docs/04 mục 1.2).</summary>
/// <param name="Page">Trang, từ 1.</param>
/// <param name="PageSize">Cỡ trang, 1–100.</param>
public sealed record PageRequest(int Page, int PageSize)
{
    /// <summary>Cỡ trang mặc định.</summary>
    public const int DefaultPageSize = 20;

    /// <summary>Cỡ trang lớn nhất.</summary>
    public const int MaxPageSize = 100;

    /// <summary>Số dòng bỏ qua.</summary>
    public int Skip => (Page - 1) * PageSize;
}

/// <summary>Một trang kết quả.</summary>
/// <typeparam name="T">Kiểu phần tử.</typeparam>
/// <param name="Items">Phần tử.</param>
/// <param name="TotalItems">Tổng số phần tử.</param>
public sealed record PageResult<T>(IReadOnlyList<T> Items, int TotalItems);

/// <summary>Một vùng giá kèm dòng giá của nó.</summary>
/// <param name="Zone">Vùng.</param>
/// <param name="Row">Dòng giá.</param>
public sealed record ZonePriceRow(LandPriceZone Zone, LandPriceTableRow Row);

/// <summary>Yêu cầu cập nhật hệ số K đã kiểm dạng; trường vắng giữ giá trị hiện có.</summary>
/// <param name="Coefficient">Hệ số mới.</param>
/// <param name="ValidFrom">Ngày bắt đầu mới; null giữ hiện có.</param>
/// <param name="ValidTo">Ngày hết hiệu lực mới; chỉ dùng khi <paramref name="ValidToSpecified"/>.</param>
/// <param name="ValidToSpecified">Yêu cầu có mặt trường valid_to (cho phép đặt null).</param>
/// <param name="LegalBasis">Căn cứ pháp lý mới; chỉ dùng khi <paramref name="LegalBasisSpecified"/>.</param>
/// <param name="LegalBasisSpecified">Yêu cầu có mặt trường legal_basis.</param>
public sealed record KCoefficientUpdate(decimal Coefficient, DateOnly? ValidFrom, DateOnly? ValidTo, bool ValidToSpecified, string? LegalBasis, bool LegalBasisSpecified);

/// <summary>Đọc bảng giá, vùng giá và hệ số K.</summary>
public interface IPricingReadStore
{
    /// <summary>Các kỳ có dòng giá hiệu lực tại ngày <paramref name="day"/>.</summary>
    Task<IReadOnlyList<PricePeriodSummary>> FindPeriodsEffectiveOnAsync(DateOnly day, CancellationToken cancellationToken);

    /// <summary>Một kỳ theo mã; null khi không có.</summary>
    Task<PricePeriodSummary?> FindPeriodAsync(Guid periodId, CancellationToken cancellationToken);

    /// <summary>Vùng theo mã trong một kỳ.</summary>
    Task<LandPriceZone?> FindZoneAsync(Guid periodId, string zoneCode, CancellationToken cancellationToken);

    /// <summary>Các dòng giá của một vùng, một loại đất trong một kỳ.</summary>
    Task<IReadOnlyList<LandPriceTableRow>> ListPriceRowsAsync(Guid periodId, Guid zoneId, string landTypeCode, CancellationToken cancellationToken);

    /// <summary>Mọi phiên bản hệ số K của một loại đất.</summary>
    Task<IReadOnlyList<KCoefficient>> ListKCoefficientsAsync(string landTypeCode, CancellationToken cancellationToken);

    /// <summary>Một hệ số K theo id; null khi không có.</summary>
    Task<KCoefficient?> FindKCoefficientAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Toàn bộ hệ số K (mọi loại đất, địa bàn, kỳ hiệu lực) cho xuất bảng giá.</summary>
    Task<IReadOnlyList<KCoefficient>> ListAllKCoefficientsAsync(CancellationToken cancellationToken);

    /// <summary>Mọi dòng giá của một kỳ kèm vùng giá, cho xuất bảng giá toàn thành phố.</summary>
    Task<IReadOnlyList<ZonePriceRow>> ListExportRowsAsync(Guid periodId, CancellationToken cancellationToken);

    /// <summary>Danh sách kỳ, mới nhất trước.</summary>
    Task<PageResult<PricePeriodSummary>> ListPeriodsAsync(PageRequest page, CancellationToken cancellationToken);

    /// <summary>Danh sách hệ số K, mới nhất trước.</summary>
    Task<PageResult<KCoefficient>> ListKCoefficientsPageAsync(PageRequest page, CancellationToken cancellationToken);

    /// <summary>Vùng giá trị của một phường, xã trong một kỳ; có <paramref name="landTypeCode"/> thì chỉ vùng có giá cho loại đất đó.</summary>
    Task<PageResult<LandPriceZone>> ListZonesAsync(Guid periodId, string adminUnitCode, string? landTypeCode, PageRequest page, CancellationToken cancellationToken);

    /// <summary>Dòng giá của mọi vùng thuộc một phường, xã trong một kỳ, cùng loại đất và vị trí.</summary>
    Task<IReadOnlyList<ZonePriceRow>> ListZonePricesAsync(
        Guid periodId, string adminUnitCode, string landTypeCode, LandPricePosition position, CancellationToken cancellationToken);

    /// <summary>Dựng lại nội dung đã ban hành của một kỳ (cho idempotency); null khi kỳ chưa có.</summary>
    Task<PricePeriodContent?> LoadPeriodContentAsync(Guid periodId, CancellationToken cancellationToken);
}

/// <summary>Người thực hiện thao tác hành chính, ghi vào nhật ký kiểm toán.</summary>
/// <param name="OfficerId">identity.officer.id.</param>
/// <param name="RoleCode">Vai trò lúc thao tác.</param>
/// <param name="RequestId">X-Request-Id.</param>
/// <param name="ClientIp">Địa chỉ IP nguồn.</param>
/// <param name="UserAgent">Chuỗi trình duyệt.</param>
/// <param name="SessionId">sid của phiên.</param>
/// <param name="FullName">Họ tên cán bộ từ identity-service cho nhãn actor_label (docs/04 QT-AA1); null khi không tra được.</param>
public sealed record ActorContext(Guid OfficerId, string? RoleCode, string? RequestId, IPAddress? ClientIp, string? UserAgent, string? SessionId, string? FullName = null);

/// <summary>Kết quả ghi một kỳ mới.</summary>
public enum IssueWriteOutcome
{
    /// <summary>Đã ghi.</summary>
    Created,

    /// <summary>Kỳ cùng mã đã có (gọi lại cùng khoá idempotency).</summary>
    AlreadyExists,
}

/// <summary>Ghi kỳ bảng giá mới, đóng hiệu lực kỳ trước và ghi kiểm toán trong cùng một giao dịch.</summary>
public interface IPricePeriodWriter
{
    /// <summary>
    /// Ghi <paramref name="content"/>. Trong cùng giao dịch: đóng hiệu lực các dòng giá và hệ số K đang áp
    /// dụng bị thay thế, ghi sự kiện audit.entry_recorded vào outbox (AC-053). Lỗi bất kỳ bước nào thì
    /// không bước nào được cam kết.
    /// </summary>
    Task<(IssueWriteOutcome Outcome, int ClosedRows)> IssueAsync(PricePeriodContent content, ActorContext actor, CancellationToken cancellationToken);
}

/// <summary>Cập nhật một hệ số K và ghi kiểm toán trong cùng giao dịch.</summary>
public interface IKCoefficientWriter
{
    /// <summary>
    /// Cập nhật hệ số K theo <paramref name="expectedVersion"/> (If-Match); phiên bản lệch trả CONFLICT_STALE_VERSION,
    /// trùng khoá (land_type_code, admin_unit_code, valid_from) trả CONFLICT_DUPLICATE. Ghi audit.entry_recorded
    /// với giá trị cũ và mới, không có nhánh bỏ qua kiểm toán.
    /// </summary>
    Task<KCoefficient> UpdateAsync(Guid id, int expectedVersion, KCoefficientUpdate update, ActorContext actor, CancellationToken cancellationToken);
}

/// <summary>Ngữ cảnh phân quyền của cán bộ, đọc từ identity-service mỗi yêu cầu (docs/06 mục 5.3, AC-005).</summary>
/// <param name="OfficerId">identity.officer.id.</param>
/// <param name="IsActive">account_status = active.</param>
/// <param name="RoleCodes">Vai trò đang hiệu lực.</param>
/// <param name="PermissionCodes">Mã quyền đang hiệu lực (role_permission).</param>
public sealed record OfficerAccess(Guid OfficerId, bool IsActive, IReadOnlyList<string> RoleCodes, IReadOnlySet<string> PermissionCodes)
{
    /// <summary>Có mã quyền và tài khoản đang hoạt động.</summary>
    public bool Has(string permissionCode) => IsActive && PermissionCodes.Contains(permissionCode);
}

/// <summary>Kết quả tra cán bộ theo claim sub.</summary>
/// <param name="Access">Ngữ cảnh phân quyền.</param>
/// <param name="SessionActive">Có khi tra kèm sid: true khi phiên còn hiệu lực; null khi không gửi sid.</param>
public sealed record OfficerLookup(OfficerAccess Access, bool? SessionActive);

/// <summary>Đọc vai trò và mã quyền của cán bộ qua gRPC AccessService (identity-service).</summary>
public interface IOfficerAccessProvider
{
    /// <summary>
    /// Tra cán bộ theo officer.external_id (claim sub) bằng GetOfficerAccessContextByExternalId, kèm
    /// <paramref name="sid"/> để kiểm phiên trong cùng lời gọi; null khi identity-service trả NOT_FOUND.
    /// </summary>
    Task<OfficerLookup?> GetByExternalIdAsync(string externalId, string? sid, CancellationToken cancellationToken);

    /// <summary>Họ tên cán bộ (BatchGetOfficerNames) cho nhãn actor_label (QT-AA1); không tra được thì null.</summary>
    Task<string?> GetOfficerNameAsync(Guid officerId, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
}
