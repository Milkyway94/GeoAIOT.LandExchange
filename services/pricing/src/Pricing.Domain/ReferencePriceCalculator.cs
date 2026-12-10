using System.Globalization;
using Gddd.Time;

namespace Gddd.Pricing.Domain;

/// <summary>
/// Cách làm tròn tích giá bảng × hệ số K × diện tích về đồng nguyên.
/// CẦN CHỐT: CC-105 (T0.5-PRICE-ROUNDING) — chưa có quy tắc; mặc định <see cref="None"/>.
/// </summary>
public enum PriceRoundingMode
{
    /// <summary>Không làm tròn: tích phải là số nguyên đồng, nếu không thì không trả số.</summary>
    None,

    /// <summary>Làm tròn thường, nửa đơn vị làm tròn lên (MidpointRounding.AwayFromZero).</summary>
    HalfUp,

    /// <summary>Làm tròn về số chẵn gần nhất khi đúng nửa đơn vị.</summary>
    HalfEven,

    /// <summary>Làm tròn xuống (bỏ phần lẻ).</summary>
    Down,

    /// <summary>Làm tròn lên.</summary>
    Up,
}

/// <summary>Làm tròn ở bước nào. CẦN CHỐT: CC-105.</summary>
public enum PriceRoundingStage
{
    /// <summary>Chỉ làm tròn giá tham chiếu cuối cùng; tích trung gian giữ chính xác.</summary>
    FinalOnly,

    /// <summary>Làm tròn đơn giá sau hệ số K trước, rồi nhân diện tích và làm tròn lần nữa.</summary>
    PerSquareMetreThenFinal,
}

/// <summary>Quy tắc làm tròn đọc từ cấu hình. CẦN CHỐT: CC-105 — mặc định không làm tròn.</summary>
/// <param name="Mode">Cách làm tròn.</param>
/// <param name="Stage">Bước làm tròn.</param>
public sealed record PriceRoundingPolicy(PriceRoundingMode Mode, PriceRoundingStage Stage)
{
    /// <summary>Mặc định: không làm tròn (CC-105 chưa chốt).</summary>
    public static PriceRoundingPolicy Default { get; } = new(PriceRoundingMode.None, PriceRoundingStage.FinalOnly);

    /// <summary>Đưa một số thập phân không âm về đồng nguyên theo quy tắc.</summary>
    public long ToDong(decimal exact)
    {
        decimal rounded = Mode switch
        {
            PriceRoundingMode.None => decimal.Truncate(exact) == exact
                ? exact
                : throw new PricingRuleException(
                    "rounding_rule_required",
                    "Giá tham chiếu không phải số nguyên đồng và chưa có quy tắc làm tròn."),
            PriceRoundingMode.HalfUp => decimal.Round(exact, 0, MidpointRounding.AwayFromZero),
            PriceRoundingMode.HalfEven => decimal.Round(exact, 0, MidpointRounding.ToEven),
            PriceRoundingMode.Down => decimal.Floor(exact),
            PriceRoundingMode.Up => decimal.Ceiling(exact),
            _ => throw new ArgumentOutOfRangeException(nameof(exact)),
        };
        if (rounded > MoneyVnd.MaxDong)
        {
            throw new PricingRuleException("amount_overflow", "Giá tham chiếu vượt giới hạn lưu trữ.");
        }

        return decimal.ToInt64(rounded);
    }
}

/// <summary>Kết quả tính giá tham chiếu của một thửa.</summary>
/// <param name="PricePerM2">Giá bảng, đồng/m2.</param>
/// <param name="KCoefficient">Hệ số K, bốn chữ số thập phân.</param>
/// <param name="PriceAfterKPerM2">Giá bảng sau hệ số K, đồng/m2.</param>
/// <param name="Area">Diện tích dùng để tính.</param>
/// <param name="ReferencePrice">Giá tham chiếu = giá bảng × K × diện tích, đồng.</param>
public sealed record ReferencePriceResult(MoneyVnd PricePerM2, decimal KCoefficient, MoneyVnd PriceAfterKPerM2, AreaM2 Area, MoneyVnd ReferencePrice)
{
    /// <summary>Hệ số K dạng chuỗi bốn chữ số thập phân (contracts/proto: "1.1500").</summary>
    public string KCoefficientText => FormatCoefficient(KCoefficient);

    /// <summary>Định dạng hệ số K đúng bốn chữ số thập phân.</summary>
    public static string FormatCoefficient(decimal k) => k.ToString("0.0000", CultureInfo.InvariantCulture);
}

/// <summary>
/// Tính giá tham chiếu nhà nước: <c>price_per_m2 × coefficient × area_m2</c> (docs/03 mục 3.6). Toàn bộ
/// bằng <see cref="decimal"/>, không dùng số thực dấu phẩy động; tràn số ném lỗi, không cắt ngầm.
/// </summary>
public static class ReferencePriceCalculator
{
    /// <summary>Đơn giá sau hệ số K, đồng/m2, theo quy tắc làm tròn.</summary>
    public static MoneyVnd PriceAfterK(MoneyVnd pricePerM2, decimal coefficient, PriceRoundingPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        KCoefficient.EnsureValid(coefficient);
        return MoneyVnd.FromDong(policy.ToDong(Multiply(pricePerM2.ToNumeric(), coefficient)));
    }

    /// <summary>Giá tham chiếu của thửa.</summary>
    public static ReferencePriceResult Calculate(MoneyVnd pricePerM2, decimal coefficient, AreaM2 area, PriceRoundingPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        KCoefficient.EnsureValid(coefficient);
        if (pricePerM2.Dong <= 0)
        {
            throw new PricingRuleException("price_not_positive", "Giá bảng phải lớn hơn 0.");
        }

        var afterK = PriceAfterK(pricePerM2, coefficient, policy);
        var exactTotal = policy.Stage == PriceRoundingStage.PerSquareMetreThenFinal
            ? Multiply(afterK.ToNumeric(), area.SquareMetres)
            : Multiply(Multiply(pricePerM2.ToNumeric(), coefficient), area.SquareMetres);
        var total = MoneyVnd.FromDong(policy.ToDong(exactTotal));
        return new ReferencePriceResult(pricePerM2, coefficient, afterK, area, total);
    }

    /// <summary>
    /// Chênh lệch phần trăm của giá khai so với giá tham chiếu, dương là cao hơn bảng giá
    /// (transaction_case.price_deviation_pct, numeric(7,2)). Làm tròn hai chữ số, nửa đơn vị làm tròn
    /// xa số 0 — đề xuất của service; đây là tỷ lệ hiển thị, không phải số tiền (không thuộc CC-105).
    /// </summary>
    public static decimal DeviationPercent(MoneyVnd declared, MoneyVnd reference)
    {
        if (reference.Dong <= 0)
        {
            throw new PricingRuleException("reference_not_positive", "Giá tham chiếu phải lớn hơn 0.");
        }

        var pct = (declared.ToNumeric() - reference.ToNumeric()) * 100m / reference.ToNumeric();
        return decimal.Round(pct, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>Định dạng phần trăm đúng hai chữ số thập phân.</summary>
    public static string FormatPercent(decimal pct) => pct.ToString("0.00", CultureInfo.InvariantCulture);

    private static decimal Multiply(decimal left, decimal right)
    {
        try
        {
            return checked(left * right);
        }
        catch (OverflowException ex)
        {
            throw new PricingRuleException("amount_overflow", "Giá tham chiếu vượt giới hạn tính toán.", ex);
        }
    }
}
