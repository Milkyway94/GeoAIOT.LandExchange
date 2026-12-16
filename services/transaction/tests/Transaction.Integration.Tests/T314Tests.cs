using System.Text.Json.Nodes;
using Gddd.DataScope;
using Gddd.Errors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Transaction.Application;
using Transaction.Domain;
using Transaction.Infrastructure.Messaging;

namespace Transaction.Integration.Tests;

/// <summary>
/// Task T3.14: sửa lỗi nghiệm thu V3 (reports/V3.md) phần transaction-service — L1 (thiếu thời hạn đơn trực tuyến không lọt lỗi
/// validation tới công dân), L2 (fees, escrow, sla của OfficerCaseDetail), G-09 (AnchorRef), G-15 (số biên lai chuyển khoản),
/// G-17 (thửa nhiều Giấy chứng nhận issued). HTTP thật, CSDL thật (svc_transaction), hệ thống ngoài qua giả lập. Mọi số tiền,
/// mã giao dịch là DỮ LIỆU GIẢ LẬP.
/// </summary>
public sealed class T314Tests(ServiceFixture fixture)
{
    private const long Deposit = 150_000_000;
    private static readonly Guid Leader = FakeOfficerAccess.FinanceLeaderTa;

    private sealed record Published(string Id, Guid Transferor, Guid Transferee, string CaseCode, FakeParcels.Entry Parcel);

    // ---------------- L2 ----------------

    [Fact]
    public async Task OfficerDetail_HasFeesAndSla_AfterTaxNotice_AndBankTransferReceipt_G15()
    {
        var p = await PublishedAsync("direct_transfer");
        Assert.True(await ProcessAsync("notary.result_received", NotaryEvent(p.CaseCode)));
        Assert.Equal("contract_signing", await StateAsync(p.Id));
        var leader = fixture.Officer(Leader);

        // Chưa có thông báo thuế: fees vẫn có (tax_notice null, items rỗng); sla.elapsed_working_days là số nguyên.
        var before = await Api.GetAsync(leader, "/api/v1/admin/cases/" + p.Id);
        Assert.True(before.Status == 200, before.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}", "get", 200, before.Body);
        Assert.Null(before.Data["fees"]!["tax_notice"]);
        Assert.Empty(before.Data["fees"]!["items"]!.AsArray());
        Assert.Null(before.Data["escrow"]);
        Assert.Equal(0, before.Data["sla"]!["elapsed_working_days"]!.GetValue<int>());
        // contract_signing không có hạn ngày làm việc: trường có mặt với giá trị null (QT-CD3, hợp đồng T4.C0; task T4.5).
        Assert.True(before.Data["sla"]!.AsObject().ContainsKey("step_limit_working_days"));
        Assert.Null(before.Data["sla"]!["step_limit_working_days"]);

        Assert.True(await ProcessAsync("tax.notice_received", TaxNotice(p, "TB-GL-T314-" + p.CaseCode)));
        var detail = await Api.GetAsync(leader, "/api/v1/admin/cases/" + p.Id);
        OpenApiContract.AssertResponse("/admin/cases/{id}", "get", 200, detail.Body);
        var fees = detail.Data["fees"]!;
        Assert.Equal("TB-GL-T314-" + p.CaseCode, fees["tax_notice"]!["tax_notice_no"]!.GetValue<string>());
        Assert.Equal(2, fees["items"]!.AsArray().Count);
        Assert.All(fees["items"]!.AsArray(), i => Assert.False(i!["is_mine"]!.GetValue<bool>()));
        Assert.Equal(0, fees["totals"]!["my_payable_vnd"]!.GetValue<long>());
        Assert.Equal(48_000_000, fees["totals"]!["other_party_payable_vnd"]!.GetValue<long>());

        // G-15: chuyển khoản đối soát khớp thì lần nộp có số biên lai (mã giao dịch Kho bạc của bút toán khớp).
        var citizenFees = await Api.GetAsync(fixture.Citizen(p.Transferor), $"/api/v1/cases/{p.Id}/fees");
        var pit = citizenFees.Data["items"]!.AsArray().Single(i => i!["fee_type"]!.GetValue<string>() == "personal_income_tax")!["id"]!.GetValue<string>();
        var order = await Api.SendAsync(fixture.Citizen(p.Transferor), HttpMethod.Post, "/api/v1/payment-orders",
            new JsonObject { ["case_id"] = p.Id, ["fee_item_ids"] = new JsonArray(pit), ["method"] = "bank_transfer" }, idempotent: true);
        Assert.True(order.Status == 201, order.Body);
        var treasuryRef = "KB-GL-T314-" + Guid.NewGuid().ToString("N")[..10];
        fixture.Treasury.Credit(order.Data["transfer_memo"]!.GetValue<string>(), 38_000_000, treasuryRef);
        await ReconcileAsync();
        Assert.Equal("paid", await fixture.ScalarAsync<string>("SELECT status::text FROM transaction.fee_item WHERE id = @id", ("id", Guid.Parse(pit))));
        Assert.Equal(treasuryRef, await fixture.ScalarAsync<string>(
            "SELECT receipt_no FROM transaction.payment_transaction WHERE payment_order_id = @o AND status = 'succeeded'",
            ("o", Guid.Parse(order.Data["id"]!.GetValue<string>()))));
        var paidFees = await Api.GetAsync(fixture.Citizen(p.Transferor), $"/api/v1/cases/{p.Id}/fees");
        OpenApiContract.AssertResponse("/cases/{id}/fees", "get", 200, paidFees.Body);
        Assert.Equal(treasuryRef, paidFees.Data["items"]!.AsArray().Single(i => i!["id"]!.GetValue<string>() == pit)!["receipt_no"]!.GetValue<string>());
        var receipts = await Api.GetAsync(fixture.Citizen(p.Transferor), "/api/v1/me/receipts");
        OpenApiContract.AssertResponse("/me/receipts", "get", 200, receipts.Body);
        Assert.Contains(receipts.Data.AsArray(), r => r!["receipt_no"]!.GetValue<string>() == treasuryRef);
        var settled = await Wait.ForEventAsync(fixture.Events, "payment.settled", e => e["payment_order_id"]?.GetValue<string>() == order.Data["id"]!.GetValue<string>());
        EventSchemas.AssertValid(settled);
        Assert.Equal(treasuryRef, EventSchemas.Payload(settled)["receipt_no"]!.GetValue<string>());

        var after = await Api.GetAsync(leader, "/api/v1/admin/cases/" + p.Id);
        OpenApiContract.AssertResponse("/admin/cases/{id}", "get", 200, after.Body);
        Assert.Equal(treasuryRef, after.Data["fees"]!["items"]!.AsArray().Single(i => i!["id"]!.GetValue<string>() == pit)!["receipt_no"]!.GetValue<string>());
    }

