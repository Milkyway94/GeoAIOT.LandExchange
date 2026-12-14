using Transaction.Application;
using Transaction.Domain;
using Transaction.Infrastructure.Messaging;

namespace Transaction.Unit.Tests;

/// <summary>Quy tắc tài chính thuần (task T3.2): số tạm tính, đối chiếu sao kê Kho bạc, biến động tiền cọc.</summary>
public sealed class FinanceRulesTests
{
    private static readonly FeeRates DocRates = new(2m, 0.5m, null, null);

    [Fact]
    public void FeeEstimate_Transfer_UsesDocumentRates_AndPayerRoles()
    {
        // docs/01 mục 10.4: thuế TNCN 2% do bên chuyển nhượng nộp; lệ phí trước bạ 0,5% do bên nhận chuyển nhượng nộp.
        var lines = FeeEstimator.Estimate(CaseType.Transfer, 1_900_000_000, DocRates);
        Assert.Equal(2, lines.Count);
        var pit = Assert.Single(lines, l => l.FeeType == FeeType.PersonalIncomeTax);
        Assert.Equal(38_000_000, pit.AmountVnd);
        Assert.Equal(FeePayerRole.Transferor, pit.PayerRole);
        Assert.Equal("platform_schedule", pit.DeterminedBy);
        var reg = Assert.Single(lines, l => l.FeeType == FeeType.RegistrationFee);
        Assert.Equal(9_500_000, reg.AmountVnd);
        Assert.Equal(FeePayerRole.Transferee, reg.PayerRole);
        Assert.Equal("0,5%", reg.RateDesc);
    }

    [Fact]
    public void FeeEstimate_ScheduleFees_OnlyWhenConfigured()
    {
        // Mức phí của HĐND chưa có trong tài liệu: không cấu hình thì không sinh khoản (CẦN CHỐT T3.2-FEE-SCHEDULE).
        Assert.DoesNotContain(FeeEstimator.Estimate(CaseType.Transfer, 1_000_000_000, DocRates), l => l.FeeType is FeeType.AppraisalFee or FeeType.ChangeRegistrationFee);
        var withSchedule = FeeEstimator.Estimate(CaseType.Transfer, 1_000_000_000, DocRates with { ChangeRegistrationFeeVnd = 1, AppraisalFeeVnd = 2 });
        Assert.Equal(4, withSchedule.Count);
        Assert.All(withSchedule.Where(l => l.FeeType is FeeType.AppraisalFee or FeeType.ChangeRegistrationFee), l => Assert.Equal(FeePayerRole.Transferor, l.PayerRole));
    }

    [Theory]
    [InlineData(CaseType.Gift)]
    [InlineData(CaseType.Inheritance)]
    [InlineData(CaseType.Mortgage)]
    [InlineData(CaseType.Lease)]
    public void FeeEstimate_OtherCaseTypes_NeverEstimatePersonalIncomeTax(CaseType type) =>
        // Miễn thuế thu nhập cá nhân tuỳ quan hệ (CẦN CHỐT: T3.4-PIT-EXEMPTION); thế chấp, cho thuê không có khoản này.
        Assert.DoesNotContain(FeeEstimator.Estimate(type, 1_000_000_000, DocRates), l => l.FeeType == FeeType.PersonalIncomeTax);

    [Fact]
    public void FeeEstimate_NoPrice_Empty() => Assert.Empty(FeeEstimator.Estimate(CaseType.Transfer, null, DocRates));

    [Fact]
    public void Percent_RoundsToWholeDong_HalfAwayFromZero()
    {
        Assert.Equal(5, FeeEstimator.Percent(1_000, 0.5m));
        Assert.Equal(1, FeeEstimator.Percent(100, 0.5m));
        Assert.Equal(0, FeeEstimator.Percent(99, 0.5m));
    }

    private static readonly OpenOrder FeeOrder = new(Guid.NewGuid(), Guid.NewGuid(), "CT-NK-025-148", "DN-CT-NK-025-148-01", 57_350_000);
    private static readonly OpenOrder DepositOrder = new(Guid.NewGuid(), FeeOrder.CaseId, "CT-NK-025-148", "DC-CT-NK-025-148-01", 190_000_000);

    [Fact]
    public void Match_ByCaseCodeAndExactAmount()
    {
        var m = TreasuryMatcher.MatchCredit("CT-NK-025-148 0920•••••417", 57_350_000, [FeeOrder, DepositOrder]);
        Assert.Equal(ReconciliationStatus.Matched, m.Status);
        Assert.Equal(FeeOrder.OrderId, m.Order!.OrderId);
    }

    [Fact]
    public void Match_ByOrderCode_AmountDiffers_IsAmountMismatch_NotRounded()
    {
        var m = TreasuryMatcher.MatchCredit("nop tien DN-CT-NK-025-148-01", 57_349_999, [FeeOrder, DepositOrder]);
        Assert.Equal(ReconciliationStatus.AmountMismatch, m.Status);
        Assert.Equal(57_350_000m, m.PlatformAmountVnd);
    }

    [Fact]
    public void Match_LowercaseAndDiacritics_Normalized()
    {
        var m = TreasuryMatcher.MatchCredit("ct-nk-025-148 Nguyễn Văn A đặt cọc", 190_000_000, [FeeOrder, DepositOrder]);
        Assert.Equal(ReconciliationStatus.Matched, m.Status);
        Assert.Equal(DepositOrder.OrderId, m.Order!.OrderId);
    }

    [Fact]
    public void Match_NoCaseCode_IsUnmatchedReference()
    {
        Assert.Equal(ReconciliationStatus.UnmatchedReference, TreasuryMatcher.MatchCredit("chuyen tien dat", 57_350_000, [FeeOrder]).Status);
        Assert.Equal(ReconciliationStatus.UnmatchedReference, TreasuryMatcher.MatchCredit(null, 57_350_000, [FeeOrder]).Status);
    }

