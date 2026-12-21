using System.Text.Json.Nodes;
using Gddd.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Bộ lọc GET /listings.</summary>
public sealed record ListingFilter
{
    /// <summary>Tìm theo tiêu đề hoặc địa chỉ.</summary>
    public string? Q { get; init; }

    /// <summary>Phường xã.</summary>
    public IReadOnlyList<string> AdminUnitCodes { get; init; } = [];

    /// <summary>Loại đất.</summary>
    public IReadOnlyList<string> LandTypeCodes { get; init; } = [];

    /// <summary>Giá tối thiểu.</summary>
    public long? PriceMin { get; init; }

    /// <summary>Giá tối đa.</summary>
    public long? PriceMax { get; init; }

    /// <summary>Diện tích tối thiểu.</summary>
    public decimal? AreaMin { get; init; }

    /// <summary>Diện tích tối đa.</summary>
    public decimal? AreaMax { get; init; }

    /// <summary>Trạng thái tin (view công khai chỉ có published).</summary>
    public IReadOnlyList<ListingStatus> Statuses { get; init; } = [];

    /// <summary>Chỉ tin đủ 4 điều kiện.</summary>
    public bool Article55PassedOnly { get; init; }

    /// <summary>Sắp xếp: published_at, price_vnd, area_m2, tiền tố "-" là giảm dần.</summary>
    public string Sort { get; init; } = "-published_at";
}

/// <summary>Phần hồ sơ đi kèm một tin, đọc dưới tài khoản dịch vụ (view công khai không có case_code).</summary>
public sealed record ListingCaseInfo(Guid ListingId, Guid CaseId, string CaseCode, CaseState State, short StepNo);

