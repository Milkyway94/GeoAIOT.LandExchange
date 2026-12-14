using Gddd.DataScope;
using Gddd.Errors;
using Gddd.Time;
using LandParcel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LandParcel.Application.Queries;

/// <summary>Bộ lọc danh sách thửa của cán bộ (GET /admin/parcels).</summary>
public sealed record AdminParcelFilter
{
    /// <summary>admin_unit_code; giao với phạm vi của cán bộ.</summary>
    public IReadOnlyList<string> AdminUnitCodes { get; init; } = [];

    /// <summary>land_type_code.</summary>
    public IReadOnlyList<string> LandTypeCodes { get; init; } = [];

    /// <summary>trade_status.</summary>
    public IReadOnlyList<string> TradeStatuses { get; init; } = [];

    /// <summary>sync_status.</summary>
    public IReadOnlyList<string> SyncStatuses { get; init; } = [];

    /// <summary>address_resolution_status.</summary>
    public string? AddressResolutionStatus { get; init; }

    /// <summary>Tìm theo mã thửa hoặc địa chỉ.</summary>
    public string? Q { get; init; }

    /// <summary>Sắp xếp.</summary>
    public string? Sort { get; init; }

    /// <summary>Điều kiện không gian.</summary>
    public SpatialFilter? Spatial { get; init; }
}

