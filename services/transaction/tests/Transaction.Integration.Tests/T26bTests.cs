using System.Net.Http.Headers;
using System.Text;
using Gddd.Transaction.V1;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Transaction.Api.Auth;
using Transaction.Infrastructure.Messaging;
using Transaction.Infrastructure.Persistence;
using static Transaction.Integration.Tests.FakeOfficerAccess;

namespace Transaction.Integration.Tests;

/// <summary>
/// T2.6b: CaseAccessService.HasOpenCases; restriction.released đặt lại in_case qua SetParcelCaseHold (khử trùng event_id);
/// phân vùng tháng listing_view; tra người gọi theo sub, vneid_subject_id, kiểm phiên (sid) và aud.
/// </summary>
public sealed class T26bTests(ServiceFixture fixture)
{
    private CaseAccessService.CaseAccessServiceClient Grpc(out GrpcChannel channel)
    {
        channel = GrpcChannel.ForAddress(fixture.Factory.Server.BaseAddress, new GrpcChannelOptions { HttpHandler = fixture.Factory.Server.CreateHandler() });
        return new CaseAccessService.CaseAccessServiceClient(channel);
    }

    [Fact]
    public async Task HasOpenCases_CountsCasesCreatedOrAsParty_UntilTerminal()
    {
        var client = Grpc(out var channel);
        using var _ = channel;
        var ct = TestContext.Current.CancellationToken;

        var none = await client.HasOpenCasesAsync(new HasOpenCasesRequest { CitizenId = Guid.NewGuid().ToString("D") }, cancellationToken: ct);
        Assert.False(none.HasOpenCases);
        Assert.Equal(0, none.OpenCaseCount);

        var draft = await CaseFlowTests.DraftAsync(fixture);
        var submitted = await CaseFlowTests.SubmittedAsync(fixture);
        var creator = await client.HasOpenCasesAsync(new HasOpenCasesRequest { CitizenId = draft.Citizen.ToString("D") }, cancellationToken: ct);
        Assert.True(creator.HasOpenCases);
        Assert.Equal(1, creator.OpenCaseCount);

        // Là một bên (case_party.citizen_id) nhưng không lập hồ sơ.
        var partyCitizen = Guid.CreateVersion7();
        await fixture.ExecuteAsync(
            "UPDATE transaction.case_party SET citizen_id = @c WHERE case_id = @id AND role = 'transferee'",
            ("c", partyCitizen), ("id", Guid.Parse(submitted.Id)));
        var party = await client.HasOpenCasesAsync(new HasOpenCasesRequest { CitizenId = partyCitizen.ToString("D") }, cancellationToken: ct);
        Assert.Equal(1, party.OpenCaseCount);

        // Hồ sơ ở trạng thái cuối không tính.
        await fixture.ExecuteAsync("UPDATE shared.transaction_case SET state = 'cancelled' WHERE id = @id", ("id", Guid.Parse(draft.Id)));
        var after = await client.HasOpenCasesAsync(new HasOpenCasesRequest { CitizenId = draft.Citizen.ToString("D") }, cancellationToken: ct);
        Assert.False(after.HasOpenCases);

        var invalid = await Assert.ThrowsAsync<global::Grpc.Core.RpcException>(async () =>
            await client.HasOpenCasesAsync(new HasOpenCasesRequest { CitizenId = "khong-phai-uuid" }, cancellationToken: ct));
        Assert.Equal(global::Grpc.Core.StatusCode.InvalidArgument, invalid.StatusCode);
    }

    private static ReceivedEvent Released(Guid eventId, Guid parcelId)
    {
        var envelope = new System.Text.Json.Nodes.JsonObject
        {
            ["event_id"] = eventId.ToString("D"),
            ["event_name"] = "restriction.released",
            ["event_version"] = 1,
            ["payload"] = new System.Text.Json.Nodes.JsonObject
            {
                ["restriction_id"] = Guid.NewGuid().ToString("D"),
                ["parcel_id"] = parcelId.ToString("D"),
                ["released_by"] = OfficerTa.ToString("D"),
            },
        };
        return ReceivedEvent.Parse(Encoding.UTF8.GetBytes(envelope.ToJsonString()))!;
    }

    [Fact]
    public async Task RestrictionReleased_ParcelWithOpenCase_SetsCaseHoldOnce_PerEventId()
    {
        var submitted = await CaseFlowTests.SubmittedAsync(fixture);
        var parcelId = submitted.Parcel.Info.Id;
        var processor = fixture.Factory.Services.GetRequiredService<RestrictionEventProcessor>();
        var ct = TestContext.Current.CancellationToken;
        var evt = Released(Guid.NewGuid(), parcelId);

        Assert.True(await processor.HandleAsync(evt, ct));
        Assert.False(await processor.HandleAsync(evt, ct));

        var calls = fixture.ParcelHold.Calls.Where(c => c.ParcelId == parcelId).ToList();
        var call = Assert.Single(calls);
        Assert.True(call.HasOpenCase);
        Assert.Equal(Guid.Parse(submitted.Id), call.CaseId);
        Assert.False(call.CaseEnded);
        Assert.False(string.IsNullOrEmpty(call.CaseCode));
    }