    [Fact]
    public async Task OfficerDetail_HasEscrow_PendingThenHolding_WithReceipt()
    {
        var p = await PublishedAsync("through_platform");
        var leader = fixture.Officer(Leader);
        var sla = (await Api.GetAsync(leader, "/api/v1/admin/cases/" + p.Id)).Data["sla"]!;
        Assert.Equal(0, sla["elapsed_working_days"]!.GetValue<int>());
        Assert.True(sla["step_limit_working_days"]!.GetValue<int>() > 0);

        var created = await Api.SendAsync(fixture.Citizen(p.Transferee), HttpMethod.Post, $"/api/v1/cases/{p.Id}/escrow",
            new JsonObject { ["amount_vnd"] = Deposit, ["method"] = "bank_transfer" }, idempotent: true);
        Assert.True(created.Status == 201, created.Body);
        var pending = await Api.GetAsync(leader, "/api/v1/admin/cases/" + p.Id);
        OpenApiContract.AssertResponse("/admin/cases/{id}", "get", 200, pending.Body);
        Assert.Equal(Deposit, pending.Data["escrow"]!["amount_vnd"]!.GetValue<long>());
        Assert.Null(pending.Data["escrow"]!["deposited_at"]);

        var treasuryRef = "KB-GL-T314-" + Guid.NewGuid().ToString("N")[..10];
        fixture.Treasury.Credit(created.Data["payment_order"]!["transfer_memo"]!.GetValue<string>(), Deposit, treasuryRef);
        await ReconcileAsync();
        Assert.Equal("deposit_held", await StateAsync(p.Id));
        var held = await Api.GetAsync(leader, "/api/v1/admin/cases/" + p.Id);
        OpenApiContract.AssertResponse("/admin/cases/{id}", "get", 200, held.Body);
        Assert.Equal("holding", held.Data["escrow"]!["status"]!.GetValue<string>());
        Assert.Equal(Deposit, held.Data["escrow"]!["amount_vnd"]!.GetValue<long>());
        Assert.Single(held.Data["escrow"]!["movements"]!.AsArray());
        Assert.IsType<int>(held.Data["sla"]!["elapsed_working_days"]!.GetValue<int>());
        Assert.Equal(treasuryRef, await fixture.ScalarAsync<string>(
            "SELECT receipt_no FROM transaction.payment_transaction WHERE payment_order_id = @o",
            ("o", Guid.Parse(created.Data["payment_order"]!["id"]!.GetValue<string>()))));

        // Phạm vi: cán bộ ngoài địa bàn không đọc được chi tiết (kèm fees, escrow).
        Assert.Equal(404, (await Api.GetAsync(fixture.Officer(FakeOfficerAccess.OfficerNk), "/api/v1/admin/cases/" + p.Id)).Status);
    }

