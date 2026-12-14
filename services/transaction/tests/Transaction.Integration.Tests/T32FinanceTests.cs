using System.Text.Json.Nodes;
using Gddd.DataScope;
using Microsoft.Extensions.DependencyInjection;
using Transaction.Application;
using Transaction.Domain;
using Transaction.Infrastructure;

namespace Transaction.Integration.Tests;

/// <summary>
/// Task T3.2: phí, lệ phí, thuế, tiền đặt cọc, đối soát Kho bạc, công chứng và đăng bộ. HTTP thật, CSDL thật (svc_transaction),
/// hệ thống ngoài qua giả lập (cổng thanh toán, sao kê Kho bạc). Mọi số tiền là DỮ LIỆU GIẢ LẬP.
/// </summary>
public sealed class T32FinanceTests(ServiceFixture fixture)
{
    private const long Deposit = 190_000_000;
    private static readonly Guid Leader = FakeOfficerAccess.FinanceLeaderTa;

    private sealed record Published(string Id, Guid Transferor, Guid Transferee, string CaseCode, FakeParcels.Entry Parcel);

    /// <summary>Hồ sơ chuyển nhượng đã công bố, thanh toán qua sàn; bên nhận chuyển nhượng gắn với một công dân.</summary>
    private async Task<Published> PublishedAsync(string paymentMode = "through_platform")
    {
        var (id, transferor, parcel) = await CaseFlowTests.SubmittedAsync(fixture);
        var officer = fixture.Officer(FakeOfficerAccess.OfficerTa);
        var received = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/receive", new JsonObject(), ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id));
        Assert.True(received.Status == 200, received.Body);
        var claimed = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/verification/claim", ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id));
        Assert.True(claimed.Status == 200, claimed.Body);
        var approve = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/approve", new JsonObject
        {
            ["verification_results"] = new JsonArray(
                Condition("has_certificate", "ilis"), Condition("no_dispute", "court"),
                Condition("no_seizure", "enforcement_agency"), Condition("within_term", "ilis")),
            ["supplementary_check_results"] = new JsonArray(new JsonObject { ["check_code"] = "no_right_restriction", ["result"] = "pass", ["data_source"] = "planning_db" }),
            ["signature"] = Api.Signature(),
        }, ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id), idempotent: true);
        Assert.True(approve.Status == 200, approve.Body);
        Assert.Equal("published", approve.Data["state"]!.GetValue<string>());

        // Liên kết bên nhận chuyển nhượng với tài khoản công dân: chưa có luồng trong hợp đồng (báo cáo T3.2), dựng bằng SQL.
        var transferee = Guid.CreateVersion7();
        await fixture.ExecuteAsync("UPDATE transaction.case_party SET citizen_id = @c WHERE case_id = @id AND role = 'transferee'", ("c", transferee), ("id", Guid.Parse(id)));
        await fixture.ExecuteAsync("UPDATE shared.transaction_case SET payment_mode = @m WHERE id = @id", ("m", paymentMode), ("id", Guid.Parse(id)));
        var code = await fixture.ScalarAsync<string>("SELECT case_code FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(id)));
        return new Published(id, transferor, transferee, code!, parcel);
    }

    private async Task<string> StateAsync(string id) =>
        (await fixture.ScalarAsync<string>("SELECT state::text FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(id))))!;

    private async Task<ApiResponse> ReconcileAsync()
    {
        var run = await Api.SendAsync(fixture.Officer(Leader), HttpMethod.Post, "/api/v1/admin/reconciliations/run", new JsonObject());
        Assert.True(run.Status == 200, run.Body);
        OpenApiContract.AssertResponse("/admin/reconciliations/run", "post", 200, run.Body);
        return run;
    }

    private async Task<T> SystemAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = SystemScopes.Create(fixture.Factory.Services.GetRequiredService<IServiceScopeFactory>(), "test-integration");
        return await work(scope.ServiceProvider);
    }

    private async Task<T> AsOfficerAsync<T>(Guid officerId, Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var access = fixture.Officers.Get(officerId);
        scope.ServiceProvider.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.FromAccessContext(access));
        scope.ServiceProvider.GetRequiredService<ActorContext>()
            .SetOfficer(officerId, access.Roles.Select(r => r.RoleCode), access.PermissionCodes, [CaseType.Transfer]);
        return await work(scope.ServiceProvider);
    }

    /// <summary>Đặt cọc qua sàn đến khi đối soát khớp; trả mã khoản cọc.</summary>
    private async Task<string> DepositHeldAsync(Published p)
    {
        var created = await Api.SendAsync(fixture.Citizen(p.Transferee), HttpMethod.Post, $"/api/v1/cases/{p.Id}/escrow",
            new JsonObject { ["amount_vnd"] = Deposit, ["method"] = "bank_transfer" }, idempotent: true);
        Assert.True(created.Status == 201, created.Body);
        fixture.Treasury.Credit(created.Data["payment_order"]!["transfer_memo"]!.GetValue<string>(), Deposit);
        await ReconcileAsync();
        Assert.Equal("deposit_held", await StateAsync(p.Id));
        var escrow = await Api.GetAsync(fixture.Citizen(p.Transferee), $"/api/v1/cases/{p.Id}/escrow");
        Assert.True(escrow.Status == 200, escrow.Body);
        return escrow.Data["id"]!.GetValue<string>();
    }

    private static NotarizationResult Notarized() =>
        new(true, "2026/HĐ-CC-GL", DateTimeOffset.UtcNow.AddMinutes(-10), "Văn phòng công chứng Giả Lập", "gl/notary/contract.pdf", null);

    [Fact]
    public async Task FeeEstimate_Transfer_SplitsByPayer_AndIsContractValid()
    {
        var (id, transferor, _) = await CaseFlowTests.DraftAsync(fixture);
        var estimate = await Api.GetAsync(fixture.Citizen(transferor), $"/api/v1/cases/{id}/fee-estimate");
        Assert.True(estimate.Status == 200, estimate.Body);
        OpenApiContract.AssertResponse("/cases/{id}/fee-estimate", "get", 200, estimate.Body);
        var items = estimate.Data["items"]!.AsArray();
        Assert.Equal(38_000_000, items.Single(i => i!["fee_type"]!.GetValue<string>() == "personal_income_tax")!["amount_vnd"]!.GetValue<long>());
        Assert.Equal(9_500_000, items.Single(i => i!["fee_type"]!.GetValue<string>() == "registration_fee")!["amount_vnd"]!.GetValue<long>());
        Assert.Equal(350_000, items.Single(i => i!["fee_type"]!.GetValue<string>() == "change_registration_fee")!["amount_vnd"]!.GetValue<long>());
        Assert.DoesNotContain(items, i => i!["fee_type"]!.GetValue<string>() == "appraisal_fee");
        var totals = estimate.Data["totals"]!;
        Assert.Equal(38_350_000, totals["my_payable_vnd"]!.GetValue<long>());
        Assert.Equal(9_500_000, totals["other_party_payable_vnd"]!.GetValue<long>());

        // Người ngoài hồ sơ: như không tồn tại.
        Assert.Equal(404, (await Api.GetAsync(fixture.Citizen(Guid.CreateVersion7()), $"/api/v1/cases/{id}/fee-estimate")).Status);
        var fees = await Api.GetAsync(fixture.Citizen(transferor), $"/api/v1/cases/{id}/fees");
        Assert.True(fees.Status == 200, fees.Body);
        OpenApiContract.AssertResponse("/cases/{id}/fees", "get", 200, fees.Body);
        Assert.Empty(fees.Data["items"]!.AsArray());
    }

    [Fact]
    public async Task Escrow_DepositReconciled_Notarized_Released_WithAuditAndEvents()
    {
        var p = await PublishedAsync();

        // Bên chuyển nhượng không nộp cọc; chỉ bên nhận chuyển nhượng.
        var wrongPayer = await Api.SendAsync(fixture.Citizen(p.Transferor), HttpMethod.Post, $"/api/v1/cases/{p.Id}/escrow",
            new JsonObject { ["amount_vnd"] = Deposit, ["method"] = "bank_transfer" }, idempotent: true);
        Assert.Equal(403, wrongPayer.Status);

        var created = await Api.SendAsync(fixture.Citizen(p.Transferee), HttpMethod.Post, $"/api/v1/cases/{p.Id}/escrow",
            new JsonObject { ["amount_vnd"] = Deposit, ["method"] = "bank_transfer" }, idempotent: true);
        Assert.True(created.Status == 201, created.Body);
        OpenApiContract.AssertResponse("/cases/{id}/escrow", "post", 201, created.Body);
        var order = created.Data["payment_order"]!;
        Assert.Equal("pending", order["status"]!.GetValue<string>());
        Assert.Null(order["gateway_redirect_url"]);
        Assert.StartsWith(p.CaseCode + " ", order["transfer_memo"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(ServiceFixture.HoldingAccount, order["beneficiary_account"]!.GetValue<string>());
        Assert.Null(created.Data["status"]);

        // Chưa có tiền về: không có escrow_deposit (docs/01 mục 10.2), GET trả khoản đang chờ.
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.escrow_deposit WHERE case_id = @id", ("id", Guid.Parse(p.Id))));
        var pending = await Api.GetAsync(fixture.Citizen(p.Transferee), $"/api/v1/cases/{p.Id}/escrow");
        Assert.True(pending.Status == 200, pending.Body);
        OpenApiContract.AssertResponse("/cases/{id}/escrow", "get", 200, pending.Body);
        var orderCreated = await Wait.ForEventAsync(fixture.Events, "payment.order_created", e => e["payment_order_id"]?.GetValue<string>() == order["id"]!.GetValue<string>());
        EventSchemas.AssertValid(orderCreated);

        // Hai đơn cọc mở cùng lúc: không cho.
        var again = await Api.SendAsync(fixture.Citizen(p.Transferee), HttpMethod.Post, $"/api/v1/cases/{p.Id}/escrow",
            new JsonObject { ["amount_vnd"] = Deposit, ["method"] = "bank_transfer" }, idempotent: true);
        Assert.Equal(409, again.Status);

        fixture.Treasury.Credit(order["transfer_memo"]!.GetValue<string>(), Deposit);
        await ReconcileAsync();
        Assert.Equal("deposit_held", await StateAsync(p.Id));
        Assert.Equal("deposited", await fixture.ScalarAsync<string>("SELECT status::text FROM transaction.listing WHERE case_id = @id", ("id", Guid.Parse(p.Id))));
        var escrow = await Api.GetAsync(fixture.Citizen(p.Transferee), $"/api/v1/cases/{p.Id}/escrow");
        OpenApiContract.AssertResponse("/cases/{id}/escrow", "get", 200, escrow.Body);
        Assert.Equal("holding", escrow.Data["status"]!.GetValue<string>());
        var depositId = escrow.Data["id"]!.GetValue<string>();
        var movements = escrow.Data["movements"]!.AsArray();
        Assert.Equal("deposit_in", Assert.Single(movements)!["movement_type"]!.GetValue<string>());
        var deposited = await Wait.ForEventAsync(fixture.Events, "escrow.deposited", e => Wait.IsCase(e, p.Id));
        EventSchemas.AssertValid(deposited);
        // hold_until = 30 ngày lịch kể từ lúc đối soát khớp (escrow_hold_days).
        Assert.Equal(30, await fixture.ScalarAsync<int>(
            "SELECT round(extract(epoch FROM hold_until - deposited_at) / 86400)::int FROM transaction.escrow_deposit WHERE id = @id", ("id", Guid.Parse(depositId))));

        // Phạm vi: lãnh đạo Tân An thấy, lãnh đạo Ninh Kiều không, quản trị hệ thống không có quyền.
        var list = await Api.GetAsync(fixture.Officer(Leader), "/api/v1/admin/escrow?status=holding&page_size=100");
        Assert.True(list.Status == 200, list.Body);
        OpenApiContract.AssertResponse("/admin/escrow", "get", 200, list.Body);
        Assert.Contains(list.Data.AsArray(), d => d!["id"]!.GetValue<string>() == depositId);
        Assert.Equal("•••• 4417", list.Json["meta"]!["treasury_account_masked"]!.GetValue<string>());
        var other = await Api.GetAsync(fixture.Officer(FakeOfficerAccess.FinanceLeaderNk), "/api/v1/admin/escrow?page_size=100");
        Assert.DoesNotContain(other.Data.AsArray(), d => d!["id"]!.GetValue<string>() == depositId);
        Assert.Equal(403, (await Api.GetAsync(fixture.Officer(FakeOfficerAccess.SystemAdmin), "/api/v1/admin/escrow")).Status);
        var summary = await Api.GetAsync(fixture.Officer(Leader), "/api/v1/admin/escrow/summary");
        Assert.True(summary.Status == 200, summary.Body);
        OpenApiContract.AssertResponse("/admin/escrow/summary", "get", 200, summary.Body);

        // Giải ngân trước khi công chứng: không cho (QT-F12).
        var early = await Api.SendAsync(fixture.Officer(Leader), HttpMethod.Post, $"/api/v1/admin/escrow/{depositId}/movements", Movement("release_out", "KB-GL-REL-" + depositId[..8]), idempotent: true);
        Assert.Equal(422, early.Status);
        OpenApiContract.AssertError(early.Body, "CASE_INVALID_TRANSITION");

        Assert.Equal(NotarizationOutcome.Notarized,
            await SystemAsync(sp => sp.GetRequiredService<CaseStepCommands>().RecordNotarizationAsync(Guid.Parse(p.Id), Notarized(), CancellationToken.None)));
        Assert.Equal("contract_signing", await StateAsync(p.Id));
        Assert.Equal("2026/HĐ-CC-GL", await fixture.ScalarAsync<string>("SELECT notarized_contract_no FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(p.Id))));

        // Chỉ có escrow.read: không ghi nhận được giải ngân.
        var reader = await Api.SendAsync(fixture.Officer(FakeOfficerAccess.EscrowReaderTa), HttpMethod.Post, $"/api/v1/admin/escrow/{depositId}/movements",
            Movement("release_out", "KB-GL-REL-" + depositId[..8]), idempotent: true);
        Assert.Equal(403, reader.Status);

        // Sai số tiền: giải ngân phải đúng toàn bộ tiền cọc.
        var partial = await Api.SendAsync(fixture.Officer(Leader), HttpMethod.Post, $"/api/v1/admin/escrow/{depositId}/movements",
            Movement("release_out", "KB-GL-REL-" + depositId[..8], Deposit - 1), idempotent: true);
        Assert.Equal(422, partial.Status);

        var treasuryRef = "KB-GL-REL-" + depositId[..8];
        var released = await Api.SendAsync(fixture.Officer(Leader), HttpMethod.Post, $"/api/v1/admin/escrow/{depositId}/movements", Movement("release_out", treasuryRef), idempotent: true);
        Assert.True(released.Status == 201, released.Body);
        OpenApiContract.AssertResponse("/admin/escrow/{id}/movements", "post", 201, released.Body);
        Assert.Equal(Leader.ToString("D"), released.Data["ordered_by"]!["id"]!.GetValue<string>());
        Assert.Equal("released", await fixture.ScalarAsync<string>("SELECT status::text FROM transaction.escrow_deposit WHERE id = @id", ("id", Guid.Parse(depositId))));
        EventSchemas.AssertValid(await Wait.ForEventAsync(fixture.Events, "escrow.released", e => e["escrow_deposit_id"]?.GetValue<string>() == depositId));

        // Kiểm toán kèm ghi mốc bản ghi escrow_movement, cùng giao dịch.
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            """
            SELECT count(*) FROM transaction.outbox_event
            WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = 'escrow.movement_record'
              AND payload->>'target_id' = @id AND payload->'ledger_record'->>'source_table' = 'escrow_movement'
            """, ("id", p.Id)));

        // Mã Kho bạc trùng: bảng chỉ INSERT, treasury_ref duy nhất.
        var duplicate = await Api.SendAsync(fixture.Officer(Leader), HttpMethod.Post, $"/api/v1/admin/escrow/{depositId}/movements", Movement("adjustment", treasuryRef, 1), idempotent: true);
        Assert.Equal(422, duplicate.Status);
        OpenApiContract.AssertError(duplicate.Body, "CASE_INVALID_TRANSITION");

        // Đối soát bút toán tiền ra: khớp với biến động đã ghi nhận.
        fixture.Treasury.Debit(treasuryRef, Deposit);
        await ReconcileAsync();
        Assert.Equal("matched", await fixture.ScalarAsync<string>("SELECT status::text FROM transaction.treasury_reconciliation WHERE treasury_ref = @r", ("r", treasuryRef)));
    }

    [Fact]
    public async Task Escrow_SuspendedCase_KeepsMoney_NoAutoRefund_QdCoc01()
    {
        var p = await PublishedAsync();
        var depositId = await DepositHeldAsync(p);
        var officer = fixture.Officer(FakeOfficerAccess.OfficerTa);
        var suspend = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{p.Id}/suspend",
            new JsonObject { ["reason_code"] = "dispute", ["reason_text"] = "Có đơn tranh chấp đang thụ lý (giả lập)." }, ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, p.Id));
        Assert.True(suspend.Status == 200, suspend.Body);
        Assert.Equal("suspended", await StateAsync(p.Id));

        // QD-COC-01: tạm dừng không tự hoàn cọc.
        Assert.Equal("holding", await fixture.ScalarAsync<string>("SELECT status::text FROM transaction.escrow_deposit WHERE id = @id", ("id", Guid.Parse(depositId))));
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.escrow_movement WHERE escrow_deposit_id = @id AND movement_type = 'refund_out'", ("id", Guid.Parse(depositId))));
        Assert.DoesNotContain(fixture.Events.For("escrow.refunded"), e => EventSchemas.Payload(e)["escrow_deposit_id"]?.GetValue<string>() == depositId);

        // Tranh chấp tiền cọc: giữ nguyên, mọi biến động trả ESCROW_DISPUTED; sàn chỉ ghi nhận, không phán quyết.
        var disputed = await AsOfficerAsync(Leader, sp => sp.GetRequiredService<EscrowCommands>().OpenDisputeAsync(Guid.Parse(depositId), "Hai bên không thống nhất về tiền cọc (giả lập).", null, CancellationToken.None));
        Assert.Equal(EscrowStatus.Disputed, disputed.Status);
        EventSchemas.AssertValid(await Wait.ForEventAsync(fixture.Events, "escrow.disputed", e => e["escrow_deposit_id"]?.GetValue<string>() == depositId));
        var refundWhileDisputed = await Api.SendAsync(fixture.Officer(Leader), HttpMethod.Post, $"/api/v1/admin/escrow/{depositId}/movements",
            Movement("refund_out", "KB-GL-REF-" + depositId[..8]), idempotent: true);
        Assert.Equal(422, refundWhileDisputed.Status);
        OpenApiContract.AssertError(refundWhileDisputed.Body, "ESCROW_DISPUTED");

        // Ra khỏi tranh chấp chỉ bằng văn bản (thoả thuận công chứng hoặc bản án), có ký số; về holding.
        var closed = await AsOfficerAsync(Leader, sp => sp.GetRequiredService<EscrowCommands>().CloseDisputeAsync(Guid.Parse(depositId),
            "Bản án số 01/2026/DS-ST (giả lập)", new SignedRequest("sig-gia-lap-" + Guid.NewGuid().ToString("N"), "GL-SERIAL-01", new JsonObject(), null), null, CancellationToken.None));
        Assert.Equal(EscrowStatus.Holding, closed.Status);

        // Hoàn trả theo lệnh của cán bộ có thẩm quyền khi hồ sơ tạm dừng (QT-F12).
        var refund = await Api.SendAsync(fixture.Officer(Leader), HttpMethod.Post, $"/api/v1/admin/escrow/{depositId}/movements",
            Movement("refund_out", "KB-GL-REF-" + depositId[..8]), idempotent: true);
        Assert.True(refund.Status == 201, refund.Body);
        EventSchemas.AssertValid(await Wait.ForEventAsync(fixture.Events, "escrow.refunded", e => e["escrow_deposit_id"]?.GetValue<string>() == depositId));
    }

    [Fact]
    public async Task Notarization_WithNewRestriction_SuspendsCase_EscrowStaysHolding()
    {
        var p = await PublishedAsync();
        var depositId = await DepositHeldAsync(p);
        p.Parcel.Restrictions.Add(FakeParcels.Restriction("seizure", "block_all", VerificationConditionCode.NoSeizure));
        Assert.Equal(NotarizationOutcome.Suspended,
            await SystemAsync(sp => sp.GetRequiredService<CaseStepCommands>().RecordNotarizationAsync(Guid.Parse(p.Id), Notarized(), CancellationToken.None)));
        Assert.Equal("suspended", await StateAsync(p.Id));
        Assert.Null(await fixture.ScalarAsync<DateTime?>("SELECT notarized_at FROM shared.transaction_case WHERE id = @id", ("id", Guid.Parse(p.Id))));
        Assert.Equal("holding", await fixture.ScalarAsync<string>("SELECT status::text FROM transaction.escrow_deposit WHERE id = @id", ("id", Guid.Parse(depositId))));
    }

    [Fact]
    public async Task Escrow_PastHoldUntil_BecomesOverdue_NoAutoMovement()
    {
        var p = await PublishedAsync();
        var depositId = await DepositHeldAsync(p);
        await fixture.ExecuteAsync("UPDATE transaction.escrow_deposit SET hold_until = now() - interval '1 hour' WHERE id = @id", ("id", Guid.Parse(depositId)));
        Assert.True(await SystemAsync(sp => sp.GetRequiredService<EscrowCommands>().MarkOverdueAsync(CancellationToken.None)) >= 1);
        Assert.Equal("overdue", await fixture.ScalarAsync<string>("SELECT status::text FROM transaction.escrow_deposit WHERE id = @id", ("id", Guid.Parse(depositId))));
        // BR-042: chỉ cảnh báo; không tự giải ngân, không tự hoàn trả.
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.escrow_movement WHERE escrow_deposit_id = @id", ("id", Guid.Parse(depositId))));
        EventSchemas.AssertValid(await Wait.ForEventAsync(fixture.Events, "escrow.overdue", e => Wait.IsCase(e, p.Id)));
    }

    [Fact]
    public async Task Escrow_Rejected_ForDirectTransferCase()
    {
        var p = await PublishedAsync(paymentMode: "direct_transfer");
        var created = await Api.SendAsync(fixture.Citizen(p.Transferee), HttpMethod.Post, $"/api/v1/cases/{p.Id}/escrow",
            new JsonObject { ["amount_vnd"] = Deposit, ["method"] = "bank_transfer" }, idempotent: true);
        Assert.Equal(422, created.Status);
        OpenApiContract.AssertError(created.Body, "CASE_INVALID_TRANSITION");
    }

    [Fact]
    public async Task Fees_TaxNotice_Pay_Reconcile_Register_Complete()
    {
        var p = await PublishedAsync(paymentMode: "direct_transfer");
        // Thanh toán ngoài sàn: chuyển bước 6 ngay khi công chứng (docs/01 bước 5 "Ngoại lệ").
        Assert.Equal(NotarizationOutcome.Notarized,
            await SystemAsync(sp => sp.GetRequiredService<CaseStepCommands>().RecordNotarizationAsync(Guid.Parse(p.Id), Notarized(), CancellationToken.None)));

        // Chưa có thông báo thuế: không bắt đầu đăng bộ được.
        var early = await Assert.ThrowsAsync<Gddd.Errors.GdddException>(() =>
            AsOfficerAsync(Leader, sp => sp.GetRequiredService<CaseStepCommands>().StartRegistrationAsync(Guid.Parse(p.Id), null, CancellationToken.None)));
        Assert.Equal("CASE_INVALID_TRANSITION", early.Code);

        var notice = new TaxNotice("TB-GL-0001", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(10),
        [
            new TaxNoticeLine(FeeType.PersonalIncomeTax, FeePayerRole.Transferor, 38_000_000, "2% trên giá chuyển nhượng", "1012"),
            new TaxNoticeLine(FeeType.ChangeRegistrationFee, FeePayerRole.Transferor, 350_000, "Theo mức phí của Hội đồng nhân dân thành phố", null),
            new TaxNoticeLine(FeeType.RegistrationFee, FeePayerRole.Transferee, 9_500_000, "0,5%", "2802"),
        ]);
        var items = await SystemAsync(sp => sp.GetRequiredService<CaseStepCommands>().RecordTaxNoticeAsync(Guid.Parse(p.Id), notice, CancellationToken.None));
        Assert.Equal(3, items.Count);

        var fees = await Api.GetAsync(fixture.Citizen(p.Transferor), $"/api/v1/cases/{p.Id}/fees");
        Assert.True(fees.Status == 200, fees.Body);
        OpenApiContract.AssertResponse("/cases/{id}/fees", "get", 200, fees.Body);
        Assert.Equal("TB-GL-0001", fees.Data["tax_notice"]!["tax_notice_no"]!.GetValue<string>());
        Assert.Equal(38_350_000, fees.Data["totals"]!["my_payable_vnd"]!.GetValue<long>());
        Assert.Equal(9_500_000, fees.Data["totals"]!["other_party_payable_vnd"]!.GetValue<long>());
        var feeItems = fees.Data["items"]!.AsArray();
        string Fee(string type) => feeItems.Single(i => i!["fee_type"]!.GetValue<string>() == type)!["id"]!.GetValue<string>();

        await AsOfficerAsync(Leader, sp => sp.GetRequiredService<CaseStepCommands>().StartRegistrationAsync(Guid.Parse(p.Id), null, CancellationToken.None));
        Assert.Equal("registering", await StateAsync(p.Id));

        // QT-F1: gom khoản của bên khác -> PERMISSION_DENIED.
        var mixed = await Api.SendAsync(fixture.Citizen(p.Transferor), HttpMethod.Post, "/api/v1/payment-orders", new JsonObject
        {
            ["case_id"] = p.Id,
            ["fee_item_ids"] = new JsonArray(Fee("personal_income_tax"), Fee("registration_fee")),
            ["method"] = "bank_transfer",
        }, idempotent: true);
        Assert.Equal(403, mixed.Status);

        // Bên chuyển nhượng chuyển khoản; đơn pending tới khi đối soát khớp (QT-F4).
        var order = await Api.SendAsync(fixture.Citizen(p.Transferor), HttpMethod.Post, "/api/v1/payment-orders", new JsonObject
        {
            ["case_id"] = p.Id,
            ["fee_item_ids"] = new JsonArray(Fee("personal_income_tax"), Fee("change_registration_fee")),
            ["method"] = "bank_transfer",
        }, idempotent: true);
        Assert.True(order.Status == 201, order.Body);
        OpenApiContract.AssertResponse("/payment-orders", "post", 201, order.Body);
        Assert.Equal(38_350_000, order.Data["total_amount_vnd"]!.GetValue<long>());
        Assert.Equal("pending", order.Data["status"]!.GetValue<string>());
        Assert.Equal(ServiceFixture.RevenueAccount, order.Data["beneficiary_account"]!.GetValue<string>());
        var orderId = order.Data["id"]!.GetValue<string>();
        var get = await Api.GetAsync(fixture.Citizen(p.Transferor), "/api/v1/payment-orders/" + orderId);
        OpenApiContract.AssertResponse("/payment-orders/{id}", "get", 200, get.Body);
        Assert.Equal(404, (await Api.GetAsync(fixture.Citizen(p.Transferee), "/api/v1/payment-orders/" + orderId)).Status);

        // Gom lại khoản đang nằm trong đơn mở: 409.
        var twice = await Api.SendAsync(fixture.Citizen(p.Transferor), HttpMethod.Post, "/api/v1/payment-orders", new JsonObject
        {
            ["case_id"] = p.Id,
            ["fee_item_ids"] = new JsonArray(Fee("personal_income_tax")),
            ["method"] = "counter",
        }, idempotent: true);
        Assert.Equal(409, twice.Status);

        // Bên nhận chuyển nhượng nộp lệ phí trước bạ qua cổng trực tuyến.
        var online = await Api.SendAsync(fixture.Citizen(p.Transferee), HttpMethod.Post, "/api/v1/payment-orders", new JsonObject
        {
            ["case_id"] = p.Id,
            ["fee_item_ids"] = new JsonArray(Fee("registration_fee")),
            ["method"] = "online_gateway",
        }, idempotent: true);
        Assert.True(online.Status == 201, online.Body);
        Assert.Equal("created", online.Data["status"]!.GetValue<string>());
        var onlineId = online.Data["id"]!.GetValue<string>();
        var txn = await Api.SendAsync(fixture.Citizen(p.Transferee), HttpMethod.Post, $"/api/v1/payment-orders/{onlineId}/transactions",
            new JsonObject { ["channel_name"] = "internet_banking", ["return_url"] = "https://dichvucong.gia-lap.invalid/ket-qua" }, idempotent: true);
        Assert.True(txn.Status == 201, txn.Body);
        OpenApiContract.AssertResponse("/payment-orders/{id}/transactions", "post", 201, txn.Body);
        Assert.StartsWith("https://thanhtoan.gia-lap.invalid/pay/", txn.Data["gateway_redirect_url"]!.GetValue<string>(), StringComparison.Ordinal);

        // Cổng báo thành công: khoản chỉ sang pending_settlement (QT-F8); báo lại cùng provider_txn_ref thì bỏ qua (QT-F7).
        var onlineCode = online.Data["order_code"]!.GetValue<string>();
        var result = new GatewayPaymentResult("DVCQG-GL-" + onlineId[..8], onlineCode, 9_500_000, "succeeded", DateTimeOffset.UtcNow.AddMinutes(-2),
            "internet_banking", "BL-GL-" + onlineId[..8], true, "{\"gia_lap\":true}");
        Assert.Equal(GatewayResultOutcome.Succeeded, await SystemAsync(sp => sp.GetRequiredService<PaymentCommands>().RecordGatewayResultAsync(result, CancellationToken.None)));
        Assert.Equal(GatewayResultOutcome.Duplicate, await SystemAsync(sp => sp.GetRequiredService<PaymentCommands>().RecordGatewayResultAsync(result, CancellationToken.None)));
        Assert.Equal("pending_settlement", await fixture.ScalarAsync<string>("SELECT status::text FROM transaction.fee_item WHERE id = @id", ("id", Guid.Parse(Fee("registration_fee")))));
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.payment_transaction WHERE provider_txn_ref = @r", ("r", result.ProviderTxnRef)));

        // Chưa đối soát: chưa hoàn tất đăng bộ được (pending_settlement chưa đủ).
        var notYet = await Assert.ThrowsAsync<Gddd.Errors.GdddException>(() => AsOfficerAsync(Leader, sp =>
            sp.GetRequiredService<CaseStepCommands>().CompleteRegistrationAsync(Guid.Parse(p.Id), Guid.NewGuid(), Signature(), null, CancellationToken.None)));
        Assert.Equal("CASE_INVALID_TRANSITION", notYet.Code);

        // Kho bạc có hai bút toán khớp mã hồ sơ và số tiền.
        fixture.Treasury.Credit(order.Data["transfer_memo"]!.GetValue<string>(), 38_350_000);
        fixture.Treasury.Credit(online.Data["transfer_memo"]!.GetValue<string>(), 9_500_000);
        await ReconcileAsync();
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.fee_item WHERE case_id = @id AND status <> 'paid'", ("id", Guid.Parse(p.Id))));
        EventSchemas.AssertValid(await Wait.ForEventAsync(fixture.Events, "payment.settled", e => e["payment_order_id"]?.GetValue<string>() == orderId));

        var receipts = await Api.GetAsync(fixture.Citizen(p.Transferee), "/api/v1/me/receipts");
        Assert.True(receipts.Status == 200, receipts.Body);
        OpenApiContract.AssertResponse("/me/receipts", "get", 200, receipts.Body);
        Assert.Contains(receipts.Data.AsArray(), r => r!["receipt_no"]!.GetValue<string>() == result.ReceiptNo);

        var certificate = Guid.NewGuid();
        var (completed, _) = await AsOfficerAsync(Leader, sp =>
            sp.GetRequiredService<CaseStepCommands>().CompleteRegistrationAsync(Guid.Parse(p.Id), certificate, Signature(), null, CancellationToken.None));
        Assert.Equal(CaseState.Completed, completed.State);
        EventSchemas.AssertValid(await Wait.ForEventAsync(fixture.Events, "case.completed", e => Wait.IsCase(e, p.Id)));
        // Hoàn tất là quyết định hành chính: ghi mốc tức thời (case_approval).
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            """
            SELECT count(*) FROM transaction.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id
              AND payload->>'action_code' = 'case.complete_registration' AND payload->'ledger_record'->>'record_type' = 'case_approval'
              AND payload->>'anchor_mode' = 'immediate'
            """, ("id", p.Id)));
    }

    [Fact]
    public async Task Reconciliation_Mismatch_GoesToOfficerQueue_NotAutoFixed()
    {
        var p = await PublishedAsync();
        var created = await Api.SendAsync(fixture.Citizen(p.Transferee), HttpMethod.Post, $"/api/v1/cases/{p.Id}/escrow",
            new JsonObject { ["amount_vnd"] = Deposit, ["method"] = "bank_transfer" }, idempotent: true);
        Assert.True(created.Status == 201, created.Body);

        // Lệch số tiền: ghi amount_mismatch, đơn vẫn pending, không tạo khoản cọc.
        var wrongAmount = fixture.Treasury.Credit(p.CaseCode + " nop coc", Deposit - 1_000);
        // Ghi sai nội dung chuyển khoản: unmatched_reference.
        var noReference = fixture.Treasury.Credit("chuyen tien coc dat (gia lap)", Deposit);
        await ReconcileAsync();
        Assert.Equal("published", await StateAsync(p.Id));
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.escrow_deposit WHERE case_id = @id", ("id", Guid.Parse(p.Id))));
        var mismatchId = await fixture.ScalarAsync<Guid>("SELECT id FROM transaction.treasury_reconciliation WHERE treasury_ref = @r", ("r", wrongAmount.TreasuryRef));
        Assert.Equal("amount_mismatch", await fixture.ScalarAsync<string>("SELECT status::text FROM transaction.treasury_reconciliation WHERE id = @id", ("id", mismatchId)));
        Assert.Equal(-1_000m, await fixture.ScalarAsync<decimal>("SELECT difference_vnd FROM transaction.treasury_reconciliation WHERE id = @id", ("id", mismatchId)));
        EventSchemas.AssertValid(await Wait.ForEventAsync(fixture.Events, "payment.reconciliation_mismatch", e => e["reconciliation_id"]?.GetValue<string>() == mismatchId.ToString("D")));

        // Chạy lại: bút toán đã đối soát bỏ qua, không ghi trùng.
        await ReconcileAsync();
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.treasury_reconciliation WHERE treasury_ref = @r", ("r", wrongAmount.TreasuryRef)));

        var list = await Api.GetAsync(fixture.Officer(Leader), "/api/v1/admin/reconciliations?status=amount_mismatch&page_size=100");
        Assert.True(list.Status == 200, list.Body);
        OpenApiContract.AssertResponse("/admin/reconciliations", "get", 200, list.Body);
        Assert.Contains(list.Data.AsArray(), r => r!["id"]!.GetValue<string>() == mismatchId.ToString("D") && r["case_code"]!.GetValue<string>() == p.CaseCode);
        // Dòng chưa gắn hồ sơ chỉ phạm vi toàn thành phố thấy (chính sách p_treasury_reconciliation_officer).
        var unassignedList = await Api.GetAsync(fixture.Officer(Leader), "/api/v1/admin/reconciliations?status=unmatched_reference&page_size=100");
        Assert.DoesNotContain(unassignedList.Data.AsArray(), r => r!["treasury_ref"]?.GetValue<string>() == noReference.TreasuryRef);

        // amount_mismatch: không gán thủ công, không sửa số tiền.
        var assign = await Api.SendAsync(fixture.Officer(Leader), HttpMethod.Post, $"/api/v1/admin/reconciliations/{mismatchId}/resolve", new JsonObject
        {
            ["resolution_action"] = "manual_assign",
            ["case_id"] = p.Id,
            ["resolution_note"] = "Gán thử dòng lệch số tiền (giả lập).",
        });
        Assert.Equal(422, assign.Status);
        OpenApiContract.AssertError(assign.Body, "PAYMENT_AMOUNT_MISMATCH");

        var resolved = await Api.SendAsync(fixture.Officer(Leader), HttpMethod.Post, $"/api/v1/admin/reconciliations/{mismatchId}/resolve", new JsonObject
        {
            ["resolution_action"] = "confirm_external",
            ["resolution_note"] = "Đã chuyển cơ quan thuế xử lý phần chênh lệch (giả lập).",
        });
        Assert.True(resolved.Status == 200, resolved.Body);
        OpenApiContract.AssertResponse("/admin/reconciliations/{id}/resolve", "post", 200, resolved.Body);
        Assert.Equal("resolved", resolved.Data["status"]!.GetValue<string>());
        Assert.Equal(Leader.ToString("D"), resolved.Data["resolved_by"]!["id"]!.GetValue<string>());
        Assert.Equal("pending", await fixture.ScalarAsync<string>("SELECT status::text FROM transaction.payment_order WHERE id = @id",
            ("id", Guid.Parse(created.Data["payment_order"]!["id"]!.GetValue<string>()))));
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id AND payload->'ledger_record'->>'record_type' = 'sync_error_resolution'",
            ("id", mismatchId.ToString("D"))));

        // Ghi chú quá ngắn và hành động lạ: không nhận.
        var shortNote = await Api.SendAsync(fixture.Officer(Leader), HttpMethod.Post, $"/api/v1/admin/reconciliations/{mismatchId}/resolve",
            new JsonObject { ["resolution_action"] = "no_action", ["resolution_note"] = "ngắn" });
        Assert.Equal(400, shortNote.Status);

        // Không có treasury.reconcile.run: không chạy được đối soát.
        Assert.Equal(403, (await Api.SendAsync(fixture.Officer(FakeOfficerAccess.EscrowReaderTa), HttpMethod.Post, "/api/v1/admin/reconciliations/run", new JsonObject())).Status);
    }

    [Fact]
    public async Task Reconciliation_ManualAssign_SettlesDeposit()
    {
        var p = await PublishedAsync();
        var created = await Api.SendAsync(fixture.Citizen(p.Transferee), HttpMethod.Post, $"/api/v1/cases/{p.Id}/escrow",
            new JsonObject { ["amount_vnd"] = Deposit + 7, ["method"] = "counter" }, idempotent: true);
        Assert.True(created.Status == 201, created.Body);
        var line = fixture.Treasury.Credit("nop tien khong ghi ma (gia lap) " + Guid.NewGuid().ToString("N")[..6], Deposit + 7);
        await ReconcileAsync();
        var rowId = await fixture.ScalarAsync<Guid>("SELECT id FROM transaction.treasury_reconciliation WHERE treasury_ref = @r", ("r", line.TreasuryRef));
        Assert.Equal("unmatched_reference", await fixture.ScalarAsync<string>("SELECT status::text FROM transaction.treasury_reconciliation WHERE id = @id", ("id", rowId)));

        // Dòng chưa gắn hồ sơ: chỉ phạm vi toàn thành phố xử lý được; dùng tài khoản dịch vụ thay cán bộ cấp thành phố.
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.ForServiceAccount("test-city-wide"));
        var access = fixture.Officers.Get(Leader);
        scope.ServiceProvider.GetRequiredService<ActorContext>().SetOfficer(Leader, access.Roles.Select(r => r.RoleCode), access.PermissionCodes, [CaseType.Transfer]);
        var row = await scope.ServiceProvider.GetRequiredService<ReconciliationService>().ResolveAsync(rowId,
            new ResolveInput("manual_assign", null, Guid.Parse(p.Id), "Người nộp ghi sai nội dung; đã đối chiếu sao kê (giả lập)."), null, CancellationToken.None);
        Assert.Equal(ReconciliationStatus.Resolved, row.Status);
        Assert.Equal("deposit_held", await StateAsync(p.Id));
        Assert.Equal("holding", await fixture.ScalarAsync<string>("SELECT status::text FROM transaction.escrow_deposit WHERE case_id = @id", ("id", Guid.Parse(p.Id))));
    }

    private static SignedRequest Signature() => new("sig-gia-lap-" + Guid.NewGuid().ToString("N"), "GL-SERIAL-01", new JsonObject(), null);

    private static JsonObject Movement(string type, string treasuryRef, long amount = Deposit) => new()
    {
        ["movement_type"] = type,
        ["amount_vnd"] = amount,
        ["treasury_ref"] = treasuryRef,
        ["occurred_at"] = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("yyyy-MM-ddTHH:mm:ssK", System.Globalization.CultureInfo.InvariantCulture),
        ["legal_basis"] = "Hợp đồng công chứng (giả lập)",
        ["note"] = "Ghi nhận theo chứng từ Kho bạc (giả lập).",
    };

    private static JsonObject Condition(string code, string source) => new()
    {
        ["condition_code"] = code,
        ["result"] = "pass",
        ["data_source"] = source,
        ["source_reference"] = "Tra cứu giả lập",
    };
}
