using System.Text.Json.Nodes;
using Gddd.DataScope;
using Microsoft.Extensions.DependencyInjection;
using Transaction.Application;
using Transaction.Domain;
using Transaction.Infrastructure;
using Transaction.Infrastructure.Messaging;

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

    /// <summary>
    /// Hồ sơ chuyển nhượng đã công bố, thanh toán qua sàn; bên nhận chuyển nhượng gắn với công dân theo QT-C19 (đăng nhập
    /// VNeID, khớp national_id_hash), không dựng bằng SQL.
    /// </summary>
    private async Task<Published> PublishedAsync(string paymentMode = "through_platform")
    {
        var transfereeNationalId = FakeCitizens.NewNationalId();
        var (id, transferor, parcel) = await CaseFlowTests.SubmittedAsync(fixture, transfereeNationalId: transfereeNationalId);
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

        // QT-C19: bên nhận chuyển nhượng đăng nhập; service gắn case_party chưa gắn có cùng national_id_hash.
        var transferee = Guid.CreateVersion7();
        fixture.Citizens.NationalIds[transferee] = transfereeNationalId;
        var linked = await Api.GetAsync(fixture.Citizen(transferee), "/api/v1/cases/" + id);
        Assert.True(linked.Status == 200, linked.Body);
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
        // QT-F26: đơn nộp tiền cọc ghi order_kind = escrow_deposit.
        Assert.Equal("escrow_deposit", created.Data["payment_order"]!["order_kind"]!.GetValue<string>());
        Assert.Equal("escrow_deposit", await fixture.ScalarAsync<string>(
            "SELECT order_kind FROM transaction.payment_order WHERE id = @id", ("id", Guid.Parse(created.Data["payment_order"]!["id"]!.GetValue<string>()))));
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
        Assert.EndsWith(ServiceFixture.HoldingAccount[^4..], summary.Data["treasury_account_masked"]!.GetValue<string>(), StringComparison.Ordinal);

        // Giải ngân trước khi công chứng: không cho (QT-F12).
        var early = await Api.SendAsync(fixture.Officer(Leader), HttpMethod.Post, $"/api/v1/admin/escrow/{depositId}/movements", Movement("release_out", "KB-GL-REL-" + depositId[..8]), idempotent: true);
        Assert.Equal(422, early.Status);
        OpenApiContract.AssertError(early.Body, "CASE_INVALID_TRANSITION");

        // Hồ sơ vào deposit_held: gửi hồ sơ sang tổ chức công chứng qua integration-gateway (CC-203).
        Assert.True(await ProcessAsync("case.state_changed", new JsonObject
        {
            ["case_id"] = p.Id,
            ["case_code"] = p.CaseCode,
            ["from_state"] = "published",
            ["to_state"] = "deposit_held",
        }));
        var dossier = Assert.Single(fixture.Treasury.Dossiers.Values, d => d.CaseCode == p.CaseCode);
        Assert.Equal("clear", dossier.RestrictionRecheckResult);
        Assert.Equal("pass", dossier.Article55.NotRestricted);
        Assert.Equal(2, dossier.PartyRefs.Count);

        // Kết quả công chứng về qua sự kiện notary.result_received; sự kiện lặp không ghi lần hai.
        var notaryEvent = NotaryEvent(p.CaseCode);
        var notaryId = Guid.NewGuid();
        Assert.True(await ProcessAsync("notary.result_received", notaryEvent, notaryId));
        Assert.False(await ProcessAsync("notary.result_received", notaryEvent, notaryId));
        Assert.True(await ProcessAsync("notary.result_received", notaryEvent));
        Assert.Equal("contract_signing", await StateAsync(p.Id));
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.case_state_history WHERE case_id = @id AND action_code = 'notarize'", ("id", Guid.Parse(p.Id))));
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
        var releaseBody = Movement("release_out", treasuryRef);
        var released = await Api.SendAsync(fixture.Officer(Leader), HttpMethod.Post, $"/api/v1/admin/escrow/{depositId}/movements", releaseBody, idempotent: true);
        Assert.True(released.Status == 201, released.Body);
        // QT-F18 (task T3.C2): đối tượng được ký là khoản cọc, target_version = null.
        var movementCall = fixture.Signatures.Last(releaseBody["signature"]!["signature_id"]!.GetValue<string>());
        Assert.Equal("escrow.movement_record", movementCall.Action.ActionCode);
        Assert.Equal("escrow_deposit", movementCall.Action.TargetType);
        Assert.Equal(depositId, movementCall.Action.TargetId);
        Assert.Null(movementCall.Action.TargetVersion);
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
        var leader = fixture.Officer(Leader);
        Assert.Equal(403, (await Api.SendAsync(fixture.Officer(FakeOfficerAccess.EscrowReaderTa), HttpMethod.Post, $"/api/v1/admin/escrow/{depositId}/dispute",
            new JsonObject { ["dispute_note"] = "Thử không có quyền (giả lập)." }, ifMatch: await DepositVersionAsync(depositId))).Status);
        var disputed = await Api.SendAsync(leader, HttpMethod.Post, $"/api/v1/admin/escrow/{depositId}/dispute",
            new JsonObject { ["dispute_note"] = "Hai bên không thống nhất về tiền cọc (giả lập)." }, ifMatch: await DepositVersionAsync(depositId));
        Assert.True(disputed.Status == 200, disputed.Body);
        OpenApiContract.AssertResponse("/admin/escrow/{id}/dispute", "post", 200, disputed.Body);
        Assert.Equal("disputed", disputed.Data["status"]!.GetValue<string>());
        EventSchemas.AssertValid(await Wait.ForEventAsync(fixture.Events, "escrow.disputed", e => e["escrow_deposit_id"]?.GetValue<string>() == depositId));
        var refundWhileDisputed = await Api.SendAsync(fixture.Officer(Leader), HttpMethod.Post, $"/api/v1/admin/escrow/{depositId}/movements",
            Movement("refund_out", "KB-GL-REF-" + depositId[..8]), idempotent: true);
        Assert.Equal(422, refundWhileDisputed.Status);
        OpenApiContract.AssertError(refundWhileDisputed.Body, "ESCROW_DISPUTED");

        // Ra khỏi tranh chấp chỉ bằng văn bản (thoả thuận công chứng hoặc bản án), có ký số; về holding.
        var closeBody = new JsonObject
        {
            ["resolution_kind"] = "court_judgment",
            ["resolution_basis"] = "Bản án dân sự sơ thẩm (giả lập) xác định bên nhận lại tiền cọc.",
            ["document_no"] = "01/2026/DS-ST (giả lập)",
            ["document_date"] = DateTimeOffset.UtcNow.AddDays(-3).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ["document_sha256"] = new string('a', 64),
            ["signature"] = Api.Signature(),
        };
        var badKind = await Api.SendAsync(leader, HttpMethod.Post, $"/api/v1/admin/escrow/{depositId}/dispute/close",
            With(closeBody, "resolution_kind", "platform_decision"), ifMatch: await DepositVersionAsync(depositId), idempotent: true);
        Assert.Equal(400, badKind.Status);
        var closeVersion = await DepositVersionAsync(depositId);
        var closed = await Api.SendAsync(leader, HttpMethod.Post, $"/api/v1/admin/escrow/{depositId}/dispute/close", closeBody,
            ifMatch: closeVersion, idempotent: true);
        Assert.True(closed.Status == 200, closed.Body);
        // QT-F17 (task T3.C2): đối tượng được ký là khoản cọc, target_version là If-Match.
        var closeCall = fixture.Signatures.Last(closeBody["signature"]!["signature_id"]!.GetValue<string>());
        Assert.Equal("escrow.dispute_close", closeCall.Action.ActionCode);
        Assert.Equal("escrow_deposit", closeCall.Action.TargetType);
        Assert.Equal(depositId, closeCall.Action.TargetId);
        Assert.Equal(closeVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), closeCall.Action.TargetVersion);
        OpenApiContract.AssertResponse("/admin/escrow/{id}/dispute/close", "post", 200, closed.Body);
        Assert.Equal("holding", closed.Data["status"]!.GetValue<string>());
        Assert.Equal("court_judgment", closed.Data["dispute_resolution_kind"]!.GetValue<string>());
        Assert.NotNull(await fixture.ScalarAsync<DateTime?>("SELECT dispute_closed_at FROM transaction.escrow_deposit WHERE id = @id", ("id", Guid.Parse(depositId))));
        // Ghi nhận căn cứ đóng tranh chấp là sửa dữ liệu pháp lý: ghi mốc tức thời (không tắt được).
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            """
            SELECT count(*) FROM transaction.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id
              AND payload->>'action_code' = 'escrow.dispute_close' AND payload->'ledger_record'->>'record_type' = 'legal_data_change'
              AND payload->>'anchor_mode' = 'immediate' AND actor_label NOT LIKE 'officer:%'
            """, ("id", p.Id)));
        // G-05 (task T4.37): mở rồi đóng tranh chấp trên cùng khoản cọc là hai quyết định, mỗi quyết định một record_id
        // (docs/09 mục 9.6), không dùng lại id khoản cọc hay id quyết định trước.
        var disputeIds = await fixture.ScalarAsync<string[]>(
            """
            SELECT array_agg(payload->'ledger_record'->>'record_id')
              FROM transaction.outbox_event
             WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id
               AND payload->>'action_code' IN ('escrow.dispute_open', 'escrow.dispute_close')
               AND payload->'ledger_record'->>'record_type' = 'legal_data_change'
            """, ("id", p.Id));
        Assert.NotNull(disputeIds);
        Assert.Equal(2, disputeIds.Length);
        Assert.Equal(2, disputeIds.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(depositId, disputeIds);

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
        Assert.True(await ProcessAsync("notary.result_received", NotaryEvent(p.CaseCode)));
        Assert.Equal("contract_signing", await StateAsync(p.Id));

        // Hồ sơ vào contract_signing: nộp tờ khai thuế qua integration-gateway (CC-17); bên nộp chỉ là tham chiếu case_party.
        Assert.True(await ProcessAsync("case.state_changed", new JsonObject
        {
            ["case_id"] = p.Id,
            ["case_code"] = p.CaseCode,
            ["from_state"] = "published",
            ["to_state"] = "contract_signing",
        }));
        var declaration = Assert.Single(fixture.Treasury.Declarations.Values, d => d.CaseCode == p.CaseCode);
        Assert.Equal(p.Id, fixture.Treasury.TaxCaseIds[declaration.DeclarationRef]);
        Assert.Equal(1_900_000_000, declaration.DeclaredPriceVnd);
        Assert.Equal(2, declaration.Parties.Count);

        // Chưa có thông báo thuế: không bắt đầu đăng bộ được.
        var leader = fixture.Officer(Leader);
        var early = await Api.SendAsync(leader, HttpMethod.Post, $"/api/v1/admin/cases/{p.Id}/start-registration", new JsonObject(),
            ifMatch: await CaseFlowTests.OfficerVersionAsync(leader, p.Id), idempotent: true);
        Assert.Equal(422, early.Status);
        OpenApiContract.AssertError(early.Body, "CASE_INVALID_TRANSITION");

        // Thông báo nghĩa vụ tài chính về qua sự kiện tax.notice_received (không có đường nhập tay, CC-199); lặp thì bỏ qua.
        var notice = TaxNoticeEvent(p);
        Assert.True(await ProcessAsync("tax.notice_received", notice));
        Assert.True(await ProcessAsync("tax.notice_received", notice));
        Assert.Equal(3L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.fee_item WHERE case_id = @id AND determined_by = 'tax_office' AND tax_notice_no = 'TB-GL-0001'", ("id", Guid.Parse(p.Id))));

        var fees = await Api.GetAsync(fixture.Citizen(p.Transferor), $"/api/v1/cases/{p.Id}/fees");
        Assert.True(fees.Status == 200, fees.Body);
        OpenApiContract.AssertResponse("/cases/{id}/fees", "get", 200, fees.Body);
        Assert.Equal("TB-GL-0001", fees.Data["tax_notice"]!["tax_notice_no"]!.GetValue<string>());
        Assert.Equal(38_350_000, fees.Data["totals"]!["my_payable_vnd"]!.GetValue<long>());
        Assert.Equal(9_500_000, fees.Data["totals"]!["other_party_payable_vnd"]!.GetValue<long>());
        var feeItems = fees.Data["items"]!.AsArray();
        string Fee(string type) => feeItems.Single(i => i!["fee_type"]!.GetValue<string>() == type)!["id"]!.GetValue<string>();
        // QT-F23: is_mine theo bên nộp của chính công dân đăng nhập.
        Assert.True(feeItems.Single(i => i!["fee_type"]!.GetValue<string>() == "personal_income_tax")!["is_mine"]!.GetValue<bool>());
        Assert.False(feeItems.Single(i => i!["fee_type"]!.GetValue<string>() == "registration_fee")!["is_mine"]!.GetValue<bool>());
        var transfereeFees = await Api.GetAsync(fixture.Citizen(p.Transferee), $"/api/v1/cases/{p.Id}/fees");
        Assert.True(transfereeFees.Data["items"]!.AsArray().Single(i => i!["fee_type"]!.GetValue<string>() == "registration_fee")!["is_mine"]!.GetValue<bool>());

        var started = await Api.SendAsync(leader, HttpMethod.Post, $"/api/v1/admin/cases/{p.Id}/start-registration", new JsonObject { ["note"] = "Bắt đầu đăng bộ (giả lập)." },
            ifMatch: await CaseFlowTests.OfficerVersionAsync(leader, p.Id), idempotent: true);
        Assert.True(started.Status == 200, started.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}/start-registration", "post", 200, started.Body);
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
        Assert.Matches("^DN-[0-9]{4}-[0-9]{6}$", order.Data["order_code"]!.GetValue<string>());
        Assert.Equal("pending", order.Data["status"]!.GetValue<string>());
        Assert.Equal(ServiceFixture.RevenueAccount, order.Data["beneficiary_account"]!.GetValue<string>());
        Assert.Equal(ServiceFixture.TreasuryName, order.Data["beneficiary_name"]!.GetValue<string>());
        Assert.Equal("fee", order.Data["order_kind"]!.GetValue<string>());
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
        // QT-F28: return_url ngoài danh sách tiền tố bị từ chối, không gọi Cổng thanh toán.
        foreach (var bad in new[] { "https://lua-dao.invalid/ket-qua", "ung-dung-gia-lap://khac/", "https://dichvucong.gia-lap.invalid/a\u0001" })
        {
            var refused = await Api.SendAsync(fixture.Citizen(p.Transferee), HttpMethod.Post, $"/api/v1/payment-orders/{onlineId}/transactions",
                new JsonObject { ["channel_name"] = "internet_banking", ["return_url"] = bad }, idempotent: true);
            Assert.Equal(400, refused.Status);
            OpenApiContract.AssertError(refused.Body, "VALIDATION_FAILED");
            Assert.Contains("return_url", refused.Body, StringComparison.Ordinal);
        }

        Assert.Contains("not_allowed", (await Api.SendAsync(fixture.Citizen(p.Transferee), HttpMethod.Post, $"/api/v1/payment-orders/{onlineId}/transactions",
            new JsonObject { ["channel_name"] = "internet_banking", ["return_url"] = "https://lua-dao.invalid/" }, idempotent: true)).Body, StringComparison.Ordinal);
        Assert.DoesNotContain(fixture.Treasury.PaymentRequests, r => r.OrderCode == online.Data["order_code"]!.GetValue<string>());
        var txn = await Api.SendAsync(fixture.Citizen(p.Transferee), HttpMethod.Post, $"/api/v1/payment-orders/{onlineId}/transactions",
            new JsonObject { ["channel_name"] = "internet_banking", ["return_url"] = "https://dichvucong.gia-lap.invalid/ket-qua" }, idempotent: true);
        Assert.True(txn.Status == 201, txn.Body);
        OpenApiContract.AssertResponse("/payment-orders/{id}/transactions", "post", 201, txn.Body);
        Assert.StartsWith("https://thanhtoan.gia-lap.invalid/pay/", txn.Data["gateway_redirect_url"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains(fixture.Treasury.PaymentRequests, r => r.OrderCode == online.Data["order_code"]!.GetValue<string>() && r.AmountVnd == 9_500_000
            && r.ReturnUrl == "https://dichvucong.gia-lap.invalid/ket-qua");

        // Cổng báo thành công: khoản chỉ sang pending_settlement (QT-F8); báo lại cùng provider_txn_ref thì bỏ qua (QT-F7).
        var onlineCode = online.Data["order_code"]!.GetValue<string>();
        var providerRef = "DVCQG-GL-" + onlineId[..8];
        var receiptNo = "BL-GL-" + onlineId[..8];
        var gatewayEvent = new JsonObject
        {
            ["receipt_id"] = Guid.NewGuid().ToString("D"),
            ["order_code"] = onlineCode,
            ["provider_txn_ref"] = providerRef,
            ["amount_vnd"] = 9_500_000,
            ["gateway_status"] = "succeeded",
            ["paid_at"] = Iso(DateTimeOffset.UtcNow.AddMinutes(-2)),
            ["channel"] = "internet_banking",
            ["receipt_no"] = receiptNo,
            ["received_at"] = Iso(DateTimeOffset.UtcNow.AddMinutes(-1)),
        };
        Assert.True(await ProcessAsync("payment.gateway_result_received", gatewayEvent));
        Assert.True(await ProcessAsync("payment.gateway_result_received", gatewayEvent));
        Assert.Equal("pending_settlement", await fixture.ScalarAsync<string>("SELECT status::text FROM transaction.fee_item WHERE id = @id", ("id", Guid.Parse(Fee("registration_fee")))));
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.payment_transaction WHERE provider_txn_ref = @r", ("r", providerRef)));

        // Chưa đối soát: chưa hoàn tất đăng bộ được (pending_settlement chưa đủ).
        var notYet = await Api.SendAsync(leader, HttpMethod.Post, $"/api/v1/admin/cases/{p.Id}/complete-registration",
            new JsonObject { ["new_certificate_id"] = Guid.NewGuid().ToString("D"), ["signature"] = Api.Signature() },
            ifMatch: await CaseFlowTests.OfficerVersionAsync(leader, p.Id), idempotent: true);
        Assert.Equal(422, notYet.Status);
        OpenApiContract.AssertError(notYet.Body, "CASE_INVALID_TRANSITION");

        // Kho bạc có hai bút toán khớp mã hồ sơ và số tiền.
        fixture.Treasury.Credit(order.Data["transfer_memo"]!.GetValue<string>(), 38_350_000);
        fixture.Treasury.Credit(online.Data["transfer_memo"]!.GetValue<string>(), 9_500_000);
        await ReconcileAsync();
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.fee_item WHERE case_id = @id AND status <> 'paid'", ("id", Guid.Parse(p.Id))));
        EventSchemas.AssertValid(await Wait.ForEventAsync(fixture.Events, "payment.settled", e => e["payment_order_id"]?.GetValue<string>() == orderId));

        var receipts = await Api.GetAsync(fixture.Citizen(p.Transferee), "/api/v1/me/receipts");
        Assert.True(receipts.Status == 200, receipts.Body);
        OpenApiContract.AssertResponse("/me/receipts", "get", 200, receipts.Body);
        Assert.Contains(receipts.Data.AsArray(), r => r!["receipt_no"]!.GetValue<string>() == receiptNo);

        // Bắt buộc ký số.
        var unsigned = await Api.SendAsync(leader, HttpMethod.Post, $"/api/v1/admin/cases/{p.Id}/complete-registration",
            new JsonObject { ["new_certificate_id"] = Guid.NewGuid().ToString("D") }, ifMatch: await CaseFlowTests.OfficerVersionAsync(leader, p.Id), idempotent: true);
        Assert.NotEqual(200, unsigned.Status);
        Assert.Equal("registering", await StateAsync(p.Id));

        // QT-F15a: Giấy chứng nhận phải là của chính thửa, đã cấp (issued), không phải Giấy chứng nhận đang có lúc lập hồ sơ.
        foreach (var (bad, issue) in new[]
                 {
                     (Guid.NewGuid(), "not_found"),
                     (fixture.Parcels.IssueCertificate(p.Parcel.Info.Id, status: "processing"), "not_issued"),
                     (p.Parcel.Info.Certificates[0].Id, "same_as_current"),
                 })
        {
            var rejected = await Api.SendAsync(leader, HttpMethod.Post, $"/api/v1/admin/cases/{p.Id}/complete-registration",
                new JsonObject { ["new_certificate_id"] = bad.ToString("D"), ["signature"] = Api.Signature() },
                ifMatch: await CaseFlowTests.OfficerVersionAsync(leader, p.Id), idempotent: true);
            Assert.Equal(422, rejected.Status);
            OpenApiContract.AssertError(rejected.Body, "CASE_INVALID_TRANSITION");
            Assert.Contains($"\"issue\":\"{issue}\"", rejected.Body, StringComparison.Ordinal);
        }

        // Thế chấp mới nhận registration_no.
        var withRegistrationNo = await Api.SendAsync(leader, HttpMethod.Post, $"/api/v1/admin/cases/{p.Id}/complete-registration",
            new JsonObject { ["new_certificate_id"] = Guid.NewGuid().ToString("D"), ["registration_no"] = "DKTC-GL-01", ["signature"] = Api.Signature() },
            ifMatch: await CaseFlowTests.OfficerVersionAsync(leader, p.Id), idempotent: true);
        Assert.Equal(400, withRegistrationNo.Status);

        var certificate = fixture.Parcels.IssueCertificate(p.Parcel.Info.Id);
        var completed = await Api.SendAsync(leader, HttpMethod.Post, $"/api/v1/admin/cases/{p.Id}/complete-registration",
            new JsonObject { ["new_certificate_id"] = certificate.ToString("D"), ["signature"] = Api.Signature() },
            ifMatch: await CaseFlowTests.OfficerVersionAsync(leader, p.Id), idempotent: true);
        Assert.True(completed.Status == 200, completed.Body);
        OpenApiContract.AssertResponse("/admin/cases/{id}/complete-registration", "post", 200, completed.Body);
        Assert.Equal("completed", completed.Data["state"]!.GetValue<string>());
        Assert.Equal(certificate.ToString("D"), completed.Data["new_certificate_id"]!.GetValue<string>());
        var completedEvent = await Wait.ForEventAsync(fixture.Events, "case.completed", e => Wait.IsCase(e, p.Id));
        EventSchemas.AssertValid(completedEvent);
        Assert.Equal("transfer", EventSchemas.Payload(completedEvent)["case_type"]!.GetValue<string>());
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

        // QT-F21: dòng lệch xếp vào hàng đợi e_treasury_ref của integration-gateway.
        var queued = fixture.Treasury.Queued[mismatchId.ToString("D")];
        Assert.Equal("amount_mismatch", queued.ReconciliationStatus);
        Assert.Equal(Deposit - 1_000, queued.AmountVnd);
        Assert.Equal(p.Id, queued.CaseId);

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
        var closedQueue = fixture.Treasury.Closed[mismatchId.ToString("D")];
        Assert.Equal("confirm_external", closedQueue.ResolutionAction);
        Assert.Equal(Leader.ToString("D"), closedQueue.ResolvedByOfficerId);
        Assert.Equal("pending", await fixture.ScalarAsync<string>("SELECT status::text FROM transaction.payment_order WHERE id = @id",
            ("id", Guid.Parse(created.Data["payment_order"]!["id"]!.GetValue<string>()))));
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id AND payload->'ledger_record'->>'record_type' = 'sync_error_resolution'",
            ("id", mismatchId.ToString("D"))));
        // QT-I9 (docs/09 mục 9.6): record_id của sync_error_resolution là id dòng nhật ký kiểm toán quyết định,
        // bằng aggregate_id của audit.entry_recorded và bằng resolution_audit_log_id gửi sang integration-gateway.
        Assert.False(string.IsNullOrEmpty(closedQueue.ResolutionAuditLogId));
        var recordId = await fixture.ScalarAsync<string>(
            "SELECT payload->'ledger_record'->>'record_id' FROM transaction.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id AND payload->'ledger_record'->>'record_type' = 'sync_error_resolution'",
            ("id", mismatchId.ToString("D")));
        var aggregateId = await fixture.ScalarAsync<string>(
            "SELECT aggregate_id FROM transaction.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id AND payload->'ledger_record'->>'record_type' = 'sync_error_resolution'",
            ("id", mismatchId.ToString("D")));
        Assert.Equal(closedQueue.ResolutionAuditLogId, recordId);
        Assert.Equal(closedQueue.ResolutionAuditLogId, aggregateId);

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

    [Fact]
    public async Task TreasuryEntryEvent_ReconcilesDepositEarly_Idempotent()
    {
        var p = await PublishedAsync();
        var created = await Api.SendAsync(fixture.Citizen(p.Transferee), HttpMethod.Post, $"/api/v1/cases/{p.Id}/escrow",
            new JsonObject { ["amount_vnd"] = Deposit, ["method"] = "bank_transfer" }, idempotent: true);
        Assert.True(created.Status == 201, created.Body);
        var at = DateTimeOffset.UtcNow.AddMinutes(-3);
        var entry = new JsonObject
        {
            ["receipt_id"] = Guid.NewGuid().ToString("D"),
            ["treasury_ref"] = "KB-GL-EV-" + Guid.NewGuid().ToString("N")[..10],
            ["account_no"] = ServiceFixture.HoldingAccount,
            ["direction"] = "credit",
            ["amount_vnd"] = Deposit,
            ["memo"] = created.Data["payment_order"]!["transfer_memo"]!.GetValue<string>(),
            ["value_date"] = Gddd.Time.VietnamTime.ToDisplay(at).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ["occurred_at"] = Iso(at),
            ["received_at"] = Iso(at.AddSeconds(5)),
        };
        Assert.True(await ProcessAsync("treasury.statement_entry_received", entry));
        Assert.True(await ProcessAsync("treasury.statement_entry_received", entry));
        Assert.Equal("deposit_held", await StateAsync(p.Id));
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM transaction.treasury_reconciliation WHERE treasury_ref = @r",
            ("r", entry["treasury_ref"]!.GetValue<string>())));
    }

    [Fact]
    public async Task AdminEscrow_FiltersByCaseCodeAndDepositDate()
    {
        var p = await PublishedAsync();
        var depositId = await DepositHeldAsync(p);
        var leader = fixture.Officer(Leader);
        var today = Gddd.Time.VietnamTime.ToDisplay(DateTimeOffset.UtcNow).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var byCode = await Api.GetAsync(leader, $"/api/v1/admin/escrow?case_code={Uri.EscapeDataString(p.CaseCode)}&deposited_from={today}&deposited_to={today}");
        Assert.True(byCode.Status == 200, byCode.Body);
        OpenApiContract.AssertResponse("/admin/escrow", "get", 200, byCode.Body);
        Assert.Equal(depositId, Assert.Single(byCode.Data.AsArray())!["id"]!.GetValue<string>());
        var future = await Api.GetAsync(leader, $"/api/v1/admin/escrow?case_code={Uri.EscapeDataString(p.CaseCode)}&deposited_from=2999-01-01");
        Assert.Empty(future.Data.AsArray());
        var inverted = await Api.GetAsync(leader, "/api/v1/admin/escrow?deposited_from=2026-12-10&deposited_to=2026-12-01");
        Assert.Equal(400, inverted.Status);

        var summary = await Api.GetAsync(leader, "/api/v1/admin/escrow/summary");
        Assert.True(summary.Status == 200, summary.Body);
        OpenApiContract.AssertResponse("/admin/escrow/summary", "get", 200, summary.Body);
    }

    [Fact]
    public async Task Movement_WithoutSignature_IsRejected()
    {
        var p = await PublishedAsync();
        var depositId = await DepositHeldAsync(p);
        Assert.True(await ProcessAsync("notary.result_received", NotaryEvent(p.CaseCode)));
        var body = Movement("release_out", "KB-GL-NOSIG-" + depositId[..8]);
        body.Remove("signature");
        var unsigned = await Api.SendAsync(fixture.Officer(Leader), HttpMethod.Post, $"/api/v1/admin/escrow/{depositId}/movements", body, idempotent: true);
        Assert.NotEqual(201, unsigned.Status);
        Assert.Equal("holding", await fixture.ScalarAsync<string>("SELECT status::text FROM transaction.escrow_deposit WHERE id = @id", ("id", Guid.Parse(depositId))));
    }

    [Fact]
    public async Task PartyLink_OnCitizenLogin_LinksUnlinkedParty_WithAudit()
    {
        var nationalId = FakeCitizens.NewNationalId();
        var (id, _, _) = await CaseFlowTests.SubmittedAsync(fixture, transfereeNationalId: nationalId);
        var stranger = Guid.CreateVersion7();
        Assert.Equal(404, (await Api.GetAsync(fixture.Citizen(stranger), "/api/v1/cases/" + id)).Status);

        var transferee = Guid.CreateVersion7();
        fixture.Citizens.NationalIds[transferee] = nationalId;
        var first = await Api.GetAsync(fixture.Citizen(transferee), "/api/v1/cases/" + id);
        Assert.True(first.Status == 200, first.Body);
        Assert.Equal(transferee, await fixture.ScalarAsync<Guid>(
            "SELECT citizen_id FROM transaction.case_party WHERE case_id = @id AND role = 'transferee'", ("id", Guid.Parse(id))));
        Assert.Equal("national_id_hash_match", await fixture.ScalarAsync<string>(
            "SELECT citizen_link_method FROM transaction.case_party WHERE case_id = @id AND role = 'transferee' AND citizen_linked_at IS NOT NULL", ("id", Guid.Parse(id))));
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = 'case.party_link' AND payload->>'target_id' = @id",
            ("id", id)));
        // QT-C19 (task T3.C2): case.party_linked cùng giao dịch, đúng schema, người nhận là công dân vừa gắn.
        var linked = await Wait.ForEventAsync(fixture.Events, "case.party_linked", e => Wait.IsCase(e, id));
        EventSchemas.AssertValid(linked);
        var linkedPayload = EventSchemas.Payload(linked);
        Assert.Equal(transferee.ToString("D"), linkedPayload["citizen_id"]!.GetValue<string>());
        Assert.Equal("transferee", linkedPayload["party_role"]!.GetValue<string>());
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.outbox_event WHERE event_name = 'case.party_linked' AND payload->>'case_id' = @id", ("id", id)));

        // Lần đăng nhập sau: đã gắn, không ghi thêm.
        Assert.Equal(200, (await Api.GetAsync(fixture.Citizen(transferee), "/api/v1/cases/" + id)).Status);
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = 'case.party_link' AND payload->>'target_id' = @id",
            ("id", id)));
    }

    [Fact]
    public async Task NotarySubmission_PartnerRefuses_RecordsNote_NoRetry()
    {
        var p = await PublishedAsync(paymentMode: "direct_transfer");
        fixture.Treasury.NotaryRefuses[p.CaseCode] = true;
        // Đối tác từ chối có chủ đích (business): không ném lỗi (không thử lại), ghi lịch sử nội bộ.
        Assert.True(await ProcessAsync("case.state_changed", new JsonObject
        {
            ["case_id"] = p.Id,
            ["case_code"] = p.CaseCode,
            ["from_state"] = "approved",
            ["to_state"] = "published",
        }));
        Assert.Equal(1L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.case_state_history WHERE case_id = @id AND action_code = 'note' AND reason_text LIKE '%NOTARY_NOT_ACCEPTED_GIA_LAP%'",
            ("id", Guid.Parse(p.Id))));
        Assert.DoesNotContain(fixture.Treasury.Dossiers.Values, d => d.CaseCode == p.CaseCode);
        Assert.Equal("published", await StateAsync(p.Id));
    }

    /// <summary>
    /// V4 L5 (T4.26): hồ sơ đã có kết luận chính thức (đã công bố) không nhận tiền kiểm của công dân; dòng kiểm hiện hành
    /// không đổi. CẦN CHỐT: T4.26-PRECHECK-STATES.
    /// </summary>
    [Fact]
    public async Task Precheck_AfterOfficialConclusion_IsRejected_AndChecksUnchanged()
    {
        var p = await PublishedAsync();
        const string Snapshot = "SELECT string_agg(id::text || result::text || coalesce(checked_at::text, ''), ',' ORDER BY id) FROM transaction.verification_check WHERE case_id = @id AND superseded_at IS NULL";
        var before = await fixture.ScalarAsync<string>(Snapshot, ("id", Guid.Parse(p.Id)));

        var precheck = await Api.SendAsync(fixture.Citizen(p.Transferor), HttpMethod.Post, $"/api/v1/cases/{p.Id}/precheck", new JsonObject());

        Assert.Equal(422, precheck.Status);
        OpenApiContract.AssertError(precheck.Body, "CASE_INVALID_TRANSITION");
        Assert.Equal(before, await fixture.ScalarAsync<string>(Snapshot, ("id", Guid.Parse(p.Id))));
        Assert.Equal("published", await StateAsync(p.Id));
    }

    /// <summary>
    /// V4 L5 (T4.26): kết quả Điều 55 gửi tổ chức công chứng là kết luận chính thức (Article55Service.Effective), kể cả khi
    /// dòng tự kiểm hiện hành mới hơn (dữ liệu tồn trước khi precheck bị chặn theo trạng thái).
    /// </summary>
    [Fact]
    public async Task NotaryDossier_UsesOfficialConclusion_EvenWhenPreliminaryIsNewer()
    {
        var p = await PublishedAsync(paymentMode: "direct_transfer");
        var caseId = Guid.Parse(p.Id);
        Assert.Equal(4L, await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.verification_check WHERE case_id = @id AND superseded_at IS NULL AND NOT is_preliminary AND result = 'pass'", ("id", caseId)));
        // Bản tự kiểm hiện hành mới hơn kết luận chính thức và cho kết quả khác (manual_check, fail). Bảng kiểm chỉ thêm dòng
        // (BR-015): dòng tự kiểm cũ được thay bằng dòng mới, như một lần tiền kiểm.
        await fixture.ExecuteAsync(NewerPreliminarySql("verification_check", "condition_code", "manual_check", caseId));
        await fixture.ExecuteAsync(NewerPreliminarySql("supplementary_check", "check_code", "fail", caseId));
        Assert.True(await fixture.ScalarAsync<long>(
            "SELECT count(*) FROM transaction.verification_check WHERE case_id = @id AND superseded_at IS NULL AND is_preliminary AND result = 'manual_check'", ("id", caseId)) > 0);

        Assert.True(await ProcessAsync("case.state_changed", new JsonObject
        {
            ["case_id"] = p.Id,
            ["case_code"] = p.CaseCode,
            ["from_state"] = "pending_leader_approval",
            ["to_state"] = "published",
        }));

        var dossier = Assert.Single(fixture.Treasury.Dossiers.Values, d => d.CaseCode == p.CaseCode);
        Assert.Equal(
            new[] { "pass", "pass", "pass", "pass", "pass" },
            new[] { dossier.Article55.Clause1, dossier.Article55.Clause2, dossier.Article55.Clause3, dossier.Article55.Clause4, dossier.Article55.NotRestricted });
    }

    /// <summary>Thay dòng tự kiểm hiện hành của hồ sơ bằng dòng mới (checked_at sau một giờ) mang kết quả <paramref name="result"/>.</summary>
    private static string NewerPreliminarySql(string table, string codeColumn, string result, Guid caseId) => $"""
        DO $$
        DECLARE r record; nid uuid;
        BEGIN
          FOR r IN SELECT * FROM transaction.{table} WHERE case_id = '{caseId:D}' AND superseded_at IS NULL AND is_preliminary LOOP
            nid := gen_random_uuid();
            UPDATE transaction.{table} SET superseded_at = now(), superseded_by = nid WHERE id = r.id;
            INSERT INTO transaction.{table} (id, case_id, {codeColumn}, legal_clause, result, is_preliminary, data_source, checked_at)
            VALUES (nid, r.case_id, r.{codeColumn}, r.legal_clause, '{result}', true, r.data_source, now() + interval '1 hour');
          END LOOP;
        END $$;
        """;

    private async Task<bool> ProcessAsync(string eventName, JsonObject payload, Guid? eventId = null)
    {
        var processor = fixture.Factory.Services.GetRequiredService<IntegrationEventProcessor>();
        var received = new ReceivedEvent(eventId ?? Guid.NewGuid(), eventName, 1, "req-gia-lap", System.Text.Json.JsonDocument.Parse(payload.ToJsonString()).RootElement.Clone());
        return await processor.HandleAsync(received, CancellationToken.None);
    }

    private async Task<int> DepositVersionAsync(string depositId) =>
        await fixture.ScalarAsync<int>("SELECT version FROM transaction.escrow_deposit WHERE id = @id", ("id", Guid.Parse(depositId)));

    private static string Iso(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);

    private static JsonObject With(JsonObject body, string name, string value)
    {
        var copy = body.DeepClone().AsObject();
        copy[name] = value;
        return copy;
    }

    private static JsonObject NotaryEvent(string caseCode) => new()
    {
        ["receipt_id"] = Guid.NewGuid().ToString("D"),
        ["case_code"] = caseCode,
        ["dossier_ref"] = Guid.NewGuid().ToString("D"),
        ["notary_ref"] = "CC-GL-REF",
        ["outcome"] = "notarized",
        ["contract_no"] = "2026/HĐ-CC-GL",
        ["notarized_at"] = Iso(DateTimeOffset.UtcNow.AddMinutes(-10)),
        ["notary_office"] = "Văn phòng công chứng Giả Lập",
        ["refusal_reason"] = null,
        ["document_digest"] = new string('b', 64),
        ["received_at"] = Iso(DateTimeOffset.UtcNow.AddMinutes(-5)),
    };

    private static JsonObject TaxNoticeEvent(Published p) => new()
    {
        ["tracking_id"] = Guid.NewGuid().ToString("D"),
        ["case_id"] = p.Id,
        ["case_code"] = p.CaseCode,
        ["declaration_ref"] = Guid.NewGuid().ToString("D"),
        ["declaration_id"] = "TK-GL-0001",
        ["outcome"] = "determined",
        ["tax_notice_no"] = "TB-GL-0001",
        ["determined_at"] = Iso(DateTimeOffset.UtcNow.AddMinutes(-1)),
        ["due_at"] = Iso(DateTimeOffset.UtcNow.AddDays(10)),
        ["items"] = new JsonArray(
            TaxItem("personal_income_tax", "transferor", 38_000_000, "1012", "2% trên giá chuyển nhượng"),
            TaxItem("change_registration_fee", "transferor", 350_000, "2201", "Theo mức phí của Hội đồng nhân dân thành phố (giả lập)"),
            TaxItem("registration_fee", "transferee", 9_500_000, "2802", "0,5%")),
        ["total_vnd"] = 47_850_000,
        ["reject_reason"] = null,
        ["result_at"] = Iso(DateTimeOffset.UtcNow),
    };

    private static JsonObject TaxItem(string type, string role, long amount, string subItem, string rate) => new()
    {
        ["fee_type"] = type,
        ["payer_role"] = role,
        ["amount_vnd"] = amount,
        ["budget_sub_item"] = subItem,
        ["rate_desc"] = rate,
        ["waive_reason"] = null,
    };

    private static JsonObject Movement(string type, string treasuryRef, long amount = Deposit) => new()
    {
        ["movement_type"] = type,
        ["amount_vnd"] = amount,
        ["treasury_ref"] = treasuryRef,
        ["occurred_at"] = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("yyyy-MM-ddTHH:mm:ssK", System.Globalization.CultureInfo.InvariantCulture),
        ["legal_basis"] = "Hợp đồng công chứng (giả lập)",
        ["note"] = "Ghi nhận theo chứng từ Kho bạc (giả lập).",
        ["signature"] = Api.Signature(),
    };

    private static JsonObject Condition(string code, string source) => new()
    {
        ["condition_code"] = code,
        ["result"] = "pass",
        ["data_source"] = source,
        ["source_reference"] = "Tra cứu giả lập",
    };
}
