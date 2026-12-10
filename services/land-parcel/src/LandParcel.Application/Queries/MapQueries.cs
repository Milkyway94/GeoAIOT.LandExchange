using Gddd.DataScope;
using Gddd.Errors;
using Microsoft.EntityFrameworkCore;

namespace LandParcel.Application.Queries;

/// <summary>
/// Cụm gom thửa công khai (GET /map/clusters). Đường công khai chỉ đọc view shared.public_land_parcel
/// (không có hình học), nên cụm gom theo phường, xã: số thửa của view theo admin_unit_code, vị trí là
/// tâm đơn vị hành chính trong danh mục. Không lộ vị trí từng thửa.
/// CẦN CHỐT: T1.C1-PUBLIC-COLUMNS — nếu tâm thửa được công khai thì gom theo lưới thay vì theo đơn vị.
/// </summary>
public sealed class MapQueries(ILandParcelDb db, ActorContext actor, IDataScopeAccessor scope, ICatalogProvider catalogProvider)
{
    /// <summary>Cụm trong khung nhìn.</summary>
    public async Task<(IReadOnlyList<MapClusterDto> Clusters, MapClusterMetaDto Meta)> ClustersAsync(
        string? bbox, int? zoom, IReadOnlyList<string> landTypeCodes, long? priceMin, long? priceMax, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(landTypeCodes);
        if (actor.Kind != ActorKind.Public || scope.Current.Kind != DataScopeKind.Public)
        {
            throw new InvalidOperationException("Đường công khai phải chạy trong ngữ cảnh DataScopeContext.Public.");
        }

        if (zoom is not { } z || z is < 0 or > 22)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("zoom", "required_between_0_and_22")]);
        }

        if (string.IsNullOrWhiteSpace(bbox))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("bbox", "required")]);
        }

        if (priceMin is not null || priceMax is not null)
        {
            // Giá thuộc tin rao bán (transaction-service); service này không có dữ liệu giá để lọc.
            throw new GdddException(ErrorCodes.ValidationUnknownFilter, details: [new ErrorDetail("price_min", "not_supported_by_land_parcel_service")]);
        }

        var box = SpatialFilter.ParseBbox(bbox);
        var query = db.PublicParcels.AsNoTracking();
        if (landTypeCodes.Count > 0)
        {
            var codes = landTypeCodes.ToArray();
            query = query.Where(p => codes.Contains(p.LandTypeCode));
        }

        var counts = await query.GroupBy(p => p.AdminUnitCode)
            .Select(g => new { Code = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var catalog = await catalogProvider.GetAsync(cancellationToken);

        var clusters = new List<MapClusterDto>();
        foreach (var c in counts)
        {
            if (!catalog.Units.TryGetValue(c.Code, out var unit) || unit.Centroid is not { } centroid)
            {
                continue;
            }

            if (centroid.X < box[0] || centroid.X > box[2] || centroid.Y < box[1] || centroid.Y > box[3])
            {
                continue;
            }

            clusters.Add(new MapClusterDto(centroid.X, centroid.Y, c.Count, null, null, null, c.Code));
        }

        clusters.Sort((a, b) => string.CompareOrdinal(a.AdminUnitCode, b.AdminUnitCode));
        return (clusters, new MapClusterMetaDto(z, bbox, clusters.Sum(c => c.ParcelCount)));
    }
}
