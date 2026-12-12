using System.Globalization;
using Gddd.DataScope;
using Gddd.Errors;
using Gddd.Time;
using LandParcel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NetTopologySuite.Geometries;

namespace LandParcel.Application.Queries;

/// <summary>Tham số bản đồ công khai. Giá trị mặc định là đề xuất của service (task T1.6b), đổi trong cấu hình.</summary>
public sealed class MapOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Map";

    /// <summary>Mức thu phóng đề nghị khi tìm thấy phường, xã.</summary>
    public int AdminUnitZoom { get; set; } = 14;

    /// <summary>Mức thu phóng đề nghị khi tìm thấy thửa hoặc địa chỉ thửa.</summary>
    public int ParcelZoom { get; set; } = 18;
}

/// <summary>Một kết quả tìm thửa trong chỉ mục công khai (chỉ cột công khai).</summary>
public sealed record PublicParcelHit(Guid Id, string ParcelCode, string AdminUnitCode, string? AddressText);

/// <summary>Tìm thửa trong chỉ mục công khai Elasticsearch (ADR-016).</summary>
public interface IPublicParcelSearch
{
    /// <summary>Tìm theo mã thửa, địa chỉ, tên phường xã (kể cả tên cũ), có dấu hoặc không dấu.</summary>
    Task<IReadOnlyList<PublicParcelHit>> SearchAsync(string text, string? adminUnitCode, int size, CancellationToken cancellationToken);
}

