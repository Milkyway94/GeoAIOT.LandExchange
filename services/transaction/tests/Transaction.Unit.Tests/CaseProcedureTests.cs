using Transaction.Application;
using Transaction.Domain;

namespace Transaction.Unit.Tests;

/// <summary>GET /case-procedures (T2.6d): bước áp dụng theo hình thức, thời hạn từ system_setting, không tự đặt số.</summary>
public sealed class CaseProcedureTests
{
    [Fact]
    public void Transfer_GoesThroughAllEightSteps()
    {
        var steps = CaseProcedure.Steps(CaseType.Transfer);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], steps.Select(s => s.StepNo));
        Assert.All(steps, s => Assert.True(s.Applies));
    }

    [Theory]
    [InlineData(CaseType.Gift)]
    [InlineData(CaseType.Inheritance)]
    [InlineData(CaseType.Mortgage)]
    [InlineData(CaseType.Lease)]
    public void NonTransfer_SkipsListingAndDeposit(CaseType caseType)
    {
        var steps = CaseProcedure.Steps(caseType);
        Assert.False(steps.Single(s => s.StepNo == 4).Applies);
        Assert.False(steps.Single(s => s.StepNo == 5).Applies);
        Assert.All(steps.Where(s => s.StepNo is not (4 or 5)), s => Assert.True(s.Applies));
    }

    [Fact]
    public void Sla_ReadFromSettings_OnlyForStepsWithKeys()
    {
        var settings = new CaseSettings { ReceiveDays = 2, VerifyDays = 5, PublishDays = 1, RegisterDays = 12 };
        var steps = CatalogQueries.Procedure(CaseType.Transfer, settings)["steps"]!.AsArray();
        int? Sla(int i) => steps[i]!["sla_working_days"]?.GetValue<int>();
        Assert.Null(Sla(0));
        Assert.Equal(2, Sla(1));
        Assert.Equal(5, Sla(2));
        Assert.Equal(1, Sla(3));
        Assert.Null(Sla(4));
        Assert.Null(Sla(5));
        Assert.Equal(12, Sla(6));
        Assert.Null(Sla(7));

        var mortgage = CatalogQueries.Procedure(CaseType.Mortgage, settings)["steps"]!.AsArray();
        Assert.Null(mortgage[3]!["sla_working_days"]);
    }

    [Fact]
    public void EffectiveChecks_IgnoreSupersededRows()
    {
        var old = new VerificationCheck { ConditionCode = VerificationConditionCode.HasCertificate, Result = VerificationResult.Pass, IsPreliminary = false, SupersededAt = DateTimeOffset.UtcNow };
        var current = new VerificationCheck { ConditionCode = VerificationConditionCode.HasCertificate, Result = VerificationResult.Fail, IsPreliminary = true };
        var effective = Article55Service.Effective([old, current]);
        Assert.Equal(4, effective.Count);
        Assert.Equal(VerificationResult.Fail, effective[0].Result);
    }
}
