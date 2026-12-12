using Gddd.Errors;
using Gddd.Pricing.Domain;
using Gddd.Time;

namespace Gddd.Pricing.Application.Queries;

/// <summary>Cấu hình tính giá của service (mục <c>Pricing</c>).</summary>
public sealed class PricingOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Pricing";

    /// <summary>Cách làm tròn. CẦN CHỐT: CC-105 — mặc định None (không làm tròn).</summary>
    public PriceRoundingMode RoundingMode { get; set; } = PriceRoundingMode.None;

    /// <summary>Bước làm tròn. CẦN CHỐT: CC-105 — mặc định chỉ làm tròn kết quả cuối.</summary>
    public PriceRoundingStage RoundingStage { get; set; } = PriceRoundingStage.FinalOnly;

    /// <summary>Quy tắc làm tròn đang dùng.</summary>
    public PriceRoundingPolicy RoundingPolicy => new(RoundingMode, RoundingStage);
}

/// <summary>Lỗi "chưa có giá tham chiếu" và chọn kỳ bảng giá, dùng chung cho các truy vấn.</summary>
public static class PriceLookupSupport
{
    /// <summary>Câu báo cho người dùng khi không trả được con số.</summary>
    public const string UnavailableMessage = "Chưa xác định được giá tham chiếu theo bảng giá đất cho thửa đất này.";

    /// <summary>
    /// Không trả số khi không xác định được vùng, vị trí, dòng giá, hệ số K hay quy tắc làm tròn:
    /// PRICE_REFERENCE_UNAVAILABLE (422; gRPC FAILED_PRECONDITION), docs/04 mục 1.5, QT-C7. details nêu
    /// phần thiếu.
    /// </summary>
    public static GdddException Unavailable(string field, string issue) =>
        new(ErrorCodes.PriceReferenceUnavailable, UnavailableMessage, [new ErrorDetail(field, issue)]);

    /// <summary>Thêm lỗi "required" khi tham số bắt buộc trống.</summary>
    public static void Require(string? value, string field, List<ErrorDetail> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(new ErrorDetail(field, "required"));
        }
    }

    /// <summary>Ném VALIDATION_FAILED gom mọi lỗi theo trường, nếu có.</summary>
    public static void ThrowIfAny(List<ErrorDetail> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }
    }

    /// <summary>Ngày hôm nay theo giờ Asia/Ho_Chi_Minh.</summary>
    public static DateOnly Today(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return DateOnly.FromDateTime(VietnamTime.ToDisplay(timeProvider.GetUtcNow()).DateTime);
    }

    /// <summary>
    /// Kỳ bảng giá: theo mã nếu có; nếu không thì kỳ có hiệu lực tại <paramref name="day"/>. Không có kỳ thì
    /// NOT_FOUND; nhiều kỳ cùng hiệu lực là lỗi dữ liệu, không tự chọn.
    /// </summary>
    public static async Task<PricePeriodSummary> SelectPeriodAsync(IPricingReadStore store, Guid? periodId, DateOnly day, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (periodId is { } id)
        {
            return await store.FindPeriodAsync(id, cancellationToken).ConfigureAwait(false)
                ?? throw new GdddException(ErrorCodes.NotFound, "Không tìm thấy kỳ bảng giá.", [new ErrorDetail("period_id", "not_found")]);
        }

        var periods = await store.FindPeriodsEffectiveOnAsync(day, cancellationToken).ConfigureAwait(false);
        return periods.Count switch
        {
            0 => throw new GdddException(ErrorCodes.NotFound, "Không có kỳ bảng giá đang áp dụng tại ngày tra cứu.", [new ErrorDetail("period", "no_effective_period")]),
            1 => periods[0],
            _ => throw new InvalidOperationException("Có nhiều kỳ bảng giá cùng hiệu lực tại một ngày; dữ liệu bảng giá lỗi."),
        };
    }

    /// <summary>
    /// Ngày dùng để chọn hệ số K: ngày tra cứu nếu nằm trong kỳ; nếu chọn kỳ theo mã mà ngày tra cứu ngoài
    /// kỳ thì dùng ngày bắt đầu của kỳ.
    /// </summary>
    public static DateOnly CoefficientDay(PricePeriodSummary period, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(period);
        return Validity.Covers(period.ValidFrom, period.ValidTo, day) ? day : period.ValidFrom;
    }

    /// <summary>Chọn hệ số K; không có thì không trả số.</summary>
    public static async Task<KCoefficient> SelectCoefficientAsync(
        IPricingReadStore store, string landTypeCode, string adminUnitCode, DateOnly day, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        var candidates = await store.ListKCoefficientsAsync(landTypeCode, cancellationToken).ConfigureAwait(false);
        try
        {
            return KCoefficient.SelectFor(candidates, landTypeCode, adminUnitCode, day)
                ?? throw Unavailable("k_coefficient", "k_coefficient_missing");
        }
        catch (PricingRuleException ex)
        {
            throw Unavailable("k_coefficient", ex.Issue);
        }
    }

    /// <summary>Đổi lỗi quy tắc tính giá (thiếu quy tắc làm tròn, tràn số) thành "chưa có giá tham chiếu".</summary>
    public static T Compute<T>(Func<T> calculation)
    {
        ArgumentNullException.ThrowIfNull(calculation);
        try
        {
            return calculation();
        }
        catch (PricingRuleException ex)
        {
            throw Unavailable("reference_price", ex.Issue);
        }
    }
}
