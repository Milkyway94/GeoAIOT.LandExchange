using NetTopologySuite.Geometries;

namespace LandParcel.Domain;

/// <summary>
/// Hình học thửa qua view công khai land_parcel.public_parcel_geometry (db/land_parcel V004), đọc dưới
/// vai trò gddd_public_read. Chỉ thửa có trong shared.public_land_parcel; không có geom_3405,
/// computed_area_m2, source_srid, synced_at.
/// </summary>
public sealed class PublicParcelGeometryRow
{
    /// <summary>parcel_id.</summary>
    public Guid ParcelId { get; set; }

    /// <summary>geom.</summary>
    public MultiPolygon? Geom { get; set; }

    /// <summary>centroid.</summary>
    public Point? Centroid { get; set; }
}
