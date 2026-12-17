using LandParcel.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandParcel.Application;

/// <summary>
/// Cửa vào dữ liệu của tầng ứng dụng. Cài đặt là DbContext kế thừa <c>Gddd.DataScope.ScopedDbContext</c>:
/// mọi truy vấn qua đây chịu bộ lọc phạm vi lớp 1 và chính sách hàng lớp 2 (ràng buộc 9, 10).
/// </summary>
public interface ILandParcelDb
{
    /// <summary>shared.land_parcel (lọc theo phạm vi).</summary>
    DbSet<Parcel> Parcels { get; }

    /// <summary>land_parcel.admin_unit (danh mục, không có phạm vi).</summary>
    DbSet<AdminUnit> AdminUnits { get; }

    /// <summary>land_parcel.admin_unit_mapping.</summary>
    DbSet<AdminUnitMapping> AdminUnitMappings { get; }

    /// <summary>land_parcel.land_type.</summary>
    DbSet<LandType> LandTypes { get; }

    /// <summary>land_parcel.certificate (chính sách hàng theo thửa).</summary>
    DbSet<Certificate> Certificates { get; }

    /// <summary>land_parcel.parcel_owner (nội dung, dữ liệu cá nhân).</summary>
    DbSet<ParcelOwner> ParcelOwners { get; }

    /// <summary>land_parcel.parcel_restriction.</summary>
    DbSet<ParcelRestriction> Restrictions { get; }

    /// <summary>land_parcel.parcel_geometry.</summary>
    DbSet<ParcelGeometry> Geometries { get; }

    /// <summary>shared.public_land_parcel (view công khai, chỉ đọc).</summary>
    DbSet<PublicParcelRow> PublicParcels { get; }

    /// <summary>land_parcel.public_parcel_geometry (view công khai, chỉ đọc).</summary>
    DbSet<PublicParcelGeometryRow> PublicParcelGeometries { get; }

    /// <summary>land_parcel.sync_error_queue (chỉ đọc, của integration-gateway).</summary>
    DbSet<SyncErrorQueueEntry> SyncErrors { get; }

    /// <summary>land_parcel.parcel_open_case (V014, chỉ thêm hoặc xoá; nguồn MyParcel.open_case, QT-P7).</summary>
    DbSet<ParcelOpenCase> OpenCases { get; }

    /// <summary>DbContext để ghi outbox và kiểm toán trong cùng giao dịch.</summary>
    DbContext Context { get; }
}
