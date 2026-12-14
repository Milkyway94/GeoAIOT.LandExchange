using Transaction.Application;
using Transaction.Domain;

namespace Transaction.Unit.Tests;

/// <summary>Task T3.7: giá trị giao dịch theo hình thức (QT-AC14), phí HĐND (BR-090), vai trên thông báo thuế, ký số tiền cọc.</summary>
public sealed class T37UnitTests
{
    [Fact]
    public void TransactionValue_Transfer_UsesDeclaredPrice()
    {
        var v = TransactionValues.Of(CaseType.Transfer, 12_000_000_000, 9_000_000_000, null, null);
        Assert.Equal(new TransactionValue(12_000_000_000, TransactionValueBasis.DeclaredPrice), v);
        Assert.True(v.Exceeds(10_000_000_000));
        Assert.Equal(TransactionValue.Unknown, TransactionValues.Of(CaseType.Transfer, null, 9_000_000_000, null, null));
    }

    [Theory]
    [InlineData(CaseType.Gift)]
    [InlineData(CaseType.Inheritance)]
    public void TransactionValue_GiftInheritance_FallsBackToReferencePrice(CaseType type)
    {
        Assert.Equal(TransactionValueBasis.DeclaredPrice, TransactionValues.Of(type, 5, 7, null, null).Basis);
        Assert.Equal(new TransactionValue(7, TransactionValueBasis.ReferencePrice), TransactionValues.Of(type, null, 7, null, null));
        var unknown = TransactionValues.Of(type, null, null, null, null);
        Assert.Equal(TransactionValueBasis.None, unknown.Basis);
        Assert.False(unknown.Exceeds(0));
    }

    [Fact]
    public void TransactionValue_Mortgage_UsesSecuredAmount() =>
        Assert.Equal(new TransactionValue(11_000_000_000, TransactionValueBasis.SecuredAmount),
            TransactionValues.Of(CaseType.Mortgage, 1, 2, 11_000_000_000, null));

    [Theory]
    [InlineData(LeaseRentCycle.Monthly, "2027-01-01", "2028-01-01", 12)]
    [InlineData(LeaseRentCycle.Monthly, "2027-01-01", "2027-02-15", 2)]
    [InlineData(LeaseRentCycle.Quarterly, "2027-01-01", "2028-01-01", 4)]
    [InlineData(LeaseRentCycle.Semiannual, "2027-01-01", "2028-03-01", 3)]
    [InlineData(LeaseRentCycle.Yearly, "2027-01-01", "2030-01-02", 4)]
    public void Lease_Periods_RoundPartialUp(LeaseRentCycle cycle, string from, string to, int expected) =>
        Assert.Equal(expected, TransactionValues.Periods(DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture),
            DateOnly.Parse(to, System.Globalization.CultureInfo.InvariantCulture), cycle));

    [Fact]
    public void TransactionValue_Lease_TotalRent()
    {
        var terms = new LeaseTerms(new DateOnly(2027, 1, 1), new DateOnly(2029, 1, 1), 50_000_000, LeaseRentCycle.Semiannual);
        Assert.Equal(new TransactionValue(200_000_000, TransactionValueBasis.TotalRent), TransactionValues.Of(CaseType.Lease, null, null, null, terms));
        Assert.Equal(50_000_000, TransactionValues.TotalRent(terms with { RentCycle = LeaseRentCycle.LumpSum }));
    }

    [Theory]
    [InlineData(CaseType.Transfer, FeeType.ChangeRegistrationFee, FeePayerRole.Transferor)]
    [InlineData(CaseType.Gift, FeeType.ChangeRegistrationFee, FeePayerRole.Donor)]
    [InlineData(CaseType.Inheritance, FeeType.ChangeRegistrationFee, FeePayerRole.Heir)]
    [InlineData(CaseType.Lease, FeeType.ChangeRegistrationFee, FeePayerRole.Lessor)]
    [InlineData(CaseType.Mortgage, FeeType.MortgageRegistrationFee, FeePayerRole.Mortgagor)]
    public void ScheduleLines_Br090_PerCaseType(CaseType type, FeeType registration, FeePayerRole payer)
    {
        var lines = FeeEstimator.ScheduleLines(type, new FeeRates(2m, 0.5m, 300_000, 100_000, 80_000));
        Assert.Equal([registration, FeeType.AppraisalFee], lines.Select(l => l.FeeType));
        Assert.All(lines, l => Assert.Equal(payer, l.PayerRole));
        Assert.All(lines, l => Assert.Equal("platform_schedule", l.DeterminedBy));
        Assert.Empty(FeeEstimator.ScheduleLines(type, new FeeRates(2m, 0.5m, null, null, null)));
    }

    [Theory]
    [InlineData(CaseType.Transfer, FeePayerRole.Transferee, FeePayerRole.Transferee)]
    [InlineData(CaseType.Gift, FeePayerRole.Transferor, FeePayerRole.Donor)]
    [InlineData(CaseType.Gift, FeePayerRole.Transferee, FeePayerRole.Donee)]
    [InlineData(CaseType.Inheritance, FeePayerRole.Transferee, FeePayerRole.Heir)]
    [InlineData(CaseType.Inheritance, FeePayerRole.Transferor, FeePayerRole.Heir)]
    [InlineData(CaseType.Gift, FeePayerRole.Donee, FeePayerRole.Donee)]
    public void NormalizeNoticeRole_MapsLegacyRoles(CaseType type, FeePayerRole sent, FeePayerRole expected) =>
        Assert.Equal(expected, CaseStepCommands.NormalizeNoticeRole(type, sent));

    [Fact]
    public void EscrowSignature_TargetsDeposit()
    {
        var deposit = Guid.CreateVersion7();
        var request = new SignedRequest("sig", "serial", new System.Text.Json.Nodes.JsonObject { ["dispute_note"] = "x" }, "\"4\"");
        var action = SignatureGate.BuildAction(request, "escrow.dispute_close", SignatureGate.EscrowTargetType, deposit);
        Assert.Equal("escrow_deposit", action.TargetType);
        Assert.Equal(deposit.ToString("D"), action.TargetId);
        Assert.Equal("4", action.TargetVersion);
    }

    [Fact]
    public void MatchDecedent_RequiresExactlyOneCurrentOwner()
    {
        var hash = new byte[32];
        hash[0] = 1;
        OwnerInfo Owner(byte[]? h, bool current = true) => new(Guid.NewGuid(), "citizen", "Nguyễn Văn A", h, "0921xxxxx789", null, null, true, current);
        Assert.Equal("Nguyễn Văn A", CitizenCaseCommands.MatchDecedent([Owner(hash), Owner(new byte[32])], hash).FullName);
        Assert.Throws<Gddd.Errors.GdddException>(() => CitizenCaseCommands.MatchDecedent([Owner(new byte[32])], hash));
        Assert.Throws<Gddd.Errors.GdddException>(() => CitizenCaseCommands.MatchDecedent([Owner(hash, false)], hash));
    }
}
