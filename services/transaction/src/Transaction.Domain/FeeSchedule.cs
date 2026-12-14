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
    /// Số tạm tính theo hình thức (docs/01 mục 1 bảng "Khác biệt ở từng hình thức", mục 10.4). Chỉ các khoản tài liệu nêu, chỉ
    /// mức đã có trong cấu hình; thiếu mức thì không sinh khoản đó, không tự đặt số:
    /// <list type="bullet">
    /// <item>transfer: thuế thu nhập cá nhân, lệ phí trước bạ trên giá khai; phí đăng ký biến động, phí thẩm định theo HĐND.</item>
    /// <item>gift: lệ phí trước bạ trên giá khai (nếu có khai giá), phí đăng ký biến động, phí thẩm định. Thuế thu nhập cá nhân
    /// không tạm tính vì miễn hay không tuỳ quan hệ hai bên (CẦN CHỐT: T3.4-PIT-EXEMPTION, docs/01 mục 1).</item>
    /// <item>inheritance: như gift; mọi khoản do bên nhận thừa kế nộp (không có bên chuyển quyền còn sống).</item>
    /// <item>mortgage: phí thẩm định. Phí đăng ký thế chấp chưa có mức trong cấu hình fee_schedule_hdnd (CẦN CHỐT:
    /// T3.4-FEE-MORTGAGE-REG) nên không tạm tính.</item>
    /// <item>lease: phí đăng ký biến động, phí thẩm định. Thuế của bên cho thuê do cơ quan thuế xác định, không tạm tính.</item>
    /// </list>
    /// CẦN CHỐT: T3.4-FEE-PAYER — người nộp phí đăng ký biến động, phí thẩm định của bốn hình thức ngoài chuyển nhượng; tạm
    /// lấy bên có quyền sử dụng đất (bên tặng cho, bên thế chấp, bên cho thuê) như chuyển nhượng, riêng thừa kế là bên nhận.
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

        if (caseType is CaseType.Transfer or CaseType.Gift or CaseType.Inheritance && price is { } basis)
        {
            var desc = caseType == CaseType.Transfer ? Pct(rates.RegistrationFeePct) : $"{Pct(rates.RegistrationFeePct)} trên giá khai";
            lines.Add(new(FeeType.RegistrationFee, Name(FeeType.RegistrationFee), desc,
                Percent(basis, rates.RegistrationFeePct), FeePayerRole.Transferee, PlatformSchedule));
        }

        var schedulePayer = caseType == CaseType.Inheritance ? FeePayerRole.Transferee : FeePayerRole.Transferor;
        if (caseType != CaseType.Mortgage && rates.ChangeRegistrationFeeVnd is { } change)
        {
            lines.Add(new(FeeType.ChangeRegistrationFee, Name(FeeType.ChangeRegistrationFee), HdndRate,
                change, schedulePayer, PlatformSchedule));
        }

        if (rates.AppraisalFeeVnd is { } appraisal)
        {
            lines.Add(new(FeeType.AppraisalFee, Name(FeeType.AppraisalFee), HdndRate,
                appraisal, schedulePayer, PlatformSchedule));
        }

        return lines;
    }

    /// <summary>
    /// Vai bên tham gia ứng với người nộp (fee_payer_role chỉ có transferor, transferee): bên có quyền sử dụng đất và bên
    /// nhận theo từng hình thức. Thừa kế không có bên chuyển quyền còn sống: null.
    /// </summary>
    public static CasePartyRole? PartyRole(CaseType caseType, FeePayerRole payer) => (caseType, payer) switch
    {
        (CaseType.Transfer, FeePayerRole.Transferor) => CasePartyRole.Transferor,
        (CaseType.Transfer, _) => CasePartyRole.Transferee,
        (CaseType.Gift, FeePayerRole.Transferor) => CasePartyRole.Donor,
        (CaseType.Gift, _) => CasePartyRole.Donee,
        (CaseType.Inheritance, FeePayerRole.Transferor) => null,
        (CaseType.Inheritance, _) => CasePartyRole.Heir,
        (CaseType.Mortgage, FeePayerRole.Transferor) => CasePartyRole.Mortgagor,
        (CaseType.Mortgage, _) => CasePartyRole.Mortgagee,
        (CaseType.Lease, FeePayerRole.Transferor) => CasePartyRole.Lessor,
        _ => CasePartyRole.Lessee,
    };

    /// <summary>Người nộp ứng với vai bên tham gia; vai không nộp khoản nào (người để lại di sản, đồng sở hữu...) thì null.</summary>
    public static FeePayerRole? PayerRole(CasePartyRole role) => role switch
    {
        CasePartyRole.Transferor or CasePartyRole.Donor or CasePartyRole.Mortgagor or CasePartyRole.Lessor => FeePayerRole.Transferor,
        CasePartyRole.Transferee or CasePartyRole.Donee or CasePartyRole.Heir or CasePartyRole.Mortgagee or CasePartyRole.Lessee => FeePayerRole.Transferee,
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
