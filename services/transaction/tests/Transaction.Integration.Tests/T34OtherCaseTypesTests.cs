using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Transaction.Infrastructure.Messaging;

namespace Transaction.Integration.Tests;

/// <summary>
/// Task T3.4: thế chấp, tặng cho, thừa kế, cho thuê đi đủ 7 bước (không tin rao bán, không đặt cọc, BR-088/BR-089). HTTP thật,
/// CSDL thật (svc_transaction), hệ thống ngoài qua giả lập. Mọi số tiền, số định danh là DỮ LIỆU GIẢ LẬP.
/// </summary>
public sealed class T34OtherCaseTypesTests(ServiceFixture fixture)
{
    private static readonly Guid Officer = FakeOfficerAccess.OfficerTaAllTypes;

    private sealed record Draft(string Id, Guid Owner, FakeParcels.Entry Parcel);

    [Fact]
    public async Task Mortgage_SevenSteps_NoListingNoEscrow_CompletedWithoutCertificate()
    {
        var d = await DraftAsync("mortgage",
            new JsonObject { ["role"] = "mortgagee", ["party_kind"] = "organization", ["tax_code"] = "0300000000" });
        var mortgagee = await PartyIdAsync(d, "mortgagee");

        // QT-MD3: không có term_to thì term_note bắt buộc.
        var noNote = await PutDetailAsync(d, "mortgage-detail", new JsonObject
        {
            ["mortgagee_party_id"] = mortgagee,
            ["credit_institution_name"] = "Ngân hàng Giả Lập",
            ["secured_amount_vnd"] = 1_000_000_000,
            ["term_from"] = "2026-12-01",
        });
        Assert.Equal(400, noNote.Status);
        OpenApiContract.AssertError(noNote.Body, "VALIDATION_FAILED");

        // Bên nhận thế chấp phải là một dòng case_party vai mortgagee của chính hồ sơ.
        var wrongParty = await PutDetailAsync(d, "mortgage-detail", MortgageBody(await PartyIdAsync(d, "mortgagor")));
        Assert.Equal(400, wrongParty.Status);

        var put = await PutDetailAsync(d, "mortgage-detail", MortgageBody(mortgagee));
        Assert.True(put.Status == 200, put.Body);
        OpenApiContract.AssertResponse("/cases/{id}/mortgage-detail", "put", 200, put.Body);
        Assert.Equal(1_000_000_000, put.Data["secured_amount_vnd"]!.GetValue<long>());
        Assert.Null(put.Data["registered_at"]);

        // Hình thức khác không khai được bảng của hình thức này.
        var wrongType = await PutDetailAsync(d, "lease-detail", LeaseBody(mortgagee, "2027-12-31"));
        Assert.Equal(400, wrongType.Status);

        await AssertDetailInCaseAsync(d, "mortgage_detail");
        var estimate = await Api.GetAsync(fixture.Citizen(d.Owner), $"/api/v1/cases/{d.Id}/fee-estimate");
        Assert.True(estimate.Status == 200, estimate.Body);
        OpenApiContract.AssertResponse("/cases/{id}/fee-estimate", "get", 200, estimate.Body);
        // Không thuế, không lệ phí trước bạ; phí đăng ký thế chấp chưa có mức (CẦN CHỐT: T3.4-FEE-MORTGAGE-REG).
        Assert.DoesNotContain(estimate.Data["items"]!.AsArray(), i => i!["fee_type"]!.GetValue<string>() is "personal_income_tax" or "registration_fee");

        var code = await SubmitAndApproveAsync(d);
        await NotarizeAsync(d, code);
        await RegisterAndCompleteAsync(d, certificate: null, caseType: "mortgage");
        Assert.NotNull(await fixture.ScalarAsync<DateTime?>("SELECT registered_at FROM transaction.case_mortgage_detail WHERE case_id = @id", ("id", Guid.Parse(d.Id))));
    }

