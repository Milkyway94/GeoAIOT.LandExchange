namespace Gddd.Pricing.Domain;

/// <summary>
/// Hệ số điều chỉnh giá đất (bảng <c>pricing.k_coefficient</c>, docs/03 mục 3.6). Không có giá trị nào
/// viết cứng trong mã: hệ số là dữ liệu nạp theo tỉnh (docs/02 mục "Dữ liệu và cấu hình theo tỉnh").
/// <c>admin_unit_code</c> trống là áp dụng toàn thành phố.
/// </summary>
public sealed class KCoefficient : IVersionedByValidity
{
    /// <summary>Giá trị lớn nhất của numeric(6,4).</summary>
    public const decimal MaxValue = 99.9999m;

    /// <summary>Số chữ số thập phân của cột.</summary>
    public const int Scale = 4;

    private KCoefficient()
    {
        LandTypeCode = string.Empty;
    }

    /// <summary>Tạo hệ số K mới.</summary>
    public static KCoefficient Create(string landTypeCode, string? adminUnitCode, decimal coefficient, DateOnly validFrom, string? legalBasis)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(landTypeCode);
        EnsureValid(coefficient);
        return new KCoefficient
        {
            Id = Guid.CreateVersion7(),
            LandTypeCode = landTypeCode,
            AdminUnitCode = string.IsNullOrWhiteSpace(adminUnitCode) ? null : adminUnitCode,
            Coefficient = decimal.Round(coefficient, Scale),
            ValidFrom = validFrom,
            LegalBasis = legalBasis,
            Version = 1,
        };
    }

    /// <summary>Kiểm một hệ số: &gt; 0 (chk_k_positive), vừa numeric(6,4), không quá bốn chữ số thập phân.</summary>
    public static void EnsureValid(decimal coefficient)
    {
        if (coefficient <= 0m)
        {
            throw new PricingRuleException("coefficient_not_positive", "Hệ số K phải lớn hơn 0.");
        }

        if (coefficient > MaxValue || decimal.Round(coefficient, Scale) != coefficient)
        {
            throw new PricingRuleException("coefficient_out_of_range", "Hệ số K có tối đa bốn chữ số thập phân và nhỏ hơn 100.");
        }
    }

    /// <summary>id.</summary>
    public Guid Id { get; private set; }

    /// <summary>land_type_code.</summary>
    public string LandTypeCode { get; private set; }

    /// <summary>admin_unit_code; null là toàn thành phố.</summary>
    public string? AdminUnitCode { get; private set; }

    /// <summary>coefficient (numeric(6,4)).</summary>
    public decimal Coefficient { get; private set; }

    /// <inheritdoc />
    public DateOnly ValidFrom { get; private set; }

    /// <inheritdoc />
    public DateOnly? ValidTo { get; private set; }

    /// <summary>legal_basis.</summary>
    public string? LegalBasis { get; private set; }

    /// <summary>version.</summary>
    public int Version { get; private set; }

    /// <summary>
    /// Sửa hệ số K (theo yêu cầu PUT đã kiểm quyền và If-Match): chỉ đổi giá trị và hiệu lực; loại đất
    /// và địa bàn là định danh của dòng, không đổi qua thao tác này.
    /// </summary>
    public void Update(decimal coefficient, DateOnly validFrom, DateOnly? validTo, string? legalBasis)
    {
        EnsureValid(coefficient);
        if (validTo is not null && validTo <= validFrom)
        {
            throw new PricingRuleException("invalid_validity", "Ngày hết hiệu lực phải sau ngày bắt đầu.");
        }

        Coefficient = decimal.Round(coefficient, Scale);
        ValidFrom = validFrom;
        ValidTo = validTo;
        LegalBasis = legalBasis;
        Version++;
    }

    /// <summary>Đóng hiệu lực khi hệ số mới bắt đầu ở <paramref name="end"/>; chỉ một lần.</summary>
    public void CloseValidity(DateOnly end)
    {
        if (ValidTo is not null)
        {
            throw new PricingRuleException("already_closed", "Hệ số K đã hết hiệu lực.");
        }

        if (end <= ValidFrom)
        {
            throw new PricingRuleException("overlaps_existing_coefficient", "Hệ số K mới phải bắt đầu sau ngày bắt đầu của hệ số đang áp dụng.");
        }

        ValidTo = end;
        Version++;
    }

    /// <summary>
    /// Chọn hệ số áp dụng cho một thửa: hệ số riêng của phường, xã ưu tiên hơn hệ số toàn thành phố.
    /// Không có hệ số nào thì trả null — không tự coi là 1 (docs/01 mục 8: hệ số K cho loại đất khác
    /// còn [CẦN CHỐT]).
    /// </summary>
    public static KCoefficient? SelectFor(IEnumerable<KCoefficient> candidates, string landTypeCode, string adminUnitCode, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var valid = candidates
            .Where(k => k.LandTypeCode == landTypeCode && Validity.Covers(k.ValidFrom, k.ValidTo, day))
            .ToList();
        var specific = valid.Where(k => k.AdminUnitCode == adminUnitCode).ToList();
        var chosen = specific.Count > 0 ? specific : valid.Where(k => k.AdminUnitCode is null).ToList();
        if (chosen.Count > 1)
        {
            throw new PricingRuleException("coefficient_ambiguous", "Có nhiều hệ số K cùng hiệu lực cho một loại đất và địa bàn.");
        }

        return chosen.Count == 1 ? chosen[0] : null;
    }
}