/// <summary>
/// Tra cứu tin rao bán không đăng nhập (AC-004): đọc view transaction.public_listing và shared.public_land_parcel dưới
/// vai trò gddd_public_read; mã hồ sơ, tiến trình và kết quả Điều 55 công khai đọc riêng dưới tài khoản dịch vụ.
/// Phản hồi không chứa thông tin cá nhân chủ sử dụng.
/// </summary>
public sealed class PublicQueries(ITransactionDb db, ISystemScope system, IParcelDirectory parcels, IAnchorStatusSource anchors, TimeProvider time)
{
    /// <summary>Các khoá sắp xếp được phép.</summary>
    public static readonly IReadOnlySet<string> SortKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "published_at", "-published_at", "price_vnd", "-price_vnd", "area_m2", "-area_m2",
    };

    /// <summary>GET /listings.</summary>
    public async Task<PageResult> ListAsync(ListingFilter filter, int page, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!SortKeys.Contains(filter.Sort))
        {
            throw new GdddException(ErrorCodes.ValidationSortNotAllowed, details: [Errors.Detail("sort", "not_allowed", filter.Sort)]);
        }

        if (filter.Statuses.Count > 0 && !filter.Statuses.Contains(ListingStatus.Published))
        {
            return new PageResult([], 0);
        }

        var query = Apply(db.PublicListings.AsNoTracking(), filter);
        var total = await query.CountAsync(cancellationToken);
        var rows = await Sort(query, filter.Sort).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var parcelIds = rows.Select(r => r.ParcelId).Distinct().ToList();
        var parcelMap = await db.PublicParcels.AsNoTracking().Where(p => parcelIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, cancellationToken);
        var cases = await CaseInfoAsync([.. rows.Select(r => r.Id)]);
        return new PageResult([.. rows.Where(r => cases.ContainsKey(r.Id)).Select(r => (JsonNode)Summary(r, parcelMap.GetValueOrDefault(r.ParcelId), cases[r.Id]))], total);
    }

    /// <summary>
    /// GET /listings/{id}/similar: tin cùng phường, xã và loại đất, diện tích lệch không quá 30%, mới trước.
    /// </summary>
    public async Task<PageResult> SimilarAsync(Guid id, int page, int pageSize, CancellationToken cancellationToken)
    {
        var source = await db.PublicListings.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, cancellationToken)
            ?? throw Errors.NotFound();
        var minArea = source.AreaM2 * 0.7m;
        var maxArea = source.AreaM2 * 1.3m;
        var query = db.PublicListings.AsNoTracking()
            .Where(l => l.Id != id && l.AdminUnitCode == source.AdminUnitCode && l.LandTypeCode == source.LandTypeCode
                && l.AreaM2 >= minArea && l.AreaM2 <= maxArea);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(l => l.PublishedAt).ThenBy(l => l.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var parcelIds = rows.Select(r => r.ParcelId).Distinct().ToList();
        var parcelMap = await db.PublicParcels.AsNoTracking().Where(p => parcelIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, cancellationToken);
        var cases = await CaseInfoAsync([.. rows.Select(r => r.Id)]);
        return new PageResult(
            [.. rows.Where(r => cases.ContainsKey(r.Id)).Select(r => (JsonNode)Summary(r, parcelMap.GetValueOrDefault(r.ParcelId), cases[r.Id]))],
            total);
    }

    /// <summary>
    /// POST /listings/{id}/views: ghi lượt xem cho tin đã công bố, không lưu IP; người đã đăng nhập ghi kèm citizen_id.
    /// Ghi dưới tài khoản dịch vụ vì đường công khai chỉ đọc view (gddd_public_read).
    /// </summary>
    public async Task RecordViewAsync(Guid id, string? source, Guid? citizenId, CancellationToken cancellationToken)
    {
        await system.RunAsync("transaction-public-listing-view", async sp =>
        {
            var sdb = sp.GetRequiredService<ITransactionDb>();
            var exists = await sdb.Listings.AsNoTracking()
                .AnyAsync(l => l.Id == id && l.Status == ListingStatus.Published && l.DeletedAt == null, cancellationToken);
            if (!exists)
            {
                throw Errors.NotFound();
            }

            await using var tx = await sdb.Context.Database.BeginTransactionAsync(cancellationToken);
            await InsertViewAsync(sdb, id, citizenId, source, cancellationToken);
            await sdb.Context.Database.ExecuteSqlRawAsync(
                "UPDATE transaction.listing SET view_count = view_count + 1 WHERE id = {0}::uuid",
                new object[] { id }, cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return true;
        });
    }

    private static Task<int> InsertViewAsync(ITransactionDb sdb, Guid id, Guid? citizenId, string? source, CancellationToken cancellationToken)
    {
        const string columns = "INSERT INTO transaction.listing_view (listing_id, citizen_id, source) VALUES ({0}::uuid, ";
        if (citizenId is { } citizen && source is not null)
        {
            return sdb.Context.Database.ExecuteSqlRawAsync(columns + "{1}::uuid, {2}::text)", new object[] { id, citizen, source }, cancellationToken);
        }

        if (citizenId is { } citizenOnly)
        {
            return sdb.Context.Database.ExecuteSqlRawAsync(columns + "{1}::uuid, NULL)", new object[] { id, citizenOnly }, cancellationToken);
        }

        if (source is not null)
        {
            return sdb.Context.Database.ExecuteSqlRawAsync(columns + "NULL, {1}::text)", new object[] { id, source }, cancellationToken);
        }

        return sdb.Context.Database.ExecuteSqlRawAsync(columns + "NULL, NULL)", new object[] { id }, cancellationToken);
    }

    /// <summary>GET /listings/{id}.</summary>
    public async Task<JsonObject> DetailAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await db.PublicListings.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, cancellationToken) ?? throw Errors.NotFound();
        var parcel = await db.PublicParcels.AsNoTracking().FirstOrDefaultAsync(p => p.Id == row.ParcelId, cancellationToken);
        var info = (await CaseInfoAsync([row.Id])).GetValueOrDefault(row.Id) ?? throw Errors.NotFound();
        var (checks, decision) = await system.RunAsync("transaction-public-listing", async sp =>
        {
            var sdb = sp.GetRequiredService<ITransactionDb>();
            var rows = await sdb.Verifications.AsNoTracking().Where(v => v.CaseId == info.CaseId && v.SupersededAt == null).ToListAsync(CancellationToken.None);
            var h = await sdb.History.AsNoTracking()
                .Where(x => x.CaseId == info.CaseId && (x.ActionCode == "approve" || x.ActionCode == "leader_approve"))
                .OrderByDescending(x => x.Seq).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(CancellationToken.None);
            return (rows, h);
        });
        IReadOnlyList<RestrictionInfo> restrictions = [];
        try
        {
            restrictions = await parcels.ListActiveRestrictionsAsync(row.ParcelId, cancellationToken);
        }
        catch (GdddException ex) when (ex.Code == ErrorCodes.IntegrationUnavailable)
        {
            restrictions = [];
        }

        var now = time.GetUtcNow();
        var supplementary = Article55.Evaluate(new ParcelFacts(true, true, null, null, null, [.. restrictions.Select(r => r.ToFact())]),
            RiskFlagEvaluator.Today(now), new HashSet<VerificationConditionCode>(), false).Supplementary;
        var node = Summary(row, parcel, info);
        node["parcel"] = parcel is null ? null : new JsonObject
        {
            ["parcel_code"] = parcel.ParcelCode,
            ["map_sheet_no"] = parcel.MapSheetNo,
            ["parcel_no"] = parcel.ParcelNo,
            ["address_text"] = parcel.AddressText,
            ["admin_unit"] = Views.AdminUnitRef(parcel.AdminUnitCode),
            ["land_type"] = new JsonObject { ["code"] = parcel.LandTypeCode },
            ["area_m2"] = parcel.AreaM2,
            ["term_type"] = EnumText.Of(parcel.TermType),
            ["planning_status"] = parcel.PlanningStatus,
            ["trade_status"] = EnumText.Of(parcel.TradeStatus),
        };
        node["media"] = new JsonArray();
        node["contact_phone_masked"] = row.ContactPhoneMasked;
        node["article55"] = new JsonArray([.. Article55Service.Effective(checks).Select(Views.VerificationCheckPublic)]);
        node["supplementary_checks"] = new JsonArray([.. supplementary.Select(s => Views.SupplementaryPublic(s, now))]);
        node["case_progress"] = new JsonObject
        {
            ["state"] = EnumText.Of(info.State),
            ["step_no"] = (int)info.StepNo,
            ["step_label"] = CaseStateMachine.StepLabel(info.StepNo),
        };
        var anchor = decision is { } d ? await anchors.GetAsync("case_approval", d, cancellationToken) : null;

        // Sổ cái chưa xác nhận thì hiển thị "đang chờ ghi mốc": không có mã xác minh, không bao giờ mã giả (ràng buộc 6).
        node["blockchain_anchor"] = new JsonObject
        {
            ["status"] = anchor?.Status ?? "pending",
            ["verification_code"] = anchor?.Status == "confirmed" ? anchor.VerificationCode : null,
            ["anchored_at"] = anchor?.Status == "confirmed" ? Json.Time(anchor.AnchoredAt) : null,
        };
        node["view_count"] = row.ViewCount;
        return node;
    }

    private Task<Dictionary<Guid, ListingCaseInfo>> CaseInfoAsync(List<Guid> listingIds) =>
        system.RunAsync("transaction-public-listing", async sp =>
        {
            var sdb = sp.GetRequiredService<ITransactionDb>();
            return await sdb.Listings.AsNoTracking()
                .Where(l => listingIds.Contains(l.Id))
                .Join(sdb.Cases.AsNoTracking(), l => l.CaseId, c => c.Id, (l, c) => new ListingCaseInfo(l.Id, c.Id, c.CaseCode, c.State, c.StepNo))
                .ToDictionaryAsync(x => x.ListingId, CancellationToken.None);
        });

    private static JsonObject Summary(PublicListingRow r, PublicLandParcelRow? p, ListingCaseInfo info)
    {
        var node = SummaryCore(r, p, info);
        if (p is not null)
        {
            node["term_type"] = EnumText.Of(p.TermType);
        }

        return node;
    }

    private static JsonObject SummaryCore(PublicListingRow r, PublicLandParcelRow? p, ListingCaseInfo info) => new()
    {
        ["id"] = r.Id.ToString("D"),
        ["case_code"] = info.CaseCode,
        ["title"] = r.Title,
        ["address_display"] = r.AddressDisplay,
        ["admin_unit"] = Views.AdminUnitRef(r.AdminUnitCode),
        ["land_type"] = new JsonObject { ["code"] = r.LandTypeCode },
        ["area_m2"] = r.AreaM2,
        ["price_vnd"] = (long)r.PriceVnd,
        ["price_per_m2"] = (long)r.PricePerM2,
        ["status"] = "published",
        ["article55_passed_count"] = (int)r.Article55PassedCount,
        ["verified_by_agency"] = r.VerifiedByAgency,
        ["verified_at"] = Json.Time(r.VerifiedAt),
        ["map_sheet_no"] = p?.MapSheetNo,
        ["parcel_no"] = p?.ParcelNo,
        ["certificate_no"] = null,
        ["cover_image_url"] = null,
        ["published_at"] = Json.Time(r.PublishedAt),
    };

    private static IQueryable<PublicListingRow> Apply(IQueryable<PublicListingRow> query, ListingFilter f)
    {
        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var q = "%" + f.Q.Trim().ToLowerInvariant().Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
            query = query.Where(l => EF.Functions.Like(l.Title.ToLower(), q, "\\") || EF.Functions.Like(l.AddressDisplay.ToLower(), q, "\\"));
        }

        if (f.AdminUnitCodes.Count > 0)
        {
            query = query.Where(l => f.AdminUnitCodes.Contains(l.AdminUnitCode));
        }

        if (f.LandTypeCodes.Count > 0)
        {
            query = query.Where(l => f.LandTypeCodes.Contains(l.LandTypeCode));
        }

        if (f.PriceMin is { } pmin)
        {
            query = query.Where(l => l.PriceVnd >= pmin);
        }

        if (f.PriceMax is { } pmax)
        {
            query = query.Where(l => l.PriceVnd <= pmax);
        }

        if (f.AreaMin is { } amin)
        {
            query = query.Where(l => l.AreaM2 >= amin);
        }

        if (f.AreaMax is { } amax)
        {
            query = query.Where(l => l.AreaM2 <= amax);
        }

        if (f.Article55PassedOnly)
        {
            query = query.Where(l => l.Article55PassedCount == Article55Outcome.TotalCount);
        }

        return query;
    }

    private static IQueryable<PublicListingRow> Sort(IQueryable<PublicListingRow> query, string sort) => sort switch
    {
        "published_at" => query.OrderBy(l => l.PublishedAt).ThenBy(l => l.Id),
        "price_vnd" => query.OrderBy(l => l.PriceVnd).ThenBy(l => l.Id),
        "-price_vnd" => query.OrderByDescending(l => l.PriceVnd).ThenBy(l => l.Id),
        "area_m2" => query.OrderBy(l => l.AreaM2).ThenBy(l => l.Id),
        "-area_m2" => query.OrderByDescending(l => l.AreaM2).ThenBy(l => l.Id),
        _ => query.OrderByDescending(l => l.PublishedAt).ThenBy(l => l.Id),
    };
}
