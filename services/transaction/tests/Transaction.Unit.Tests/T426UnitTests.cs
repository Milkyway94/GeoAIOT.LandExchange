using Transaction.Application;
using Transaction.Domain;

namespace Transaction.Unit.Tests;

/// <summary>Task T4.26: sửa V4 lần 1, L4 (tên Kho bạc theo cấu hình) và L5 (tiền kiểm theo trạng thái hồ sơ).</summary>
public sealed class T426UnitTests
{
    // CẦN CHỐT: T4.26-PRECHECK-STATES — chỉ các trạng thái công dân còn chỉnh hồ sơ.
    [Fact]
    public void PrecheckStates_AreOnlyDraftAndAwaitingSupplement()
    {
        Assert.Equal(
            new[] { CaseState.Draft, CaseState.AwaitingSupplement }.Order(),
            CitizenCaseCommands.PrecheckStates.Order());
    }

    [Theory]
    [InlineData(CaseState.Submitted)]
    [InlineData(CaseState.Verifying)]
    [InlineData(CaseState.PendingLeaderApproval)]
    [InlineData(CaseState.Published)]
    [InlineData(CaseState.DepositHeld)]
    public void PrecheckStates_ExcludeStatesWithOrAfterOfficialCheck(CaseState state) =>
        Assert.DoesNotContain(state, CitizenCaseCommands.PrecheckStates);

    [Fact]
    public void TreasuryName_HasNoBuiltInDefault()
    {
        Assert.Null(new FinanceOptions().TreasuryName);
        Assert.Contains(new FinanceOptions { TreasuryName = "   " }.MissingSettings(), m => m.StartsWith("Finance:TreasuryName", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void RequireSetting_Missing_IsIntegrationNotConnected(string? value)
    {
        var ex = Assert.Throws<Gddd.Errors.GdddException>(() => PaymentCommands.RequireSetting(value, "treasury_name"));
        Assert.Equal(Gddd.Errors.ErrorCodes.IntegrationNotConnected, ex.Code);
        Assert.Contains(ex.Details ?? [], d => d.Field == "treasury_name" && d.Issue == "not_configured");
    }
}
