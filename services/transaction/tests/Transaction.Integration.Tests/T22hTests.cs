using System.Text.Json.Nodes;

namespace Transaction.Integration.Tests;

/// <summary>
/// Task T2.2h theo hợp đồng T2.C11: actor_role_code = organization_rep khi công dân thao tác nhân danh tổ chức (docs/06
/// AC-060). Tổ chức, công dân, hồ sơ là dữ liệu giả lập.
/// </summary>
public sealed class T22hTests(ServiceFixture fixture)
{
    private Task<string?> HistoryRoleAsync(string id, string action) =>
        fixture.ScalarAsync<string>(
            "SELECT actor_role_code FROM transaction.case_state_history WHERE case_id = @id AND action_code = @action ORDER BY occurred_at DESC LIMIT 1",
            ("id", Guid.Parse(id)), ("action", action));

    private Task<string?> AuditRoleAsync(string id, string actionCode) =>
        fixture.ScalarAsync<string>(
            "SELECT payload->>'actor_role_code' FROM transaction.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id AND payload->>'action_code' = @action ORDER BY occurred_at DESC LIMIT 1",
            ("id", id), ("action", actionCode));

    private Task<object?> AddOrganizationPartyAsync(string caseId, Guid organizationId) =>
        fixture.ScalarAsync<object>(
            """
            INSERT INTO transaction.case_party (case_id, role, party_kind, organization_id, full_name, owner_match_status)
            VALUES (@case, 'co_owner', 'organization', @org, 'Công ty giả lập', 'matched')
            """,
            ("case", Guid.Parse(caseId)), ("org", organizationId));

    private async Task<string> SubmitAsync(string id, Guid citizen)
    {
        var submitted = await Api.SendAsync(fixture.Citizen(citizen), HttpMethod.Post, $"/api/v1/cases/{id}/submit",
            new JsonObject { ["confirm_declaration"] = true, ["signature"] = Api.Signature() }, idempotent: true);
        Assert.True(submitted.Status == 200, submitted.Body);
        return id;
    }

    [Fact]
    public async Task Submit_OnBehalfOfOrganizationParty_RecordsOrganizationRep()
    {
        var (id, citizen, _) = await CaseFlowTests.DraftAsync(fixture);
        var organization = Guid.CreateVersion7();
        await AddOrganizationPartyAsync(id, organization);
        fixture.Citizens.RepresentedOrganizations[citizen] = organization;

        await SubmitAsync(id, citizen);

        Assert.Equal("organization_rep", await HistoryRoleAsync(id, "submit"));
        Assert.Equal("organization_rep", await AuditRoleAsync(id, "case.submit"));
    }

    [Fact]
    public async Task Submit_RepresentedOrganizationNotAPartyOfCase_RecordsCitizen()
    {
        var (id, citizen, _) = await CaseFlowTests.DraftAsync(fixture);
        await AddOrganizationPartyAsync(id, Guid.CreateVersion7());
        fixture.Citizens.RepresentedOrganizations[citizen] = Guid.CreateVersion7();

        await SubmitAsync(id, citizen);

        Assert.Equal("citizen", await HistoryRoleAsync(id, "submit"));
        Assert.Equal("citizen", await AuditRoleAsync(id, "case.submit"));
    }

    [Fact]
    public async Task Submit_OrganizationPartyButCitizenRepresentsNone_RecordsCitizen()
    {
        var (id, citizen, _) = await CaseFlowTests.DraftAsync(fixture);
        await AddOrganizationPartyAsync(id, Guid.CreateVersion7());

        await SubmitAsync(id, citizen);

        Assert.Equal("citizen", await HistoryRoleAsync(id, "submit"));
    }
}
