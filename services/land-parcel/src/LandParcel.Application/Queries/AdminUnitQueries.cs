using Gddd.DataScope;
using Gddd.Errors;
using Gddd.Time;
using LandParcel.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandParcel.Application.Queries;

/// <summary>Truy vấn danh mục hành chính theo phiên bản và bản đồ chuyển đổi địa chỉ (docs/04 mục 3.17).</summary>
public sealed class AdminUnitQueries(
    ILandParcelDb db,
    ActorContext actor,
    IDataScopeAccessor scope,
    ICatalogProvider catalogProvider,
    TimeProvider timeProvider)
{
    private DateOnly Today => DateOnly.FromDateTime(VietnamTime.ToDisplay(timeProvider.GetUtcNow()).DateTime);

    /// <summary>Danh mục phường, xã đang hiệu lực (GET /admin/admin-units). Không có cấp huyện.</summary>
    public async Task<PagedResult<AdminUnitDto>> ListCurrentAsync(PageRequest page, CancellationToken cancellationToken)
    {
        RequireOfficer();
        var query = db.AdminUnits.AsNoTracking()
            .Where(u => u.Status == AdminUnitStatus.Active && u.ValidTo == null && u.Level != AdminUnitLevel.City);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(u => u.Code).Skip(page.Skip).Take(page.PageSize).ToListAsync(cancellationToken);
        return new PagedResult<AdminUnitDto>([.. items.Select(ParcelMapper.ToDto)], page.Meta(total));
    }

    /// <summary>Danh mục theo phiên bản, kể cả đơn vị đã hết hiệu lực (GET /admin/admin-units/versions).</summary>
    public async Task<PagedResult<AdminUnitDto>> ListVersionsAsync(DateOnly? validOn, PageRequest page, CancellationToken cancellationToken)
    {
        RequireOfficer();
        var query = db.AdminUnits.AsNoTracking();
        if (validOn is { } d)
        {
            query = query.Where(u => u.ValidFrom <= d && (u.ValidTo == null || d < u.ValidTo));
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(u => u.ValidFrom).ThenBy(u => u.Code).Skip(page.Skip).Take(page.PageSize).ToListAsync(cancellationToken);
        return new PagedResult<AdminUnitDto>([.. items.Select(ParcelMapper.ToDto)], page.Meta(total));
    }

    /// <summary>
    /// Danh sách ánh xạ (GET /admin/admin-units/mappings). QT-AM1: theo phạm vi, chỉ dòng có đơn vị mới
    /// thuộc địa bàn; quản trị hệ thống thấy toàn bộ (bảng danh mục, không phải nội dung hồ sơ).
    /// </summary>
    public async Task<PagedResult<AdminUnitMappingDto>> ListMappingsAsync(string? oldUnitCode, string? newUnitCode, PageRequest page, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.AdminUnitMappingRead);
        var query = ScopedMappings();
        if (!string.IsNullOrWhiteSpace(oldUnitCode))
        {
            query = query.Where(m => m.OldUnitCode == oldUnitCode);
        }

        if (!string.IsNullOrWhiteSpace(newUnitCode))
        {
            query = query.Where(m => m.NewUnitCode == newUnitCode);
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(m => m.OldUnitCode).ThenBy(m => m.NewUnitCode).Skip(page.Skip).Take(page.PageSize).ToListAsync(cancellationToken);
        var catalog = await catalogProvider.GetAsync(cancellationToken);
        return new PagedResult<AdminUnitMappingDto>([.. items.Select(m => ParcelMapper.ToDto(m, catalog))], page.Meta(total));
    }

    /// <summary>Một dòng ánh xạ (GET /admin/admin-units/mappings/{id}).</summary>
    public async Task<AdminUnitMappingDto> GetMappingAsync(Guid id, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.AdminUnitMappingRead);
        var mapping = await ScopedMappings().FirstOrDefaultAsync(m => m.Id == id, cancellationToken)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var catalog = await catalogProvider.GetAsync(cancellationToken);
        return ParcelMapper.ToDto(mapping, catalog);
    }

    /// <summary>
    /// Tra một mã hoặc tên đơn vị cũ ra các đơn vị hiện hành ứng viên (GET /admin/admin-units/mappings/resolve).
    /// Trả mảng; nhiều phần tử thì cán bộ phải chọn (QT-AM2). <paramref name="documentDate"/> là ngày cấp
    /// giấy tờ ghi địa chỉ cũ.
    /// </summary>
    public async Task<AdminUnitResolveResultDto> ResolveAsync(string query, DateOnly? asOf, DateOnly? documentDate, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.AdminUnitMappingRead);
        if (string.IsNullOrWhiteSpace(query))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("q", "required")]);
        }

        var catalog = await catalogProvider.GetAsync(cancellationToken);
        var text = query.Trim();
        var matches = catalog.Units.ContainsKey(text)
            ? [catalog.Units[text]]
            : catalog.Units.Values.Where(u => u.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();

        var candidates = new Dictionary<string, ResolveCandidateDto>(StringComparer.Ordinal);
        var ambiguous = matches.Count > 1;
        foreach (var unit in matches)
        {
            var result = LegacyAddressResolver.Resolve(unit.Code, asOf ?? Today, catalog.Units, catalog.Mappings, documentDate);
            ambiguous |= result.RequiresOfficerConfirmation;
            foreach (var c in result.Candidates)
            {
                candidates.TryAdd(c.Unit.Code, new ResolveCandidateDto(
                    catalog.UnitRef(c.Unit.Code)!, ParcelMapper.ConfidenceText(c.Confidence), unit.Name, c.MappingId));
            }
        }

        var list = candidates.Values.OrderBy(c => c.CurrentUnit.Code, StringComparer.Ordinal).ToList();
        if (list.Count > 1)
        {
            list = [.. list.Select(c => c with { Confidence = "needs_officer_confirmation" })];
        }

        return new AdminUnitResolveResultDto(text, list, ambiguous || list.Count != 1);
    }

    private IQueryable<AdminUnitMapping> ScopedMappings()
    {
        var query = db.AdminUnitMappings.AsNoTracking();
        var current = scope.Current;
        var isSystemAdmin = actor.Roles.Contains(DataScopeContext.SystemAdminRole, StringComparer.Ordinal);
        if (isSystemAdmin || current.IsCityWide)
        {
            return query;
        }

        var codes = current.AdminUnitCodes.ToArray();
        return query.Where(m => codes.Contains(m.NewUnitCode));
    }

    private void RequireOfficer()
    {
        if (actor.Kind != ActorKind.Officer)
        {
            throw new GdddException(ErrorCodes.AuthRequired);
        }
    }
}
