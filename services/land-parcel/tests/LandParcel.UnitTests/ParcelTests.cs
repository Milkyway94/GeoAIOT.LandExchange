using Gddd.Errors;
using LandParcel.Domain;

namespace LandParcel.UnitTests;

// Thửa giả lập, không phải dữ liệu địa chính thật.
public sealed class ParcelTests
{
    private static Parcel NewParcel(ParcelTradeStatus trade = ParcelTradeStatus.Tradable, string? legacy = null) =>
        Parcel.Create(Guid.CreateVersion7(), "GL-001", "12", "148", "92TA", "ODT", 125.4m, LandUseTermType.Indefinite,
            legacyAdminUnitCode: legacy, tradeStatus: trade, syncStatus: ParcelSyncStatus.Matched);

    [Theory]
    [InlineData(SyncErrorCode.MismatchOwner, ParcelSyncStatus.MismatchedOwner)]
    [InlineData(SyncErrorCode.AreaDiff, ParcelSyncStatus.MismatchedArea)]
    [InlineData(SyncErrorCode.AddrUnresolved, ParcelSyncStatus.MismatchedAddress)]
    public void Mismatch_locks_tradable_parcel(SyncErrorCode code, ParcelSyncStatus expected)
    {
        var parcel = NewParcel();
        var outcome = parcel.ApplySyncError(code);

        Assert.True(outcome.Changed);
        Assert.Equal(ParcelTradeStatus.Tradable, outcome.PreviousTradeStatus);
        Assert.Equal(ParcelTradeStatus.Locked, parcel.TradeStatus);
        Assert.Equal(expected, parcel.SyncStatus);
        Assert.False(string.IsNullOrWhiteSpace(parcel.TradeStatusReason));
        Assert.Equal(2, parcel.Version);
    }

    [Fact]
    public void Redelivered_event_changes_nothing()
    {
        var parcel = NewParcel();
        parcel.ApplySyncError(SyncErrorCode.MismatchOwner);
        var second = parcel.ApplySyncError(SyncErrorCode.MismatchOwner);

        Assert.False(second.Changed);
        Assert.Equal(2, parcel.Version);
    }

    [Theory]
    [InlineData(ParcelTradeStatus.NotDigitized)]
    [InlineData(ParcelTradeStatus.Restricted)]
    public void Higher_priority_trade_status_is_kept(ParcelTradeStatus status)
    {
        // docs/01 mục 5: not_digitized > restricted > locked > in_case > tradable.
        var parcel = NewParcel(status);
        var outcome = parcel.ApplySyncError(SyncErrorCode.AreaDiff);

        Assert.True(outcome.Changed);
        Assert.Equal(status, parcel.TradeStatus);
        Assert.Equal(ParcelSyncStatus.MismatchedArea, parcel.SyncStatus);
    }

    [Fact]
    public void In_case_parcel_is_locked()
    {
        var parcel = NewParcel(ParcelTradeStatus.InCase);
        parcel.ApplySyncError(SyncErrorCode.MismatchOwner);
        Assert.Equal(ParcelTradeStatus.Locked, parcel.TradeStatus);
    }

    [Theory]
    [InlineData(SyncErrorCode.TreasuryRef)]
    [InlineData(SyncErrorCode.CertNotFound)]
    [InlineData(SyncErrorCode.Other)]
    public void Non_locking_codes_do_not_touch_parcel(SyncErrorCode code)
    {
        var parcel = NewParcel();
        Assert.False(parcel.ApplySyncError(code).Changed);
        Assert.Equal(ParcelTradeStatus.Tradable, parcel.TradeStatus);
        Assert.Equal(1, parcel.Version);
    }

    [Theory]
    [InlineData("e_mismatch_owner", SyncErrorCode.MismatchOwner)]
    [InlineData("e_area_diff", SyncErrorCode.AreaDiff)]
    [InlineData("e_addr_unresolved", SyncErrorCode.AddrUnresolved)]
    [InlineData("e_other", SyncErrorCode.Other)]
    public void Error_codes_parse_from_database_enum(string text, SyncErrorCode expected)
    {
        Assert.True(ParcelLockPolicy.TryParseErrorCode(text, out var code));
        Assert.Equal(expected, code);
    }

    [Theory]
    [InlineData("mismatch_owner")]
    [InlineData("E_MISMATCH_OWNER")]
    [InlineData("")]
    [InlineData(null)]
    public void Unknown_error_codes_are_rejected(string? text) =>
        Assert.False(ParcelLockPolicy.TryParseErrorCode(text, out _));

    [Fact]
    public void Officer_confirms_one_of_the_candidates()
    {
        var parcel = NewParcel(legacy: "92L03");
        var officer = Guid.CreateVersion7();
        var at = DateTimeOffset.Parse("2026-03-02T01:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        parcel.ConfirmAdminUnit("92PD", ["92NK", "92PD"], officer, at);

        Assert.Equal("92PD", parcel.AdminUnitCode);
        Assert.Equal(AddressResolutionStatus.Confirmed, parcel.AddressResolutionStatus);
        Assert.Equal(officer, parcel.AddressConfirmedBy);
        Assert.Equal(at, parcel.AddressConfirmedAt);
        var duplicate = Assert.Throws<GdddException>(() => parcel.ConfirmAdminUnit("92PD", ["92NK", "92PD"], officer, at));
        Assert.Equal(ErrorCodes.ConflictDuplicate, duplicate.Code);
    }

    [Fact]
    public void Confirm_rejects_non_candidate()
    {
        var parcel = NewParcel(legacy: "92L03");
        var ex = Assert.Throws<GdddException>(() => parcel.ConfirmAdminUnit("92CR", ["92NK", "92PD"], Guid.CreateVersion7(), DateTimeOffset.UnixEpoch));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        Assert.Equal("92TA", parcel.AdminUnitCode);
    }

    [Fact]
    public void Fixed_term_requires_end_date_and_area_must_be_positive()
    {
        Assert.Throws<GdddException>(() => Parcel.Create(Guid.CreateVersion7(), "GL-2", "1", "1", "92TA", "ODT", 10m, LandUseTermType.FixedTerm));
        Assert.Throws<GdddException>(() => Parcel.Create(Guid.CreateVersion7(), "GL-2", "1", "1", "92TA", "ODT", 0m, LandUseTermType.Indefinite));
    }
}
