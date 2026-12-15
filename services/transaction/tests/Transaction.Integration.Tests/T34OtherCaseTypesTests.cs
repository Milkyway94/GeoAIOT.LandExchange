using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Transaction.Infrastructure.Messaging;

namespace Transaction.Integration.Tests;

/// <summary>
/// Task T3.4: thế chấp, tặng cho, thừa kế, cho thuê đi đủ 7 bước (không tin rao bán, không đặt cọc, BR-088/BR-089). HTTP thật,
/// CSDL thật (svc_transaction), hệ thống ngoài qua giả lập. Mọi số tiền, số định danh là DỮ LIỆU GIẢ LẬP.
/// </summary>
public sealed partial class T34OtherCaseTypesTests(ServiceFixture fixture)
{
    private static readonly Guid Officer = FakeOfficerAccess.OfficerTaAllTypes;

    private sealed record Draft(string Id, Guid Owner, FakeParcels.Entry Parcel);

    [Fact]
    public async Task Mortgage_SevenSteps_NoListingNoEscrow_CompletedWithoutCertificate()
    {
        var d = await DraftAsync("mortgage",
            Organization("mortgagee", "0300000000"));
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

        // QT-MD5: trường chỉ đọc gửi lên bị bỏ qua, liệt kê ở meta.ignored_fields; QT-MD7: chi nhánh, mục đích vay.
        var body = MortgageBody(mortgagee);
        body["registration_no"] = "TU-KHAI-GL";
        body["credit_institution_branch"] = "Chi nhánh Ninh Kiều (giả lập)";
        body["loan_purpose"] = "housing";
        var put = await PutDetailAsync(d, "mortgage-detail", body);
        Assert.True(put.Status == 200, put.Body);
        OpenApiContract.AssertResponse("/cases/{id}/mortgage-detail", "put", 200, put.Body);
        Assert.Equal(1_000_000_000, put.Data["secured_amount_vnd"]!.GetValue<long>());
        Assert.Null(put.Data["registered_at"]);
        Assert.Null(put.Data["registration_no"]);
        Assert.Equal("housing", put.Data["loan_purpose"]!.GetValue<string>());
        Assert.Equal("Chi nhánh Ninh Kiều (giả lập)", put.Data["credit_institution_branch"]!.GetValue<string>());
        Assert.Equal(["registration_no"], put.Meta!["ignored_fields"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal(400, (await PutDetailAsync(d, "mortgage-detail", With(MortgageBody(mortgagee), "loan_purpose", "speculation"))).Status);

        // Bên nhận thế chấp là tổ chức: trường của tổ chức trả về; dòng *-detail trỏ tới không xoá được qua PATCH (QT-C9f).
        var party = await PartyAsync(d, "mortgagee");
        Assert.Equal("0300000000", party["tax_code"]!.GetValue<string>());
        Assert.Equal("Ngân hàng Giả Lập", party["full_name"]!.GetValue<string>());
        var drop = await Api.SendAsync(fixture.Citizen(d.Owner), HttpMethod.Patch, "/api/v1/cases/" + d.Id,
            new JsonObject { ["parties"] = new JsonArray() }, ifMatch: await CitizenVersionAsync(d));
        Assert.Equal(400, drop.Status);
        Assert.Contains("party_referenced", drop.Body, StringComparison.Ordinal);

        // Hình thức khác không khai được bảng của hình thức này.
        var wrongType = await PutDetailAsync(d, "lease-detail", LeaseBody(mortgagee, "2027-12-31"));
        Assert.Equal(400, wrongType.Status);

        await AssertDetailInCaseAsync(d, "mortgage_detail");
        var estimate = await Api.GetAsync(fixture.Citizen(d.Owner), $"/api/v1/cases/{d.Id}/fee-estimate");
        Assert.True(estimate.Status == 200, estimate.Body);
        OpenApiContract.AssertResponse("/cases/{id}/fee-estimate", "get", 200, estimate.Body);
        // Không thuế, không lệ phí trước bạ; phí đăng ký thế chấp chưa có mức (CẦN CHỐT: T3.4-FEE-MORTGAGE-REG).
        Assert.DoesNotContain(estimate.Data["items"]!.AsArray(), i => i!["fee_type"]!.GetValue<string>() is "personal_income_tax" or "registration_fee");

        var (code, approve) = await SubmitAndApproveAsync(d);
        // QT-AC14: giá trị so ngưỡng duyệt hai cấp của thế chấp là số tiền được bảo đảm.
        Assert.Equal("secured_amount", approve["transaction_value_basis"]!.GetValue<string>());
        Assert.Equal(1_000_000_000, approve["transaction_value_vnd"]!.GetValue<long>());
        await NotarizeAsync(d, code);
        await RegisterAndCompleteAsync(d, certificate: null, caseType: "mortgage");
        Assert.NotNull(await fixture.ScalarAsync<DateTime?>("SELECT registered_at FROM transaction.case_mortgage_detail WHERE case_id = @id", ("id", Guid.Parse(d.Id))));
        Assert.Equal("DKTC-GL-" + code, await fixture.ScalarAsync<string>("SELECT registration_no FROM transaction.case_mortgage_detail WHERE case_id = @id", ("id", Guid.Parse(d.Id))));
    }

    [Fact]
    public async Task Lease_SevenSteps_CompletedWithoutCertificate()
    {
        var d = await DraftAsync("lease", Citizen("lessee"));
        var lessee = await PartyIdAsync(d, "lessee");
        var semiannual = await PutDetailAsync(d, "lease-detail", With(With(LeaseBody(lessee, "2031-12-31"), "rent_cycle", "semiannual"), "land_use_purpose", "Trồng cây ăn trái (giả lập)"));
        Assert.True(semiannual.Status == 200, semiannual.Body);
        Assert.Equal("semiannual", semiannual.Data["rent_cycle"]!.GetValue<string>());
        Assert.Equal("Trồng cây ăn trái (giả lập)", semiannual.Data["land_use_purpose"]!.GetValue<string>());
        Assert.Empty(semiannual.Meta!["ignored_fields"]!.AsArray());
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

        var (code, approve) = await SubmitAndApproveAsync(d);
        // QT-AC14: tổng tiền thuê 5 năm (2027-01-01 đến 2031-12-31, theo năm, kỳ lẻ tính tròn).
        Assert.Equal("total_rent", approve["transaction_value_basis"]!.GetValue<string>());
        Assert.Equal(600_000_000, approve["transaction_value_vnd"]!.GetValue<long>());

        // QT-LD5: allowed-case-types trả lease_to của hồ sơ cho thuê đang mở.
        var allowed = await Api.GetAsync(fixture.Citizen(d.Owner), $"/api/v1/me/parcels/{d.Parcel.Info.ParcelCode}/allowed-case-types");
        Assert.True(allowed.Status == 200, allowed.Body);
        Assert.Equal("2031-12-31", allowed.Data["open_cases"]!.AsArray().Single()!["lease_to"]!.GetValue<string>());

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

        var (code, approve) = await SubmitAndApproveAsync(d);
        Assert.Equal("declared_price", approve["transaction_value_basis"]!.GetValue<string>());
        await NotarizeAsync(d, code);
        Assert.True(await ProcessAsync("case.state_changed", StateChanged(d.Id, code)));
        var declaration = Assert.Single(fixture.Treasury.Declarations.Values, x => x.CaseCode == code);
        Assert.Equal(800_000_000, declaration.DeclaredPriceVnd);
        Assert.Equal(d.Id, declaration.CaseId);
        // Bên trên tờ khai mang vai thật (donor, donee), không còn transferor/transferee.
        Assert.Equal(["Donee", "Donor"], declaration.Parties.Select(x => x.Role.ToString()).Order(StringComparer.Ordinal));
        Assert.True(await ProcessAsync("tax.notice_received", WaivedNotice(d.Id, code, "donee")));
        // Giả lập thuế trả payer_role theo case_type (docs/05 5.7a, T3.C3): tặng cho cả hai khoản là donee.
        Assert.Equal(2L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.fee_item WHERE case_id = @id AND determined_by = 'tax_office' AND payer_role = 'donee'", ("id", Guid.Parse(d.Id))));
        await RegisterAndCompleteAsync(d, certificate: fixture.Parcels.IssueCertificate(d.Parcel.Info.Id), caseType: "gift");
    }

    [Fact]
    public async Task Inheritance_ByHeir_TwoUnlinkedHeirs_OwnShareById_SevenSteps()
    {
        // QT-C2a: người lập hồ sơ là người thừa kế, khai số định danh người để lại di sản; hệ thống tự tạo dòng decedent và heir.
        // Hai người thừa kế khác chưa đăng nhập sàn (citizen_id rỗng) ghi được cùng lúc (transaction V009, uq_case_party_nid).
        var d = await DraftAsync("inheritance", null, parties: new JsonArray(
            Me("heir", sharePct: 40, relation: "con"),
            Citizen("heir", sharePct: 30, relation: "con"),
            Citizen("heir", sharePct: 30, relation: "con")));
        var caseId = Guid.Parse(d.Id);
        Assert.Equal(3L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.case_party WHERE case_id = @id AND role = 'heir'", ("id", caseId)));
        Assert.Equal(2L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.case_party WHERE case_id = @id AND role = 'heir' AND citizen_id IS NULL", ("id", caseId)));
        Assert.Equal(d.Owner, await fixture.ScalarAsync<Guid>(
            "SELECT citizen_id FROM transaction.case_party WHERE case_id = @id AND role = 'heir' AND citizen_link_method = 'creator'", ("id", caseId)));
        var detail = await Api.GetAsync(fixture.Citizen(d.Owner), "/api/v1/cases/" + d.Id);
        OpenApiContract.AssertResponse("/cases/{id}", "get", 200, detail.Body);
        var parties = detail.Data["parties"]!.AsArray();
        var mine = Assert.Single(parties, x => x!["is_me"]!.GetValue<bool>());
        Assert.Equal("heir", mine!["role"]!.GetValue<string>());
        // T3.C3 (QT-C2a): họ tên, số che của người lập hồ sơ lấy từ identity-service, không ghi nhãn chờ xác minh.
        Assert.Equal(FakeCitizens.FullNameOf(d.Owner), mine["full_name"]!.GetValue<string>());
        Assert.Equal(FakeCitizens.MaskOf(fixture.Citizens.NationalIds[d.Owner]), mine["national_id_masked"]!.GetValue<string>());
        Assert.Equal(40m, mine["share_pct"]!.GetValue<decimal>());
        var decedent = Assert.Single(parties, x => x!["role"]!.GetValue<string>() == "decedent");
        Assert.Equal("Nguyễn Văn Giả Lập", decedent!["full_name"]!.GetValue<string>());
        Assert.False(decedent["is_me"]!.GetValue<bool>());

        // Cùng người hai dòng cùng vai: chỉ mục uq_case_party_nid chặn, 409.
        var dup = Citizen("heir", sharePct: 10);
        var duplicate = await Api.SendAsync(fixture.Citizen(d.Owner), HttpMethod.Patch, "/api/v1/cases/" + d.Id, new JsonObject
        {
            ["parties"] = new JsonArray([.. KeepAll(parties), dup, dup.DeepClone()]),
        }, ifMatch: await CitizenVersionAsync(d));
        Assert.Equal(409, duplicate.Status);

        var put = await PutDetailAsync(d, "inheritance-detail", With(With(InheritanceBody(decedent["id"]!.GetValue<string>()),
            "decedent_died_on", "2026-10-02"), "decedent_last_residence_text", "Phường Tân An, thành phố Cần Thơ (giả lập)"));
        Assert.True(put.Status == 200, put.Body);
        OpenApiContract.AssertResponse("/cases/{id}/inheritance-detail", "put", 200, put.Body);
        Assert.Equal(100m, put.Data["heir_share_total"]!.GetValue<decimal>());
        Assert.Equal("2026-10-02", put.Data["decedent_died_on"]!.GetValue<string>());

        // QT-ID4b: đổi sang chia theo diện tích khi các dòng heir đang khai tỷ lệ.
        var mode = await PutDetailAsync(d, "inheritance-detail", With(InheritanceBody(decedent["id"]!.GetValue<string>()), "share_mode", "area"));
        Assert.Equal(400, mode.Status);
        OpenApiContract.AssertError(mode.Body, "VALIDATION_FAILED");

        var (code, approve) = await SubmitAndApproveAsync(d);
        // QT-AC14: thừa kế không khai giá thì so ngưỡng bằng giá tham chiếu.
        Assert.Equal("reference_price", approve["transaction_value_basis"]!.GetValue<string>());
        await NotarizeAsync(d, code);
        // CC-211 (tax_service.proto, T3.C2): không khai giá vẫn gửi tờ khai, giá khai 0, kèm giá tham chiếu và case_id.
        Assert.True(await ProcessAsync("case.state_changed", StateChanged(d.Id, code)));
        var declaration = Assert.Single(fixture.Treasury.Declarations.Values, x => x.CaseCode == code);
        Assert.Equal(0, declaration.DeclaredPriceVnd);
        Assert.True(declaration.ReferencePriceVnd > 0);
        Assert.Equal(d.Id, declaration.CaseId);
        Assert.Equal(3, declaration.Parties.Count);
        Assert.All(declaration.Parties, x => Assert.Equal("Heir", x.Role.ToString()));
        Assert.True(await ProcessAsync("tax.notice_received", WaivedNotice(d.Id, code, "heir")));
        // docs/05 5.7a (T3.C3): khoản vai heir gán cho dòng heir của người lập hồ sơ.
        Assert.Equal(2L, await fixture.ScalarAsync<long>(
            """
            SELECT count(*) FROM transaction.fee_item f JOIN transaction.case_party p ON p.id = f.payer_party_id
            WHERE f.case_id = @id AND f.determined_by = 'tax_office' AND f.payer_role = 'heir'
              AND p.citizen_link_method = 'creator' AND p.citizen_id = @c
            """, ("id", caseId), ("c", d.Owner)));
        await RegisterAndCompleteAsync(d, certificate: fixture.Parcels.IssueCertificate(d.Parcel.Info.Id), caseType: "inheritance");
    }

    [Fact]
    public async Task Inheritance_DecedentNationalId_Rules()
    {
        var heir = NewCitizen();
        fixture.Citizens.NationalIds[heir] = FakeCitizens.NewNationalId();
        var decedentId = FakeCitizens.NewNationalId();
        var parcel = await fixture.NewParcelAsync(Seed.UnitTa, NewCitizen(), ownerNationalId: decedentId);
        var client = fixture.Citizen(heir);
        async Task<ApiResponse> Create(JsonObject body) => await Api.SendAsync(client, HttpMethod.Post, "/api/v1/cases", body, idempotent: true);

        // Thiếu: 400; gửi kèm hình thức khác: 400.
        Assert.Equal(400, (await Create(new JsonObject { ["parcel_code"] = parcel.Info.ParcelCode, ["case_type"] = "inheritance" })).Status);
        Assert.Equal(400, (await Create(new JsonObject { ["parcel_code"] = parcel.Info.ParcelCode, ["case_type"] = "transfer", ["decedent_national_id"] = decedentId })).Status);
        // Không khớp chủ sử dụng đang đứng tên: 403 không kèm details, không tạo nháp.
        var wrong = await Create(new JsonObject { ["parcel_code"] = parcel.Info.ParcelCode, ["case_type"] = "inheritance", ["decedent_national_id"] = FakeCitizens.NewNationalId() });
        Assert.Equal(403, wrong.Status);
        OpenApiContract.AssertError(wrong.Body, "PERMISSION_DENIED");
        Assert.DoesNotContain("details\":[{", wrong.Body, StringComparison.Ordinal);
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM shared.transaction_case WHERE parcel_id = @p", ("p", parcel.Info.Id)));
        // Người thừa kế không phải chủ sử dụng: hình thức khác vẫn 403 (QT-C2).
        Assert.Equal(403, (await Create(new JsonObject { ["parcel_code"] = parcel.Info.ParcelCode, ["case_type"] = "gift" })).Status);

        var ok = await Create(new JsonObject { ["parcel_code"] = parcel.Info.ParcelCode, ["case_type"] = "inheritance", ["decedent_national_id"] = decedentId });
        Assert.True(ok.Status == 201, ok.Body);
        Assert.DoesNotContain(decedentId, ok.Body, StringComparison.Ordinal);

        // Dòng decedent không xoá, không khai thêm được; đổi hình thức khỏi thừa kế bị chặn.
        var id = ok.Data["id"]!.GetValue<string>();
        var addDecedent = await Api.SendAsync(client, HttpMethod.Patch, "/api/v1/cases/" + id,
            new JsonObject { ["parties"] = new JsonArray(Citizen("decedent")) }, ifMatch: ok.Version);
        Assert.Equal(400, addDecedent.Status);
        var empty = await Api.SendAsync(client, HttpMethod.Patch, "/api/v1/cases/" + id, new JsonObject { ["parties"] = new JsonArray() }, ifMatch: ok.Version);
        Assert.True(empty.Status == 200, empty.Body);
        Assert.Equal(2L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.case_party WHERE case_id = @id", ("id", Guid.Parse(id))));
        var toGift = await Api.SendAsync(client, HttpMethod.Patch, "/api/v1/cases/" + id, new JsonObject { ["case_type"] = "gift" },
            ifMatch: await fixture.ScalarAsync<int>("SELECT version FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(id))));
        Assert.Equal(400, toGift.Status);
    }

    [Fact]
    public async Task Inheritance_ShareTotalNot100_IsBlockedAtApi()
    {
        var d = await DraftAsync("inheritance", null, parties: new JsonArray(
            Me("heir", sharePct: 60),
            Citizen("heir", sharePct: 30)));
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
        var d = await DraftAsync("inheritance", null, parties: new JsonArray(
            Me("heir", sharePct: 50),
            Citizen("heir", sharePct: 50)));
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
    public async Task Mortgage_WithoutDetail_CannotSubmit()
    {
        var d = await DraftAsync("mortgage",
            Organization("mortgagee", "0300000001"));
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

    /// <summary>
    /// Hồ sơ nháp. Thừa kế (QT-C2a): thửa đứng tên người để lại di sản, người lập hồ sơ là người thừa kế khai số định danh
    /// người để lại di sản; phần tử parties có "id" = "$me" được thay bằng id dòng heir của người lập hồ sơ (QT-C9f).
    /// </summary>
    private async Task<Draft> DraftAsync(string caseType, JsonObject? party, long? price = null, Guid? owner = null, FakeParcels.Entry? parcel = null,
        JsonArray? parties = null, int expectPatch = 200)
    {
        var inheritance = caseType == "inheritance";
        var citizen = owner ?? NewCitizen();
        fixture.Citizens.NationalIds[citizen] = FakeCitizens.NewNationalId();
        var decedentNationalId = FakeCitizens.NewNationalId();
        parcel ??= inheritance
            ? await fixture.NewParcelAsync(Seed.UnitTa, NewCitizen(), ownerNationalId: decedentNationalId)
            : await fixture.NewParcelAsync(Seed.UnitTa, citizen, ownerNationalId: fixture.Citizens.NationalIds[citizen]);
        var client = fixture.Citizen(citizen);
        var create = new JsonObject { ["parcel_code"] = parcel.Info.ParcelCode, ["case_type"] = caseType };
        if (inheritance)
        {
            create["decedent_national_id"] = decedentNationalId;
        }

        var created = await Api.SendAsync(client, HttpMethod.Post, "/api/v1/cases", create, idempotent: true);
        Assert.True(created.Status == 201, created.Body);
        OpenApiContract.AssertResponse("/cases", "post", 201, created.Body);
        Assert.False(created.Data["publish_listing"]?.GetValue<bool>() ?? false);
        var id = created.Data["id"]!.GetValue<string>();
        var list = parties ?? new JsonArray(party!);
        foreach (var item in list.OfType<JsonObject>().Where(x => x["id"]?.GetValue<string>() == "$me"))
        {
            item["id"] = created.Data["parties"]!.AsArray().Single(x => x!["is_me"]!.GetValue<bool>())!["id"]!.GetValue<string>();
        }

        var body = new JsonObject { ["parties"] = list };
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

    private async Task<JsonObject> PartyAsync(Draft d, string role)
    {
        var detail = await Api.GetAsync(fixture.Citizen(d.Owner), "/api/v1/cases/" + d.Id);
        Assert.True(detail.Status == 200, detail.Body);
        return detail.Data["parties"]!.AsArray().First(p => p!["role"]!.GetValue<string>() == role)!.AsObject();
    }

    // Giữ mọi dòng hiện có theo id (QT-C9f).
    private static JsonNode[] KeepAll(JsonArray parties) =>
        [.. parties.Select(p => (JsonNode)new JsonObject
        {
            ["id"] = p!["id"]!.GetValue<string>(),
            ["role"] = p["role"]!.GetValue<string>(),
            ["party_kind"] = p["party_kind"]!.GetValue<string>(),
        })];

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

    /// <summary>Bước 1–3: gửi, tiếp nhận, nhận thẩm tra, duyệt; không sinh tin rao bán (BR-088). Trả mã hồ sơ và kết quả duyệt.</summary>
    private async Task<(string Code, JsonObject Approve)> SubmitAndApproveAsync(Draft d)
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
        return ((await fixture.ScalarAsync<string>("SELECT case_code FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(d.Id))))!, approve.Data.AsObject());
    }

    /// <summary>Bước 6: kết quả công chứng về qua sự kiện; hồ sơ không qua deposit_held (BR-089).</summary>
    private async Task NotarizeAsync(Draft d, string code)
    {
        Assert.True(await ProcessAsync("notary.result_received", NotaryEvent(code)), "notary.result_received không được xử lý");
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
        await AssertScheduleFeesAsync(d, caseType);

        // QT-F15: sai cách dùng new_certificate_id theo hình thức thì từ chối.
        var wrong = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{d.Id}/complete-registration", new JsonObject
        {
            ["new_certificate_id"] = certificate is null ? Guid.NewGuid().ToString("D") : null,
            ["signature"] = Api.Signature(),
        }, ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, d.Id), idempotent: true);
        Assert.Equal(400, wrong.Status);
        Assert.Equal("registering", await StateAsync(d.Id));

        var completeBody = new JsonObject
        {
            ["new_certificate_id"] = certificate?.ToString("D"),
            ["signature"] = Api.Signature(),
        };
        if (caseType == "mortgage")
        {
            // QT-F15: thế chấp bắt buộc registration_no.
            var missing = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{d.Id}/complete-registration", completeBody.DeepClone().AsObject(),
                ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, d.Id), idempotent: true);
            Assert.Equal(400, missing.Status);
            Assert.Contains("registration_no", missing.Body, StringComparison.Ordinal);
            completeBody["registration_no"] = "DKTC-GL-" + await fixture.ScalarAsync<string>("SELECT case_code FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(d.Id)));
        }

        var completed = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{d.Id}/complete-registration", completeBody,
            ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, d.Id), idempotent: true);
        Assert.True(completed.Status == 200, completed.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}/complete-registration", "post", 200, completed.Body);
        Assert.Equal("completed", completed.Data["state"]!.GetValue<string>());

        // Task T4.5 (hợp đồng T4.C1, QT-RT8): CaseAccessService trả completed_at và decision_issued_at từ case_state_history.
        var access = await T45Tests.AccessContextAsync(fixture, d.Id);
        Assert.NotNull(access.CompletedAt);
        Assert.NotNull(access.DecisionIssuedAt);
        Assert.True(access.DecisionIssuedAt.ToDateTimeOffset() <= access.CompletedAt.ToDateTimeOffset(),
            $"decision_issued_at {access.DecisionIssuedAt} sau completed_at {access.CompletedAt}");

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

    /// <summary>
    /// BR-090, QT-F14: khi sang registering hệ thống sinh khoản phí theo mức HĐND (giả lập: phí đăng ký biến động 350.000,
    /// phí đăng ký thế chấp 90.000, phí thẩm định null nên không sinh và ghi lịch sử nội bộ). Bên nộp là bên có quyền sử
    /// dụng đất, thừa kế là người thừa kế lập hồ sơ. Sau đó đánh dấu đã thu (giả lập luồng nộp đã kiểm ở T3.2).
    /// </summary>
    private async Task AssertScheduleFeesAsync(Draft d, string caseType)
    {
        var caseId = Guid.Parse(d.Id);
        var (feeType, amount, payer) = caseType switch
        {
            "mortgage" => ("mortgage_registration_fee", 90_000L, "mortgagor"),
            "gift" => ("change_registration_fee", 350_000L, "donor"),
            "inheritance" => ("change_registration_fee", 350_000L, "heir"),
            _ => ("change_registration_fee", 350_000L, "lessor"),
        };
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            """
            SELECT count(*) FROM transaction.fee_item f JOIN transaction.case_party p ON p.id = f.payer_party_id
            WHERE f.case_id = @id AND f.determined_by = 'platform_schedule' AND f.fee_type::text = @t AND f.amount_vnd = @a
              AND f.payer_role::text = @r AND p.role::text = @r AND p.citizen_id = @c
            """, ("id", caseId), ("t", feeType), ("a", amount), ("r", payer), ("c", d.Owner)));
        Assert.Equal(0L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.fee_item WHERE case_id = @id AND fee_type = 'appraisal_fee'", ("id", caseId)));
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.case_state_history WHERE case_id = @id AND is_internal_note AND reason_text LIKE 'Chưa có mức phí theo nghị quyết%'", ("id", caseId)));
        await fixture.ExecuteAsync(
            "UPDATE transaction.fee_item SET status = 'paid', paid_at = now() WHERE case_id = @id AND determined_by = 'platform_schedule'", ("id", caseId));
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

    // Dòng của chính người lập hồ sơ, gửi kèm id (thay "$me" trong DraftAsync).
    private static JsonObject Me(string role, decimal? sharePct = null, string? relation = null)
    {
        var p = new JsonObject { ["id"] = "$me", ["role"] = role, ["party_kind"] = "citizen" };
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

    private static JsonObject Organization(string role, string taxCode) => new()
    {
        ["role"] = role,
        ["party_kind"] = "organization",
        ["full_name"] = "Ngân hàng Giả Lập",
        ["tax_code"] = taxCode,
        ["representative_name"] = "Trần Văn Đại Diện (giả lập)",
        ["head_office_address"] = "Phường Ninh Kiều, thành phố Cần Thơ (giả lập)",
    };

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
    private static JsonObject WaivedNotice(string id, string code, string payerRole) => new()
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
                ["payer_role"] = payerRole,
                ["amount_vnd"] = 0,
                ["budget_sub_item"] = "1012",
                ["rate_desc"] = "Miễn theo quan hệ (giả lập)",
                ["waive_reason"] = "Miễn thuế giữa cha mẹ và con (giả lập)",
            },
            new JsonObject
            {
                ["fee_type"] = "registration_fee",
                ["payer_role"] = payerRole,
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
