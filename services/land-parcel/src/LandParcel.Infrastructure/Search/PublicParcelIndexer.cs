using LandParcel.Application;
using LandParcel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LandParcel.Infrastructure.Search;

/// <summary>
/// Nạp chỉ mục công khai từ view shared.public_land_parcel, đọc trong ngữ cảnh
/// <c>DataScopeContext.Public</c> (vai trò gddd_public_read): chỉ mục không bao giờ nhận được cột mà
/// đường công khai không thấy. Không đọc chéo schema của service khác.
/// </summary>
public sealed class PublicParcelIndexer(
    IServiceScopeFactory scopeFactory,
    PublicParcelIndex index,
    ICatalogProvider catalogProvider,
    IOptions<ElasticsearchOptions> options)
{
    /// <summary>Dựng lại toàn bộ chỉ mục; trả số tài liệu đã ghi.</summary>
    public async Task<int> ReindexAllAsync(CancellationToken cancellationToken)
    {
        await index.EnsureIndexAsync(cancellationToken);
        var catalog = await catalogProvider.GetAsync(cancellationToken);
        var total = 0;
        Guid? after = null;
        while (true)
        {
            List<PublicParcelRow> batch;
            await using (var scope = SystemScopes.CreatePublic(scopeFactory))
            {
                var db = scope.ServiceProvider.GetRequiredService<ILandParcelDb>();
                var query = db.PublicParcels.AsNoTracking();
                if (after is { } last)
                {
                    query = query.Where(p => p.Id.CompareTo(last) > 0);
                }

                batch = await query.OrderBy(p => p.Id).Take(options.Value.BatchSize).ToListAsync(cancellationToken);
            }

            if (batch.Count == 0)
            {
                break;
            }

            await index.UpsertAsync([.. batch.Select(r => ToDocument(r, catalog))], cancellationToken);
            total += batch.Count;
            after = batch[^1].Id;
        }

        await index.RefreshAsync(cancellationToken);
        return total;
    }

    /// <summary>Ghi lại một thửa sau sự kiện; thửa không còn trong view thì xoá tài liệu.</summary>
    public async Task ReindexParcelAsync(Guid parcelId, CancellationToken cancellationToken)
    {
        await index.EnsureIndexAsync(cancellationToken);
        PublicParcelRow? row;
        await using (var scope = SystemScopes.CreatePublic(scopeFactory))
        {
            var db = scope.ServiceProvider.GetRequiredService<ILandParcelDb>();
            row = await db.PublicParcels.AsNoTracking().FirstOrDefaultAsync(p => p.Id == parcelId, cancellationToken);
        }

        if (row is null)
        {
            await index.DeleteAsync(parcelId, cancellationToken);
            return;
        }

        var catalog = await catalogProvider.GetAsync(cancellationToken);
        await index.UpsertAsync([ToDocument(row, catalog)], cancellationToken);
    }

    /// <summary>Tài liệu chỉ mục từ một dòng của view công khai.</summary>
    public static PublicParcelDocument ToDocument(PublicParcelRow row, CatalogSnapshot catalog)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(catalog);
        return new PublicParcelDocument
        {
            Id = row.Id,
            ParcelCode = row.ParcelCode,
            MapSheetNo = row.MapSheetNo,
            ParcelNo = row.ParcelNo,
            AdminUnitCode = row.AdminUnitCode,
            AdminUnitName = catalog.UnitRef(row.AdminUnitCode)?.Name,
            LegacyAdminUnitNames = catalog.LegacyNamesOf(row.AdminUnitCode),
            AddressText = row.AddressText,
            LandTypeCode = row.LandTypeCode,
            LandTypeName = catalog.LandTypeRef(row.LandTypeCode)?.Name,
            AreaM2 = row.AreaM2,
            TermType = EnumText.Of(row.TermType),
            PlanningStatus = row.PlanningStatus,
            TradeStatus = EnumText.Of(row.TradeStatus),
        };
    }
}
