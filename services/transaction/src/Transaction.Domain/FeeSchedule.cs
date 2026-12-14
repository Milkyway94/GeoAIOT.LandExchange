namespace Transaction.Domain;

/// <summary>
/// Tham số tính số tạm tính (docs/01 mục 10.4). Số chính thức do Chi cục Thuế xác định (fee_item.determined_by =
/// tax_office); sàn không tự tính lại. Mức phí theo Nghị quyết Hội đồng nhân dân thành phố chưa có trong tài liệu nên
/// không có mặc định: thiếu cấu hình thì không sinh khoản đó.
/// </summary>
/// <param name="PersonalIncomeTaxPct">Thuế thu nhập cá nhân chuyển nhượng, phần trăm trên giá chuyển nhượng (docs/01: 2).</param>
/// <param name="RegistrationFeePct">Lệ phí trước bạ, phần trăm (docs/01: 0,5).</param>
/// <param name="ChangeRegistrationFeeVnd">Phí đăng ký biến động theo HĐND thành phố. CẦN CHỐT: T3.2-FEE-SCHEDULE.</param>
/// <param name="AppraisalFeeVnd">Phí thẩm định hồ sơ theo HĐND thành phố. CẦN CHỐT: T3.2-FEE-SCHEDULE.</param>
public sealed record FeeRates(decimal PersonalIncomeTaxPct, decimal RegistrationFeePct, long? ChangeRegistrationFeeVnd, long? AppraisalFeeVnd);

/// <summary>Một khoản tạm tính (chưa lưu).</summary>
public sealed record FeeEstimateLine(FeeType FeeType, string Name, string RateDesc, long AmountVnd, FeePayerRole PayerRole, string DeterminedBy);

/// <summary>Tính số tạm tính theo giá vừa khai. Hàm thuần, không đọc CSDL.</summary>
public static class FeeEstimator
{
    /// <summary>Tên khoản in trên đơn nộp.</summary>
    public static string Name(FeeType type) => type switch
    {
        FeeType.PersonalIncomeTax => "Thuế thu nhập cá nhân",
        FeeType.RegistrationFee => "Lệ phí trước bạ",
        FeeType.AppraisalFee => "Phí thẩm định hồ sơ",
        FeeType.ChangeRegistrationFee => "Phí đăng ký biến động đất đai",
        FeeType.NotaryFee => "Phí công chứng",
        _ => "Khoản khác",
    };

    /// <summary>
    /// Số tạm tính của hồ sơ chuyển nhượng. Bốn hình thức còn lại (tặng cho, thừa kế, thế chấp, cho thuê) chưa có biểu
    /// tạm tính trong tài liệu (miễn thuế theo quan hệ, căn cứ tính lệ phí trước bạ khi không có giá chuyển nhượng):
    /// trả danh sách rỗng. CẦN CHỐT: T3.2-FEE-OTHER-TYPES.
    /// Làm tròn tới đồng, nửa đơn vị làm tròn lên. CẦN CHỐT: T3.2-FEE-ROUNDING — quy tắc làm tròn của cơ quan thuế.
    /// </summary>
    public static IReadOnlyList<FeeEstimateLine> Estimate(CaseType caseType, long? declaredPriceVnd, FeeRates rates)
    {
        ArgumentNullException.ThrowIfNull(rates);
        if (caseType != CaseType.Transfer || declaredPriceVnd is not > 0)
        {
            return [];
        }

        var price = declaredPriceVnd.Value;
        var lines = new List<FeeEstimateLine>
        {
            new(FeeType.PersonalIncomeTax, Name(FeeType.PersonalIncomeTax), $"{Pct(rates.PersonalIncomeTaxPct)} trên giá chuyển nhượng",
                Percent(price, rates.PersonalIncomeTaxPct), FeePayerRole.Transferor, "platform_schedule"),
            new(FeeType.RegistrationFee, Name(FeeType.RegistrationFee), Pct(rates.RegistrationFeePct),
                Percent(price, rates.RegistrationFeePct), FeePayerRole.Transferee, "platform_schedule"),
        };
        if (rates.ChangeRegistrationFeeVnd is { } change)
        {
            lines.Add(new(FeeType.ChangeRegistrationFee, Name(FeeType.ChangeRegistrationFee), "Theo mức phí của Hội đồng nhân dân thành phố",
                change, FeePayerRole.Transferor, "platform_schedule"));
        }

        if (rates.AppraisalFeeVnd is { } appraisal)
        {
            lines.Add(new(FeeType.AppraisalFee, Name(FeeType.AppraisalFee), "Theo mức phí của Hội đồng nhân dân thành phố",
                appraisal, FeePayerRole.Transferor, "platform_schedule"));
        }

        return lines;
    }

    /// <summary><paramref name="price"/> nhân <paramref name="pct"/> phần trăm, làm tròn tới đồng.</summary>
    public static long Percent(long price, decimal pct) =>
        (long)Math.Round(price * pct / 100m, 0, MidpointRounding.AwayFromZero);

    private static string Pct(decimal pct) =>
        pct.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',') + "%";
}
