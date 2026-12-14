namespace Transaction.Domain;

/// <summary>
/// Tham số tính số tạm tính (docs/01 mục 10.4). Số chính thức do Chi cục Thuế xác định (fee_item.determined_by =
/// tax_office); sàn không tự tính lại. Mức phí theo Nghị quyết Hội đồng nhân dân thành phố chưa có trong tài liệu nên
/// không có mặc định: thiếu cấu hình thì không sinh khoản đó.
/// </summary>
/// <param name="PersonalIncomeTaxPct">Thuế thu nhập cá nhân chuyển nhượng, phần trăm trên giá chuyển nhượng (docs/01: 2).</param>
/// <param name="RegistrationFeePct">Lệ phí trước bạ, phần trăm (docs/01: 0,5).</param>
/// <param name="ChangeRegistrationFeeVnd">Phí đăng ký biến động theo HĐND thành phố. CẦN CHỐT: CC-51.</param>
/// <param name="AppraisalFeeVnd">Phí thẩm định hồ sơ theo HĐND thành phố. CẦN CHỐT: CC-51.</param>
/// <param name="MortgageRegistrationFeeVnd">Phí đăng ký thế chấp theo HĐND thành phố (transaction V009). CẦN CHỐT: CC-51.</param>
public sealed record FeeRates(
    decimal PersonalIncomeTaxPct, decimal RegistrationFeePct, long? ChangeRegistrationFeeVnd, long? AppraisalFeeVnd, long? MortgageRegistrationFeeVnd = null);

/// <summary>Một khoản tạm tính (chưa lưu).</summary>
public sealed record FeeEstimateLine(FeeType FeeType, string Name, string RateDesc, long AmountVnd, FeePayerRole PayerRole, string DeterminedBy);

/// <summary>Tính số tạm tính theo giá vừa khai và khoản phí theo HĐND. Hàm thuần, không đọc CSDL.</summary>
public static class FeeEstimator
{
    /// <summary>Tên khoản in trên đơn nộp.</summary>
    public static string Name(FeeType type) => type switch
    {
        FeeType.PersonalIncomeTax => "Thuế thu nhập cá nhân",
        FeeType.RegistrationFee => "Lệ phí trước bạ",
        FeeType.AppraisalFee => "Phí thẩm định hồ sơ",
        FeeType.ChangeRegistrationFee => "Phí đăng ký biến động đất đai",
        FeeType.MortgageRegistrationFee => "Phí đăng ký thế chấp",
        FeeType.NotaryFee => "Phí công chứng",
        _ => "Khoản khác",
    };

    /// <summary>
    /// Số tạm tính theo hình thức (docs/01 mục 1 bảng "Khác biệt ở từng hình thức", mục 10.4). Chỉ các khoản tài liệu nêu, chỉ
    /// mức đã có trong cấu hình; thiếu mức thì không sinh khoản đó, không tự đặt số:
    /// <list type="bullet">
    /// <item>transfer: thuế thu nhập cá nhân, lệ phí trước bạ trên giá khai; các khoản theo HĐND (<see cref="ScheduleLines"/>).</item>
    /// <item>gift: lệ phí trước bạ trên giá khai (nếu có khai giá), các khoản theo HĐND. Thuế thu nhập cá nhân không tạm tính
    /// vì miễn hay không tuỳ quan hệ hai bên (CẦN CHỐT: T3.4-PIT-EXEMPTION, docs/01 mục 1).</item>
    /// <item>inheritance: như gift; mọi khoản do người thừa kế nộp.</item>
    /// <item>mortgage, lease: chỉ các khoản theo HĐND (không có thông báo thuế, QT-F14).</item>
    /// </list>
    /// Vai người nộp trùng vai case_party của bên nộp (transaction V009, QT-F26).
    /// CẦN CHỐT: T3.4-FEE-REGISTRATION-BASE — căn cứ tính lệ phí trước bạ của tặng cho, thừa kế (giá khai hay giá bảng giá
    /// đất); tạm tính trên giá khai, không khai giá thì không tạm tính.
    /// Làm tròn tới đồng, nửa đơn vị làm tròn lên. CẦN CHỐT: T3.2-FEE-ROUNDING — quy tắc làm tròn của cơ quan thuế.
    /// </summary>
    public static IReadOnlyList<FeeEstimateLine> Estimate(CaseType caseType, long? declaredPriceVnd, FeeRates rates)
    {
        ArgumentNullException.ThrowIfNull(rates);
        var price = declaredPriceVnd is > 0 ? declaredPriceVnd.Value : (long?)null;
        if (caseType == CaseType.Transfer && price is null)
        {
            return [];
        }

        var lines = new List<FeeEstimateLine>();
        if (caseType == CaseType.Transfer)
        {
            lines.Add(new(FeeType.PersonalIncomeTax, Name(FeeType.PersonalIncomeTax), $"{Pct(rates.PersonalIncomeTaxPct)} trên giá chuyển nhượng",
                Percent(price!.Value, rates.PersonalIncomeTaxPct), FeePayerRole.Transferor, PlatformSchedule));
        }

        if (ReceiverRole(caseType) is { } receiver && price is { } basis)
        {
            var desc = caseType == CaseType.Transfer ? Pct(rates.RegistrationFeePct) : $"{Pct(rates.RegistrationFeePct)} trên giá khai";
            lines.Add(new(FeeType.RegistrationFee, Name(FeeType.RegistrationFee), desc,
                Percent(basis, rates.RegistrationFeePct), receiver, PlatformSchedule));
        }

        lines.AddRange(ScheduleLines(caseType, rates));
        return lines;
    }

