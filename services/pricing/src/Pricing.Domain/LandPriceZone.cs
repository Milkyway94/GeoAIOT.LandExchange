namespace Gddd.Pricing.Domain;

/// <summary>
/// Vùng giá trị của một kỳ bảng giá (bảng <c>pricing.land_price_zone</c>, docs/03 mục 3.4).
/// Mã vùng duy nhất trong một kỳ. Cột <c>geom</c> không ánh xạ ở đây: nạp hình học vùng chưa có
/// đặc tả (lớp bản đồ giá theo vùng chưa làm ở T1.8).
/// </summary>
public sealed class LandPriceZone
{
    private LandPriceZone()
    {
        ZoneCode = string.Empty;
        Name = string.Empty;
        AdminUnitCode = string.Empty;
    }

    /// <summary>Tạo vùng mới cho một kỳ bảng giá.</summary>
    public static LandPriceZone Create(
        Guid pricePeriodId,
        string zoneCode,
        string name,
        string adminUnitCode,
        string? streetName,
        string? segmentDesc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zoneCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(adminUnitCode);
        if (pricePeriodId == Guid.Empty)
        {
            throw new ArgumentException("Thiếu mã kỳ bảng giá.", nameof(pricePeriodId));
        }

        return new LandPriceZone
        {
            Id = Guid.CreateVersion7(),
            PricePeriodId = pricePeriodId,
            ZoneCode = zoneCode,
            Name = name,
            AdminUnitCode = adminUnitCode,
            StreetName = streetName,
            SegmentDesc = segmentDesc,
            IsActive = true,
            Version = 1,
        };
    }

    /// <summary>id.</summary>
    public Guid Id { get; private set; }

    /// <summary>zone_code.</summary>
    public string ZoneCode { get; private set; }

    /// <summary>name.</summary>
    public string Name { get; private set; }

    /// <summary>admin_unit_code: phường, xã chứa vùng (tham chiếu land_parcel.admin_unit, không khoá ngoại).</summary>
    public string AdminUnitCode { get; private set; }

    /// <summary>street_name.</summary>
    public string? StreetName { get; private set; }

    /// <summary>segment_desc.</summary>
    public string? SegmentDesc { get; private set; }

    /// <summary>price_period_id.</summary>
    public Guid PricePeriodId { get; private set; }

    /// <summary>is_active.</summary>
    public bool IsActive { get; private set; }

    /// <summary>version.</summary>
    public int Version { get; private set; }
}
