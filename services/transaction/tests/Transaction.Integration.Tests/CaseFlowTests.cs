using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Transaction.Application;
using Transaction.Infrastructure;

namespace Transaction.Integration.Tests;

/// <summary>Luồng hồ sơ chuyển nhượng từ nháp đến công bố tin, qua HTTP thật, CSDL thật (svc_transaction).</summary>
public sealed class CaseFlowTests(ServiceFixture fixture)
{
    private static readonly Guid OfficerTa = FakeOfficerAccess.OfficerTa;

    /// <summary>Hồ sơ nháp đủ điều kiện gửi: thửa riêng, bên nhận chuyển nhượng, giá khai, giấy tờ bắt buộc.</summary>
    internal static async Task<(string Id, Guid Citizen, FakeParcels.Entry Parcel)> DraftAsync(ServiceFixture fixture, string unit = Seed.UnitTa, FakeParcels.Entry? parcel = null, Guid? citizen = null, string transfereeNationalId = "092000000001")
    {
        var owner = citizen ?? Guid.CreateVersion7();
        parcel ??= await fixture.NewParcelAsync(unit, owner);
        var client = fixture.Citizen(owner);
        var created = await Api.SendAsync(client, HttpMethod.Post, "/api/v1/cases",
            new JsonObject { ["parcel_code"] = parcel.Info.ParcelCode, ["case_type"] = "transfer" }, idempotent: true);
        Assert.True(created.Status == 201, created.Body);
        OpenApiContract.AssertResponse("/cases", "post", 201, created.Body);
        var id = created.Data["id"]!.GetValue<string>();

        var patched = await Api.SendAsync(client, HttpMethod.Patch, "/api/v1/cases/" + id, new JsonObject
        {
            ["declared_price_vnd"] = 1_900_000_000,
            ["payment_mode"] = "direct_transfer",
            ["parties"] = new JsonArray(new JsonObject { ["role"] = "transferee", ["party_kind"] = "citizen", ["national_id"] = transfereeNationalId }),
        }, ifMatch: created.Version);
        Assert.True(patched.Status == 200, patched.Body);
        OpenApiContract.AssertResponse("/cases/{id}", "patch", 200, patched.Body);
        fixture.Documents.WithDocuments[Guid.Parse(id)] = true;
        return (id, owner, parcel);
    }

    internal static async Task<(string Id, Guid Citizen, FakeParcels.Entry Parcel)> SubmittedAsync(ServiceFixture fixture, string unit = Seed.UnitTa, string transfereeNationalId = "092000000001")
    {
        var draft = await DraftAsync(fixture, unit, transfereeNationalId: transfereeNationalId);
        var submitted = await Api.SendAsync(fixture.Citizen(draft.Citizen), HttpMethod.Post, $"/api/v1/cases/{draft.Id}/submit",
            new JsonObject { ["confirm_declaration"] = true, ["signature"] = Api.Signature() }, idempotent: true);
        Assert.True(submitted.Status == 200, submitted.Body);
        OpenApiContract.AssertResponse("/cases/{id}/submit", "post", 200, submitted.Body);
        Assert.Equal("submitted", submitted.Data["state"]!.GetValue<string>());
        return draft;
    }

    internal static async Task<int> OfficerVersionAsync(HttpClient officer, string id)
    {
        var detail = await Api.GetAsync(officer, "/api/v1/admin/cases/" + id);
        Assert.True(detail.Status == 200, detail.Body);
        return detail.Data["version"]!.GetValue<int>();
    }

    [Fact]
    public async Task Transfer_FromDraftToPublished_ProducesListing_AndValidEvents()
    {
        var (id, _, parcel) = await SubmittedAsync(fixture);
        var officer = fixture.Officer(OfficerTa);

        var received = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/receive", new JsonObject(), ifMatch: await OfficerVersionAsync(officer, id));
        Assert.True(received.Status == 200, received.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}/receive", "post", 200, received.Body);

        var claimed = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/verification/claim", ifMatch: await OfficerVersionAsync(officer, id));
        Assert.True(claimed.Status == 200, claimed.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}/verification/claim", "post", 200, claimed.Body);
        Assert.Equal(4, claimed.Data["conditions"]!.AsArray().Count);

        var detail = await Api.GetAsync(officer, "/api/v1/admin/cases/" + id);
        OpenApiContract.AssertResponse("/admin/cases/{id}", "get", 200, detail.Body);
        Assert.Equal("verifying", detail.Data["state"]!.GetValue<string>());

        var approve = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/approve", new JsonObject
        {
            ["verification_results"] = new JsonArray(
                Condition("has_certificate", "ilis"), Condition("no_dispute", "court"),
                Condition("no_seizure", "enforcement_agency"), Condition("within_term", "ilis")),
            ["supplementary_check_results"] = new JsonArray(new JsonObject { ["check_code"] = "no_right_restriction", ["result"] = "pass", ["data_source"] = "planning_db" }),
            ["signature"] = Api.Signature(),
        }, ifMatch: detail.Data["version"]!.GetValue<int>(), idempotent: true);
        Assert.True(approve.Status == 200, approve.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}/approve", "post", 200, approve.Body);
        Assert.Equal("published", approve.Data["state"]!.GetValue<string>());
        var listingId = approve.Data["listing_id"]!.GetValue<string>();

