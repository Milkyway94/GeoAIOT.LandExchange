using LandParcel.Domain;

namespace LandParcel.Application;

/// <summary>
/// Sự kiện ilis.parcel_snapshot_synced v1 đã đọc (contracts/events/schemas/ilis.parcel_snapshot_synced.v1.schema.json).
/// Chủ sử dụng chỉ ở dạng băm và che (QT-E3).
/// </summary>
/// <param name="EventId">event_id của vỏ; khoá khử trùng.</param>
/// <param name="RequestId">request_id của vỏ.</param>
/// <param name="IlisParcelId">payload.ilis_parcel_id.</param>
/// <param name="ParcelId">payload.parcel_id.</param>
/// <param name="SyncJobId">payload.sync_job_id.</param>
/// <param name="SourceUpdatedAt">payload.source_updated_at.</param>
/// <param name="FetchedAt">payload.fetched_at.</param>
/// <param name="Parcel">payload.parcel.</param>
/// <param name="Certificates">payload.certificates.</param>
/// <param name="LandUsers">payload.land_users.</param>
/// <param name="Restrictions">payload.restrictions.</param>
public sealed record IlisParcelSnapshotEvent(
    Guid EventId,
    string? RequestId,
    string IlisParcelId,
    Guid? ParcelId,
    Guid? SyncJobId,
    DateTimeOffset? SourceUpdatedAt,
    DateTimeOffset FetchedAt,
    IlisSnapshotParcel Parcel,
    IReadOnlyList<IlisSnapshotCertificate> Certificates,
    IReadOnlyList<IlisSnapshotLandUser> LandUsers,
    IReadOnlyList<IlisSnapshotRestriction> Restrictions);

/// <summary>payload.parcel.</summary>
public sealed record IlisSnapshotParcel(
    string MapSheetNo,
    string ParcelNo,
    string? AdminUnitCode,
    string? AddressText,
    decimal AreaM2,
    string LandTypeCode,
    LandUseTermType TermType,
    DateOnly? TermEndDate);

/// <summary>Một phần tử payload.certificates.</summary>
/// <param name="IlisCertificateId">ilis_certificate_id.</param>
/// <param name="CertificateNo">certificate_no.</param>
/// <param name="IssuedDate">issued_date.</param>
/// <param name="Status">status.</param>
/// <param name="ReplacedByCertificateNo">
/// replaced_by_certificate_no (T4.C1, G-21, docs/05 mục 5.2): số Giấy chứng nhận mới đã thay giấy này; chỉ có khi
/// status = replaced. Vắng hoặc null khi iLIS không báo (CẦN CHỐT: CC-08).
/// </param>
public sealed record IlisSnapshotCertificate(
    string? IlisCertificateId, string CertificateNo, DateOnly? IssuedDate, CertificateStatus Status, string? ReplacedByCertificateNo = null);

/// <summary>Một phần tử payload.land_users (băm và che, không có họ tên đầy đủ).</summary>
public sealed record IlisSnapshotLandUser(PartyKind OwnerKind, string? OwnerRefHash, string? OwnerRefMasked, string OwnerNameMasked, decimal? ShareRatio);

/// <summary>Một phần tử payload.restrictions.</summary>
public sealed record IlisSnapshotRestriction(string DocumentNo, RestrictionType RestrictionType, string IssuingAuthority, DateOnly EffectiveFrom, DateOnly? EffectiveTo);

/// <summary>Chủ sử dụng đầy đủ đọc qua gRPC IlisService.GetIlisParcelSnapshot (kênh nội bộ, không qua Kafka).</summary>
/// <param name="OwnerKind">owner_kind.</param>
/// <param name="FullName">full_name.</param>
/// <param name="NationalIdHash">Băm có muối số định danh; null khi iLIS không có số.</param>
/// <param name="ShareRatio">share_ratio.</param>
public sealed record IlisLandUserDetail(PartyKind OwnerKind, string FullName, byte[]? NationalIdHash, decimal? ShareRatio);

