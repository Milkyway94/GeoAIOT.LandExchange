using System.Globalization;

namespace Gddd.Time;

/// <summary>
/// Số tiền nguyên đơn vị đồng, tương ứng cột numeric(18,0) và kiểu money_vnd của
/// contracts/events/common/types.v1.schema.json. Không dùng số thực (CLAUDE.md).
/// </summary>
public readonly record struct MoneyVnd : IComparable<MoneyVnd>
{
    /// <summary>Giá trị lớn nhất của numeric(18,0).</summary>
    public const long MaxDong = 999_999_999_999_999_999;

    private MoneyVnd(long dong) => Dong = dong;

    /// <summary>Số đồng.</summary>
    public long Dong { get; }

    /// <summary>Số tiền không âm (money_vnd).</summary>
    public static MoneyVnd FromDong(long dong)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(dong);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(dong, MaxDong);
        return new MoneyVnd(dong);
    }

    /// <summary>Chênh lệch tiền, có thể âm (money_vnd_signed).</summary>
    public static MoneyVnd FromSignedDong(long dong)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(dong, -MaxDong);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(dong, MaxDong);
        return new MoneyVnd(dong);
    }

    /// <summary>Đọc từ giá trị numeric(18,0) của cơ sở dữ liệu; từ chối số có phần lẻ.</summary>
    public static MoneyVnd FromNumeric(decimal value)
    {
        if (decimal.Truncate(value) != value)
        {
            throw new ArgumentException("Số tiền phải là số nguyên đồng.", nameof(value));
        }

        return FromSignedDong(decimal.ToInt64(value));
    }

    /// <summary>Giá trị ghi vào cột numeric(18,0).</summary>
    public decimal ToNumeric() => Dong;

    /// <summary>Cộng, kiểm tràn.</summary>
    public static MoneyVnd operator +(MoneyVnd left, MoneyVnd right) => FromSignedDong(checked(left.Dong + right.Dong));

    /// <summary>Trừ, kiểm tràn.</summary>
    public static MoneyVnd operator -(MoneyVnd left, MoneyVnd right) => FromSignedDong(checked(left.Dong - right.Dong));

    /// <summary>Cộng (tên thay thế cho toán tử).</summary>
    public static MoneyVnd Add(MoneyVnd left, MoneyVnd right) => left + right;

    /// <summary>Trừ (tên thay thế cho toán tử).</summary>
    public static MoneyVnd Subtract(MoneyVnd left, MoneyVnd right) => left - right;

    /// <inheritdoc />
    public int CompareTo(MoneyVnd other) => Dong.CompareTo(other.Dong);

    /// <summary>So sánh.</summary>
    public static bool operator <(MoneyVnd left, MoneyVnd right) => left.Dong < right.Dong;

    /// <summary>So sánh.</summary>
    public static bool operator >(MoneyVnd left, MoneyVnd right) => left.Dong > right.Dong;

    /// <summary>So sánh.</summary>
    public static bool operator <=(MoneyVnd left, MoneyVnd right) => left.Dong <= right.Dong;

    /// <summary>So sánh.</summary>
    public static bool operator >=(MoneyVnd left, MoneyVnd right) => left.Dong >= right.Dong;

    /// <summary>Chuỗi số nguyên, bất biến văn hoá (dạng ghi vào JSON, nhật ký).</summary>
    public override string ToString() => Dong.ToString(CultureInfo.InvariantCulture);
}
