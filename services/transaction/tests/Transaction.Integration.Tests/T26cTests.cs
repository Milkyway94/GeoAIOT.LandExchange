using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Transaction.Api.Auth;
using Transaction.Infrastructure.Messaging;
using static Transaction.Integration.Tests.FakeOfficerAccess;

namespace Transaction.Integration.Tests;

/// <summary>
/// T2.6c: giữ thửa qua SetParcelCaseHold khi nộp và khi kết thúc hồ sơ (đường bền outbox → case.state_changed → bộ tiêu
/// thụ thử lại), parcel.trade_status_changed, danh sách thu hồi phiên security.session_revoked (QT-SS7).
/// </summary>
public sealed class T26cTests(ServiceFixture fixture)
{
    private static ReceivedEvent Envelope(string name, JsonObject payload)
    {
        var envelope = new JsonObject
        {
            ["event_id"] = Guid.NewGuid().ToString("D"),
            ["event_name"] = name,
            ["event_version"] = 1,
            ["payload"] = payload,
        };
        return ReceivedEvent.Parse(Encoding.UTF8.GetBytes(envelope.ToJsonString()))!;
    }

    private async Task<ReceivedEvent> StateChangedAsync(string caseId, string toState)
    {
        var e = await Wait.ForEventAsync(fixture.Events, "case.state_changed", p => Wait.IsCase(p, caseId) && p["to_state"]?.GetValue<string>() == toState);
        EventSchemas.AssertValid(e);
        return ReceivedEvent.Parse(e.Value.Span)!;
    }

    private async Task RejectAsync(string id)
    {
        var officer = fixture.Officer(OfficerTa);
        var rejected = await Api.SendAsync(officer, HttpMethod.Post, $"/api/v1/admin/cases/{id}/reject",
            new JsonObject { ["reject_reason_code"] = "no_certificate", ["signature"] = Api.Signature() },
            ifMatch: await CaseFlowTests.OfficerVersionAsync(officer, id), idempotent: true);
        Assert.True(rejected.Status == 200, rejected.Body);
    }

    [Theory]
    [InlineData("draft", "submitted", true)]
    [InlineData("draft", "cancelled", false)]
    [InlineData("submitted", "received", false)]
    [InlineData("awaiting_supplement", "submitted", false)]
    [InlineData("suspended", "verifying", false)]
    [InlineData("verifying", "rejected", true)]
    [InlineData("awaiting_supplement", "returned", true)]
    [InlineData("registering", "completed", true)]
    [InlineData("published", "cancelled", true)]
    public void Triggers_OnLeavingDraftOrReachingTerminal(string from, string to, bool expected) =>
        Assert.Equal(expected, CaseHoldEventProcessor.Triggers(from, to));

    [Fact]
    public async Task Submit_HoldsParcel_AfterTransientLandParcelFailure_ThenRetrySucceeds()
    {
        var (id, _, parcel) = await CaseFlowTests.SubmittedAsync(fixture);
        var parcelId = parcel.Info.Id;
        var evt = await StateChangedAsync(id, "submitted");
        var processor = fixture.Factory.Services.GetRequiredService<CaseHoldEventProcessor>();
        var ct = TestContext.Current.CancellationToken;

        // land-parcel-service tạm lỗi hai lần: sự kiện không được đánh dấu đã xử lý, bộ tiêu thụ thử lại tới khi được.
        fixture.ParcelHold.FailuresLeft[parcelId] = 2;
        var errors = new ConcurrentQueue<Exception>();
        var attempts = await EventRetry.RunAsync(c => processor.HandleAsync(evt, c), TimeSpan.FromMilliseconds(10), errors.Enqueue, ct);

        Assert.Equal(3, attempts);
        Assert.Equal(2, errors.Count);
        var call = Assert.Single(fixture.ParcelHold.Calls, c => c.ParcelId == parcelId);
        Assert.True(call.HasOpenCase);
        Assert.Equal(Guid.Parse(id), call.CaseId);
        // Task T4.5: mọi lời gọi có hồ sơ gửi case_code và case_ended.
        Assert.False(string.IsNullOrEmpty(call.CaseCode));
        Assert.False(call.CaseEnded);

        // Giao lại cùng event_id: khử trùng, không gọi lại.
        Assert.False(await processor.HandleAsync(evt, ct));
        Assert.Single(fixture.ParcelHold.Calls, c => c.ParcelId == parcelId);
    }

