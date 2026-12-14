using System.Text.Json.Nodes;
using Npgsql;
using Transaction.Domain;

namespace Transaction.Integration.Tests;

/// <summary>
/// Task T3.11 theo hợp đồng T3.C3 (đề xuất của tài liệu): current_certificate_id (shared V005, QT-F15a), dòng heir người lập
/// hồ sơ lấy họ tên từ identity-service (QT-C2a), trường sửa được trên dòng bên (QT-C9f), thứ tự kiểm POST /cases thừa kế,
/// allowed-case-types (QT-ATC6), cờ high_value theo giá trị QT-AC14, bên nộp trên thông báo thuế (docs/05 5.7a).
/// HTTP thật, CSDL thật, hệ thống ngoài qua giả lập. Mọi số liệu là DỮ LIỆU GIẢ LẬP.
/// </summary>
public sealed partial class T34OtherCaseTypesTests
{
    [Fact]
    public async Task CreateCase_RecordsCurrentCertificate_Immutable()
    {
        var d = await DraftAsync("lease", Citizen("lessee"));
        var caseId = Guid.Parse(d.Id);
        Assert.Equal(d.Parcel.Info.Certificates[0].Id, await fixture.ScalarAsync<Guid>(
            "SELECT current_certificate_id FROM shared.transaction_case WHERE id = @id", ("id", caseId)));

        // trg_case_current_certificate_immutable_upd: đã ghi thì không đổi, không xoá.
        var change = await Assert.ThrowsAnyAsync<PostgresException>(() => fixture.ExecuteAsync(
            "UPDATE shared.transaction_case SET current_certificate_id = NULL WHERE id = @id", ("id", caseId)));
        Assert.Contains("current_certificate_id", change.MessageText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateCase_TwoIssuedCertificates_NullColumn_SkipsSameAsCurrent()
    {
        var owner = NewCitizen();
        var parcel = await fixture.NewParcelAsync(Seed.UnitTa, owner);
        var old = parcel.Info.Certificates[0].Id;
        fixture.Parcels.IssueCertificate(parcel.Info.Id, issuedDate: new DateOnly(2018, 1, 1));
        var d = await DraftAsync("gift", Citizen("donee", relation: "con"), price: 800_000_000, owner: owner, parcel: parcel);
        Assert.Null(await fixture.ScalarAsync<Guid?>(
            "SELECT current_certificate_id FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(d.Id))));

        var (code, _) = await SubmitAndApproveAsync(d);
        await NotarizeAsync(d, code);
        Assert.True(await ProcessAsync("case.state_changed", StateChanged(d.Id, code)));
        Assert.True(await ProcessAsync("tax.notice_received", WaivedNotice(d.Id, code, "donee")));
        // Cột null: bỏ kiểm same_as_current (QT-F15a), giấy issued của chính thửa được nhận.
        await RegisterAndCompleteAsync(d, certificate: old, caseType: "gift");
    }

    [Fact]
    public async Task Inheritance_CreatorHeir_WithoutVneidData_IsUnavailable_NoDraft()
    {
        var heir = NewCitizen();
        fixture.Citizens.NationalIds[heir] = FakeCitizens.NewNationalId();
        fixture.Citizens.NoVneidData[heir] = true;
        var decedentId = FakeCitizens.NewNationalId();
        var parcel = await fixture.NewParcelAsync(Seed.UnitTa, NewCitizen(), ownerNationalId: decedentId);
        var r = await Api.SendAsync(fixture.Citizen(heir), HttpMethod.Post, "/api/v1/cases",
            new JsonObject { ["parcel_code"] = parcel.Info.ParcelCode, ["case_type"] = "inheritance", ["decedent_national_id"] = decedentId }, idempotent: true);
        Assert.Equal(502, r.Status);
        OpenApiContract.AssertError(r.Body, "INTEGRATION_UNAVAILABLE");
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM shared.transaction_case WHERE parcel_id = @p", ("p", parcel.Info.Id)));
    }

    [Fact]
    public async Task Inheritance_CreateOrder_Body_Then_Decedent_Then_Tradable_Then_Matrix()
    {
        var owner = NewCitizen();
        var ownerNationalId = FakeCitizens.NewNationalId();
        var parcel = await fixture.NewParcelAsync(Seed.UnitTa, owner, ownerNationalId: ownerNationalId);
        var heir = NewCitizen();
        fixture.Citizens.NationalIds[heir] = FakeCitizens.NewNationalId();
        var client = fixture.Citizen(heir);
        async Task<ApiResponse> Create(string decedent) => await Api.SendAsync(client, HttpMethod.Post, "/api/v1/cases",
            new JsonObject { ["parcel_code"] = parcel.Info.ParcelCode, ["case_type"] = "inheritance", ["decedent_national_id"] = decedent }, idempotent: true);

        // Thửa bị khoá: người không khớp vẫn chỉ nhận 403 (không đọc được trade_status); thân sai vẫn 400 trước.
        var tradable = parcel.Info;
        parcel.Info = tradable with { TradeStatus = ParcelTradeStatus.Locked };
        Assert.Equal(400, (await Create("123")).Status);
        var stranger = await Create(FakeCitizens.NewNationalId());
        Assert.Equal(403, stranger.Status);
        Assert.DoesNotContain("trade_status", stranger.Body, StringComparison.Ordinal);
        var locked = await Create(ownerNationalId);
        Assert.Equal(422, locked.Status);
        OpenApiContract.AssertError(locked.Body, "PARCEL_NOT_TRADABLE");
        parcel.Info = tradable;

        // QT-ATC6: người thừa kế không đứng tên thửa nên allowed-case-types trả 403.
        Assert.Equal(403, (await Api.GetAsync(client, $"/api/v1/me/parcels/{parcel.Info.ParcelCode}/allowed-case-types")).Status);

        // Hồ sơ tặng cho đang mở trên thửa: thừa kế loại trừ mọi hình thức khác (ma trận), 422 sau khi đối chiếu khớp.
        var gift = await DraftAsync("gift", Citizen("donee", nationalId: fixture.Citizens.NationalIds[heir]), price: 800_000_000, owner: owner, parcel: parcel);
        var submitted = await SubmitAsync(gift);
        Assert.True(submitted.Status == 200, submitted.Body);
        var giftCode = await fixture.ScalarAsync<string>("SELECT case_code FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(gift.Id)));

        var strangerAgain = await Create(FakeCitizens.NewNationalId());
        Assert.Equal(403, strangerAgain.Status);
        Assert.DoesNotContain(giftCode!, strangerAgain.Body, StringComparison.Ordinal);

        // Người gọi là bên nhận tặng cho của hồ sơ chặn (gắn qua băm số định danh, QT-C19): thấy mã hồ sơ (QT-ATC3).
        var party = await Create(ownerNationalId);
        Assert.Equal(422, party.Status);
        OpenApiContract.AssertError(party.Body, "CASE_TYPE_INCOMPATIBLE");
        Assert.Contains(giftCode!, party.Body, StringComparison.Ordinal);

        // Người thừa kế khác, không là bên của hồ sơ chặn: 422 không kèm mã hồ sơ.
        var other = NewCitizen();
        fixture.Citizens.NationalIds[other] = FakeCitizens.NewNationalId();
        var hidden = await Api.SendAsync(fixture.Citizen(other), HttpMethod.Post, "/api/v1/cases",
            new JsonObject { ["parcel_code"] = parcel.Info.ParcelCode, ["case_type"] = "inheritance", ["decedent_national_id"] = ownerNationalId }, idempotent: true);
        Assert.Equal(422, hidden.Status);
        OpenApiContract.AssertError(hidden.Body, "CASE_TYPE_INCOMPATIBLE");
        Assert.DoesNotContain(giftCode!, hidden.Body, StringComparison.Ordinal);
        Assert.Equal(0L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM shared.transaction_case WHERE parcel_id = @p AND case_type = 'inheritance'", ("p", parcel.Info.Id)));
    }

    [Fact]
    public async Task Inheritance_PatchPartyRules_CreatorHeirAndDecedent()
    {
        var d = await DraftAsync("inheritance", null, parties: new JsonArray(Me("heir", sharePct: 100, relation: "con")));
        var detail = await Api.GetAsync(fixture.Citizen(d.Owner), "/api/v1/cases/" + d.Id);
        var parties = detail.Data["parties"]!.AsArray();
        var mine = parties.Single(x => x!["is_me"]!.GetValue<bool>())!["id"]!.GetValue<string>();
        var decedent = parties.Single(x => x!["role"]!.GetValue<string>() == "decedent")!["id"]!.GetValue<string>();

        async Task<ApiResponse> Patch(params JsonObject[] rows) => await Api.SendAsync(fixture.Citizen(d.Owner), HttpMethod.Patch, "/api/v1/cases/" + d.Id,
            new JsonObject { ["parties"] = new JsonArray([.. rows]) }, ifMatch: await CitizenVersionAsync(d));
        static JsonObject Row(string id, string role, params (string Key, JsonNode? Value)[] fields)
        {
            var o = new JsonObject { ["id"] = id, ["role"] = role, ["party_kind"] = "citizen" };
            foreach (var (k, v) in fields)
            {
                o[k] = v;
            }

            return o;
        }

        // Dòng heir của người lập hồ sơ: họ tên, số định danh, trường tổ chức là immutable.
        foreach (var (key, value) in new (string, JsonNode?)[] { ("full_name", "Tên Khác"), ("national_id", FakeCitizens.NewNationalId()), ("tax_code", "0300000009") })
        {
            var r = await Patch(Row(mine, "heir", (key, value)));
            Assert.Equal(400, r.Status);
            Assert.Contains($"\"field\":\"parties[0].{key}\"", r.Body, StringComparison.Ordinal);
            Assert.Contains("\"issue\":\"immutable\"", r.Body, StringComparison.Ordinal);
        }

        // Sửa được phần nhận, quan hệ, resides_abroad.
        var ok = await Patch(Row(mine, "heir", ("share_pct", 100), ("relation_to_subject", "vợ"), ("resides_abroad", true)));
        Assert.True(ok.Status == 200, ok.Body);
        Assert.Equal(FakeCitizens.FullNameOf(d.Owner), await fixture.ScalarAsync<string>(
            "SELECT full_name FROM transaction.case_party WHERE id = @id", ("id", Guid.Parse(mine))));

        // Dòng decedent gửi kèm trường: decedent_managed_by_system; chỉ id, role, party_kind thì được.
        var touched = await Patch(Row(decedent, "decedent", ("share_pct", 10)));
        Assert.Equal(400, touched.Status);
        Assert.Contains("decedent_managed_by_system", touched.Body, StringComparison.Ordinal);
        Assert.True((await Patch(Row(decedent, "decedent"), Row(mine, "heir"))).Status == 200);

        // Vắng cả hai dòng: giữ nguyên, kể cả khi inheritance-detail trỏ tới decedent (không party_referenced).
        Assert.Equal(200, (await PutDetailAsync(d, "inheritance-detail", InheritanceBody(decedent))).Status);
        var empty = await Patch();
        Assert.True(empty.Status == 200, empty.Body);
        Assert.Equal(2L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.case_party WHERE case_id = @id", ("id", Guid.Parse(d.Id))));
    }

    [Fact]
    public async Task Patch_OrganizationFieldOnIndividualRow_IsImmutable()
    {
        var d = await DraftAsync("lease", Citizen("lessee"));
        var lessee = await PartyIdAsync(d, "lessee");
        var r = await Api.SendAsync(fixture.Citizen(d.Owner), HttpMethod.Patch, "/api/v1/cases/" + d.Id, new JsonObject
        {
            ["parties"] = new JsonArray(new JsonObject { ["id"] = lessee, ["role"] = "lessee", ["party_kind"] = "citizen", ["head_office_address"] = "Địa chỉ giả lập" }),
        }, ifMatch: await CitizenVersionAsync(d));
        Assert.Equal(400, r.Status);
        Assert.Contains("\"field\":\"parties[0].head_office_address\"", r.Body, StringComparison.Ordinal);
        Assert.Contains("\"issue\":\"immutable\"", r.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HighValueFlag_UsesTransactionValue_SecuredAmount()
    {
        var d = await DraftAsync("mortgage", Organization("mortgagee", "0300000011"));
        var body = MortgageBody(await PartyIdAsync(d, "mortgagee"));
        body["secured_amount_vnd"] = 12_000_000_000;
        var put = await PutDetailAsync(d, "mortgage-detail", body);
        Assert.True(put.Status == 200, put.Body);
        var submitted = await SubmitAsync(d);
        Assert.True(submitted.Status == 200, submitted.Body);

        // QT-AC14 (T3.C3): cờ high_value theo số tiền được bảo đảm, không theo giá khai (thế chấp không có giá khai).
        var detected = await fixture.ScalarAsync<string>(
            "SELECT detected_value::text FROM transaction.case_risk_flag WHERE case_id = @id AND flag_code = 'high_value'", ("id", Guid.Parse(d.Id)));
        var value = JsonNode.Parse(detected!)!;
        Assert.Equal(12_000_000_000, value["transaction_value_vnd"]!.GetValue<long>());
        Assert.Equal("secured_amount", value["transaction_value_basis"]!.GetValue<string>());
        var e = await Wait.ForEventAsync(fixture.Events, "case.risk_flagged", p => Wait.IsCase(p, d.Id) && p["flag_code"]?.GetValue<string>() == "high_value");
        EventSchemas.AssertValid(e);
        Assert.Equal("secured_amount", EventSchemas.Payload(e)["detected_value"]!["transaction_value_basis"]!.GetValue<string>());
    }

    [Fact]
    public async Task TaxNotice_RoleWithoutParty_NoFeeItem_InternalNote()
    {
        var d = await DraftAsync("gift", Citizen("donee", relation: "con"), price: 800_000_000);
        var (code, _) = await SubmitAndApproveAsync(d);
        await NotarizeAsync(d, code);
        Assert.True(await ProcessAsync("tax.notice_received", WaivedNotice(d.Id, code, "transferee")));
        var caseId = Guid.Parse(d.Id);
        Assert.Equal(0L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.fee_item WHERE case_id = @id AND determined_by = 'tax_office'", ("id", caseId)));
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            """
            SELECT count(*) FROM transaction.case_state_history
            WHERE case_id = @id AND is_internal_note AND NOT visible_to_citizen AND reason_text LIKE '%bên nộp không có trong hồ sơ%'
            """, ("id", caseId)));
    }
}