    // ---------------- G-09 ----------------

    [Fact]
    public async Task OfficerDetail_BlockchainAnchor_PendingUntilBatch_ThenFullAnchorRef_NeverFake()
    {
        var p = await PublishedAsync("direct_transfer");
        var leader = fixture.Officer(Leader);
        var approveId = await fixture.ScalarAsync<Guid>(
            "SELECT id FROM transaction.case_state_history WHERE case_id = @id AND action_code = 'approve'", ("id", Guid.Parse(p.Id)));

        // Chưa có bản ghi ghi mốc: dạng chờ.
        var pending = await Api.GetAsync(leader, "/api/v1/admin/cases/" + p.Id);
        OpenApiContract.AssertResponse("/admin/cases/{id}", "get", 200, pending.Body);
        AssertPendingAnchor(pending.Data["blockchain_anchor"]!);

        // blockchain-service báo confirmed nhưng không kèm lô nào: không dựng lô, vẫn dạng chờ (không mã giả).
        fixture.Anchors.Confirmed[("case_approval", approveId)] = new AnchorStatusInfo("confirmed", "GL-MA-XAC-MINH-GIA-LAP", DateTimeOffset.UtcNow);
        var noBatch = await Api.GetAsync(leader, "/api/v1/admin/cases/" + p.Id);
        OpenApiContract.AssertResponse("/admin/cases/{id}", "get", 200, noBatch.Body);
        AssertPendingAnchor(noBatch.Data["blockchain_anchor"]!);

        // Lô local_hash_chain đã xác nhận (DỮ LIỆU GIẢ LẬP): đủ trường của AnchorRef.
        var anchorId = Guid.CreateVersion7();
        var groupId = Guid.CreateVersion7();
        var confirmedAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        fixture.Anchors.Confirmed[("case_approval", approveId)] = new AnchorStatusInfo("confirmed", "GL-MA-XAC-MINH-GIA-LAP", confirmedAt)
        {
            Anchors =
            [
                new AnchorLayerInfo(anchorId, groupId, "immediate", "local_hash_chain", "primary", "confirmed", "not_applicable",
                    new string('a', 64), 1, null, null, null, confirmedAt.AddSeconds(-2), confirmedAt, 0),
            ],
        };
        var confirmed = await Api.GetAsync(leader, "/api/v1/admin/cases/" + p.Id);
        OpenApiContract.AssertResponse("/admin/cases/{id}", "get", 200, confirmed.Body);
        var anchor = confirmed.Data["blockchain_anchor"]!;
        Assert.Equal(anchorId.ToString("D"), anchor["id"]!.GetValue<string>());
        Assert.Equal(groupId.ToString("D"), anchor["anchor_group_id"]!.GetValue<string>());
        Assert.Equal("local_hash_chain", anchor["network"]!.GetValue<string>());
        Assert.Equal("primary", anchor["anchor_role"]!.GetValue<string>());
        Assert.Equal("confirmed", anchor["status"]!.GetValue<string>());
        Assert.Equal("immediate", anchor["anchor_mode"]!.GetValue<string>());
        Assert.Equal(new string('a', 64), anchor["merkle_root"]!.GetValue<string>());
        Assert.Null(anchor["tx_hash"]);
        Assert.Null(anchor["block_number"]);
        Assert.Null(anchor["chain_id"]);
    }