    /// <summary>
    /// Khoản phí theo mức của Hội đồng nhân dân thành phố (BR-090, docs/04 QT-F14): transfer, gift, inheritance, lease có phí
    /// đăng ký biến động và phí thẩm định; mortgage có phí đăng ký thế chấp và phí thẩm định. Mức null thì không sinh khoản
    /// đó (QT-F25). Bên nộp mặc định là bên có quyền sử dụng đất, thừa kế là người thừa kế (CẦN CHỐT: CC-210).
    /// </summary>
    public static IReadOnlyList<FeeEstimateLine> ScheduleLines(CaseType caseType, FeeRates rates)
    {
        ArgumentNullException.ThrowIfNull(rates);
        var payer = SchedulePayer(caseType);
        var lines = new List<FeeEstimateLine>();
        var (registrationType, registrationVnd) = caseType == CaseType.Mortgage
            ? (FeeType.MortgageRegistrationFee, rates.MortgageRegistrationFeeVnd)
            : (FeeType.ChangeRegistrationFee, rates.ChangeRegistrationFeeVnd);
        if (registrationVnd is { } registration)
        {
            lines.Add(new(registrationType, Name(registrationType), HdndRate, registration, payer, PlatformSchedule));
        }

        if (rates.AppraisalFeeVnd is { } appraisal)
        {
            lines.Add(new(FeeType.AppraisalFee, Name(FeeType.AppraisalFee), HdndRate, appraisal, payer, PlatformSchedule));
        }

        return lines;
    }

    /// <summary>Loại khoản HĐND của hình thức (để báo thiếu mức).</summary>
    public static IReadOnlyList<FeeType> ScheduleFeeTypes(CaseType caseType) => caseType == CaseType.Mortgage
        ? [FeeType.MortgageRegistrationFee, FeeType.AppraisalFee]
        : [FeeType.ChangeRegistrationFee, FeeType.AppraisalFee];

    /// <summary>
    /// Bên nộp khoản theo HĐND (BR-090 "Ai nộp", mặc định đang áp): bên có quyền sử dụng đất; thừa kế là người thừa kế.
    /// CẦN CHỐT: CC-210.
    /// </summary>
    public static FeePayerRole SchedulePayer(CaseType caseType) => caseType switch
    {
        CaseType.Transfer => FeePayerRole.Transferor,
        CaseType.Gift => FeePayerRole.Donor,
        CaseType.Inheritance => FeePayerRole.Heir,
        CaseType.Mortgage => FeePayerRole.Mortgagor,
        _ => FeePayerRole.Lessor,
    };

    /// <summary>Bên nhận quyền nộp lệ phí trước bạ (chỉ hình thức sang tên).</summary>
    public static FeePayerRole? ReceiverRole(CaseType caseType) => caseType switch
    {
        CaseType.Transfer => FeePayerRole.Transferee,
        CaseType.Gift => FeePayerRole.Donee,
        CaseType.Inheritance => FeePayerRole.Heir,
        _ => null,
    };

    /// <summary>Vai bên tham gia của người nộp: fee_payer_role trùng tên vai case_party (transaction V009).</summary>
    public static CasePartyRole PartyRole(FeePayerRole payer) => payer switch
    {
        FeePayerRole.Transferor => CasePartyRole.Transferor,
        FeePayerRole.Transferee => CasePartyRole.Transferee,
        FeePayerRole.Donor => CasePartyRole.Donor,
        FeePayerRole.Donee => CasePartyRole.Donee,
        FeePayerRole.Heir => CasePartyRole.Heir,
        FeePayerRole.Mortgagor => CasePartyRole.Mortgagor,
        FeePayerRole.Mortgagee => CasePartyRole.Mortgagee,
        FeePayerRole.Lessor => CasePartyRole.Lessor,
        _ => CasePartyRole.Lessee,
    };

    /// <summary>Người nộp ứng với vai bên tham gia; vai không nộp khoản nào (người để lại di sản, đồng sở hữu...) thì null.</summary>
    public static FeePayerRole? PayerRole(CasePartyRole role) => role switch
    {
        CasePartyRole.Transferor => FeePayerRole.Transferor,
        CasePartyRole.Transferee => FeePayerRole.Transferee,
        CasePartyRole.Donor => FeePayerRole.Donor,
        CasePartyRole.Donee => FeePayerRole.Donee,
        CasePartyRole.Heir => FeePayerRole.Heir,
        CasePartyRole.Mortgagor => FeePayerRole.Mortgagor,
        CasePartyRole.Mortgagee => FeePayerRole.Mortgagee,
        CasePartyRole.Lessor => FeePayerRole.Lessor,
        CasePartyRole.Lessee => FeePayerRole.Lessee,
        _ => null,
    };

    private const string PlatformSchedule = "platform_schedule";

    private const string HdndRate = "Theo mức phí của Hội đồng nhân dân thành phố";

    /// <summary><paramref name="price"/> nhân <paramref name="pct"/> phần trăm, làm tròn tới đồng.</summary>
    public static long Percent(long price, decimal pct) =>
        (long)Math.Round(price * pct / 100m, 0, MidpointRounding.AwayFromZero);

    private static string Pct(decimal pct) =>
        pct.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',') + "%";
}
