using Gddd.Time;

namespace Gddd.Pricing.Domain;

/// <summary>
/// Một dòng bảng giá đất (bảng <c>pricing.land_price_table</c>, docs/03 mục 3.5): giá bảng của một vùng,
/// một loại đất, một vị trí trong một kỳ. Giá bảng là căn cứ tính thuế, lệ phí, tiền sử dụng đất, không
/// phải giá thị trường. Dòng đã ban hành không sửa nội dung; kỳ mới ban hành thì dòng cũ chỉ được đóng
/// hiệu lực (docs/03 mục 2: phiên bản hoá bằng valid_from, valid_to, không xoá).
/// </summary>
public sealed class LandPriceTableRow : IVersionedByValidity
{
    private LandPriceTableRow()
    {
        PeriodName = string.Empty;
        LandTypeCode = string.Empty;
    }

    /// <summary>Tạo dòng giá của một kỳ mới.</summary>
    public static LandPriceTableRow Create(
        Guid periodId,
        string periodName,
        Guid zoneId,
        string landTypeCode,
        LandPricePosition position,
        string? positionDesc,
        MoneyVnd pricePerM2,
        DateOnly validFrom,
        string? legalBasis)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(periodName);
        ArgumentException.ThrowIfNullOrWhiteSpace(landTypeCode);
        if (periodId == Guid.Empty || zoneId == Guid.Empty)
        {
            throw new ArgumentException("Thiếu mã kỳ hoặc mã vùng.");
        }

        // chk_land_price_positive.
        if (pricePerM2.Dong <= 0)
        {
            throw new PricingRuleException("price_not_positive", "Giá bảng phải lớn hơn 0.");
        }

        return new LandPriceTableRow
        {
            Id = Guid.CreateVersion7(),
            PeriodId = periodId,
            PeriodName = periodName,
            ZoneId = zoneId,
            LandTypeCode = landTypeCode,
            Position = position,
            PositionDesc = positionDesc,
            PricePerM2 = pricePerM2.Dong,
            ValidFrom = validFrom,
            LegalBasis = legalBasis,
            Version = 1,
        };
    }

    /// <summary>id.</summary>
    public Guid Id { get; private set; }

    /// <summary>period_id.</summary>
    public Guid PeriodId { get; private set; }

    /// <summary>period_name.</summary>
    public string PeriodName { get; private set; }

    /// <summary>zone_id.</summary>
    public Guid ZoneId { get; private set; }

    /// <summary>land_type_code.</summary>
    public string LandTypeCode { get; private set; }

    /// <summary>position_code.</summary>
    public LandPricePosition Position { get; private set; }

    /// <summary>position_desc.</summary>
    public string? PositionDesc { get; private set; }

    /// <summary>price_per_m2: đồng trên mét vuông, số nguyên.</summary>
    public long PricePerM2 { get; private set; }

    /// <inheritdoc />
    public DateOnly ValidFrom { get; private set; }

    /// <inheritdoc />
    public DateOnly? ValidTo { get; private set; }

    /// <summary>legal_basis.</summary>
    public string? LegalBasis { get; private set; }

    /// <summary>version: khoá lạc quan.</summary>
    public int Version { get; private set; }

    /// <summary>Giá bảng dạng tiền.</summary>
    public MoneyVnd Price => MoneyVnd.FromDong(PricePerM2);

    /// <summary>
    /// Đóng hiệu lực khi kỳ mới bắt đầu ở <paramref name="end"/>. Chỉ đóng được một lần, và ngày đóng phải
    /// sau ngày bắt đầu (chk_land_price_validity). Không có đường nào sửa giá của dòng đã ban hành.
    /// </summary>
    public void CloseValidity(DateOnly end)
    {
        if (ValidTo is not null)
        {
            throw new PricingRuleException("already_closed", "Dòng bảng giá đã hết hiệu lực.");
        }

        if (end <= ValidFrom)
        {
            throw new PricingRuleException("overlaps_existing_period", "Kỳ mới phải bắt đầu sau ngày bắt đầu của kỳ đang áp dụng.");
        }

        ValidTo = end;
        Version++;
    }
}