    private static void AssertPendingAnchor(JsonNode anchor)
    {
        Assert.Equal("pending", anchor["status"]!.GetValue<string>());
        var o = anchor.AsObject();
        foreach (var field in new[] { "id", "merkle_root", "tx_hash", "block_number", "chain_id", "network", "anchor_role" })
        {
            Assert.False(o.ContainsKey(field), field);
        }
    }

    // ---------------- L1 ----------------

    [Fact]
    public async Task OnlineOrder_WithoutLifetime_Is503NotConnected_NotValidationOfUnsentField()
    {
        var p = await PublishedAsync("direct_transfer");
        Assert.True(await ProcessAsync("notary.result_received", NotaryEvent(p.CaseCode)));
        Assert.True(await ProcessAsync("tax.notice_received", TaxNotice(p, "TB-GL-T314L1-" + p.CaseCode)));
        var fees = await Api.GetAsync(fixture.Citizen(p.Transferee), $"/api/v1/cases/{p.Id}/fees");
        var registrationFee = fees.Data["items"]!.AsArray().Single(i => i!["fee_type"]!.GetValue<string>() == "registration_fee")!["id"]!.GetValue<string>();

        // Thiếu Finance:OnlineOrderLifetime: INTEGRATION_NOT_CONNECTED (online_order_lifetime, not_configured), không tạo đơn.
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.ForCitizen(p.Transferee));
            scope.ServiceProvider.GetRequiredService<ActorContext>().SetCitizen(p.Transferee);
            var noLifetime = Options.Create(new FinanceOptions { RevenueAccount = ServiceFixture.RevenueAccount, HoldingAccount = ServiceFixture.HoldingAccount, TreasuryName = ServiceFixture.TreasuryName });
            var commands = ActivatorUtilities.CreateInstance<PaymentCommands>(scope.ServiceProvider, noLifetime);
            var ex = await Assert.ThrowsAsync<GdddException>(() => commands.CreateOrderAsync(
                new CreateOrderInput(Guid.Parse(p.Id), [Guid.Parse(registrationFee)], PaymentMethod.OnlineGateway, "t314-" + Guid.NewGuid().ToString("N")), CancellationToken.None));
            Assert.Equal(ErrorCodes.IntegrationNotConnected, ex.Code);
            Assert.Contains(ex.Details ?? [], d => d.Field == "online_order_lifetime" && d.Issue == "not_configured");

