using System.Text.Json.Nodes;
using Transaction.Application;

namespace Transaction.Integration.Tests;

/// <summary>
/// Task T3.14 — V3 L3: thừa kế trên thửa không có giá tham chiếu. Thông báo thuế ghi khoản 0 đồng không kèm lý do miễn thì khoản
/// được ghi waived với lý do mặc định, không sinh khoản unpaid 0 đồng; hồ sơ đi hết 7 bước. DỮ LIỆU GIẢ LẬP.
/// </summary>
public sealed partial class T34OtherCaseTypesTests
{
    [Fact]
    public async Task T314_Inheritance_NoReferencePrice_ZeroAmountNotice_Waived_SevenSteps()
    {
        var d = await DraftAsync("inheritance", null, parties: new JsonArray(Me("heir", sharePct: 60, relation: "con"), Citizen("heir", sharePct: 40, relation: "con")));
        fixture.Prices.Unavailable[d.Parcel.Info.Id] = true;
        var put = await PutDetailAsync(d, "inheritance-detail", InheritanceBody(await PartyIdAsync(d, "decedent")));
        Assert.True(put.Status == 200, put.Body);

        var (code, _) = await SubmitAndApproveAsync(d);
        await NotarizeAsync(d, code);
        Assert.True(await ProcessAsync("case.state_changed", StateChanged(d.Id, code)), "case.state_changed không được xử lý");
        var declaration = Assert.Single(fixture.Treasury.Declarations.Values, x => x.CaseCode == code);
        Assert.Equal(0, declaration.ReferencePriceVnd);

        // Giả lập thuế tính trên max(giá khai, giá tham chiếu) = 0: hai khoản 0 đồng, không có lý do miễn.
        var notice = WaivedNotice(d.Id, code, "heir");
        foreach (var item in notice["items"]!.AsArray())
        {
            item!["waive_reason"] = null;
        }

        Assert.True(await ProcessAsync("tax.notice_received", notice), "tax.notice_received không được xử lý");
        var caseId = Guid.Parse(d.Id);
        Assert.Equal(0L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.fee_item WHERE case_id = @id AND status = 'unpaid'", ("id", caseId)));
        Assert.Equal(2L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.fee_item WHERE case_id = @id AND status = 'waived' AND amount_vnd = 0 AND waive_reason = @r",
            ("id", caseId), ("r", CaseStepCommands.ZeroAmountWaiveReason("TB-GL-" + code))));

        var fees = await Api.GetAsync(fixture.Citizen(d.Owner), $"/api/v1/cases/{d.Id}/fees");
        Assert.True(fees.Status == 200, fees.Body);
        OpenApiContract.AssertResponse("/cases/{id}/fees", "get", 200, fees.Body);
        Assert.All(fees.Data["items"]!.AsArray(), i => Assert.Equal("waived", i!["status"]!.GetValue<string>()));
        var officerDetail = await Api.GetAsync(fixture.Officer(Officer), "/api/v1/admin/cases/" + d.Id);
        OpenApiContract.AssertResponse("/admin/cases/{id}", "get", 200, officerDetail.Body);
        // QT-CD5 (T4.C3): không có giá tham chiếu thì reference_price_vnd có mặt và là null.
        Assert.True(officerDetail.Data.AsObject().ContainsKey("reference_price_vnd"));
        Assert.Null(officerDetail.Data["reference_price_vnd"]);
        Assert.Equal("TB-GL-" + code, officerDetail.Data["fees"]!["tax_notice"]!["tax_notice_no"]!.GetValue<string>());

        // Dòng unpaid 0 đồng còn sót từ trước bản sửa (như CT-GL-901-008 ở V3) không còn chặn hoàn tất.
        await fixture.ExecuteAsync(
            "UPDATE transaction.fee_item SET status = 'unpaid', waive_reason = NULL WHERE case_id = @id AND fee_type = 'registration_fee'", ("id", caseId));
        await RegisterAndCompleteAsync(d, certificate: fixture.Parcels.IssueCertificate(d.Parcel.Info.Id), caseType: "inheritance");
    }
}
