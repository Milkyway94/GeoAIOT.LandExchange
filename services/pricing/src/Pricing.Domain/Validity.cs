namespace Gddd.Pricing.Domain;

/// <summary>
/// Hiệu lực theo ngày lịch của bảng giá và hệ số K: hiệu lực tại ngày <c>d</c> khi
/// <c>valid_from &lt;= d &lt; valid_to</c>, <c>valid_to</c> trống là đang áp dụng
/// (contracts/proto/gddd/pricing/v1: "valid_from &lt;= ngày &lt; valid_to"; docs/03 mục 3.5).
/// </summary>
public static class Validity
{
    /// <summary>Có hiệu lực tại ngày <paramref name="day"/> không.</summary>
    public static bool Covers(DateOnly validFrom, DateOnly? validTo, DateOnly day) =>
        validFrom <= day && (validTo is null || day < validTo.Value);
}

/// <summary>Bản ghi có hiệu lực theo thời gian, chỉ đóng hiệu lực được, không sửa nội dung.</summary>
public interface IVersionedByValidity
{
    /// <summary>Ngày bắt đầu áp dụng.</summary>
    DateOnly ValidFrom { get; }

    /// <summary>Ngày hết áp dụng (không tính); null là đang áp dụng.</summary>
    DateOnly? ValidTo { get; }
}

/// <summary>Lỗi quy tắc nghiệp vụ của miền giá đất.</summary>
public sealed class PricingRuleException : Exception
{
    /// <summary>Tạo lỗi kèm mã vấn đề (snake_case) để tầng ứng dụng đổi sang mã lỗi chương 04.</summary>
    public PricingRuleException(string issue, string message)
        : base(message)
    {
        Issue = issue;
    }

    /// <summary>Tạo lỗi kèm mã vấn đề và lỗi gốc.</summary>
    public PricingRuleException(string issue, string message, Exception innerException)
        : base(message, innerException)
    {
        Issue = issue;
    }

    /// <summary>Không dùng.</summary>
    public PricingRuleException()
        : this("pricing_rule", "Vi phạm quy tắc giá đất.")
    {
    }

    /// <summary>Không dùng.</summary>
    public PricingRuleException(string message)
        : this("pricing_rule", message)
    {
    }

    /// <summary>Không dùng.</summary>
    public PricingRuleException(string message, Exception innerException)
        : base(message, innerException)
    {
        Issue = "pricing_rule";
    }

    /// <summary>Mã vấn đề, ví dụ <c>rounding_rule_required</c>.</summary>
    public string Issue { get; } = "pricing_rule";
}
