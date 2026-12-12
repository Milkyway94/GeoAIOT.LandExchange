using Transaction.Domain;

namespace Transaction.Unit.Tests;

/// <summary>Điều 55: đúng 4 điều kiện; "không bị hạn chế quyền" là kiểm bổ sung thứ năm tách riêng, không cộng vào số đạt.</summary>
public sealed class Article55Tests
{
    private static readonly DateOnly Today = new(2026, 12, 13);
    private static readonly HashSet<VerificationConditionCode> AllEnabled = [.. Enum.GetValues<VerificationConditionCode>()];

    private static ParcelFacts Clean(params RestrictionFact[] restrictions) =>
        new(true, true, "GL-CERT-001", LandUseTermType.Indefinite, null, restrictions);

    private static RestrictionFact Restriction(string type, string impact, params VerificationConditionCode[] affects) =>
        new(Guid.NewGuid(), type, impact, affects, "GL-VB-01", "Cơ quan giả lập");

    [Fact]
    public void Codes_AreExactlyFourKhoan()
    {
        Assert.Equal(4, Article55.Codes.Count);
        Assert.Equal(4, Enum.GetValues<VerificationConditionCode>().Length);
        Assert.Equal(Article55Outcome.TotalCount, Article55.Codes.Count);
        Assert.Equal("Khoản 1 Điều 55 Luật Kinh doanh bất động sản 2023", Article55.LegalClause(VerificationConditionCode.HasCertificate));
        Assert.Equal("Khoản 4 Điều 55 Luật Kinh doanh bất động sản 2023", Article55.LegalClause(VerificationConditionCode.WithinTerm));
    }

    [Fact]
    public void AllClean_CourtConnected_FourPass_SupplementaryPass()
    {
        var r = Article55.Evaluate(Clean(), Today, AllEnabled, courtConnected: true);
        Assert.Equal(4, r.Conditions.Count);
        Assert.Equal(4, r.PassedCount);
        Assert.Single(r.Supplementary);
        Assert.Equal(Article55.NoRightRestriction, r.Supplementary[0].CheckCode);
        Assert.Equal(VerificationResult.Pass, r.Supplementary[0].Result);
    }

    [Fact]
    public void CourtNotConnected_DisputeAndSeizure_AreManualCheck_NeverPass()
    {
        var r = Article55.Evaluate(Clean(), Today, AllEnabled, courtConnected: false);
        Assert.Equal(VerificationResult.ManualCheck, r.Conditions.Single(c => c.Code == VerificationConditionCode.NoDispute).Result);
        Assert.Equal(VerificationResult.ManualCheck, r.Conditions.Single(c => c.Code == VerificationConditionCode.NoSeizure).Result);
        Assert.Equal(2, r.PassedCount);
    }

    [Fact]
    public void SourceUnavailable_EverythingManualCheck()
    {
        var r = Article55.Evaluate(Clean() with { SourceAvailable = false }, Today, AllEnabled, true);
        Assert.All(r.Conditions, c => Assert.Equal(VerificationResult.ManualCheck, c.Result));
        Assert.Equal(VerificationResult.ManualCheck, r.Supplementary[0].Result);
        Assert.Equal(0, r.PassedCount);
    }

    [Fact]
    public void Mortgage_FailsSupplementaryOnly_DoesNotChangePassedCount()
    {
        var mortgage = Restriction("mortgage", "partial_limit");
        var r = Article55.Evaluate(Clean(mortgage), Today, AllEnabled, true);
        Assert.Equal(4, r.PassedCount);
        Assert.False(r.AnyFailed);
        Assert.Equal(VerificationResult.Fail, r.Supplementary[0].Result);
        Assert.Equal(mortgage.Id, r.Supplementary[0].RelatedRestrictionId);
        Assert.True(Article55.BlockedByMortgage(CaseType.Transfer, [mortgage]));
        Assert.True(Article55.BlockedByMortgage(CaseType.Gift, [mortgage]));
        Assert.False(Article55.BlockedByMortgage(CaseType.Lease, [mortgage]));
    }

    [Fact]
    public void Seizure_FailsNoSeizure()
    {
        var seizure = Restriction("seizure", "block_all");
        var r = Article55.Evaluate(Clean(seizure), Today, AllEnabled, true);
        var c = r.Conditions.Single(x => x.Code == VerificationConditionCode.NoSeizure);
        Assert.Equal(VerificationResult.Fail, c.Result);
        Assert.Equal(seizure.Id, c.RelatedRestrictionId);
        Assert.True(r.AnyFailed);
        Assert.Equal(3, r.PassedCount);
    }

    [Fact]
    public void CourtOrder_AffectingDispute_FailsNoDispute_InformationalIgnored()
    {
        var r = Article55.Evaluate(Clean(Restriction("court_order", "block_all", VerificationConditionCode.NoDispute)), Today, AllEnabled, true);
        Assert.Equal(VerificationResult.Fail, r.Conditions.Single(x => x.Code == VerificationConditionCode.NoDispute).Result);

        var info = Article55.Evaluate(Clean(Restriction("court_order", "informational", VerificationConditionCode.NoDispute)), Today, AllEnabled, true);
        Assert.Equal(VerificationResult.Pass, info.Conditions.Single(x => x.Code == VerificationConditionCode.NoDispute).Result);
    }

    [Fact]
    public void NoCertificate_Fails_NotDigitized_ManualCheck()
    {
        var none = Article55.Evaluate(Clean() with { IssuedCertificateNo = null }, Today, AllEnabled, true);
        Assert.Equal(VerificationResult.Fail, none.Conditions.Single(x => x.Code == VerificationConditionCode.HasCertificate).Result);

        var notDigitized = Article55.Evaluate(Clean() with { IsDigitized = false }, Today, AllEnabled, true);
        Assert.Equal(VerificationResult.ManualCheck, notDigitized.Conditions.Single(x => x.Code == VerificationConditionCode.HasCertificate).Result);
    }

    [Theory]
    [InlineData(2027, 1, 1, VerificationResult.Pass)]
    [InlineData(2026, 12, 13, VerificationResult.Pass)]
    [InlineData(2026, 12, 12, VerificationResult.Fail)]
    public void FixedTerm(int y, int m, int d, VerificationResult expected)
    {
        var r = Article55.Evaluate(Clean() with { TermType = LandUseTermType.FixedTerm, TermEndDate = new DateOnly(y, m, d) }, Today, AllEnabled, true);
        Assert.Equal(expected, r.Conditions.Single(x => x.Code == VerificationConditionCode.WithinTerm).Result);
    }

    [Fact]
    public void DisabledCondition_IsPending()
    {
        var enabled = new HashSet<VerificationConditionCode> { VerificationConditionCode.HasCertificate };
        var r = Article55.Evaluate(Clean(), Today, enabled, true);
        Assert.Equal(1, r.PassedCount);
        Assert.Equal(3, r.Conditions.Count(c => c.Result == VerificationResult.Pending));
    }
}
