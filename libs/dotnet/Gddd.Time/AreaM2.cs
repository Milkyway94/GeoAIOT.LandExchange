using System.Globalization;

namespace Gddd.Time;

/// <summary>
/// Diện tích mét vuông, hai chữ số thập phân, tương ứng cột numeric(14,2) (ví dụ land_parcel.area_m2).
/// </summary>
public readonly record struct AreaM2 : IComparable<AreaM2>
{
    /// <summary>Giá trị lớn nhất của numeric(14,2).</summary>
    public const decimal MaxValue = 999_999_999_999.99m;

    private AreaM2(decimal squareMetres) => SquareMetres = squareMetres;

    /// <summary>Số mét vuông, đúng 2 chữ số thập phân.</summary>
    public decimal SquareMetres { get; }

    /// <summary>
    /// Tạo diện tích không âm. Số có quá 2 chữ số thập phân bị từ chối thay vì làm tròn ngầm,
    /// để không sai lệch với số liệu iLIS.
    /// </summary>
    public static AreaM2 FromSquareMetres(decimal value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxValue);
        var rounded = decimal.Round(value, 2, MidpointRounding.ToEven);
        if (rounded != value)
        {
            throw new ArgumentException("Diện tích chỉ có tối đa 2 chữ số thập phân.", nameof(value));
        }

        // Chuẩn hoá thang số về 2 chữ số thập phân (100 và 100.00 thành cùng một giá trị hiển thị).
        return new AreaM2(decimal.Round(rounded + 0.00m, 2));
    }

    /// <inheritdoc />
    public int CompareTo(AreaM2 other) => SquareMetres.CompareTo(other.SquareMetres);

    /// <summary>So sánh.</summary>
    public static bool operator <(AreaM2 left, AreaM2 right) => left.SquareMetres < right.SquareMetres;

    /// <summary>So sánh.</summary>
    public static bool operator >(AreaM2 left, AreaM2 right) => left.SquareMetres > right.SquareMetres;

    /// <summary>So sánh.</summary>
    public static bool operator <=(AreaM2 left, AreaM2 right) => left.SquareMetres <= right.SquareMetres;

    /// <summary>So sánh.</summary>
    public static bool operator >=(AreaM2 left, AreaM2 right) => left.SquareMetres >= right.SquareMetres;

    /// <summary>Chuỗi bất biến văn hoá với đúng 2 chữ số thập phân.</summary>
    public override string ToString() => SquareMetres.ToString("0.00", CultureInfo.InvariantCulture);
}
