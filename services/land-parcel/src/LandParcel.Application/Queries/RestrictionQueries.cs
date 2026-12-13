using Gddd.Errors;
using Gddd.Time;
using LandParcel.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandParcel.Application.Queries;

/// <summary>Bộ lọc GET /admin/restrictions (chuỗi chưa kiểm kiểu).</summary>
public sealed record RestrictionFilter
{
    /// <summary>restriction_type.</summary>
    public IReadOnlyList<string> RestrictionTypes { get; init; } = [];

    /// <summary>status.</summary>
    public IReadOnlyList<string> Statuses { get; init; } = [];

    /// <summary>source.</summary>
    public IReadOnlyList<string> Sources { get; init; } = [];

    /// <summary>issuing_authority (chứa chuỗi, không phân biệt hoa thường).</summary>
    public string? IssuingAuthority { get; init; }

    /// <summary>parcel_code.</summary>
    public string? ParcelCode { get; init; }

    /// <summary>document_no: khớp một phần, không phân biệt hoa thường, tối thiểu 2 ký tự (task T2.C3).</summary>
    public string? DocumentNo { get; init; }

    /// <summary>expiring_within_days (1..365).</summary>
    public int? ExpiringWithinDays { get; init; }
}

/// <summary>
/// Truy vấn văn bản ngăn chặn cho cán bộ (phía đọc của CQRS, docs/04 mục 3.8; quyền parcel.read của ba vai
/// trò recv, verif, leader). Phạm vi phường, xã áp Ở TẦNG TRUY VẤN: mọi truy vấn đi qua
/// <see cref="Scoped"/>, chỉ lấy văn bản có thửa thấy được qua <see cref="ILandParcelDb.Parcels"/> (bộ lọc
/// lớp 1 theo admin_unit_code), cộng chính sách hàng p_parcel_restriction_scope ở lớp 2. Quản trị hệ thống
/// không có địa bàn nghiệp vụ nên không thấy văn bản nào (ràng buộc 9).
/// </summary>
public sealed class RestrictionQueries(ILandParcelDb db, ActorContext actor, ICatalogProvider catalogProvider, TimeProvider timeProvider)
{
    /// <summary>Số ngày cảnh báo sắp hết hiệu lực (BR-034; docs/04 summary "sắp hết hiệu lực 30 ngày").</summary>
    public const int ExpiringWarningDays = 30;

    /// <summary>Cửa sổ "mới nhận" của summary (docs/04 mục 3.8: "số mới nhận 7 ngày").</summary>
    public const int NewWindowDays = 7;

    private const int MaxExpiringWithinDays = 365;

    private const int MinDocumentNoLength = 2;

    private DateOnly Today => DateOnly.FromDateTime(VietnamTime.ToDisplay(timeProvider.GetUtcNow()).DateTime);

    /// <summary>Danh sách văn bản trong phạm vi, kèm số liệu tổng hợp (RestrictionListMeta).</summary>
    public async Task<(PagedResult<RestrictionDto> Page, RestrictionSummaryDto Summary)> ListAsync(
        RestrictionFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        actor.Require(Permissions.ParcelRead);
        var query = Apply(Scoped(), filter);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.Include(r => r.Parcel)
            .OrderByDescending(r => r.EffectiveFrom).ThenBy(r => r.Id)
            .Skip(page.Skip).Take(page.PageSize)
            .ToListAsync(cancellationToken);
        var catalog = await catalogProvider.GetAsync(cancellationToken);
        var summary = await SummaryCoreAsync(cancellationToken);
        return (new PagedResult<RestrictionDto>([.. rows.Select(r => ParcelMapper.ToDto(r, catalog))], page.Meta(total)), summary);
    }

