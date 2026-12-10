namespace Gddd.Pricing.Domain;

/// <summary>
/// Vị trí trong bảng giá đất, enum Postgres <c>pricing.land_price_position</c>
/// (db/pricing/migrations/V001__init.sql). Đúng bốn giá trị, đúng thứ tự.
/// </summary>
public enum LandPricePosition
{
    /// <summary>position_1: mặt tiền đường.</summary>
    Position1,

    /// <summary>position_2: hẻm rộng từ 5 m.</summary>
    Position2,

    /// <summary>position_3: hẻm rộng 3 m đến dưới 5 m.</summary>
    Position3,

    /// <summary>position_4: hẻm rộng dưới 3 m.</summary>
    Position4,
}

/// <summary>Chuyển <see cref="LandPricePosition"/> sang giá trị enum Postgres và ngược lại.</summary>
public static class LandPricePositions
{
    /// <summary>Giá trị text của enum Postgres.</summary>
    public static string ToText(LandPricePosition value) => value switch
    {
        LandPricePosition.Position1 => "position_1",
        LandPricePosition.Position2 => "position_2",
        LandPricePosition.Position3 => "position_3",
        LandPricePosition.Position4 => "position_4",
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    /// <summary>Đọc giá trị text; trả false khi không thuộc bốn giá trị của enum.</summary>
    public static bool TryParse(string? text, out LandPricePosition value)
    {
        switch (text)
        {
            case "position_1":
                value = LandPricePosition.Position1;
                return true;
            case "position_2":
                value = LandPricePosition.Position2;
                return true;
            case "position_3":
                value = LandPricePosition.Position3;
                return true;
            case "position_4":
                value = LandPricePosition.Position4;
                return true;
            default:
                value = default;
                return false;
        }
    }

    /// <summary>Đọc giá trị text; ném lỗi khi không hợp lệ.</summary>
    public static LandPricePosition Parse(string text) =>
        TryParse(text, out var value) ? value : throw new ArgumentException($"Vị trí '{text}' không thuộc enum land_price_position.", nameof(text));
}
