using Gddd.Errors;
using Transaction.Application;
using Transaction.Domain;

namespace Transaction.Unit.Tests;

/// <summary>
/// T2.6h (hợp đồng T2.C13, docs/04 QT-VD1): If-Match của PATCH verification so với version của hồ sơ; lệch thì
/// CONFLICT_STALE_VERSION (409) trước mọi lần ghi.
/// </summary>
public sealed class CaseVersionCheckTests
{
    [Fact]
    public void Matching_version_passes()
    {
        var c = new TransactionCase { Version = 5 };
        CaseWorkflow.CheckVersion(c, 5);
        Assert.Equal(5, c.Version);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(6)]
    public void Stale_version_is_conflict_409(int ifMatch)
    {
        var ex = Assert.Throws<GdddException>(() => CaseWorkflow.CheckVersion(new TransactionCase { Version = 5 }, ifMatch));
        Assert.Equal(ErrorCodes.ConflictStaleVersion, ex.Code);
        Assert.Equal(409, ex.Definition.HttpStatus);
    }
}
