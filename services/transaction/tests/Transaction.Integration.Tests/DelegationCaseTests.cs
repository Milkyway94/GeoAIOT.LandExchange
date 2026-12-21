using System.Text.Json.Nodes;
using Transaction.Application;

namespace Transaction.Integration.Tests;

/// <summary>Hồ sơ do người được uỷ quyền lập: bên chủ sử dụng là principal, ghi created_via_delegation_id; kiểm uỷ quyền.</summary>
public sealed class DelegationCaseTests(ServiceFixture fixture)
{
    [Fact]
    public async Task Delegated_agent_creates_case_for_principal_with_active_delegation()
    {
        var owner = Guid.CreateVersion7();
        var agent = Guid.CreateVersion7();
        var parcel = await fixture.NewParcelAsync(Seed.UnitTa, owner);
        var delegationId = Guid.CreateVersion7();
        fixture.Delegations.Add(new DelegationDetails(
            delegationId, owner, agent, ["submit_case"], parcel.Info.Id, "active",
            new DateOnly(2020, 1, 1), new DateOnly(2030, 1, 1), "Chủ sử dụng giả lập", new byte[32], "0920•••••001"));

        var created = await Api.SendAsync(fixture.Citizen(agent), HttpMethod.Post, "/api/v1/cases",
            new JsonObject
            {
                ["parcel_code"] = parcel.Info.ParcelCode,
                ["case_type"] = "transfer",
                ["acting_via_delegation_id"] = delegationId.ToString("D"),
            }, idempotent: true);
        Assert.True(created.Status == 201, created.Body);
        OpenApiContract.AssertResponse("/cases", "post", 201, created.Body);
        var caseId = Guid.Parse(created.Data["id"]!.GetValue<string>());
        Assert.Equal(agent, await fixture.ScalarAsync<Guid>("SELECT created_by_citizen_id FROM shared.transaction_case WHERE id = @id", ("id", caseId)));
        Assert.Equal(delegationId, await fixture.ScalarAsync<Guid>("SELECT created_via_delegation_id FROM shared.transaction_case WHERE id = @id", ("id", caseId)));
        Assert.Equal(owner, await fixture.ScalarAsync<Guid>("SELECT citizen_id FROM \"transaction\".case_party WHERE case_id = @id AND delegation_id = @d", ("id", caseId), ("d", delegationId)));
    }

    [Fact]
    public async Task Delegated_create_denied_when_revoked_or_wrong_agent()
    {
        var owner = Guid.CreateVersion7();
        var agent = Guid.CreateVersion7();
        var other = Guid.CreateVersion7();
        var parcel = await fixture.NewParcelAsync(Seed.UnitTa, owner);
        var delegationId = Guid.CreateVersion7();
        fixture.Delegations.Add(new DelegationDetails(
            delegationId, owner, agent, ["submit_case"], null, "revoked",
            new DateOnly(2020, 1, 1), new DateOnly(2030, 1, 1), "Chủ sử dụng giả lập", new byte[32], "0920•••••001"));

        var revoked = await Api.SendAsync(fixture.Citizen(agent), HttpMethod.Post, "/api/v1/cases",
            new JsonObject
            {
                ["parcel_code"] = parcel.Info.ParcelCode,
                ["case_type"] = "transfer",
                ["acting_via_delegation_id"] = delegationId.ToString("D"),
            }, idempotent: true);
        Assert.Equal(403, revoked.Status);

        var wrongAgent = await Api.SendAsync(fixture.Citizen(other), HttpMethod.Post, "/api/v1/cases",
            new JsonObject
            {
                ["parcel_code"] = parcel.Info.ParcelCode,
                ["case_type"] = "transfer",
                ["acting_via_delegation_id"] = delegationId.ToString("D"),
            }, idempotent: true);
        Assert.Equal(403, wrongAgent.Status);
    }
}