/// <summary>Truy vấn thửa đất (phía đọc của CQRS). Phạm vi áp ở tầng truy vấn qua <see cref="ILandParcelDb"/>.</summary>
public sealed class ParcelQueries(
    ILandParcelDb db,
    ActorContext actor,
    IDataScopeAccessor scope,
    ICatalogProvider catalogProvider,
    IOptions<SpatialOptions> spatialOptions,
    TimeProvider timeProvider)
{
    private static readonly Dictionary<string, string> SortableFields = new(StringComparer.Ordinal)
    {
        ["parcel_code"] = "parcel_code",
        ["area_m2"] = "area_m2",
        ["synced_at"] = "synced_at",
        ["updated_at"] = "updated_at",
    };

    private DateOnly Today => DateOnly.FromDateTime(VietnamTime.ToDisplay(timeProvider.GetUtcNow()).DateTime);

    /// <summary>Thông tin công khai của thửa (GET /parcels/{parcel_code}); chỉ đọc view công khai.</summary>
    public async Task<PublicParcelDto> GetPublicAsync(string parcelCode, CancellationToken cancellationToken)
    {
        if (actor.Kind != ActorKind.Public || scope.Current.Kind != DataScopeKind.Public)
        {
            throw new InvalidOperationException("Đường công khai phải chạy trong ngữ cảnh DataScopeContext.Public.");
        }

        var row = await db.PublicParcels.AsNoTracking()
            .Where(p => p.ParcelCode == parcelCode)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var centroid = await db.PublicParcelGeometries.AsNoTracking()
            .Where(g => g.ParcelId == row.Id)
            .Select(g => g.Centroid)
            .FirstOrDefaultAsync(cancellationToken);
        var catalog = await catalogProvider.GetAsync(cancellationToken);
        return new PublicParcelDto(
            row.ParcelCode, row.MapSheetNo, row.ParcelNo, row.AddressText,
            catalog.UnitRef(row.AdminUnitCode), catalog.LandTypeRef(row.LandTypeCode),
            row.AreaM2, EnumText.Of(row.TermType), row.PlanningStatus, EnumText.Of(row.TradeStatus),
            centroid is null ? null : new PointDto(centroid.X, centroid.Y));
    }

    /// <summary>
    /// Tình trạng quy hoạch công khai (GET /map/parcels/{parcel_code}/planning). Chỉ đọc view công khai
    /// (planning_status, planning_affected_area_m2). is_affected: diện tích lớn hơn 0 là true, bằng 0 là false,
    /// chưa có dữ liệu là null. Không suy is_affected từ chuỗi planning_status.
    /// CẦN CHỐT: T1.9-PLANNING-LAYER — chưa có bảng quy hoạch nên chưa trả loại quy hoạch, tên dự án, hình học.
    /// </summary>
    public async Task<ParcelPlanningDto> GetPlanningAsync(string parcelCode, CancellationToken cancellationToken)
    {
        if (actor.Kind != ActorKind.Public || scope.Current.Kind != DataScopeKind.Public)
        {
            throw new InvalidOperationException("Đường công khai phải chạy trong ngữ cảnh DataScopeContext.Public.");
        }

        var row = await db.PublicParcels.AsNoTracking()
            .Where(p => p.ParcelCode == parcelCode)
            .Select(p => new { p.ParcelCode, p.PlanningStatus, p.PlanningAffectedAreaM2 })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new GdddException(ErrorCodes.NotFound);
        bool? affected = row.PlanningAffectedAreaM2 is { } area ? area > 0 : null;
        return new ParcelPlanningDto(
            row.ParcelCode, string.IsNullOrWhiteSpace(row.PlanningStatus) ? null : row.PlanningStatus, row.PlanningAffectedAreaM2, affected);
    }

    /// <summary>Danh sách thửa trong phạm vi phụ trách (GET /admin/parcels).</summary>
    public async Task<PagedResult<ParcelDto>> ListForOfficerAsync(AdminParcelFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        actor.Require(Permissions.ParcelRead);

        var query = WithChildren(db.Parcels.AsNoTracking());
        var scopeFiltered = false;
        if (filter.AdminUnitCodes.Count > 0)
        {
            // Tham số địa bàn bị giao với phạm vi; mã ngoài phạm vi bị loại và báo scope_filtered.
            var allowed = filter.AdminUnitCodes.Where(c => scope.Current.Covers(c)).ToArray();
            scopeFiltered = allowed.Length != filter.AdminUnitCodes.Count;
            query = query.Where(p => allowed.Contains(p.AdminUnitCode));
        }

        query = ApplyFilters(query, filter);
        var total = await query.CountAsync(cancellationToken);
        var items = await Sort(query, filter.Sort).Skip(page.Skip).Take(page.PageSize).AsSingleQuery().ToListAsync(cancellationToken);
        var catalog = await catalogProvider.GetAsync(cancellationToken);
        return new PagedResult<ParcelDto>(
            [.. items.Select(p => ParcelMapper.ToOfficerDto(p, catalog, detail: false, Today))],
            page.Meta(total, filter.Sort, scopeFiltered));
    }

    /// <summary>Chi tiết thửa cho cán bộ (GET /admin/parcels/{id}); ngoài phạm vi thì NOT_FOUND.</summary>
    public async Task<ParcelDto> GetForOfficerAsync(Guid id, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.ParcelRead);
        var parcel = await WithChildren(db.Parcels.AsNoTracking()).AsSingleQuery()
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var catalog = await catalogProvider.GetAsync(cancellationToken);
        return ParcelMapper.ToOfficerDto(parcel, catalog, detail: true, Today);
    }

    /// <summary>
    /// Hàng chờ đối chiếu địa chỉ sau sắp xếp đơn vị hành chính (GET /admin/parcels/address-resolution, lược đồ
    /// task T2.C3): thửa có address_resolution_status khác confirmed, trong phạm vi (lớp 1 qua
    /// <see cref="ILandParcelDb.Parcels"/>). Quyền parcel.admin_unit.resolve. count_by_status đếm theo mọi trạng
    /// thái mở trong phạm vi, không theo bộ lọc, để giao diện hiện số trên từng thẻ lọc.
    /// </summary>
    public async Task<(AddressResolutionQueueDto Queue, PageMetaDto Meta)> AddressResolutionQueueAsync(
        string? status, PageRequest page, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.ParcelAdminUnitResolve);
        string[] open = [AddressResolutionStatus.Pending, AddressResolutionStatus.AutoMatched, AddressResolutionStatus.NeedsManual, AddressResolutionStatus.Unresolved];
        string[] wanted = open;
        if (!string.IsNullOrWhiteSpace(status))
        {
            wanted = open.Contains(status, StringComparer.Ordinal)
                ? [status]
                : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("address_resolution_status", "unknown_value")]);
        }

        var counts = await db.Parcels.AsNoTracking()
            .Where(p => open.Contains(p.AddressResolutionStatus))
            .GroupBy(p => p.AddressResolutionStatus)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var filtered = db.Parcels.AsNoTracking().Where(p => wanted.Contains(p.AddressResolutionStatus));
        var total = await filtered.CountAsync(cancellationToken);
        var items = await WithChildren(filtered)
            .OrderBy(p => p.ParcelCode)
            .Skip(page.Skip).Take(page.PageSize)
            .AsSingleQuery()
            .ToListAsync(cancellationToken);
        var catalog = await catalogProvider.GetAsync(cancellationToken);
        return (
            new AddressResolutionQueueDto(
                [.. items.Select(p => ParcelMapper.ToOfficerDto(p, catalog, detail: true, Today))],
                counts.ToDictionary(c => c.Key, c => c.Count, StringComparer.Ordinal)),
            page.Meta(total));
    }

    /// <summary>
    /// Thửa công dân đang đứng tên (GET /me/parcels). Công dân không có địa bàn nên bộ lọc lớp 1 mặc định
    /// không trả gì; truy vấn tự lọc theo chủ sử dụng hiện hành, lớp 2 (p_parcel_owner_citizen) giới hạn
    /// tiếp ở cơ sở dữ liệu.
    /// </summary>
    public async Task<(PagedResult<ParcelDto> Page, IReadOnlyDictionary<string, int> Summary)> ListForCitizenAsync(
        IReadOnlyList<string> tradeStatuses, PageRequest page, CancellationToken cancellationToken)
    {
        var query = CitizenParcels(actor.RequireCitizenId());
        var statuses = Input.Enums<ParcelTradeStatus>(tradeStatuses, "trade_status");
        var summary = await query.GroupBy(p => p.TradeStatus).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        if (statuses.Count > 0)
        {
            query = query.Where(p => statuses.Contains(p.TradeStatus));
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(p => p.ParcelCode).Skip(page.Skip).Take(page.PageSize).AsSingleQuery().ToListAsync(cancellationToken);
        var catalog = await catalogProvider.GetAsync(cancellationToken);
        var openCases = await LatestOpenCasesAsync([.. items.Select(p => p.Id)], cancellationToken);
        return (
            new PagedResult<ParcelDto>([.. items.Select(p => ParcelMapper.ToCitizenDto(p, catalog, openCases.GetValueOrDefault(p.Id)))], page.Meta(total)),
            summary.ToDictionary(s => EnumText.Of(s.Key), s => s.Count, StringComparer.Ordinal));
    }

    /// <summary>Một thửa của công dân (GET /me/parcels/{parcel_code}); không đứng tên thì NOT_FOUND.</summary>
    public async Task<ParcelDto> GetForCitizenAsync(string parcelCode, CancellationToken cancellationToken)
    {
        var parcel = await CitizenParcels(actor.RequireCitizenId()).AsSingleQuery()
            .FirstOrDefaultAsync(p => p.ParcelCode == parcelCode, cancellationToken)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var catalog = await catalogProvider.GetAsync(cancellationToken);
        var openCases = await LatestOpenCasesAsync([parcel.Id], cancellationToken);
        return ParcelMapper.ToCitizenDto(parcel, catalog, openCases.GetValueOrDefault(parcel.Id));
    }

    /// <summary>
    /// Hồ sơ đang mở mới nhất (held_at lớn nhất) của mỗi thửa trong bản chiếu parcel_open_case (QT-P7). Chỉ gọi với
    /// thửa đã lọc theo chủ sử dụng hiện hành; chính sách hàng p_parcel_open_case_citizen giới hạn tiếp ở CSDL.
    /// </summary>
    private async Task<Dictionary<Guid, OpenCaseDto>> LatestOpenCasesAsync(IReadOnlyList<Guid> parcelIds, CancellationToken cancellationToken)
    {
        if (parcelIds.Count == 0)
        {
            return [];
        }

        var ids = parcelIds.ToList();
        var rows = await db.OpenCases.AsNoTracking()
            .Where(o => ids.Contains(o.ParcelId))
            .OrderByDescending(o => o.HeldAt).ThenByDescending(o => o.CaseId)
            .Select(o => new { o.ParcelId, o.CaseId, o.CaseCode })
            .ToListAsync(cancellationToken);
        var latest = new Dictionary<Guid, OpenCaseDto>();
        foreach (var row in rows)
        {
            latest.TryAdd(row.ParcelId, new OpenCaseDto(row.CaseId, row.CaseCode));
        }

        return latest;
    }

    private IQueryable<Parcel> CitizenParcels(Guid citizenId) =>
        db.Parcels.IgnoreQueryFilters().AsNoTracking()
            .Include(p => p.Certificates)
            .Include(p => p.Restrictions)
            .Where(p => db.ParcelOwners.IgnoreQueryFilters().Any(o => o.ParcelId == p.Id && o.CitizenId == citizenId && o.ValidTo == null));

    private static IQueryable<Parcel> WithChildren(IQueryable<Parcel> query) =>
        query.Include(p => p.Certificates).Include(p => p.Restrictions).Include(p => p.Owners);

    private IQueryable<Parcel> ApplyFilters(IQueryable<Parcel> query, AdminParcelFilter filter)
    {
        if (filter.LandTypeCodes.Count > 0)
        {
            var codes = filter.LandTypeCodes.ToArray();
            query = query.Where(p => codes.Contains(p.LandTypeCode));
        }

        var trade = Input.Enums<ParcelTradeStatus>(filter.TradeStatuses, "trade_status");
        if (trade.Count > 0)
        {
            query = query.Where(p => trade.Contains(p.TradeStatus));
        }

        var sync = Input.Enums<ParcelSyncStatus>(filter.SyncStatuses, "sync_status");
        if (sync.Count > 0)
        {
            query = query.Where(p => sync.Contains(p.SyncStatus));
        }

        if (filter.AddressResolutionStatus is { } ars)
        {
            if (!AddressResolutionStatus.All.Contains(ars, StringComparer.Ordinal))
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("address_resolution_status", "unknown_value")]);
            }

            query = query.Where(p => p.AddressResolutionStatus == ars);
        }

        if (!string.IsNullOrWhiteSpace(filter.Q))
        {
            var pattern = "%" + filter.Q.Trim().Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
            query = query.Where(p => EF.Functions.ILike(p.ParcelCode, pattern) || (p.AddressText != null && EF.Functions.ILike(p.AddressText, pattern)));
        }

        if (filter.Spatial is { IsEmpty: false } spatial)
        {
            var ids = SpatialQueries.MatchingParcelIds(db, spatial, spatialOptions.Value);
            query = query.Where(p => ids.Contains(p.Id));
        }

        return query;
    }

    private static IQueryable<Parcel> Sort(IQueryable<Parcel> query, string? sort)
    {
        if (string.IsNullOrWhiteSpace(sort))
        {
            return query.OrderBy(p => p.ParcelCode);
        }

        var descending = sort.StartsWith('-');
        var field = descending ? sort[1..] : sort;
        if (!SortableFields.ContainsKey(field))
        {
            throw new GdddException(ErrorCodes.ValidationSortNotAllowed, details: [new ErrorDetail("sort", "not_allowed")]);
        }

        return (field, descending) switch
        {
            ("area_m2", false) => query.OrderBy(p => p.AreaM2).ThenBy(p => p.Id),
            ("area_m2", true) => query.OrderByDescending(p => p.AreaM2).ThenBy(p => p.Id),
            ("synced_at", false) => query.OrderBy(p => p.SyncedAt).ThenBy(p => p.Id),
            ("synced_at", true) => query.OrderByDescending(p => p.SyncedAt).ThenBy(p => p.Id),
            ("updated_at", false) => query.OrderBy(p => p.UpdatedAt).ThenBy(p => p.Id),
            ("updated_at", true) => query.OrderByDescending(p => p.UpdatedAt).ThenBy(p => p.Id),
            (_, true) => query.OrderByDescending(p => p.ParcelCode),
            _ => query.OrderBy(p => p.ParcelCode),
        };
    }
}