    [Fact]
    public void Match_UnknownCaseCode_IsMissingInPlatform()
    {
        var m = TreasuryMatcher.MatchCredit("CT-TA-001-001", 1_000, [FeeOrder]);
        Assert.Equal(ReconciliationStatus.MissingInPlatform, m.Status);
        Assert.Null(m.CaseId);
    }

    [Fact]
    public void Match_TwoOrdersSameAmount_NotAutoChosen()
    {
        var twin = FeeOrder with { OrderId = Guid.NewGuid(), OrderCode = "DN-CT-NK-025-148-02" };
        var m = TreasuryMatcher.MatchCredit("CT-NK-025-148", 57_350_000, [FeeOrder, twin]);
        Assert.Equal(ReconciliationStatus.UnmatchedReference, m.Status);
        Assert.Equal(FeeOrder.CaseId, m.CaseId);
    }

    [Fact]
    public void Escrow_Disputed_BlocksEveryMovement()
    {
        foreach (var type in Enum.GetValues<EscrowMovementType>())
        {
            Assert.Equal(EscrowMovementDenial.Disputed, EscrowRules.Check(EscrowStatus.Disputed, CaseState.Cancelled, true, type, 10, 10));
        }
    }

    [Fact]
    public void Escrow_Release_RequiresNotarization_AndFullAmount()
    {
        Assert.Equal(EscrowMovementDenial.NotNotarized, EscrowRules.Check(EscrowStatus.Holding, CaseState.DepositHeld, false, EscrowMovementType.ReleaseOut, 10, 10));
        Assert.Equal(EscrowMovementDenial.AmountNotFull, EscrowRules.Check(EscrowStatus.Holding, CaseState.ContractSigning, true, EscrowMovementType.ReleaseOut, 10, 9));
        Assert.Equal(EscrowMovementDenial.None, EscrowRules.Check(EscrowStatus.Holding, CaseState.ContractSigning, true, EscrowMovementType.ReleaseOut, 10, 10));
        Assert.Equal(EscrowStatus.Released, EscrowRules.After(EscrowStatus.Holding, EscrowMovementType.ReleaseOut));
    }

    [Theory]
    [InlineData(CaseState.Suspended, true)]
    [InlineData(CaseState.Rejected, true)]
    [InlineData(CaseState.Returned, true)]
    [InlineData(CaseState.Cancelled, true)]
    [InlineData(CaseState.DepositHeld, false)]
    [InlineData(CaseState.ContractSigning, false)]
    public void Escrow_Refund_OnlyFromStoppedCases(CaseState state, bool allowed)
    {
        var denial = EscrowRules.Check(EscrowStatus.Holding, state, false, EscrowMovementType.RefundOut, 10, 10);
        Assert.Equal(allowed ? EscrowMovementDenial.None : EscrowMovementDenial.CaseStateNotRefundable, denial);
    }

    [Fact]
    public void Escrow_DepositIn_NotManual_AndClosedDepositsStayClosed()
    {
        Assert.Equal(EscrowMovementDenial.DepositInByReconciliationOnly, EscrowRules.Check(EscrowStatus.Holding, CaseState.DepositHeld, false, EscrowMovementType.DepositIn, 10, 10));
        Assert.Equal(EscrowMovementDenial.Closed, EscrowRules.Check(EscrowStatus.Released, CaseState.Completed, true, EscrowMovementType.Adjustment, 10, 1));
    }

    [Fact]
    public void Escrow_Overdue_OnlyHoldingPastHoldUntil()
    {
        var now = new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);
        Assert.True(EscrowRules.IsOverdue(EscrowStatus.Holding, now.AddSeconds(-1), now));
        Assert.False(EscrowRules.IsOverdue(EscrowStatus.Holding, now.AddSeconds(1), now));
        Assert.False(EscrowRules.IsOverdue(EscrowStatus.Disputed, now.AddDays(-1), now));
    }

    [Fact]
    public void MaskAccount_KeepsLastFour()
    {
        Assert.Equal("•••• 4417", EscrowRules.MaskAccount("3761.0.1047.00004417"));
    }

    [Fact]
    public void OrderCode_DnYearSixDigits_MemoFollowsCaseCode()
    {
        // CC-200: DN-<năm>-<6 chữ số> từ business_code_sequence.
        Assert.Equal("DN-2026-000001", PaymentCodes.OrderCode(2026, 1));
        Assert.Equal("DN-2027-123456", PaymentCodes.OrderCode(2027, 123456));
        Assert.Equal("CT-NK-025-148 0920•••••417", PaymentCodes.TransferMemo("CT-NK-025-148", "0920•••••417"));
        Assert.Equal("CT-NK-025-148", PaymentCodes.TransferMemo("CT-NK-025-148", null));
    }

    [Fact]
    public void ReconcileSchedule_NextRun_At0600And1800VietnamTime()
    {
        var times = new FinanceOptions().ReconcileTimes;
        // 05:00 giờ Việt Nam -> 06:00 cùng ngày.
        var at5 = new DateTimeOffset(2026, 12, 14, 5, 0, 0, TimeSpan.FromHours(7));
        Assert.Equal(new DateTimeOffset(2026, 12, 14, 6, 0, 0, TimeSpan.FromHours(7)), TreasuryReconcileScheduler.NextRun(at5, times));
        // 18:00 đúng mốc -> 06:00 hôm sau.
        var at18 = new DateTimeOffset(2026, 12, 14, 18, 0, 0, TimeSpan.FromHours(7));
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 6, 0, 0, TimeSpan.FromHours(7)), TreasuryReconcileScheduler.NextRun(at18, times));
    }
}
