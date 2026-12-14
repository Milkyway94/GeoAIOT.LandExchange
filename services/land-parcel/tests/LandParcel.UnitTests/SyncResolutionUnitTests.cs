using System.Text;
using Gddd.Errors;
using LandParcel.Domain;
using LandParcel.Infrastructure.Messaging;

namespace LandParcel.UnitTests;

// Thửa giả lập, không phải dữ liệu địa chính thật.
public sealed class SyncResolutionUnitTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 2, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 13);
    private static readonly Guid Officer = Guid.CreateVersion7();

    private static Parcel Locked(SyncErrorCode code = SyncErrorCode.MismatchOwner, string? legacy = null)
    {
        var parcel = Parcel.Create(Guid.CreateVersion7(), "GL-SR-1", "12", "148", "92NK", "ODT", 125.4m, LandUseTermType.Indefinite,
            legacyAdminUnitCode: legacy, tradeStatus: ParcelTradeStatus.Tradable, syncStatus: ParcelSyncStatus.Matched,
            addressResolutionStatus: AddressResolutionStatus.NeedsManual);
        parcel.ApplySyncError(code);
        return parcel;
    }

    private static ParcelRestriction Restriction(Parcel parcel, DateOnly? effectiveTo) =>
        ParcelRestriction.CreateManual(Guid.CreateVersion7(), parcel.Id, parcel.AreaM2,
            new ManualRestrictionInput("QĐ GL", RestrictionType.CourtOrder, "Toà án giả lập", null, new DateOnly(2025, 1, 1), effectiveTo, null,
                RestrictionImpact.BlockAll, null, [VerificationConditionCode.NoDispute], RestrictionSource.CourtManual),
            Officer, "scan/gl.pdf", Today);

    [Fact]
    public void Unlock_returns_locked_parcel_to_tradable_and_clears_mismatch()
    {
        var parcel = Locked();
        var outcome = parcel.UnlockAfterSyncResolution([]);

        Assert.True(outcome.Changed);
        Assert.Equal(ParcelTradeStatus.Locked, outcome.PreviousTradeStatus);
        Assert.Equal(ParcelTradeStatus.Tradable, parcel.TradeStatus);
        Assert.Equal(ParcelSyncStatus.Matched, parcel.SyncStatus);
        Assert.Null(parcel.TradeStatusReason);
        Assert.False(parcel.UnlockAfterSyncResolution([]).Changed); // giao lại: không đổi
    }

    [Fact]
    public void Unlock_keeps_parcel_restricted_while_a_block_all_restriction_is_not_released()
    {
        var parcel = Locked(SyncErrorCode.AreaDiff);
        var expired = Restriction(parcel, new DateOnly(2026, 1, 1)); // hết hiệu lực nhưng chưa gỡ (BR-033)
        Assert.Equal(RestrictionStatus.Expired, expired.Status);

        parcel.UnlockAfterSyncResolution([expired]);

        Assert.Equal(ParcelTradeStatus.Restricted, parcel.TradeStatus);
        Assert.Equal(ParcelSyncStatus.Matched, parcel.SyncStatus);
    }

    [Fact]
    public void Mismatch_lock_release_drives_parcel_unlocked_even_when_restriction_holds()
    {
        // Thửa khoá do lệch, có văn bản chặn chưa gỡ: khoá do lệch được gỡ (phát parcel.unlocked), thửa vẫn restricted.
        var restricted = Locked(SyncErrorCode.AreaDiff);
        var outcome = restricted.UnlockAfterSyncResolution([Restriction(restricted, null)]);
        Assert.True(outcome.MismatchLockReleased);
        Assert.Equal(ParcelTradeStatus.Restricted, outcome.TradeStatus);

        // Giao lại: không còn khoá do lệch nào để gỡ, không phát lần hai.
        Assert.False(restricted.UnlockAfterSyncResolution([]).MismatchLockReleased);

        // Thửa chưa từng khoá do lệch: không phát.
        var clean = Parcel.Create(Guid.CreateVersion7(), "GL-SR-2", "12", "149", "92NK", "ODT", 100m, LandUseTermType.Indefinite,
            tradeStatus: ParcelTradeStatus.Tradable, syncStatus: ParcelSyncStatus.Matched);
        Assert.False(clean.UnlockAfterSyncResolution([]).MismatchLockReleased);

        // trade_status rời locked dù sync_status không còn mã lệch: vẫn là gỡ khoá.
        Assert.True(new SyncUnlockOutcome(true, ParcelTradeStatus.Locked, ParcelTradeStatus.Tradable, ParcelSyncStatus.Matched, ParcelSyncStatus.Matched).MismatchLockReleased);
    }

    [Fact]
    public void Resolved_cadastral_area_is_copied_from_ilis_and_rounded()
    {
        var parcel = Locked(SyncErrorCode.AreaDiff);
        Assert.True(parcel.ApplyResolvedCadastralArea(105.304m));
        Assert.Equal(105.30m, parcel.AreaM2Cadastral);
        Assert.Equal(125.40m, parcel.AreaM2); // CẦN CHỐT: T2.7b-AREA-BASIS
        Assert.False(parcel.ApplyResolvedCadastralArea(105.30m));
        Assert.Equal(ErrorCodes.ValidationFailed, Assert.Throws<GdddException>(() => parcel.ApplyResolvedCadastralArea(0)).Code);
    }

    [Fact]
    public void Selected_admin_unit_must_be_a_candidate_and_reselecting_is_a_no_op()
    {
        var parcel = Locked(SyncErrorCode.AddrUnresolved, legacy: "92L03");
        Assert.Throws<GdddException>(() => parcel.SelectAdminUnitFromSyncResolution("92TA", ["92NK", "92PD"], Officer, Now));

        Assert.True(parcel.SelectAdminUnitFromSyncResolution("92PD", ["92NK", "92PD"], Officer, Now));
        Assert.Equal("92PD", parcel.AdminUnitCode);
        Assert.Equal(AddressResolutionStatus.Confirmed, parcel.AddressResolutionStatus);
        Assert.Equal(Officer, parcel.AddressConfirmedBy);
        Assert.False(parcel.SelectAdminUnitFromSyncResolution("92PD", ["92NK", "92PD"], Officer, Now));
        Assert.Equal(ParcelTradeStatus.Locked, parcel.TradeStatus); // gán phường xã không tự mở khoá
    }

    [Theory]
    [InlineData(ParcelTradeStatus.Tradable, true, ParcelTradeStatus.InCase)]
    [InlineData(ParcelTradeStatus.InCase, false, ParcelTradeStatus.Tradable)]
    [InlineData(ParcelTradeStatus.InCase, true, ParcelTradeStatus.InCase)]
    [InlineData(ParcelTradeStatus.Tradable, false, ParcelTradeStatus.Tradable)]
    [InlineData(ParcelTradeStatus.Restricted, true, ParcelTradeStatus.Restricted)]
    [InlineData(ParcelTradeStatus.Locked, true, ParcelTradeStatus.Locked)]
    [InlineData(ParcelTradeStatus.NotDigitized, true, ParcelTradeStatus.NotDigitized)]
    [InlineData(ParcelTradeStatus.Restricted, false, ParcelTradeStatus.Restricted)]
    public void Case_hold_follows_priority_order(ParcelTradeStatus start, bool hasOpenCase, ParcelTradeStatus expected)
    {
        var parcel = Parcel.Create(Guid.CreateVersion7(), "GL-CH-1", "1", "1", "92TA", "ODT", 50m, LandUseTermType.Indefinite,
            tradeStatus: start, syncStatus: ParcelSyncStatus.Matched);
        var change = parcel.SetCaseHold(hasOpenCase, "CT-NK-025-148");

        Assert.Equal(expected, parcel.TradeStatus);
        Assert.Equal(start != expected, change.Changed);
        if (expected == ParcelTradeStatus.InCase && change.Changed)
        {
            Assert.Equal("Thửa đang có hồ sơ CT-NK-025-148 chưa kết thúc.", parcel.TradeStatusReason);
        }
    }

    [Theory]
    [InlineData(null, "Thửa đang có hồ sơ chưa kết thúc.")]
    [InlineData("", "Thửa đang có hồ sơ chưa kết thúc.")]
    [InlineData("  CT-NK-025-148 ", "Thửa đang có hồ sơ CT-NK-025-148 chưa kết thúc.")]
    public void Case_hold_reason_shows_case_code_never_case_id(string? caseCode, string expected)
    {
        var parcel = Parcel.Create(Guid.CreateVersion7(), "GL-CH-2", "1", "2", "92TA", "ODT", 50m, LandUseTermType.Indefinite,
            tradeStatus: ParcelTradeStatus.Tradable, syncStatus: ParcelSyncStatus.Matched);

        parcel.SetCaseHold(true, caseCode);

        Assert.Equal(expected, parcel.TradeStatusReason);
    }

    [Fact]
    public void Parcel_open_case_trims_case_code_and_rejects_blank()
    {
        var row = ParcelOpenCase.Open(Guid.CreateVersion7(), Guid.CreateVersion7(), " CT-NK-025-148 ", DateTimeOffset.UnixEpoch);
        Assert.Equal("CT-NK-025-148", row.CaseCode);
        Assert.ThrowsAny<ArgumentException>(() => ParcelOpenCase.Open(Guid.CreateVersion7(), Guid.CreateVersion7(), " ", DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public void Sync_error_resolved_payload_is_parsed_with_deciding_officer()
    {
        var syncErrorId = Guid.CreateVersion7();
        var parcelId = Guid.CreateVersion7();
        var officer = Guid.CreateVersion7();
        var json = $$$"""
            {"event_id":"{{{Guid.CreateVersion7()}}}","event_name":"sync.error_resolved","event_version":1,
             "occurred_at":"2026-12-13T01:00:00Z","aggregate_type":"sync_error_queue","aggregate_id":"{{{syncErrorId}}}",
             "actor":{"kind":"officer","id":"{{{officer}}}","label":"officer"},"request_id":"r-2",
             "payload":{"sync_error_id":"{{{syncErrorId}}}","parcel_id":"{{{parcelId}}}","ilis_parcel_id":"GL-ILIS-1",
                        "resolution_action":"select_admin_unit","admin_unit_code":"92PD","unlock_parcel":true}}
            """;
        var evt = SyncErrorConsumer.ParseSyncErrorResolved(ReceivedEvent.Parse(Encoding.UTF8.GetBytes(json))!);

        Assert.NotNull(evt);
        Assert.Equal(officer, evt.DecidedBy);
        Assert.Equal(parcelId, evt.ParcelId);
        Assert.Equal("select_admin_unit", evt.ResolutionAction);
        Assert.Equal("92PD", evt.AdminUnitCode);
        Assert.True(evt.UnlockParcel);
    }

    [Theory]
    [InlineData("\"resolution_action\":\"auto_fix\",\"unlock_parcel\":true,\"parcel_id\":null,\"ilis_parcel_id\":null,\"admin_unit_code\":null")]
    [InlineData("\"resolution_action\":\"no_action\",\"parcel_id\":null,\"ilis_parcel_id\":null,\"admin_unit_code\":null")]
    [InlineData("\"resolution_action\":\"no_action\",\"unlock_parcel\":\"yes\",\"parcel_id\":null,\"ilis_parcel_id\":null,\"admin_unit_code\":null")]
    [InlineData("\"resolution_action\":\"no_action\",\"unlock_parcel\":false,\"ilis_parcel_id\":null,\"admin_unit_code\":null")]
    public void Malformed_sync_error_resolved_payload_is_rejected(string fields)
    {
        var json = $$$"""
            {"event_id":"{{{Guid.CreateVersion7()}}}","event_name":"sync.error_resolved","event_version":1,
             "actor":{"kind":"system","id":null,"label":"x"},
             "payload":{"sync_error_id":"{{{Guid.CreateVersion7()}}}",{{{fields}}}}}
            """;
        Assert.Null(SyncErrorConsumer.ParseSyncErrorResolved(ReceivedEvent.Parse(Encoding.UTF8.GetBytes(json))!));
    }
}
