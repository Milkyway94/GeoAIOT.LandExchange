using Gddd.DataScope;
using Gddd.Errors;
using Gddd.Transaction.V1;
using Grpc.Net.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Transaction.Application;
using Transaction.Domain;

namespace Transaction.Integration.Tests;

/// <summary>
/// Ràng buộc 9 (quản trị hệ thống không đọc nội dung hồ sơ) và 10 (phạm vi phường xã) thực thi ở tầng truy vấn:
/// kiểm ở mức service, gọi thẳng truy vấn với ngữ cảnh phạm vi, không qua lớp HTTP.
/// </summary>
public sealed class ScopeTests(ServiceFixture fixture)
{
    private async Task<AsyncServiceScope> OfficerScopeAsync(Guid officerId)
    {
        var scope = fixture.Factory.Services.CreateAsyncScope();
        var access = fixture.Officers.Get(officerId);
        scope.ServiceProvider.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.FromAccessContext(access));
        var actor = scope.ServiceProvider.GetRequiredService<ActorContext>();

        // Cấp thêm case.list, case.read cho mọi người gọi để chứng minh tầng truy vấn tự chặn, không nhờ kiểm quyền.
        actor.SetOfficer(officerId, access.Roles.Select(r => r.RoleCode), [.. access.PermissionCodes, Permissions.CaseList, Permissions.CaseRead], [CaseType.Transfer]);
        await Task.CompletedTask;
        return scope;
    }

    [Fact]
    public async Task WardOfficer_SeesOnlyOwnWard_AtQueryLayer()
    {
        var ta = await CaseFlowTests.SubmittedAsync(fixture, Seed.UnitTa);
        var nk = await CaseFlowTests.SubmittedAsync(fixture, Seed.UnitNk);

        await using var scope = await OfficerScopeAsync(FakeOfficerAccess.OfficerNk);
        var db = scope.ServiceProvider.GetRequiredService<ITransactionDb>();
        var visible = await db.Cases.Select(c => c.Id).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Contains(Guid.Parse(nk.Id), visible);
        Assert.DoesNotContain(Guid.Parse(ta.Id), visible);
        Assert.All(await db.Cases.Select(c => c.AdminUnitCode).Distinct().ToListAsync(TestContext.Current.CancellationToken), u => Assert.Equal(Seed.UnitNk, u));

        var queries = scope.ServiceProvider.GetRequiredService<CaseQueries>();
        var ex = await Assert.ThrowsAsync<GdddException>(() => queries.OfficerDetailAsync(Guid.Parse(ta.Id), CancellationToken.None));
        Assert.Equal(ErrorCodes.NotFound, ex.Code);

        var page = await queries.OfficerListAsync(new OfficerCaseFilter { AdminUnitCodes = [Seed.UnitTa] }, null, 1, 100, CancellationToken.None);
        Assert.DoesNotContain(page.Items, i => i!["id"]!.GetValue<string>() == ta.Id);
    }

    [Fact]
    public async Task SystemAdmin_CannotReadCaseContent_EvenWithPermissionGranted()
    {
        await CaseFlowTests.SubmittedAsync(fixture, Seed.UnitTa);
        Assert.True(await fixture.ScalarAsync<long>("SELECT count(*) FROM shared.transaction_case") > 0);

        await using var scope = await OfficerScopeAsync(FakeOfficerAccess.SystemAdmin);
        var db = scope.ServiceProvider.GetRequiredService<ITransactionDb>();
        Assert.Equal(0, await db.Cases.CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, await db.Parties.CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, await db.History.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SystemAdmin_Http_IsForbidden_AndOtherWard_Is404()
    {
        var ta = await CaseFlowTests.SubmittedAsync(fixture, Seed.UnitTa);

        var admin = await Api.GetAsync(fixture.Officer(FakeOfficerAccess.SystemAdmin), "/api/v1/admin/cases");
        Assert.Equal(403, admin.Status);
        OpenApiContract.AssertError(admin.Body, "PERMISSION_DENIED");

        var nk = fixture.Officer(FakeOfficerAccess.OfficerNk);
        Assert.Equal(404, (await Api.GetAsync(nk, "/api/v1/admin/cases/" + ta.Id)).Status);
        var list = await Api.GetAsync(nk, "/api/v1/admin/cases?page_size=100");
        Assert.True(list.Status == 200, list.Body);
        OpenApiContract.AssertResponse("/admin/cases", "get", 200, list.Body);
        Assert.DoesNotContain(list.Data.AsArray(), c => c!["id"]!.GetValue<string>() == ta.Id);
    }

    [Fact]
    public async Task OfficerWithoutCaseType_GetsCaseTypeNotAssigned()
    {
        var ta = await CaseFlowTests.SubmittedAsync(fixture, Seed.UnitTa);
        var officer = fixture.Officer(FakeOfficerAccess.OfficerTaMortgageOnly);
        var r = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{ta.Id}/receive", new(), ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, ta.Id));
        Assert.Equal(403, r.Status);
        OpenApiContract.AssertError(r.Body, "CASE_TYPE_NOT_ASSIGNED");
    }

    [Fact]
    public async Task CaseAccessService_ReturnsPartiesWithoutPersonalData()
    {
        var ta = await CaseFlowTests.SubmittedAsync(fixture, Seed.UnitTa);
        using var channel = GrpcChannel.ForAddress(fixture.Factory.Server.BaseAddress, new GrpcChannelOptions { HttpHandler = fixture.Factory.Server.CreateHandler() });
        var client = new CaseAccessService.CaseAccessServiceClient(channel);
        var r = await client.GetCaseAccessContextAsync(new GetCaseAccessContextRequest { CaseId = ta.Id }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(ta.Id, r.CaseId);
        Assert.Equal(ta.Citizen.ToString("D"), r.CreatedByCitizenId);
        Assert.Equal(Gddd.Common.V1.CaseState.Submitted, r.State);
        Assert.Contains(r.Parties, p => p.Role == Gddd.Common.V1.CasePartyRole.Transferor && p.CitizenId == ta.Citizen.ToString("D"));
        Assert.Contains(r.Parties, p => p.Role == Gddd.Common.V1.CasePartyRole.Transferee);

        var missing = await Assert.ThrowsAsync<Grpc.Core.RpcException>(async () =>
            await client.GetCaseAccessContextAsync(new GetCaseAccessContextRequest { CaseId = Guid.NewGuid().ToString("D") }, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(Grpc.Core.StatusCode.NotFound, missing.StatusCode);
    }
}
