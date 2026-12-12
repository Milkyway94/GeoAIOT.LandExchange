using Gddd.Identity.V1;
using Grpc.Core;
using CommonCaseType = Gddd.Common.V1.CaseType;

namespace Identity.Integration.Tests;

/// <summary>gRPC AccessService theo contracts/proto/gddd/identity/v1/access_service.proto.</summary>
[Collection(IdentityAppGroup.Name)]
public sealed class AccessGrpcTests(IdentityAppFixture app)
{
    private AccessService.AccessServiceClient Client => new(app.Channel);

    [Fact]
    public async Task GetOfficerAccessContext_SystemAdminCannotViewCaseContent()
    {
        var response = await Client.GetOfficerAccessContextAsync(new GetOfficerAccessContextRequest { OfficerId = TestData.Admin.Id.ToString("D") }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(AccountStatus.Active, response.AccountStatus);
        Assert.False(response.CanViewCaseContent);
        Assert.Contains("user.manage", response.PermissionCodes);
        Assert.DoesNotContain(response.PermissionCodes, p => p.StartsWith("case.", StringComparison.Ordinal));
        Assert.Equal("system_admin", Assert.Single(response.Roles).RoleCode);
    }

    [Fact]
    public async Task GetOfficerAccessContext_BranchScopeResolvesCoverage()
    {
        var response = await Client.GetOfficerAccessContextAsync(new GetOfficerAccessContextRequest { OfficerId = TestData.LeaderA.Id.ToString("D") }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(response.IsCityWide);
        Assert.Equal([TestData.WardA1, TestData.WardA2], response.EffectiveAdminUnitCodes);
        Assert.Equal("branch", Assert.Single(response.DataScopes).ScopeKind);
        Assert.Equal(TestData.BranchA.ToString("D"), response.RegistryBranchId);
        Assert.True(response.CanViewCaseContent);
    }

    [Fact]
    public async Task CheckDataScope_InAndOutOfScope()
    {
        var inside = await Client.CheckDataScopeAsync(new CheckDataScopeRequest
        {
            OfficerId = TestData.VerifierA.Id.ToString("D"),
            PermissionCode = "case.read",
            AdminUnitCode = TestData.WardA1,
            CaseType = CommonCaseType.Transfer,
        }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(inside.Allowed);
        Assert.Equal("admin_unit", inside.MatchedScopeKind);

        var outside = await Client.CheckDataScopeAsync(new CheckDataScopeRequest
        {
            OfficerId = TestData.VerifierA.Id.ToString("D"),
            PermissionCode = "case.read",
            AdminUnitCode = TestData.WardB1,
        }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(outside.Allowed);
        Assert.True(outside.HasPermission);
        Assert.False(outside.InScope);
        Assert.False(outside.HasMatchedScopeKind);

        var provisional = await Client.CheckDataScopeAsync(new CheckDataScopeRequest
        {
            OfficerId = TestData.VerifierA.Id.ToString("D"),
            PermissionCode = "case.read",
            AdminUnitCode = TestData.WardB1,
            ProvisionalAdminUnitCodes = { TestData.WardA1 },
        }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(provisional.Allowed);
    }

    [Fact]
    public async Task InvalidRequests_MapToGrpcStatus()
    {
        var unknownPermission = await Assert.ThrowsAsync<RpcException>(async () => await Client.CheckDataScopeAsync(new CheckDataScopeRequest
        {
            OfficerId = TestData.VerifierA.Id.ToString("D"),
            PermissionCode = "khong.co",
            AdminUnitCode = TestData.WardA1,
        }, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(StatusCode.InvalidArgument, unknownPermission.StatusCode);

        var badId = await Assert.ThrowsAsync<RpcException>(async () =>
            await Client.GetOfficerAccessContextAsync(new GetOfficerAccessContextRequest { OfficerId = "khong-phai-uuid" }, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(StatusCode.InvalidArgument, badId.StatusCode);

        var missing = await Assert.ThrowsAsync<RpcException>(async () =>
            await Client.GetOfficerAccessContextAsync(new GetOfficerAccessContextRequest { OfficerId = Guid.NewGuid().ToString("D") }, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(StatusCode.NotFound, missing.StatusCode);
    }
}