        var list = await Api.GetAsync(fixture.Client(), "/api/v1/listings?page_size=100");
        Assert.True(list.Status == 200, list.Body);
        OpenApiContract.AssertResponse("/listings", "get", 200, list.Body);
        Assert.Contains(list.Data.AsArray(), l => l!["id"]!.GetValue<string>() == listingId);

        var listing = await Api.GetAsync(fixture.Client(), "/api/v1/listings/" + listingId);
        Assert.True(listing.Status == 200, listing.Body);
        OpenApiContract.AssertResponse("/listings/{id}", "get", 200, listing.Body);

        var similar = await Api.GetAsync(fixture.Client(), $"/api/v1/listings/{listingId}/similar?page_size=3");
        Assert.True(similar.Status == 200, similar.Body);
        OpenApiContract.AssertResponse("/listings/{id}/similar", "get", 200, similar.Body);
        var view = await Api.SendAsync(fixture.Client(), HttpMethod.Post, $"/api/v1/listings/{listingId}/views", new JsonObject { ["source"] = "search" });
        Assert.Equal(204, view.Status);

        // Ghi mốc tức thời cho quyết định duyệt: bản ghi kiểm toán case_approval cùng giao dịch, phát qua outbox.
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id AND payload->'ledger_record'->>'record_type' = 'case_approval'",
            ("id", id)));

        foreach (var name in new[] { "case.created", "case.submitted", "case.state_changed", "listing.published" })
        {
            var e = await Wait.ForEventAsync(fixture.Events, name, p => Wait.IsCase(p, id));
            EventSchemas.AssertValid(e);
        }

        var audit = await Wait.ForEventAsync(fixture.Events, "audit.entry_recorded", p => p["target_id"]?.GetValue<string>() == id);
        EventSchemas.AssertValid(audit);
        Assert.Equal(parcel.Info.Id.ToString("D"), (await fixture.ScalarAsync<Guid>("SELECT parcel_id FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(id)))).ToString("D"));
    }

    [Fact]
    public async Task Reject_RequiresTemplateReason_WithLegalBasis()
    {
        var (id, citizen, _) = await SubmittedAsync(fixture);
        var officer = fixture.Officer(OfficerTa);

        // Lý do tự do: thân đóng, reason_text là trường lạ (task T2.C3).
        var freeText = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/reject",
            new JsonObject { ["reason_text"] = "Lý do tự do không theo mẫu" }, ifMatch: await OfficerVersionAsync(officer, id), idempotent: true);
        Assert.Equal(400, freeText.Status);
        OpenApiContract.AssertError(freeText.Body, "VALIDATION_FAILED");

        var noReason = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/reject",
            new JsonObject { ["signature"] = Api.Signature() }, ifMatch: await OfficerVersionAsync(officer, id), idempotent: true);
        Assert.Equal(422, noReason.Status);
        OpenApiContract.AssertError(noReason.Body, "CASE_REJECT_REASON_REQUIRED");

        var unknown = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/reject",
            new JsonObject { ["reject_reason_code"] = "ly_do_tu_dat" }, ifMatch: await OfficerVersionAsync(officer, id), idempotent: true);
        Assert.Equal(422, unknown.Status);
        OpenApiContract.AssertError(unknown.Body, "CASE_REJECT_REASON_REQUIRED");

        var rejected = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/reject",
            new JsonObject { ["reject_reason_code"] = "no_certificate", ["signature"] = Api.Signature() }, ifMatch: await OfficerVersionAsync(officer, id), idempotent: true);
        Assert.True(rejected.Status == 200, rejected.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}/reject", "post", 200, rejected.Body);
        Assert.Equal("rejected", rejected.Data["state"]!.GetValue<string>());
        Assert.False(string.IsNullOrEmpty(rejected.Data["reject_reason"]!["legal_basis"]!.GetValue<string>()));

        var e = await Wait.ForEventAsync(fixture.Events, "case.rejected", p => Wait.IsCase(p, id));
        EventSchemas.AssertValid(e);
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id AND payload->'ledger_record'->>'record_type' = 'case_rejection'",
            ("id", id)));

        var timeline = await Api.GetAsync(fixture.Citizen(citizen), $"/api/v1/cases/{id}/timeline");
        Assert.True(timeline.Status == 200, timeline.Body);
        OpenApiContract.AssertResponse("/cases/{id}/timeline", "get", 200, timeline.Body);
    }

    [Fact]
    public async Task Supplement_Overdue_BecomesReturned_NotRejected()
    {
        var (id, _, _) = await SubmittedAsync(fixture);
        var officer = fixture.Officer(OfficerTa);
        var request = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/request-supplement", new JsonObject
        {
            ["requested_document_types"] = new JsonArray("transfer_contract_draft"),
            ["reason_text"] = "Bản dự thảo hợp đồng thiếu chữ ký của bên nhận (giả lập)",
        }, ifMatch: await OfficerVersionAsync(officer, id));
        Assert.True(request.Status == 201, request.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}/request-supplement", "post", 201, request.Body);
        Assert.Equal("awaiting_supplement", await fixture.ScalarAsync<string>("SELECT state::text FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(id))));

        await fixture.ExecuteAsync("UPDATE transaction.supplement_request SET requested_at = now() - interval '16 days', due_at = now() - interval '1 minute' WHERE case_id = @id", ("id", Guid.Parse(id)));
        await using (var scope = SystemScopes.Create(fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>(), "case-timers"))
        {
            await scope.ServiceProvider.GetRequiredService<SystemCaseCommands>().ExpireSupplementsAsync(CancellationToken.None);
        }

        Assert.Equal("returned", await fixture.ScalarAsync<string>("SELECT state::text FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(id))));
        EventSchemas.AssertValid(await Wait.ForEventAsync(fixture.Events, "case.supplement_expired", p => Wait.IsCase(p, id)));
    }

    [Fact]
    public async Task RestrictionCreated_SuspendsOpenCase_FoundByParcel()
    {
        var (id, _, parcel) = await SubmittedAsync(fixture);
        await using (var scope = SystemScopes.Create(fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>(), "restriction-consumer"))
        {
            var n = await scope.ServiceProvider.GetRequiredService<SystemCaseCommands>()
                .OnRestrictionCreatedAsync(parcel.Info.Id, Guid.NewGuid(), "seizure", "block_all", CancellationToken.None);
            Assert.Equal(1, n);
        }

        Assert.Equal("suspended", await fixture.ScalarAsync<string>("SELECT state::text FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(id))));
        EventSchemas.AssertValid(await Wait.ForEventAsync(fixture.Events, "case.suspended", p => Wait.IsCase(p, id)));
    }

    [Fact]
    public async Task SecondOpenTransfer_OnSameParcel_IsIncompatible_AtDatabaseLayer()
    {
        var first = await SubmittedAsync(fixture);
        var second = await DraftAsync(fixture, parcel: first.Parcel, citizen: first.Citizen);
        var submit = await Api.SendAsync(fixture.Citizen(first.Citizen), HttpMethod.Post, $"/api/v1/cases/{second.Id}/submit",
            new JsonObject { ["confirm_declaration"] = true, ["signature"] = Api.Signature() }, idempotent: true);
        Assert.Equal(422, submit.Status);
        OpenApiContract.AssertError(submit.Body, "CASE_TYPE_INCOMPATIBLE");
    }

    [Fact]
    public async Task Submit_WithoutSignature_IsRejected()
    {
        var draft = await DraftAsync(fixture);
        var submit = await Api.SendAsync(fixture.Citizen(draft.Citizen), HttpMethod.Post, $"/api/v1/cases/{draft.Id}/submit",
            new JsonObject { ["confirm_declaration"] = true }, idempotent: true);
        Assert.Equal(403, submit.Status);
        OpenApiContract.AssertError(submit.Body, "AUTH_SIGNATURE_REQUIRED");
    }

    [Fact]
    public async Task OtherCitizen_CannotReadCase()
    {
        var draft = await DraftAsync(fixture);
        var other = await Api.GetAsync(fixture.Citizen(Guid.CreateVersion7()), "/api/v1/cases/" + draft.Id);
        Assert.Equal(404, other.Status);
    }

    [Fact]
    public async Task PublicCompatibilityMatrix_Has25Pairs()
    {
        var r = await Api.GetAsync(fixture.Client(), "/api/v1/transaction-type-compatibility");
        Assert.True(r.Status == 200, r.Body);
        OpenApiContract.AssertResponse("/transaction-type-compatibility", "get", 200, r.Body);
        Assert.Equal(25, r.Data.AsArray().Count);
    }

    [Fact]
    public async Task Health()
    {
        Assert.Equal(200, (await Api.GetAsync(fixture.Client(), "/healthz")).Status);
        Assert.Equal(200, (await Api.GetAsync(fixture.Client(), "/readyz")).Status);
    }

    [Fact]
    public async Task Milestone3Endpoints_Are404()
    {
        var citizen = fixture.Citizen(Guid.CreateVersion7());
        Assert.Equal(404, (await Api.GetAsync(citizen, "/api/v1/payment-orders/" + Guid.NewGuid())).Status);
        Assert.Equal(404, (await Api.GetAsync(citizen, $"/api/v1/cases/{Guid.NewGuid()}/escrow")).Status);
        Assert.Equal(404, (await Api.GetAsync(citizen, "/api/v1/complaints/" + Guid.NewGuid())).Status);
    }

    private static JsonObject Condition(string code, string source) => new()
    {
        ["condition_code"] = code,
        ["result"] = "pass",
        ["data_source"] = source,
        ["source_reference"] = "Tra cứu giả lập",
    };
}