    [Fact]
    public async Task Lease_SevenSteps_CompletedWithoutCertificate()
    {
        var d = await DraftAsync("lease", Citizen("lessee"));
        var lessee = await PartyIdAsync(d, "lessee");
        var put = await PutDetailAsync(d, "lease-detail", LeaseBody(lessee, "2031-12-31"));
        Assert.True(put.Status == 200, put.Body);
        OpenApiContract.AssertResponse("/cases/{id}/lease-detail", "put", 200, put.Body);
        Assert.Equal("yearly", put.Data["rent_cycle"]!.GetValue<string>());
        Assert.Null(put.Data["land_term_end_date"]);
        await AssertDetailInCaseAsync(d, "lease_detail");

        var estimate = await Api.GetAsync(fixture.Citizen(d.Owner), $"/api/v1/cases/{d.Id}/fee-estimate");
        Assert.True(estimate.Status == 200, estimate.Body);
        OpenApiContract.AssertResponse("/cases/{id}/fee-estimate", "get", 200, estimate.Body);
        var change = Assert.Single(estimate.Data["items"]!.AsArray(), i => i!["fee_type"]!.GetValue<string>() == "change_registration_fee");
        // Bên cho thuê là người lập hồ sơ: khoản phí đăng ký biến động là của mình (CẦN CHỐT: T3.4-FEE-PAYER).
        Assert.True(change!["is_mine"]!.GetValue<bool>());

        var code = await SubmitAndApproveAsync(d);
        await NotarizeAsync(d, code);
        await RegisterAndCompleteAsync(d, certificate: null, caseType: "lease");
    }

    [Fact]
    public async Task Lease_BeyondFixedLandTerm_IsBlockedByDatabase_WithContractCode()
    {
        var owner = NewCitizen();
        var parcel = await fixture.NewParcelAsync(Seed.UnitTa, owner, termEndDate: new DateOnly(2030, 12, 31));
        var d = await DraftAsync("lease", Citizen("lessee"), owner: owner, parcel: parcel);
        var lessee = await PartyIdAsync(d, "lessee");

        var beyond = await PutDetailAsync(d, "lease-detail", LeaseBody(lessee, "2031-06-30"));
        Assert.Equal(422, beyond.Status);
        OpenApiContract.AssertError(beyond.Body, "CASE_LEASE_TERM_EXCEEDS_LAND_TERM");
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.case_lease_detail WHERE case_id = @id", ("id", Guid.Parse(d.Id))));

        var within = await PutDetailAsync(d, "lease-detail", LeaseBody(lessee, "2030-06-30"));
        Assert.True(within.Status == 200, within.Body);
        Assert.Equal("2030-12-31", within.Data["land_term_end_date"]!.GetValue<string>());
    }

    [Fact]
    public async Task Gift_SevenSteps_TaxDeclared_NewCertificate()
    {
        var d = await DraftAsync("gift", Citizen("donee", relation: "con"), price: 800_000_000);
        var estimate = await Api.GetAsync(fixture.Citizen(d.Owner), $"/api/v1/cases/{d.Id}/fee-estimate");
        Assert.True(estimate.Status == 200, estimate.Body);
        OpenApiContract.AssertResponse("/cases/{id}/fee-estimate", "get", 200, estimate.Body);
        var items = estimate.Data["items"]!.AsArray();
        // Không tạm tính thuế thu nhập cá nhân (miễn tuỳ quan hệ, CẦN CHỐT: T3.4-PIT-EXEMPTION); lệ phí trước bạ trên giá khai.
        Assert.DoesNotContain(items, i => i!["fee_type"]!.GetValue<string>() == "personal_income_tax");
        var registration = Assert.Single(items, i => i!["fee_type"]!.GetValue<string>() == "registration_fee");
        Assert.Equal(4_000_000, registration!["amount_vnd"]!.GetValue<long>());
        Assert.False(registration["is_mine"]!.GetValue<bool>());

        var code = await SubmitAndApproveAsync(d);
        await NotarizeAsync(d, code);
        Assert.True(await ProcessAsync("case.state_changed", StateChanged(d.Id, code)));
        var declaration = Assert.Single(fixture.Treasury.Declarations.Values, x => x.CaseCode == code);
        Assert.Equal(800_000_000, declaration.DeclaredPriceVnd);
        Assert.True(await ProcessAsync("tax.notice_received", WaivedNotice(d.Id, code)));
        await RegisterAndCompleteAsync(d, certificate: Guid.NewGuid(), caseType: "gift");
    }