/// <summary>
/// Truy vấn công khai không đăng nhập: danh mục phường xã, loại đất, tìm địa chỉ. Danh mục là dữ liệu công
/// khai (không có phạm vi, không có dữ liệu cá nhân); thửa chỉ đọc qua view công khai và chỉ mục công khai.
/// </summary>
public sealed class PublicQueries(
    ILandParcelDb db,
    ActorContext actor,
    IDataScopeAccessor scope,
    ICatalogProvider catalogProvider,
    IPublicParcelSearch search,
    IOptions<MapOptions> mapOptions,
    TimeProvider timeProvider)
{
    /// <summary>Số kết quả mặc định của /map/geocode.</summary>
    public const int DefaultGeocodeLimit = 5;

    private DateOnly Today => DateOnly.FromDateTime(VietnamTime.ToDisplay(timeProvider.GetUtcNow()).DateTime);

    /// <summary>GET /admin-units: phường, xã hiệu lực vào ngày <paramref name="validOn"/>; không có cấp huyện.</summary>
    public async Task<IReadOnlyList<AdminUnitRefDto>> AdminUnitsAsync(string? level, string? legacyProvinceCode, DateOnly? validOn, CancellationToken cancellationToken)
    {
        RequirePublic();
        AdminUnitLevel? wanted = level switch
        {
            null or "" => null,
            "ward" => AdminUnitLevel.Ward,
            "commune" => AdminUnitLevel.Commune,
            _ => throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("level", "unknown_value")]),
        };
        var day = validOn ?? Today;
        var catalog = await catalogProvider.GetAsync(cancellationToken);
        return [.. catalog.Units.Values
            .Where(u => u.Level is AdminUnitLevel.Ward or AdminUnitLevel.Commune)
            .Where(u => wanted is null || u.Level == wanted)
            .Where(u => u.IsValidOn(day))
            .Where(u => string.IsNullOrEmpty(legacyProvinceCode) || string.Equals(u.LegacyProvinceCode, legacyProvinceCode, StringComparison.Ordinal))
            .OrderBy(u => u.Code, StringComparer.Ordinal)
            .Select(u => catalog.UnitRef(u.Code)!)];
    }

    /// <summary>GET /land-types: loại đất đang dùng, theo sort_order.</summary>
    public async Task<IReadOnlyList<LandTypePublicDto>> LandTypesAsync(CancellationToken cancellationToken)
    {
        RequirePublic();
        var catalog = await catalogProvider.GetAsync(cancellationToken);
        return [.. catalog.LandTypes.Values
            .Where(t => t.IsActive)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Code, StringComparer.Ordinal)
            .Select(t => new LandTypePublicDto(t.Code, t.Name, t.GroupCode, t.IsTradable))];
    }

    /// <summary>
    /// GET /map/geocode: phường, xã đang hiệu lực khớp tên, rồi thửa khớp mã hoặc địa chỉ trong chỉ mục công
    /// khai; toạ độ thửa từ view land_parcel.public_parcel_geometry. Không trả chủ sử dụng. Mảng rỗng khi
    /// không tìm thấy.
    /// </summary>
    public async Task<IReadOnlyList<GeocodeResultDto>> GeocodeAsync(string? q, string? adminUnitCode, int? limit, CancellationToken cancellationToken)
    {
        RequirePublic();
        var text = q?.Trim() ?? string.Empty;
        if (text.Length is < 2 or > 200)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("q", "length_between_2_and_200")]);
        }

        var size = limit ?? DefaultGeocodeLimit;
        if (size is < 1 or > 10)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("limit", "between_1_and_10")]);
        }

        var catalog = await catalogProvider.GetAsync(cancellationToken);
        var results = new List<GeocodeResultDto>(AdminUnitMatches(catalog, text, adminUnitCode).Take(size));
        if (results.Count < size)
        {
            results.AddRange(await ParcelMatchesAsync(catalog, text, adminUnitCode, size - results.Count, cancellationToken));
        }

        return results;
    }

    private IEnumerable<GeocodeResultDto> AdminUnitMatches(CatalogSnapshot catalog, string text, string? adminUnitCode)
    {
        var folded = TextFolding.Fold(text);
        return catalog.Units.Values
            .Where(u => u.IsCurrent && (u.Level is AdminUnitLevel.Ward or AdminUnitLevel.Commune) && u.Centroid is not null)
            .Where(u => string.IsNullOrEmpty(adminUnitCode) || u.Code == adminUnitCode)
            .Where(u => string.Equals(u.Code, text, StringComparison.OrdinalIgnoreCase) || TextFolding.Fold(u.Name).Contains(folded, StringComparison.Ordinal))
            .OrderBy(u => u.Name.Length).ThenBy(u => u.Code, StringComparer.Ordinal)
            .Select(u => new GeocodeResultDto("admin_unit", u.Name, catalog.UnitRef(u.Code), null,
                new PointDto(u.Centroid!.X, u.Centroid.Y), mapOptions.Value.AdminUnitZoom, Bbox(u.Boundary)));
    }

    private async Task<IReadOnlyList<GeocodeResultDto>> ParcelMatchesAsync(
        CatalogSnapshot catalog, string text, string? adminUnitCode, int size, CancellationToken cancellationToken)
    {
        var hits = await search.SearchAsync(text, adminUnitCode, size, cancellationToken);
        if (hits.Count == 0)
        {
            return [];
        }

        var ids = hits.Select(h => h.Id).ToArray();
        var geometries = await db.PublicParcelGeometries.AsNoTracking()
            .Where(g => ids.Contains(g.ParcelId))
            .ToListAsync(cancellationToken);
        var byId = geometries.ToDictionary(g => g.ParcelId);
        var results = new List<GeocodeResultDto>();
        foreach (var hit in hits)
        {
            // Thửa chưa có hình học công khai thì không có toạ độ để đặt bản đồ: bỏ, không bịa vị trí.
            if (!byId.TryGetValue(hit.Id, out var g) || (g.Centroid ?? g.Geom?.Centroid) is not { } point)
            {
                continue;
            }

            var isCode = string.Equals(hit.ParcelCode, text, StringComparison.OrdinalIgnoreCase);
            var unit = catalog.UnitRef(hit.AdminUnitCode);
            var label = isCode || string.IsNullOrWhiteSpace(hit.AddressText)
                ? string.Create(CultureInfo.InvariantCulture, $"Thửa {hit.ParcelCode}{(unit is null ? string.Empty : ", " + unit.Name)}")
                : hit.AddressText!;
            results.Add(new GeocodeResultDto(isCode ? "parcel" : "address", label, unit, hit.ParcelCode,
                new PointDto(point.X, point.Y), mapOptions.Value.ParcelZoom, Bbox(g.Geom)));
        }

        return results;
    }

    private static string? Bbox(Geometry? geometry)
    {
        if (geometry is null || geometry.IsEmpty)
        {
            return null;
        }

        var e = geometry.EnvelopeInternal;
        return string.Create(CultureInfo.InvariantCulture, $"{e.MinX},{e.MinY},{e.MaxX},{e.MaxY}");
    }

    private void RequirePublic()
    {
        if (actor.Kind != ActorKind.Public || scope.Current.Kind != DataScopeKind.Public)
        {
            throw new InvalidOperationException("Đường công khai phải chạy trong ngữ cảnh DataScopeContext.Public.");
        }
    }
}