    [Fact]
    public async Task Reject_LastOpenCase_ReleasesHold()
    {
        var (id, _, parcel) = await CaseFlowTests.SubmittedAsync(fixture);
        await RejectAsync(id);
        var processor = fixture.Factory.Services.GetRequiredService<CaseHoldEventProcessor>();

        Assert.True(await processor.HandleAsync(await StateChangedAsync(id, "rejected"), TestContext.Current.CancellationToken));

        var call = Assert.Single(fixture.ParcelHold.Calls, c => c.ParcelId == parcel.Info.Id);
        Assert.False(call.HasOpenCase);
        Assert.Equal(Guid.Parse(id), call.CaseId);
        Assert.True(call.CaseEnded);
        Assert.False(string.IsNullOrEmpty(call.CaseCode));
    }

    [Fact]
    public async Task Reject_WhileAnotherOpenCaseOnParcel_KeepsHold()
    {
        var first = await CaseFlowTests.SubmittedAsync(fixture);
        var other = await CaseFlowTests.SubmittedAsync(fixture);
        var parcelId = first.Parcel.Info.Id;

        // DỮ LIỆU GIẢ LẬP: sau khi từ chối hồ sơ thứ nhất, dời hồ sơ thứ hai sang cùng thửa (ma trận tương thích không cho
        // hai hồ sơ chuyển nhượng mở cùng lúc) để thửa còn hồ sơ mở khi xử lý sự kiện.
        await RejectAsync(first.Id);
        await fixture.ExecuteAsync("UPDATE shared.transaction_case SET parcel_id = @p WHERE id = @id", ("p", parcelId), ("id", Guid.Parse(other.Id)));
        var processor = fixture.Factory.Services.GetRequiredService<CaseHoldEventProcessor>();

        Assert.True(await processor.HandleAsync(await StateChangedAsync(first.Id, "rejected"), TestContext.Current.CancellationToken));

        // Task T4.5: lời gọi cho chính hồ sơ vừa kết thúc (case_ended = true, xoá dòng bản chiếu của nó), rồi một lời gọi cho
        // hồ sơ còn mở (case_ended = false) để trade_status_reason nêu mã hồ sơ còn mở.
        var calls = fixture.ParcelHold.Calls.Where(c => c.ParcelId == parcelId).ToList();
        Assert.Equal(2, calls.Count);
        Assert.True(calls[0].HasOpenCase);
        Assert.Equal(Guid.Parse(first.Id), calls[0].CaseId);
        Assert.True(calls[0].CaseEnded);
        Assert.True(calls[1].HasOpenCase);
        Assert.Equal(Guid.Parse(other.Id), calls[1].CaseId);
        Assert.False(calls[1].CaseEnded);
        Assert.False(string.IsNullOrEmpty(calls[1].CaseCode));
    }

    [Fact]
    public async Task DraftCancelled_DoesNotCallLandParcel()
    {
        var draft = await CaseFlowTests.DraftAsync(fixture);
        var processor = fixture.Factory.Services.GetRequiredService<CaseHoldEventProcessor>();
        var evt = Envelope("case.state_changed", new JsonObject
        {
            ["case_id"] = draft.Id,
            ["case_code"] = "GL",
            ["from_state"] = "draft",
            ["to_state"] = "cancelled",
            ["step_no"] = 1,
            ["action_code"] = "cancel",
            ["reject_reason_code"] = null,
            ["current_step_due_at"] = null,
        });

        Assert.False(await processor.HandleAsync(evt, TestContext.Current.CancellationToken));
        Assert.DoesNotContain(fixture.ParcelHold.Calls, c => c.ParcelId == draft.Parcel.Info.Id);
    }

    private static ReceivedEvent TradeStatusChanged(Guid parcelId, string from, string to) =>
        Envelope("parcel.trade_status_changed", new JsonObject
        {
            ["parcel_id"] = parcelId.ToString("D"),
            ["admin_unit_code"] = Seed.UnitTa,
            ["from_status"] = from,
            ["to_status"] = to,
            ["trade_status_reason"] = null,
        });