    [Fact]
    public async Task Inheritance_MultipleHeirs_SevenSteps_TaxNotSentWithoutPrice()
    {
        var ownerNationalId = FakeCitizens.NewNationalId();
        var d = await DraftAsync("inheritance", null, ownerNationalId: ownerNationalId, parties: new JsonArray(
            Citizen("heir", sharePct: 60, relation: "con", nationalId: ownerNationalId),
            Citizen("heir", sharePct: 40, relation: "con"),
            Citizen("decedent")));
        // Người lập hồ sơ khai lại chính mình: cập nhật dòng của mình, không sinh dòng trùng.
        Assert.Equal(2L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.case_party WHERE case_id = @id AND role = 'heir'", ("id", Guid.Parse(d.Id))));

        var put = await PutDetailAsync(d, "inheritance-detail", InheritanceBody(await PartyIdAsync(d, "decedent")));
        Assert.True(put.Status == 200, put.Body);
        OpenApiContract.AssertResponse("/cases/{id}/inheritance-detail", "put", 200, put.Body);
        Assert.Equal(100m, put.Data["heir_share_total"]!.GetValue<decimal>());

        // QT-ID4b: đổi sang chia theo diện tích khi các dòng heir đang khai tỷ lệ.
        var mode = await PutDetailAsync(d, "inheritance-detail", With(InheritanceBody(await PartyIdAsync(d, "decedent")), "share_mode", "area"));
        Assert.Equal(400, mode.Status);
        OpenApiContract.AssertError(mode.Body, "VALIDATION_FAILED");

        // Theo di chúc thì số di chúc bắt buộc.
        var will = await PutDetailAsync(d, "inheritance-detail", With(InheritanceBody(await PartyIdAsync(d, "decedent")), "basis", "will"));
        Assert.Equal(400, will.Status);
        await AssertDetailInCaseAsync(d, "inheritance_detail");

        var code = await SubmitAndApproveAsync(d);
        await NotarizeAsync(d, code);
        // Không khai giá: không gửi tờ khai (TaxService nhận declared_price_vnd > 0), ghi lịch sử nội bộ (CẦN CHỐT: T3.4-TAX-ZERO-PRICE).
        Assert.True(await ProcessAsync("case.state_changed", StateChanged(d.Id, code)));
        Assert.DoesNotContain(fixture.Treasury.Declarations.Values, x => x.CaseCode == code);
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.case_state_history WHERE case_id = @id AND action_code = 'note' AND reason_text LIKE '%tặng cho, thừa kế không khai giá%'",
            ("id", Guid.Parse(d.Id))));
        Assert.True(await ProcessAsync("tax.notice_received", WaivedNotice(d.Id, code)));
        await RegisterAndCompleteAsync(d, certificate: Guid.NewGuid(), caseType: "inheritance");
    }

    [Fact]
    public async Task Inheritance_ShareTotalNot100_IsBlockedAtApi()
    {
        var ownerNationalId = FakeCitizens.NewNationalId();
        var d = await DraftAsync("inheritance", null, ownerNationalId: ownerNationalId, parties: new JsonArray(
            Citizen("heir", sharePct: 60, nationalId: ownerNationalId),
            Citizen("heir", sharePct: 30),
            Citizen("decedent")));
        var put = await PutDetailAsync(d, "inheritance-detail", InheritanceBody(await PartyIdAsync(d, "decedent")));
        Assert.True(put.Status == 200, put.Body);
        Assert.Equal(90m, put.Data["heir_share_total"]!.GetValue<decimal>());

        var submit = await SubmitAsync(d);
        Assert.Equal(422, submit.Status);
        OpenApiContract.AssertError(submit.Body, "CASE_INHERITANCE_SHARE_INVALID");
        Assert.Equal("draft", await StateAsync(d.Id));
    }

    [Fact]
    public async Task Inheritance_ShareTotalNot100_IsBlockedByDatabase_OnDirectWrite()
    {
        var ownerNationalId = FakeCitizens.NewNationalId();
        var d = await DraftAsync("inheritance", null, ownerNationalId: ownerNationalId, parties: new JsonArray(
            Citizen("heir", sharePct: 50, nationalId: ownerNationalId),
            Citizen("heir", sharePct: 50),
            Citizen("decedent")));
        Assert.Equal(200, (await PutDetailAsync(d, "inheritance-detail", InheritanceBody(await PartyIdAsync(d, "decedent")))).Status);
        var submit = await SubmitAsync(d);
        Assert.True(submit.Status == 200, submit.Body);
        var caseId = Guid.Parse(d.Id);

        // Sửa thẳng phần nhận trên hồ sơ đã gửi: trigger trg_heir_share_total_upd chặn.
        var update = await Assert.ThrowsAnyAsync<PostgresException>(() => fixture.ExecuteAsync(
            "UPDATE transaction.case_party SET share_pct = 40 WHERE case_id = @id AND role = 'heir' AND citizen_id IS NULL", ("id", caseId)));
        Assert.Contains("tong ty le phan nhan", update.MessageText, StringComparison.Ordinal);

        // Thêm thẳng một người nhận: trg_heir_share_total_ins chặn.
        var insert = await Assert.ThrowsAnyAsync<PostgresException>(() => fixture.ExecuteAsync(
            "INSERT INTO transaction.case_party (case_id, role, citizen_id, full_name, share_pct) VALUES (@id, 'heir', @c, 'Người nhận giả lập', 10)",
            ("id", caseId), ("c", Guid.CreateVersion7())));
        Assert.Contains("tong ty le phan nhan", insert.MessageText, StringComparison.Ordinal);
        Assert.Equal(100m, await fixture.ScalarAsync<decimal>("SELECT sum(share_pct) FROM transaction.case_party WHERE case_id = @id AND role = 'heir'", ("id", caseId)));
    }

    [Fact]
    public async Task Inheritance_TwoUnlinkedHeirs_AreRejectedClearly_NotAsConflict()
    {
        // uq_case_party gộp mọi dòng chưa gắn công dân cùng vai (CẦN CHỐT: T3.4-PARTY-UNIQUE): báo 400 rõ trường.
        var d = await DraftAsync("inheritance", null, parties: new JsonArray(
            Citizen("heir", sharePct: 50), Citizen("heir", sharePct: 50), Citizen("decedent")), expectPatch: 400);
        Assert.Equal("draft", await StateAsync(d.Id));
    }

    [Fact]
    public async Task Mortgage_WithoutDetail_CannotSubmit()
    {
        var d = await DraftAsync("mortgage",
            new JsonObject { ["role"] = "mortgagee", ["party_kind"] = "organization", ["tax_code"] = "0300000001" });
        var submit = await SubmitAsync(d);
        Assert.Equal(422, submit.Status);
        OpenApiContract.AssertError(submit.Body, "CASE_TYPE_DETAIL_MISSING");
    }

    [Fact]
    public async Task ChangeCaseType_AfterDetailDeclared_IsRejected_BeforeIsAllowed()
    {
        var d = await DraftAsync("lease", Citizen("lessee"));
        var version = await CitizenVersionAsync(d);
        var toGift = await Api.SendAsync(fixture.Citizen(d.Owner), HttpMethod.Patch, "/api/v1/cases/" + d.Id,
            new JsonObject { ["case_type"] = "gift", ["parties"] = new JsonArray(Citizen("donee")) }, ifMatch: version);
        Assert.True(toGift.Status == 200, toGift.Body);
        Assert.Equal("donor", await fixture.ScalarAsync<string>(
            "SELECT role::text FROM transaction.case_party WHERE case_id = @id AND citizen_id = @c", ("id", Guid.Parse(d.Id)), ("c", d.Owner)));

        var back = await Api.SendAsync(fixture.Citizen(d.Owner), HttpMethod.Patch, "/api/v1/cases/" + d.Id,
            new JsonObject { ["case_type"] = "lease", ["parties"] = new JsonArray(Citizen("lessee")) }, ifMatch: await CitizenVersionAsync(d));
        Assert.True(back.Status == 200, back.Body);
        Assert.Equal(200, (await PutDetailAsync(d, "lease-detail", LeaseBody(await PartyIdAsync(d, "lessee"), "2027-12-31"))).Status);

        var again = await Api.SendAsync(fixture.Citizen(d.Owner), HttpMethod.Patch, "/api/v1/cases/" + d.Id,
            new JsonObject { ["case_type"] = "gift" }, ifMatch: await CitizenVersionAsync(d));
        Assert.Equal(400, again.Status);
    }

    private async Task<Draft> DraftAsync(string caseType, JsonObject? party, long? price = null, Guid? owner = null, FakeParcels.Entry? parcel = null,
        string? ownerNationalId = null, JsonArray? parties = null, int expectPatch = 200)
    {
        var citizen = owner ?? NewCitizen();
        var nationalId = ownerNationalId ?? FakeCitizens.NewNationalId();
        fixture.Citizens.NationalIds[citizen] = nationalId;
        parcel ??= await fixture.NewParcelAsync(Seed.UnitTa, citizen, ownerNationalId: nationalId);
        var client = fixture.Citizen(citizen);
        var created = await Api.SendAsync(client, HttpMethod.Post, "/api/v1/cases",
            new JsonObject { ["parcel_code"] = parcel.Info.ParcelCode, ["case_type"] = caseType }, idempotent: true);
        Assert.True(created.Status == 201, created.Body);
        OpenApiContract.AssertResponse("/cases", "post", 201, created.Body);
        Assert.False(created.Data["publish_listing"]?.GetValue<bool>() ?? false);
        var id = created.Data["id"]!.GetValue<string>();
        var body = new JsonObject { ["parties"] = parties ?? new JsonArray(party!) };
        if (price is not null)
        {
            body["declared_price_vnd"] = price;
        }

        var patched = await Api.SendAsync(client, HttpMethod.Patch, "/api/v1/cases/" + id, body, ifMatch: created.Version);
        Assert.True(patched.Status == expectPatch, patched.Body);
        if (expectPatch == 200)
        {
            OpenApiContract.AssertResponse("/cases/{id}", "patch", 200, patched.Body);
        }

        fixture.Documents.WithDocuments[Guid.Parse(id)] = true;
        return new Draft(id, citizen, parcel);
    }

    private async Task<int> CitizenVersionAsync(Draft d)
    {
        var detail = await Api.GetAsync(fixture.Citizen(d.Owner), "/api/v1/cases/" + d.Id);
        Assert.True(detail.Status == 200, detail.Body);
        return detail.Data["version"]!.GetValue<int>();
    }

    private async Task<string> PartyIdAsync(Draft d, string role)
    {
        var detail = await Api.GetAsync(fixture.Citizen(d.Owner), "/api/v1/cases/" + d.Id);
        Assert.True(detail.Status == 200, detail.Body);
        return detail.Data["parties"]!.AsArray().First(p => p!["role"]!.GetValue<string>() == role)!["id"]!.GetValue<string>();
    }

    private async Task<ApiResponse> PutDetailAsync(Draft d, string path, JsonObject body) =>
        await Api.SendAsync(fixture.Citizen(d.Owner), HttpMethod.Put, $"/api/v1/cases/{d.Id}/{path}", body, ifMatch: await CitizenVersionAsync(d));

    private async Task AssertDetailInCaseAsync(Draft d, string field)
    {
        var detail = await Api.GetAsync(fixture.Citizen(d.Owner), "/api/v1/cases/" + d.Id);
        Assert.True(detail.Status == 200, detail.Body);
        OpenApiContract.AssertResponse("/cases/{id}", "get", 200, detail.Body);
        Assert.NotNull(detail.Data[field]);
    }

    private async Task<ApiResponse> SubmitAsync(Draft d) =>
        await Api.SendAsync(fixture.Citizen(d.Owner), HttpMethod.Post, $"/api/v1/cases/{d.Id}/submit",
            new JsonObject { ["confirm_declaration"] = true, ["signature"] = Api.Signature() }, idempotent: true);

    /// <summary>Bước 1–3: gửi, tiếp nhận, nhận thẩm tra, duyệt; không sinh tin rao bán (BR-088). Trả mã hồ sơ.</summary>
    private async Task<string> SubmitAndApproveAsync(Draft d)
    {
        var submitted = await SubmitAsync(d);
        Assert.True(submitted.Status == 200, submitted.Body);
        OpenApiContract.AssertResponse("/cases/{id}/submit", "post", 200, submitted.Body);
        var officer = fixture.Officer(Officer);
        var received = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{d.Id}/receive", new JsonObject(), ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, d.Id));
        Assert.True(received.Status == 200, received.Body);
        var claimed = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{d.Id}/verification/claim", ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, d.Id));
        Assert.True(claimed.Status == 200, claimed.Body);
        var approve = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{d.Id}/approve", new JsonObject
        {
            ["verification_results"] = new JsonArray(
                Condition("has_certificate", "ilis"), Condition("no_dispute", "court"),
                Condition("no_seizure", "enforcement_agency"), Condition("within_term", "ilis")),
            ["supplementary_check_results"] = new JsonArray(new JsonObject { ["check_code"] = "no_right_restriction", ["result"] = "pass", ["data_source"] = "planning_db" }),
            ["signature"] = Api.Signature(),
        }, ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, d.Id), idempotent: true);
        Assert.True(approve.Status == 200, approve.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}/approve", "post", 200, approve.Body);
        Assert.Equal("published", approve.Data["state"]!.GetValue<string>());
        Assert.Null(approve.Data["listing_id"]);
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.listing WHERE case_id = @id", ("id", Guid.Parse(d.Id))));
        return (await fixture.ScalarAsync<string>("SELECT case_code FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(d.Id))))!;
    }

    /// <summary>Bước 6: kết quả công chứng về qua sự kiện; hồ sơ không qua deposit_held (BR-089).</summary>
    private async Task NotarizeAsync(Draft d, string code)
    {
        Assert.True(await ProcessAsync("notary.result_received", NotaryEvent(code)));
        Assert.Equal("contract_signing", await StateAsync(d.Id));
        Assert.Equal(0L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.case_state_history WHERE case_id = @id AND to_state = 'deposit_held'", ("id", Guid.Parse(d.Id))));
    }

    /// <summary>Bước 7: đăng bộ và hoàn tất; case.completed hợp lệ theo schema, new_certificate_id đúng hình thức.</summary>
    private async Task RegisterAndCompleteAsync(Draft d, Guid? certificate, string caseType)
    {
        var officer = fixture.Officer(Officer);
        var started = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{d.Id}/start-registration", new JsonObject { ["note"] = "Bắt đầu đăng ký biến động (giả lập)." },
            ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, d.Id), idempotent: true);
        Assert.True(started.Status == 200, started.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}/start-registration", "post", 200, started.Body);

        // QT-F15: sai cách dùng new_certificate_id theo hình thức thì từ chối.
        var wrong = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{d.Id}/complete-registration", new JsonObject
        {
            ["new_certificate_id"] = certificate is null ? Guid.NewGuid().ToString("D") : null,
            ["signature"] = Api.Signature(),
        }, ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, d.Id), idempotent: true);
        Assert.Equal(400, wrong.Status);
        Assert.Equal("registering", await StateAsync(d.Id));

        var completed = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{d.Id}/complete-registration", new JsonObject
        {
            ["new_certificate_id"] = certificate?.ToString("D"),
            ["signature"] = Api.Signature(),
        }, ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, d.Id), idempotent: true);
        Assert.True(completed.Status == 200, completed.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}/complete-registration", "post", 200, completed.Body);
        Assert.Equal("completed", completed.Data["state"]!.GetValue<string>());

        var e = await Wait.ForEventAsync(fixture.Events, "case.completed", p => Wait.IsCase(p, d.Id));
        EventSchemas.AssertValid(e);
        var payload = EventSchemas.Payload(e);
        Assert.Equal(caseType, payload["case_type"]!.GetValue<string>());
        if (certificate is null)
        {
            Assert.Null(payload["new_certificate_id"]);
        }
        else
        {
            Assert.Equal(certificate.Value.ToString("D"), payload["new_certificate_id"]!.GetValue<string>());
        }

        // Hoàn tất là quyết định hành chính: ghi mốc tức thời.
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            """
            SELECT count(*) FROM transaction.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id
              AND payload->>'action_code' = 'case.complete_registration' AND payload->'ledger_record'->>'record_type' = 'case_approval'
            """, ("id", d.Id)));
    }

    private async Task<string> StateAsync(string id) =>
        (await fixture.ScalarAsync<string>("SELECT state::text FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(id))))!;

    private async Task<bool> ProcessAsync(string eventName, JsonObject payload)
    {
        var processor = fixture.Factory.Services.GetRequiredService<IntegrationEventProcessor>();
        var received = new ReceivedEvent(Guid.NewGuid(), eventName, 1, "req-gia-lap", System.Text.Json.JsonDocument.Parse(payload.ToJsonString()).RootElement.Clone());
        return await processor.HandleAsync(received, CancellationToken.None);
    }

    private static Guid NewCitizen() => Guid.CreateVersion7();

    private static JsonObject Citizen(string role, decimal? sharePct = null, string? relation = null, string? nationalId = null)
    {
        var p = new JsonObject { ["role"] = role, ["party_kind"] = "citizen", ["national_id"] = nationalId ?? FakeCitizens.NewNationalId() };
        if (sharePct is not null)
        {
            p["share_pct"] = sharePct;
        }

        if (relation is not null)
        {
            p["relation_to_subject"] = relation;
        }

        return p;
    }

    private static JsonObject MortgageBody(string mortgagee) => new()
    {
        ["mortgagee_party_id"] = mortgagee,
        ["credit_institution_name"] = "Ngân hàng Giả Lập",
        ["credit_institution_code"] = "GL01",
        ["secured_amount_vnd"] = 1_000_000_000,
        ["term_from"] = "2026-12-01",
        ["term_to"] = "2031-12-01",
    };

    private static JsonObject LeaseBody(string lessee, string leaseTo) => new()
    {
        ["lessee_party_id"] = lessee,
        ["lease_from"] = "2027-01-01",
        ["lease_to"] = leaseTo,
        ["rent_amount_vnd"] = 120_000_000,
        ["rent_cycle"] = "yearly",
        ["sublease_allowed"] = false,
    };

    private static JsonObject InheritanceBody(string decedent) => new()
    {
        ["decedent_party_id"] = decedent,
        ["basis"] = "law",
        ["declaration_document_no"] = "VB-KNTK-GL-01",
        ["declaration_notarized_at"] = "2026-11-20T09:00:00+07:00",
        ["share_mode"] = "percentage",
    };

    private static JsonObject With(JsonObject body, string name, string value)
    {
        var copy = body.DeepClone().AsObject();
        copy[name] = value;
        return copy;
    }

    private static string Iso(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);

    private static JsonObject StateChanged(string id, string code) => new()
    {
        ["case_id"] = id,
        ["case_code"] = code,
        ["from_state"] = "published",
        ["to_state"] = "contract_signing",
    };

    private static JsonObject NotaryEvent(string caseCode) => new()
    {
        ["receipt_id"] = Guid.NewGuid().ToString("D"),
        ["case_code"] = caseCode,
        ["dossier_ref"] = Guid.NewGuid().ToString("D"),
        ["notary_ref"] = "CC-GL-REF",
        ["outcome"] = "notarized",
        ["contract_no"] = "2026/HĐ-CC-GL-" + caseCode,
        ["notarized_at"] = Iso(DateTimeOffset.UtcNow.AddMinutes(-10)),
        ["notary_office"] = "Văn phòng công chứng Giả Lập",
        ["refusal_reason"] = null,
        ["document_digest"] = new string('c', 64),
        ["received_at"] = Iso(DateTimeOffset.UtcNow.AddMinutes(-5)),
    };

    /// <summary>Thông báo thuế giả lập: mọi khoản được miễn (waive_reason), để bước 7 không phụ thuộc luồng nộp tiền đã kiểm ở T3.2.</summary>
    private static JsonObject WaivedNotice(string id, string code) => new()
    {
        ["tracking_id"] = Guid.NewGuid().ToString("D"),
        ["case_id"] = id,
        ["case_code"] = code,
        ["declaration_ref"] = Guid.NewGuid().ToString("D"),
        ["declaration_id"] = "TK-GL-" + code,
        ["outcome"] = "determined",
        ["tax_notice_no"] = "TB-GL-" + code,
        ["determined_at"] = Iso(DateTimeOffset.UtcNow.AddMinutes(-1)),
        ["due_at"] = Iso(DateTimeOffset.UtcNow.AddDays(10)),
        ["items"] = new JsonArray(
            new JsonObject
            {
                ["fee_type"] = "personal_income_tax",
                ["payer_role"] = "transferee",
                ["amount_vnd"] = 0,
                ["budget_sub_item"] = "1012",
                ["rate_desc"] = "Miễn theo quan hệ (giả lập)",
                ["waive_reason"] = "Miễn thuế giữa cha mẹ và con (giả lập)",
            },
            new JsonObject
            {
                ["fee_type"] = "registration_fee",
                ["payer_role"] = "transferee",
                ["amount_vnd"] = 0,
                ["budget_sub_item"] = "2802",
                ["rate_desc"] = "Miễn theo quan hệ (giả lập)",
                ["waive_reason"] = "Miễn lệ phí trước bạ giữa cha mẹ và con (giả lập)",
            }),
        ["total_vnd"] = 0,
        ["reject_reason"] = null,
        ["result_at"] = Iso(DateTimeOffset.UtcNow),
    };

    private static JsonObject Condition(string code, string source) => new()
    {
        ["condition_code"] = code,
        ["result"] = "pass",
        ["data_source"] = source,
        ["source_reference"] = "Tra cứu giả lập",
    };
}