            // T4.26 (V4 L4): thiếu Finance:TreasuryName (tên Kho bạc riêng của bản triển khai) cũng không tạo đơn.
            var noTreasury = Options.Create(new FinanceOptions { RevenueAccount = ServiceFixture.RevenueAccount, HoldingAccount = ServiceFixture.HoldingAccount, OnlineOrderLifetime = TimeSpan.FromDays(1) });
            var withoutTreasury = ActivatorUtilities.CreateInstance<PaymentCommands>(scope.ServiceProvider, noTreasury);
            var missingTreasury = await Assert.ThrowsAsync<GdddException>(() => withoutTreasury.CreateOrderAsync(
                new CreateOrderInput(Guid.Parse(p.Id), [Guid.Parse(registrationFee)], PaymentMethod.BankTransfer, "t426-" + Guid.NewGuid().ToString("N")), CancellationToken.None));
            Assert.Equal(ErrorCodes.IntegrationNotConnected, missingTreasury.Code);
            Assert.Contains(missingTreasury.Details ?? [], d => d.Field == "treasury_name" && d.Issue == "not_configured");
            // Chuyển khoản không cần thời hạn đơn.
            Assert.Null(commands.RequireOnlineLifetime(PaymentMethod.BankTransfer));
        }

        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.payment_order WHERE case_id = @id", ("id", Guid.Parse(p.Id))));

        // Có cấu hình: đơn trực tuyến có expires_at.
        var online = await Api.SendAsync(fixture.Citizen(p.Transferee), HttpMethod.Post, "/api/v1/payment-orders",
            new JsonObject { ["case_id"] = p.Id, ["fee_item_ids"] = new JsonArray(registrationFee), ["method"] = "online_gateway" }, idempotent: true);
        Assert.True(online.Status == 201, online.Body);
        OpenApiContract.AssertResponse("/payment-orders", "post", 201, online.Body);
        Assert.NotNull(online.Data["expires_at"]);

        // Đơn lập trước khi có cấu hình (expires_at rỗng): lần nộp đặt hạn, cổng nhận expires_at, công dân không nhận 400.
        var orderId = Guid.Parse(online.Data["id"]!.GetValue<string>());
        await fixture.ExecuteAsync("UPDATE transaction.payment_order SET expires_at = NULL WHERE id = @id", ("id", orderId));
        var txn = await Api.SendAsync(fixture.Citizen(p.Transferee), HttpMethod.Post, $"/api/v1/payment-orders/{orderId}/transactions",
            new JsonObject { ["channel_name"] = "internet_banking" }, idempotent: true);
        Assert.True(txn.Status == 201, txn.Body);
        Assert.Contains(fixture.Treasury.PaymentRequests, r => r.OrderCode == online.Data["order_code"]!.GetValue<string>() && r.ExpiresAt is not null
            && r.ReturnUrl == ServiceFixture.DefaultReturnUrl);
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.payment_order WHERE id = @id AND expires_at > now()", ("id", orderId)));
    }

    // ---------------- G-17 ----------------

    [Fact]
    public async Task Parcel_WithTwoIssuedCertificates_CurrentCertificateNull_WithInternalNoteForOfficer()
    {
        var owner = Guid.CreateVersion7();
        var parcel = await fixture.NewParcelAsync(Seed.UnitTa, owner);
        fixture.Parcels.IssueCertificate(parcel.Info.Id);
        var (id, _, _) = await CaseFlowTests.DraftAsync(fixture, parcel: parcel, citizen: owner);
        var caseId = Guid.Parse(id);
        Assert.Null(await fixture.ScalarAsync<Guid?>("SELECT current_certificate_id FROM shared.transaction_case WHERE id = @id", ("id", caseId)));
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            """
            SELECT count(*) FROM transaction.case_state_history WHERE case_id = @id AND action_code = 'note'
              AND is_internal_note AND NOT visible_to_citizen AND reason_text LIKE 'Thửa đất có 2 Giấy chứng nhận%'
            """, ("id", caseId)));

        // Công dân không thấy ghi chú nội bộ.
        var timeline = await Api.GetAsync(fixture.Citizen(owner), $"/api/v1/cases/{id}/timeline");
        Assert.True(timeline.Status == 200, timeline.Body);
        Assert.DoesNotContain(timeline.Data.AsArray(), h => h!.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })
            .Contains("Giấy chứng nhận đang ở trạng thái đã cấp", StringComparison.Ordinal));

        var submitted = await Api.SendAsync(fixture.Citizen(owner), HttpMethod.Post, $"/api/v1/cases/{id}/submit",
            new JsonObject { ["confirm_declaration"] = true, ["signature"] = Api.Signature() }, idempotent: true);
        Assert.True(submitted.Status == 200, submitted.Body);
        var detail = await Api.GetAsync(fixture.Officer(FakeOfficerAccess.OfficerTa), "/api/v1/admin/cases/" + id);
        OpenApiContract.AssertResponse("/admin/cases/{id}", "get", 200, detail.Body);
        Assert.Contains(detail.Data["history"]!.AsArray(), h => h!.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })
            .Contains("không xác định được Giấy chứng nhận hiện có", StringComparison.Ordinal));

        // Thửa chỉ một Giấy chứng nhận issued: ghi giấy đó, không ghi chú.
        var (single, _, singleParcel) = await CaseFlowTests.DraftAsync(fixture);
        Assert.Equal(singleParcel.Info.Certificates[0].Id, await fixture.ScalarAsync<Guid>(
            "SELECT current_certificate_id FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(single))));
        Assert.Equal(0L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.case_state_history WHERE case_id = @id AND reason_text LIKE 'Thửa đất có%Giấy chứng nhận%'", ("id", Guid.Parse(single))));
    }

    // ---------------- Hỗ trợ ----------------

    private async Task<Published> PublishedAsync(string paymentMode)
    {
        var transfereeNationalId = FakeCitizens.NewNationalId();
        var (id, transferor, parcel) = await CaseFlowTests.SubmittedAsync(fixture, transfereeNationalId: transfereeNationalId);
        var officer = fixture.Officer(FakeOfficerAccess.OfficerTa);
        Assert.Equal(200, (await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/receive", new JsonObject(), ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id))).Status);
        Assert.Equal(200, (await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/verification/claim", ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id))).Status);
        var approve = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/approve", new JsonObject
        {
            ["verification_results"] = new JsonArray(
                Condition("has_certificate", "ilis"), Condition("no_dispute", "court"),
                Condition("no_seizure", "enforcement_agency"), Condition("within_term", "ilis")),
            ["supplementary_check_results"] = new JsonArray(new JsonObject { ["check_code"] = "no_right_restriction", ["result"] = "pass", ["data_source"] = "planning_db" }),
            ["signature"] = Api.Signature(),
        }, ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id), idempotent: true);
        Assert.True(approve.Status == 200, approve.Body);

        var transferee = Guid.CreateVersion7();
        fixture.Citizens.NationalIds[transferee] = transfereeNationalId;
        Assert.Equal(200, (await Api.GetAsync(fixture.Citizen(transferee), "/api/v1/cases/" + id)).Status);
        await fixture.ExecuteAsync("UPDATE shared.transaction_case SET payment_mode = @m WHERE id = @id", ("m", paymentMode), ("id", Guid.Parse(id)));
        var code = await fixture.ScalarAsync<string>("SELECT case_code FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(id)));
        return new Published(id, transferor, transferee, code!, parcel);
    }

    private async Task<string> StateAsync(string id) =>
        (await fixture.ScalarAsync<string>("SELECT state::text FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(id))))!;

    private async Task ReconcileAsync()
    {
        var run = await Api.SendAsync(fixture.Officer(Leader), HttpMethod.Post, "/api/v1/admin/reconciliations/run", new JsonObject());
        Assert.True(run.Status == 200, run.Body);
    }

    private async Task<bool> ProcessAsync(string eventName, JsonObject payload)
    {
        var processor = fixture.Factory.Services.GetRequiredService<IntegrationEventProcessor>();
        var received = new ReceivedEvent(Guid.NewGuid(), eventName, 1, "req-gia-lap", System.Text.Json.JsonDocument.Parse(payload.ToJsonString()).RootElement.Clone());
        return await processor.HandleAsync(received, CancellationToken.None);
    }

    private static string Iso(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);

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
        ["document_digest"] = new string('d', 64),
        ["received_at"] = Iso(DateTimeOffset.UtcNow.AddMinutes(-5)),
    };

    private static JsonObject TaxNotice(Published p, string noticeNo) => new()
    {
        ["tracking_id"] = Guid.NewGuid().ToString("D"),
        ["case_id"] = p.Id,
        ["case_code"] = p.CaseCode,
        ["declaration_ref"] = Guid.NewGuid().ToString("D"),
        ["declaration_id"] = "TK-" + noticeNo,
        ["outcome"] = "determined",
        ["tax_notice_no"] = noticeNo,
        ["determined_at"] = Iso(DateTimeOffset.UtcNow.AddMinutes(-1)),
        ["due_at"] = Iso(DateTimeOffset.UtcNow.AddDays(10)),
        ["items"] = new JsonArray(
            TaxItem("personal_income_tax", "transferor", 38_000_000, "1012"),
            TaxItem("registration_fee", "transferee", 10_000_000, "2802")),
        ["total_vnd"] = 48_000_000,
        ["reject_reason"] = null,
        ["result_at"] = Iso(DateTimeOffset.UtcNow),
    };

    private static JsonObject TaxItem(string type, string role, long amount, string subItem) => new()
    {
        ["fee_type"] = type,
        ["payer_role"] = role,
        ["amount_vnd"] = amount,
        ["budget_sub_item"] = subItem,
        ["rate_desc"] = "Giả lập",
        ["waive_reason"] = null,
    };

    private static JsonObject Condition(string code, string source) => new()
    {
        ["condition_code"] = code,
        ["result"] = "pass",
        ["data_source"] = source,
        ["source_reference"] = "Tra cứu giả lập",
    };
}