    [Fact]
    public async Task RestrictionReleased_ParcelWithoutOpenCase_DoesNotCallLandParcel()
    {
        var draft = await CaseFlowTests.DraftAsync(fixture);
        var parcelId = draft.Parcel.Info.Id;
        var processor = fixture.Factory.Services.GetRequiredService<RestrictionEventProcessor>();

        // Hồ sơ nháp chưa nộp không giữ thửa (CẦN CHỐT: T2.6b-DRAFT-HOLD).
        Assert.True(await processor.HandleAsync(Released(Guid.NewGuid(), parcelId), TestContext.Current.CancellationToken));
        Assert.DoesNotContain(fixture.ParcelHold.Calls, c => c.ParcelId == parcelId);
    }

    [Fact]
    public async Task ListingViewPartitions_EnsureIsIdempotent_AndCreatesMonthsAhead()
    {
        var service = fixture.Factory.Services.GetRequiredService<ListingViewPartitionService>();
        await service.EnsureAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, await service.EnsureAsync(TestContext.Current.CancellationToken));

        var ahead = DateTime.UtcNow.AddHours(7).AddMonths(3);
        var name = $"listing_view_{ahead:yyyy}m{ahead:MM}";
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = 'transaction' AND c.relname = @n",
            ("n", name)));
    }

    [Fact]
    public async Task Officer_ResolvedBySub_WithSessionChecked()
    {
        var ok = await Api.GetAsync(fixture.Officer(OfficerTa), "/api/v1/admin/cases");
        Assert.True(ok.Status == 200, ok.Body);
        Assert.Contains(fixture.Officers.Lookups, l => l.ExternalId == ExternalId(OfficerTa) && l.Sid == "sid-" + OfficerTa.ToString("N"));

        fixture.Officers.RevokedSids["sid-revoked-ta"] = true;
        var revoked = await Api.GetAsync(fixture.WithToken(fixture.Token(AuthOptions.OfficerScheme, OfficerTa, sid: "sid-revoked-ta")), "/api/v1/admin/cases");
        Assert.Equal(401, revoked.Status);

        var noSid = await Api.GetAsync(fixture.WithToken(fixture.Token(AuthOptions.OfficerScheme, OfficerTa, sid: null)), "/api/v1/admin/cases");
        Assert.Equal(401, noSid.Status);

        var unknown = await Api.GetAsync(fixture.Officer(Guid.NewGuid()), "/api/v1/admin/cases");
        Assert.Equal(401, unknown.Status);
    }

    [Fact]
    public async Task Citizen_ResolvedByVneidSubject()
    {
        var draft = await CaseFlowTests.DraftAsync(fixture);
        var mine = await Api.GetAsync(fixture.Citizen(draft.Citizen), "/api/v1/cases/" + draft.Id);
        Assert.True(mine.Status == 200, mine.Body);

        var unknown = Guid.CreateVersion7();
        fixture.Citizens.Unknown[unknown] = true;
        Assert.Equal(401, (await Api.GetAsync(fixture.Citizen(unknown), "/api/v1/cases")).Status);

        var locked = Guid.CreateVersion7();
        fixture.Citizens.Locked[locked] = true;
        Assert.Equal(403, (await Api.GetAsync(fixture.Citizen(locked), "/api/v1/cases")).Status);
    }

    [Fact]
    public async Task Token_WithWrongAudience_IsRejected()
    {
        foreach (var scheme in new[] { AuthOptions.OfficerScheme, AuthOptions.CitizenScheme })
        {
            var id = scheme == AuthOptions.OfficerScheme ? OfficerTa : Guid.CreateVersion7();
            var path = scheme == AuthOptions.OfficerScheme ? "/api/v1/admin/cases" : "/api/v1/cases";
            var wrong = await Api.GetAsync(fixture.WithToken(fixture.Token(scheme, id, audience: "client-khac")), path);
            Assert.Equal(401, wrong.Status);
        }
    }

    [Fact]
    public async Task OptionalIdClaim_WhenConfigured_MustMatchResolvedOfficer()
    {
        await using var factory = fixture.Factory.WithWebHostBuilder(b => b.UseSetting("Auth:Officer:IdClaim", "officer_id"));
        var token = fixture.Token(AuthOptions.OfficerScheme, OfficerTa, idClaimValue: OfficerNk);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(401, (await Api.GetAsync(client, "/api/v1/admin/cases")).Status);

        var good = factory.CreateClient();
        good.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fixture.Token(AuthOptions.OfficerScheme, OfficerTa));
        var ok = await Api.GetAsync(good, "/api/v1/admin/cases");
        Assert.True(ok.Status == 200, ok.Body);
    }
}
