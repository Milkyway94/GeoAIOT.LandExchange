using System.Globalization;
using Gddd.Errors;
using Microsoft.EntityFrameworkCore;

namespace LandParcel.Application;

/// <summary>
/// Hệ quy chiếu không gian. Cột hình học trong db/ khai SRID 4326 (parcel_geometry.geom,
/// admin_unit.boundary) và bản chiếu VN-2000 3405 (geom_3405); toạ độ đầu vào đổi về SRID lưu trữ
/// bằng ST_Transform.
/// CẦN CHỐT: hệ quy chiếu (CLAUDE.md "VN-2000 múi 3 độ hay EPSG:4326"). Tham số hoá ở đây; giá trị mặc
/// định theo cột của db/.
/// </summary>
public sealed class SpatialOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Spatial";

    /// <summary>SRID của cột lưu trữ (theo db/: 4326).</summary>
    public int StorageSrid { get; set; } = 4326;

    /// <summary>SRID của toạ độ client gửi lên (bbox, điểm).</summary>
    public int InputSrid { get; set; } = 4326;

    /// <summary>Bán kính tìm tối đa, mét. Tham số kỹ thuật, đề xuất của service.</summary>
    public double MaxRadiusMeters { get; set; } = 5000;
}

/// <summary>Điều kiện không gian của truy vấn thửa.</summary>
/// <param name="Bbox">Khung minX,minY,maxX,maxY theo SRID đầu vào.</param>
/// <param name="Point">Điểm (x, y) theo SRID đầu vào.</param>
/// <param name="RadiusMeters">Bán kính quanh <paramref name="Point"/>; null thì tìm thửa chứa điểm.</param>
/// <param name="WithinAdminUnitCode">Giao với ranh giới đơn vị hành chính có mã này.</param>
public sealed record SpatialFilter(double[]? Bbox, (double X, double Y)? Point, double? RadiusMeters, string? WithinAdminUnitCode)
{
    /// <summary>Không có điều kiện nào.</summary>
    public bool IsEmpty => Bbox is null && Point is null && WithinAdminUnitCode is null;

    /// <summary>Đọc tham số bbox (minLon,minLat,maxLon,maxLat), điểm và bán kính; sai thì VALIDATION_FAILED.</summary>
    public static SpatialFilter Parse(string? bbox, double? lon, double? lat, double? radiusMeters, string? withinAdminUnitCode, SpatialOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        double[]? box = null;
        if (!string.IsNullOrWhiteSpace(bbox))
        {
            box = ParseBbox(bbox);
        }

        (double, double)? point = null;
        if (lon is not null || lat is not null)
        {
            if (lon is not { } x || lat is not { } y || !double.IsFinite(x) || !double.IsFinite(y))
            {
                throw Invalid("lon", "lon_and_lat_required_together");
            }

            point = (x, y);
        }

        if (radiusMeters is { } r)
        {
            if (point is null)
            {
                throw Invalid("radius_m", "requires_lon_lat");
            }

            if (!double.IsFinite(r) || r <= 0 || r > options.MaxRadiusMeters)
            {
                throw Invalid("radius_m", "out_of_range");
            }
        }

        return new SpatialFilter(box, point, radiusMeters, string.IsNullOrWhiteSpace(withinAdminUnitCode) ? null : withinAdminUnitCode.Trim());
    }

    /// <summary>Đọc bbox dạng minX,minY,maxX,maxY.</summary>
    public static double[] ParseBbox(string bbox)
    {
        var parts = bbox.Split(',');
        if (parts.Length != 4)
        {
            throw Invalid("bbox", "expected_minlon_minlat_maxlon_maxlat");
        }

        var values = new double[4];
        for (var i = 0; i < 4; i++)
        {
            if (!double.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]) || !double.IsFinite(values[i]))
            {
                throw Invalid("bbox", "not_a_number");
            }
        }

        if (values[0] >= values[2] || values[1] >= values[3])
        {
            throw Invalid("bbox", "min_must_be_less_than_max");
        }

        return values;
    }

    private static GdddException Invalid(string field, string issue) =>
        new(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, issue)]);
}

/// <summary>
/// Truy vấn PostGIS trên land_parcel.parcel_geometry. Trả câu con mã thửa để ghép vào truy vấn thửa có
/// phạm vi: bảng hình học không có phạm vi riêng, nên kết quả luôn giao với <c>Parcels</c> (lớp 1 và
/// chính sách hàng của shared.land_parcel). Mọi giá trị đi bằng tham số.
/// </summary>
public static class SpatialQueries
{
    /// <summary>Mã thửa thoả điều kiện không gian (câu con, chưa thực thi).</summary>
    public static IQueryable<Guid> MatchingParcelIds(ILandParcelDb db, SpatialFilter filter, SpatialOptions options)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(options);
        var storage = options.StorageSrid;
        var input = options.InputSrid;
        var database = db.Context.Database;

        // Mỗi điều kiện là một câu con; giao các câu con lại.
        IQueryable<Guid>? ids = null;
        if (filter.Bbox is { } b)
        {
            var q = database.SqlQuery<Guid>($"""
                SELECT g.parcel_id AS "Value" FROM land_parcel.parcel_geometry g
                WHERE g.geom && ST_Transform(ST_MakeEnvelope({b[0]}, {b[1]}, {b[2]}, {b[3]}, {input}), {storage})
                  AND ST_Intersects(g.geom, ST_Transform(ST_MakeEnvelope({b[0]}, {b[1]}, {b[2]}, {b[3]}, {input}), {storage}))
                """);
            ids = Intersect(ids, q);
        }

        if (filter.Point is { } p)
        {
            var q = filter.RadiusMeters is { } radius
                ? database.SqlQuery<Guid>($"""
                    SELECT g.parcel_id AS "Value" FROM land_parcel.parcel_geometry g
                    WHERE ST_DWithin(ST_Transform(g.geom, 4326)::geography,
                                     ST_Transform(ST_SetSRID(ST_MakePoint({p.X}, {p.Y}), {input}), 4326)::geography,
                                     {radius})
                    """)
                : database.SqlQuery<Guid>($"""
                    SELECT g.parcel_id AS "Value" FROM land_parcel.parcel_geometry g
                    WHERE ST_Intersects(g.geom, ST_Transform(ST_SetSRID(ST_MakePoint({p.X}, {p.Y}), {input}), {storage}))
                    """);
            ids = Intersect(ids, q);
        }

        if (filter.WithinAdminUnitCode is { } code)
        {
            var q = database.SqlQuery<Guid>($"""
                SELECT g.parcel_id AS "Value" FROM land_parcel.parcel_geometry g
                JOIN land_parcel.admin_unit a ON a.code = {code}
                WHERE a.boundary IS NOT NULL AND ST_Intersects(g.geom, a.boundary)
                """);
            ids = Intersect(ids, q);
        }

        return ids ?? throw new ArgumentException("Điều kiện không gian rỗng.", nameof(filter));
    }

    private static IQueryable<Guid> Intersect(IQueryable<Guid>? left, IQueryable<Guid> right) =>
        left is null ? right : left.Where(id => right.Contains(id));
}