    /// <summary>Chi tiết một văn bản; ngoài phạm vi thì NOT_FOUND.</summary>
    public async Task<RestrictionDto> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.ParcelRead);
        var row = await Scoped().Include(r => r.Parcel).FirstOrDefaultAsync(r => r.Id == id, cancellationToken)
            ?? throw new GdddException(ErrorCodes.NotFound);
        return ParcelMapper.ToDto(row, await catalogProvider.GetAsync(cancellationToken));
    }

    /// <summary>GET /admin/restrictions/summary.</summary>
    public async Task<RestrictionSummaryDto> SummaryAsync(CancellationToken cancellationToken)
    {
        actor.Require(Permissions.ParcelRead);
        return await SummaryCoreAsync(cancellationToken);
    }

    /// <summary>
    /// GET /admin/restrictions/sources: một dòng cho mỗi giá trị restriction_source, số văn bản trong phạm vi.
    /// Cơ chế (nhập tay hay đầu nối) theo chk_restriction_manual_entry. Trạng thái kết nối của đầu nối không
    /// trả: dữ liệu đó ở integration_endpoint của integration-gateway, svc_land_parcel không đọc được.
    /// </summary>
    public async Task<PagedResult<RestrictionSourceDto>> SourcesAsync(PageRequest page, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.ParcelRead);
        var counts = await Scoped()
            .GroupBy(r => new { r.Source, r.Status })
            .Select(g => new { g.Key.Source, g.Key.Status, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var items = Enum.GetValues<RestrictionSource>().Select(s => new RestrictionSourceDto(
            EnumText.Of(s),
            SourceLabel(s),
            ParcelRestriction.ManualSources.Contains(s) ? "manual" : "automatic",
            counts.Where(c => c.Source == s && c.Status is RestrictionStatus.Active or RestrictionStatus.Expiring).Sum(c => c.Count),
            counts.Where(c => c.Source == s && c.Status == RestrictionStatus.PendingReview).Sum(c => c.Count),
            counts.Where(c => c.Source == s).Sum(c => c.Count))).ToList();
        return new PagedResult<RestrictionSourceDto>([.. items.Skip(page.Skip).Take(page.PageSize)], page.Meta(items.Count));
    }

    /// <summary>Tên hiển thị của nguồn (docs/01 mục 9.1).</summary>
    public static string SourceLabel(RestrictionSource source) => source switch
    {
        RestrictionSource.IlisSync => "Đồng bộ từ hệ thống đăng ký đất đai VNPT iLIS",
        RestrictionSource.EnforcementAgency => "Cơ quan Thi hành án dân sự",
        RestrictionSource.PlanningDb => "Cơ sở dữ liệu quy hoạch",
        RestrictionSource.CourtManual => "Toà án nhân dân (nhập tay từ văn bản giấy)",
        RestrictionSource.BankManual => "Ngân hàng (nhập tay từ văn bản giấy)",
        RestrictionSource.OfficerManual => "Cán bộ nhập tay",
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };

    // Lớp 1 qua thửa: văn bản không có cột địa bàn riêng, thừa hưởng phạm vi của shared.land_parcel (RLS-03).
    private IQueryable<ParcelRestriction> Scoped() =>
        db.Restrictions.AsNoTracking().Where(r => db.Parcels.Any(p => p.Id == r.ParcelId));

    private async Task<RestrictionSummaryDto> SummaryCoreAsync(CancellationToken cancellationToken)
    {
        var today = Today;
        var horizon = today.AddDays(ExpiringWarningDays);
        var since = timeProvider.GetUtcNow().AddDays(-NewWindowDays);
        var inForce = Scoped().Where(r => r.Status == RestrictionStatus.Active || r.Status == RestrictionStatus.Expiring);
        var active = await inForce.CountAsync(cancellationToken);
        var parcels = await inForce.Select(r => r.ParcelId).Distinct().CountAsync(cancellationToken);
        var expiring = await inForce.CountAsync(r => r.EffectiveTo != null && r.EffectiveTo >= today && r.EffectiveTo <= horizon, cancellationToken);
        var recent = await Scoped().CountAsync(r => r.CreatedAt >= since, cancellationToken);
        var bySource = await inForce.GroupBy(r => r.Source).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        var byType = await inForce.GroupBy(r => r.RestrictionType).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        return new RestrictionSummaryDto(active, parcels, recent, expiring,
            bySource.ToDictionary(s => EnumText.Of(s.Key), s => s.Count, StringComparer.Ordinal),
            byType.ToDictionary(t => EnumText.Of(t.Key), t => t.Count, StringComparer.Ordinal));
    }

    private IQueryable<ParcelRestriction> Apply(IQueryable<ParcelRestriction> query, RestrictionFilter filter)
    {
        var types = Input.Enums<RestrictionType>(filter.RestrictionTypes, "restriction_type");
        if (types.Count > 0)
        {
            query = query.Where(r => types.Contains(r.RestrictionType));
        }

        var statuses = Input.Enums<RestrictionStatus>(filter.Statuses, "status");
        if (statuses.Count > 0)
        {
            query = query.Where(r => statuses.Contains(r.Status));
        }

        var sources = Input.Enums<RestrictionSource>(filter.Sources, "source");
        if (sources.Count > 0)
        {
            query = query.Where(r => sources.Contains(r.Source));
        }

        if (!string.IsNullOrWhiteSpace(filter.IssuingAuthority))
        {
            var pattern = ContainsPattern(filter.IssuingAuthority);
            query = query.Where(r => EF.Functions.ILike(r.IssuingAuthority, pattern));
        }

        if (filter.DocumentNo is { } documentNo)
        {
            if (documentNo.Trim().Length < MinDocumentNoLength)
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("document_no", "min_length_2")]);
            }

            var pattern = ContainsPattern(documentNo);
            query = query.Where(r => EF.Functions.ILike(r.DocumentNo, pattern));
        }

        if (!string.IsNullOrWhiteSpace(filter.ParcelCode))
        {
            var code = filter.ParcelCode.Trim();
            query = query.Where(r => db.Parcels.Any(p => p.Id == r.ParcelId && p.ParcelCode == code));
        }

        if (filter.ExpiringWithinDays is { } days)
        {
            if (days is < 1 or > MaxExpiringWithinDays)
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("expiring_within_days", "must_be_between_1_and_365")]);
            }

            var today = Today;
            var horizon = today.AddDays(days);
            query = query.Where(r => (r.Status == RestrictionStatus.Active || r.Status == RestrictionStatus.Expiring)
                && r.EffectiveTo != null && r.EffectiveTo >= today && r.EffectiveTo <= horizon);
        }

        return query;
    }

    // Mẫu ILIKE "chứa chuỗi": thoát ký tự đại diện của người dùng (\, %, _) để khớp nguyên văn.
    private static string ContainsPattern(string text) =>
        "%" + text.Trim().Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
}
