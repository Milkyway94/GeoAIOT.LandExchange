using Gddd.Errors;
using Identity.Application;
using Identity.Domain;

namespace Identity.Unit.Tests;

/// <summary>Bên gọi GetCitizenSignerIdentity (task T2.2h theo hợp đồng T2.C11) và không lộ số định danh.</summary>
public sealed class InternalCallerPolicyTests
{
    [Fact]
    public void DocumentService_IsAllowed() => InternalCallerPolicy.EnsureSignerIdentityCaller("document-service");

    [Fact]
    public void UnidentifiedCaller_IsAllowedUntilCc106() => InternalCallerPolicy.EnsureSignerIdentityCaller(null);

    [Theory]
    [InlineData("transaction-service")]
    [InlineData("notification-service")]
    [InlineData("Document-Service")]
    [InlineData("")]
    public void OtherCaller_IsPermissionDenied(string caller)
    {
        var ex = Assert.Throws<GdddException>(() => InternalCallerPolicy.EnsureSignerIdentityCaller(caller));
        Assert.Equal(ErrorCodes.PermissionDenied, ex.Code);
    }

    [Fact]
    public void SignerIdentity_ToString_HidesNationalIdAndName()
    {
        var identity = new CitizenSignerIdentity(Guid.NewGuid(), "092212345678", "Công dân giả lập", AccountStatus.Active);
        var text = identity.ToString();
        Assert.DoesNotContain("092212345678", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Công dân giả lập", text, StringComparison.Ordinal);
    }
}
