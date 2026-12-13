using Identity.Application;

namespace Identity.Unit.Tests;

/// <summary>Quy tắc thuần của tài khoản cán bộ thêm ở task T2.C3.</summary>
public sealed class AccountRuleTests
{
    [Theory]
    [InlineData("can.bo@vpdk.test", true)]
    [InlineData(" can.bo@vpdk.test ", true)]
    [InlineData("khong-co-a-cong", false)]
    [InlineData("a@b", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsEmail_RequiresEmailFormat(string? value, bool expected) => Assert.Equal(expected, OfficerAccountService.IsEmail(value));

    [Fact]
    public void AccountPolicy_DefaultsFollowDocs()
    {
        // docs/03: access_review_months mặc định 6; docs/06 AC-070: tài khoản mới hiệu lực theo chu kỳ rà soát.
        var policy = new AccountPolicy();
        Assert.Equal(6, policy.AccessReviewMonths);
        Assert.Equal(6, policy.DefaultValidityMonths);
    }

    [Fact]
    public void OfficerListFilter_None_HasNoCondition()
    {
        var none = OfficerListFilter.None;
        Assert.Null(none.Query);
        Assert.Null(none.Statuses);
        Assert.Null(none.RoleCodes);
        Assert.Null(none.RegistryBranchId);
        Assert.Null(none.AccessReviewOverdue);
    }
}