/// <summary>
/// Nguồn họ tên đầy đủ của chủ sử dụng (integration-gateway, IlisService). Chỉ gọi khi tập chủ sử dụng
/// của ảnh dữ liệu khác bản sao, vì sự kiện không mang họ tên đầy đủ (QT-E3).
/// </summary>
public interface IIlisLandUserSource
{
    /// <summary>Chủ sử dụng hiện thời của thửa <paramref name="ilisParcelId"/> trên iLIS.</summary>
    Task<IReadOnlyList<IlisLandUserDetail>> GetLandUsersAsync(string ilisParcelId, CancellationToken cancellationToken);
}

/// <summary>Kết quả xử lý một ảnh dữ liệu iLIS.</summary>
public enum IlisSnapshotHandling
{
    /// <summary>Đã cập nhật bản sao, phát parcel.synced qua outbox.</summary>
    Applied,

    /// <summary>Sự kiện đã xử lý trước đó (khử trùng theo event_id).</summary>
    AlreadyApplied,

    /// <summary>Không có thửa tương ứng trên sàn (CẦN CHỐT: CC-141, mã cũ T1.6b-SNAPSHOT-NEW-PARCEL).</summary>
    ParcelNotFound,

    /// <summary>
    /// Ảnh dữ liệu có source_updated_at cũ hơn giá trị đang lưu: không áp (docs/05 mục 5.11 nguyên tắc 4).
    /// </summary>
    Stale,

    /// <summary>Ảnh dữ liệu không áp được vào bản sao (mã danh mục lạ, vi phạm ràng buộc); không thử lại.</summary>
    Rejected,
}

/// <summary>Khoá tra một thửa trên iLIS (GetIlisParcelSnapshotRequest.parcel_key): mã iLIS, hoặc vị trí khi chưa có mã.</summary>
/// <param name="IlisParcelId">land_parcel.ilis_parcel_id; null thì tra theo vị trí.</param>
/// <param name="MapSheetNo">Số tờ bản đồ.</param>
/// <param name="ParcelNo">Số thửa.</param>
/// <param name="AdminUnitCode">Mã phường, xã hiện hành của bản sao.</param>
public sealed record IlisParcelLookup(string? IlisParcelId, string MapSheetNo, string ParcelNo, string AdminUnitCode);

/// <summary>
/// Ảnh dữ liệu một thửa đọc trực tiếp iLIS qua gRPC <c>IlisService.GetIlisParcelSnapshot</c> (tra cứu theo yêu cầu,
/// docs/05 mục 5.2, không sinh sync_job). Khác sự kiện ilis.parcel_snapshot_synced: chủ sử dụng có họ tên đầy đủ
/// (kênh nội bộ) và không có source_updated_at (hợp đồng chưa có trường này).
/// </summary>
/// <param name="IlisParcelId">parcel.ilis_parcel_id.</param>
/// <param name="FetchedAt">fetched_at.</param>
/// <param name="Parcel">parcel (admin_unit_code null khi adapter chưa giải được).</param>
/// <param name="Certificates">certificates.</param>
/// <param name="LandUsers">land_users, họ tên đầy đủ. Dữ liệu cá nhân: không ghi log kỹ thuật.</param>
/// <param name="Restrictions">restrictions.</param>
public sealed record IlisOnDemandSnapshot(
    string IlisParcelId,
    DateTimeOffset FetchedAt,
    IlisSnapshotParcel Parcel,
    IReadOnlyList<IlisSnapshotCertificate> Certificates,
    IReadOnlyList<IlisLandUserDetail> LandUsers,
    IReadOnlyList<IlisSnapshotRestriction> Restrictions);

/// <summary>
/// Đọc trực tiếp ảnh dữ liệu một thửa từ iLIS qua integration-gateway (ở môi trường phát triển là giả lập
/// infra/mocks/). Chỉ đọc, không ghi về iLIS (ràng buộc 3). iLIS không có thửa thì null; integration-gateway hoặc
/// iLIS không phản hồi thì 502 INTEGRATION_UNAVAILABLE.
/// </summary>
public interface IIlisSnapshotSource
{
    /// <summary>Ảnh dữ liệu hiện thời của thửa <paramref name="lookup"/>.</summary>
    Task<IlisOnDemandSnapshot?> GetAsync(IlisParcelLookup lookup, CancellationToken cancellationToken);
}
