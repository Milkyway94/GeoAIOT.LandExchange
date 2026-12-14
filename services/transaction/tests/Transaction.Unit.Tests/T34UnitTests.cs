using Transaction.Application;
using Transaction.Domain;

namespace Transaction.Unit.Tests;

/// <summary>Task T3.4: tổng phần nhận thừa kế (BR-081), số tạm tính và bên nộp của bốn hình thức ngoài chuyển nhượng.</summary>
public sealed class T34UnitTests
{
    private static readonly FeeRates Rates = new(2m, 0.5m, 350_000, 120_000);

    [Fact]
    public void HeirShares_Percentage_MustSumTo100()
    {
        var ok = HeirShares.Total(CaseInheritanceDetail.PercentageMode, [(60m, null), (40m, null)], 100m);
        Assert.True(ok.IsValid);
        var short_ = HeirShares.Total(CaseInheritanceDetail.PercentageMode, [(60m, null), (30m, null)], 100m);
        Assert.False(short_.IsValid);
        Assert.Equal(90m, short_.Total);
        Assert.Equal(100m, short_.Expected);
        var over = HeirShares.Total(CaseInheritanceDetail.PercentageMode, [(60m, null), (40.0001m, null)], 100m);
        Assert.False(over.IsValid);
    }

    [Fact]
    public void HeirShares_Area_MustEqualParcelArea()
    {
        Assert.True(HeirShares.Total(CaseInheritanceDetail.AreaMode, [(null, 70.5m), (null, 29.5m)], 100m).IsValid);
        Assert.False(HeirShares.Total(CaseInheritanceDetail.AreaMode, [(null, 70.5m), (null, 29m)], 100m).IsValid);
    }

    [Fact]
    public void HeirShares_NoHeir_IsInvalid() =>
        Assert.False(HeirShares.Total(CaseInheritanceDetail.PercentageMode, [], 100m).IsValid);

    [Fact]
    public void HeirShares_MismatchedRows_FollowShareMode()
    {
        (decimal?, decimal?)[] rows = [(50m, null), (null, 20m), (null, null)];
        Assert.Equal([1], HeirShares.MismatchedRows(CaseInheritanceDetail.PercentageMode, rows));
        Assert.Equal([0], HeirShares.MismatchedRows(CaseInheritanceDetail.AreaMode, rows));
    }

    [Fact]
    public void FeeEstimate_Gift_RegistrationFeeOnDeclaredPrice_PaidByDonee_NoPit()
    {
        var lines = FeeEstimator.Estimate(CaseType.Gift, 1_000_000_000, Rates);
        var fee = Assert.Single(lines, l => l.FeeType == FeeType.RegistrationFee);
        Assert.Equal(5_000_000, fee.AmountVnd);
        Assert.Equal(FeePayerRole.Donee, fee.PayerRole);
        Assert.DoesNotContain(lines, l => l.FeeType == FeeType.PersonalIncomeTax);
        Assert.Equal(FeePayerRole.Donor, Assert.Single(lines, l => l.FeeType == FeeType.ChangeRegistrationFee).PayerRole);
    }

    [Fact]
    public void FeeEstimate_Gift_WithoutPrice_OnlyScheduleFees()
    {
        var lines = FeeEstimator.Estimate(CaseType.Gift, null, Rates);
        Assert.Equal([FeeType.ChangeRegistrationFee, FeeType.AppraisalFee], lines.Select(l => l.FeeType));
    }

    [Fact]
    public void FeeEstimate_Inheritance_AllPaidByHeir()
    {
        var lines = FeeEstimator.Estimate(CaseType.Inheritance, 500_000_000, Rates);
        Assert.Equal(3, lines.Count);
        Assert.All(lines, l => Assert.Equal(FeePayerRole.Heir, l.PayerRole));
        Assert.Equal(CasePartyRole.Heir, FeeEstimator.PartyRole(FeePayerRole.Heir));
    }

    [Fact]
    public void FeeEstimate_Mortgage_MortgageRegistrationAndAppraisal_PaidByMortgagor()
    {
        // Phí đăng ký thế chấp chưa có mức (CC-51): không sinh khoản, không tự đặt số.
        var lines = FeeEstimator.Estimate(CaseType.Mortgage, 2_000_000_000, Rates);
        var appraisal = Assert.Single(lines);
        Assert.Equal(FeeType.AppraisalFee, appraisal.FeeType);
        Assert.Equal(FeePayerRole.Mortgagor, appraisal.PayerRole);
        Assert.Empty(FeeEstimator.Estimate(CaseType.Mortgage, null, Rates with { AppraisalFeeVnd = null }));

        var withMortgageFee = FeeEstimator.Estimate(CaseType.Mortgage, null, Rates with { MortgageRegistrationFeeVnd = 80_000 });
        Assert.Equal([FeeType.MortgageRegistrationFee, FeeType.AppraisalFee], withMortgageFee.Select(l => l.FeeType));
        Assert.All(withMortgageFee, l => Assert.Equal(FeePayerRole.Mortgagor, l.PayerRole));
    }

    [Fact]
    public void FeeEstimate_Lease_ScheduleFees_PaidByLessor()
    {
        var lines = FeeEstimator.Estimate(CaseType.Lease, null, Rates);
        Assert.Equal([FeeType.ChangeRegistrationFee, FeeType.AppraisalFee], lines.Select(l => l.FeeType));
        Assert.All(lines, l => Assert.Equal(CasePartyRole.Lessor, FeeEstimator.PartyRole(l.PayerRole)));
    }

    [Theory]
    [InlineData(CasePartyRole.Transferor, FeePayerRole.Transferor)]
    [InlineData(CasePartyRole.Transferee, FeePayerRole.Transferee)]
    [InlineData(CasePartyRole.Mortgagor, FeePayerRole.Mortgagor)]
    [InlineData(CasePartyRole.Lessor, FeePayerRole.Lessor)]
    [InlineData(CasePartyRole.Donor, FeePayerRole.Donor)]
    [InlineData(CasePartyRole.Donee, FeePayerRole.Donee)]
    [InlineData(CasePartyRole.Mortgagee, FeePayerRole.Mortgagee)]
    [InlineData(CasePartyRole.Lessee, FeePayerRole.Lessee)]
    [InlineData(CasePartyRole.Heir, FeePayerRole.Heir)]
    public void PayerRoleOf_SameNameAsPartyRole(CasePartyRole role, FeePayerRole expected)
    {
        Assert.Equal(expected, FinanceQueries.PayerRoleOf(role));
        Assert.Equal(role, FeeEstimator.PartyRole(expected));
    }

    [Theory]
    [InlineData(CasePartyRole.Decedent)]
    [InlineData(CasePartyRole.CoOwner)]
    [InlineData(CasePartyRole.Delegate)]
    [InlineData(CasePartyRole.NotaryOffice)]
    public void PayerRoleOf_NonPayingRoles_IsNull(CasePartyRole role) => Assert.Null(FinanceQueries.PayerRoleOf(role));
}