    [Fact]
    public async Task TradeStatusChanged_ReconcilesHold_OnlyWhenOutOfSync()
    {
        var processor = fixture.Factory.Services.GetRequiredService<ParcelTradeStatusProcessor>();
        var ct = TestContext.Current.CancellationToken;
        var (id, _, withCase) = await CaseFlowTests.SubmittedAsync(fixture);
        var draft = await CaseFlowTests.DraftAsync(fixture);

        // Thửa về tradable (ví dụ sau khi mở khoá lệch dữ liệu) mà còn hồ sơ mở: đặt lại in_case.
        Assert.True(await processor.HandleAsync(TradeStatusChanged(withCase.Info.Id, "locked", "tradable"), ct));
        var hold = Assert.Single(fixture.ParcelHold.Calls, c => c.ParcelId == withCase.Info.Id);
        Assert.True(hold.HasOpenCase);
        Assert.Equal(Guid.Parse(id), hold.CaseId);
        Assert.False(hold.CaseEnded);
        Assert.False(string.IsNullOrEmpty(hold.CaseCode));

        // Đã khớp hoặc trạng thái ưu tiên cao hơn in_case: không gọi.
        Assert.False(await processor.HandleAsync(TradeStatusChanged(withCase.Info.Id, "tradable", "in_case"), ct));
        Assert.False(await processor.HandleAsync(TradeStatusChanged(withCase.Info.Id, "in_case", "restricted"), ct));
        Assert.False(await processor.HandleAsync(TradeStatusChanged(draft.Parcel.Info.Id, "in_case", "tradable"), ct));

        // Thửa ở in_case mà chỉ có hồ sơ nháp (không giữ thửa): bỏ giữ.
        Assert.True(await processor.HandleAsync(TradeStatusChanged(draft.Parcel.Info.Id, "tradable", "in_case"), ct));
        var release = Assert.Single(fixture.ParcelHold.Calls, c => c.ParcelId == draft.Parcel.Info.Id);
        Assert.False(release.HasOpenCase);
        Assert.Null(release.CaseId);
        Assert.Null(release.CaseEnded);
        Assert.Single(fixture.ParcelHold.Calls, c => c.ParcelId == withCase.Info.Id);
    }

    private static ReceivedEvent SessionRevoked(string sid, DateTimeOffset until) =>
        Envelope("security.session_revoked", new JsonObject
        {
            ["sid"] = sid,
            ["officer_id"] = OfficerTa.ToString("D"),
            ["revoked_until"] = until.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
            ["revoked_by_self"] = false,
            ["reason"] = "Thu hồi phiên (giả lập)",
        });

    [Fact]
    public async Task SessionRevoked_RejectsSidBeforeCallingIdentity_UntilRevokedUntil()
    {
        var processor = fixture.Factory.Services.GetRequiredService<SessionRevokedProcessor>();
        var ct = TestContext.Current.CancellationToken;
        var sid = "sid-t26c-" + Guid.NewGuid().ToString("N");

        var before = await Api.GetAsync(fixture.WithToken(fixture.Token(AuthOptions.OfficerScheme, OfficerTa, sid: sid)), "/api/v1/admin/cases");
        Assert.True(before.Status == 200, before.Body);

        Assert.True(await processor.HandleAsync(SessionRevoked(sid, DateTimeOffset.UtcNow.AddMinutes(10)), ct));
        var lookupsBefore = fixture.Officers.Lookups.Count(l => l.Sid == sid);
        var after = await Api.GetAsync(fixture.WithToken(fixture.Token(AuthOptions.OfficerScheme, OfficerTa, sid: sid)), "/api/v1/admin/cases");
        Assert.Equal(401, after.Status);
        OpenApiContract.AssertError(after.Body, "AUTH_REQUIRED");

        // Bị chặn ở danh sách thu hồi cục bộ, không tới identity-service (identity-service vẫn báo phiên còn hiệu lực).
        Assert.Equal(lookupsBefore, fixture.Officers.Lookups.Count(l => l.Sid == sid));

        // revoked_until đã qua: token đã hết hạn tự nhiên, không cần giữ sid.
        var expired = "sid-t26c-expired-" + Guid.NewGuid().ToString("N");
        Assert.False(await processor.HandleAsync(SessionRevoked(expired, DateTimeOffset.UtcNow.AddMinutes(-1)), ct));
        var ok = await Api.GetAsync(fixture.WithToken(fixture.Token(AuthOptions.OfficerScheme, OfficerTa, sid: expired)), "/api/v1/admin/cases");
        Assert.True(ok.Status == 200, ok.Body);
    }
}
