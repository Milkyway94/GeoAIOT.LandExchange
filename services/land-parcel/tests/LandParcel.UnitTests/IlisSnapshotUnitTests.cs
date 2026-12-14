using System.Text;
using Gddd.Errors;
using LandParcel.Application;
using LandParcel.Application.Commands;
using LandParcel.Domain;
using LandParcel.Infrastructure.Messaging;

namespace LandParcel.UnitTests;

/// <summary>Áp ảnh dữ liệu iLIS vào bản sao: quy tắc miền, khử trùng, đọc payload (dữ liệu giả lập).</summary>
public sealed class IlisSnapshotUnitTests
{
    private static readonly DateTimeOffset Fetched = new(2026, 12, 2, 3, 0, 0, TimeSpan.Zero);

    private static Parcel NewParcel(ParcelSyncStatus sync = ParcelSyncStatus.Syncing, ParcelTradeStatus trade = ParcelTradeStatus.Tradable) =>
        Parcel.Create(Guid.CreateVersion7(), "GL-1", "1", "1", "92TA", "ODT", 100m, LandUseTermType.Indefinite, tradeStatus: trade, syncStatus: sync);

    [Fact]
    public void Normalize_timestamps_converts_plus_seven_to_utc_same_instant()
    {
        var plusSeven = TimeSpan.FromHours(7);
        var evt = new IlisParcelSnapshotEvent(
            Guid.CreateVersion7(), null, "GL-ILIS-1", null, null,
            new DateTimeOffset(2026, 12, 6, 9, 0, 0, plusSeven), new DateTimeOffset(2026, 12, 6, 10, 0, 0, plusSeven),
            new IlisSnapshotParcel("1", "1", "92TA", null, 100m, "ODT", LandUseTermType.Indefinite, null), [], [], []);

        var normalized = IlisSnapshotCommands.NormalizeTimestamps(evt);

        Assert.Equal(new DateTimeOffset(2026, 12, 6, 2, 0, 0, TimeSpan.Zero), normalized.SourceUpdatedAt);
        Assert.Equal(TimeSpan.Zero, normalized.SourceUpdatedAt!.Value.Offset);
        Assert.Equal(new DateTimeOffset(2026, 12, 6, 3, 0, 0, TimeSpan.Zero), normalized.FetchedAt);
        Assert.Equal(TimeSpan.Zero, normalized.FetchedAt.Offset);
        Assert.Null(IlisSnapshotCommands.NormalizeTimestamps(evt with { SourceUpdatedAt = null }).SourceUpdatedAt);
    }

    [Fact]
    public void Dedup_id_is_deterministic_per_event_and_rfc_version_8()
    {
        var eventId = Guid.CreateVersion7();
        var a = IlisSnapshotCommands.DedupEventId(eventId);
        Assert.Equal(a, IlisSnapshotCommands.DedupEventId(eventId));
        Assert.NotEqual(a, IlisSnapshotCommands.DedupEventId(Guid.CreateVersion7()));
        Assert.Equal('8', a.ToString("D")[14]);
    }

    [Fact]
    public void Apply_copies_ilis_fields_and_marks_matched_from_syncing()
    {
        var parcel = NewParcel();
        var changed = parcel.ApplyIlisData("ILIS-1", "2", "3", "Địa chỉ giả lập", 101.456m, "ONT", LandUseTermType.Indefinite, null, null, Fetched);

        Assert.Contains(Parcel.Fields.AreaM2Cadastral, changed);
        Assert.Contains(Parcel.Fields.SyncStatus, changed);
        Assert.Equal(101.46m, parcel.AreaM2Cadastral);
        Assert.Equal(100m, parcel.AreaM2);
        Assert.Equal("92TA", parcel.AdminUnitCode);
        Assert.Equal(ParcelSyncStatus.Matched, parcel.SyncStatus);
        Assert.Equal(Fetched, parcel.SyncedAt);
    }

    [Fact]
    public void Apply_does_not_clear_a_reported_mismatch()
    {
        var parcel = NewParcel(ParcelSyncStatus.MismatchedOwner, ParcelTradeStatus.Locked);
        var changed = parcel.ApplyIlisData("ILIS-1", "1", "1", null, 100m, "ODT", LandUseTermType.Indefinite, null, null, Fetched);

        Assert.DoesNotContain(Parcel.Fields.SyncStatus, changed);
        Assert.Equal(ParcelSyncStatus.MismatchedOwner, parcel.SyncStatus);
        Assert.Equal(ParcelTradeStatus.Locked, parcel.TradeStatus);
    }

    [Fact]
    public void Apply_rejects_fixed_term_without_end_date_and_other_ilis_id()
    {
        var parcel = NewParcel();
        var ex = Assert.Throws<GdddException>(() =>
            parcel.ApplyIlisData("ILIS-1", "1", "1", null, 100m, "ODT", LandUseTermType.FixedTerm, null, null, Fetched));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);

        parcel.ApplyIlisData("ILIS-1", "1", "1", null, 100m, "ODT", LandUseTermType.Indefinite, null, null, Fetched);
        Assert.Throws<GdddException>(() =>
            parcel.ApplyIlisData("ILIS-2", "1", "1", null, 100m, "ODT", LandUseTermType.Indefinite, null, null, Fetched));
    }

    [Fact]
    public void Source_updated_at_is_recorded_and_older_snapshot_is_detected()
    {
        var parcel = NewParcel();
        var t1 = new DateTimeOffset(2026, 12, 1, 3, 0, 0, TimeSpan.Zero);
        Assert.False(parcel.IsOlderThanReplica(t1)); // chưa có giá trị đang lưu: không so được

        var changed = parcel.ApplyIlisData("ILIS-1", "1", "1", null, 100m, "ODT", LandUseTermType.Indefinite, null, t1, Fetched);
        Assert.Contains(Parcel.Fields.SourceUpdatedAt, changed);
        Assert.Equal(t1, parcel.SourceUpdatedAt);

        Assert.True(parcel.IsOlderThanReplica(t1.AddMinutes(-1)));
        Assert.False(parcel.IsOlderThanReplica(t1));
        Assert.False(parcel.IsOlderThanReplica(t1.AddMinutes(1)));
        Assert.False(parcel.IsOlderThanReplica(null)); // iLIS không trả (CC-08): không suy đoán thứ tự

        // Ảnh không có source_updated_at: ghi đúng null, không giữ giá trị cũ, không lấy synced_at thay.
        parcel.ApplyIlisData("ILIS-1", "1", "1", null, 100m, "ODT", LandUseTermType.Indefinite, null, null, Fetched);
        Assert.Null(parcel.SourceUpdatedAt);
    }

    [Fact]
    public void Restriction_in_force_restricts_but_never_overrides_not_digitized()
    {
        var today = new DateOnly(2026, 12, 2);
        var seizure = ParcelRestriction.FromIlis(Guid.CreateVersion7(), "KB-1", RestrictionType.Seizure, "Cơ quan giả lập", today, null, today, Fetched);
        Assert.Equal([VerificationConditionCode.NoSeizure], seizure.AffectsCondition);
        Assert.Equal(RestrictionSource.IlisSync, seizure.Source);

        var parcel = NewParcel();
        Assert.True(parcel.ApplyRestrictedStatus(seizure));
        Assert.Equal(ParcelTradeStatus.Restricted, parcel.TradeStatus);

        var notDigitized = NewParcel(trade: ParcelTradeStatus.NotDigitized);
        Assert.False(notDigitized.ApplyRestrictedStatus(seizure));
        Assert.Equal(ParcelTradeStatus.NotDigitized, notDigitized.TradeStatus);
    }

    [Fact]
    public void Expired_restriction_on_arrival_is_not_in_force_and_missing_one_goes_to_review()
    {
        var today = new DateOnly(2026, 12, 2);
        var expired = ParcelRestriction.FromIlis(Guid.CreateVersion7(), "TC-1", RestrictionType.Mortgage, "Ngân hàng giả lập",
            new DateOnly(2020, 1, 1), new DateOnly(2021, 1, 1), today, Fetched);
        Assert.Equal(RestrictionStatus.Expired, expired.Status);
        Assert.False(expired.MarkMissingFromIlis(Fetched));

        var active = ParcelRestriction.FromIlis(Guid.CreateVersion7(), "TC-2", RestrictionType.Mortgage, "Ngân hàng giả lập", today, null, today, Fetched);
        Assert.True(active.MarkMissingFromIlis(Fetched));
        Assert.Equal(RestrictionStatus.PendingReview, active.Status);
    }

    [Theory]
    [InlineData("Phường Tân An", "phuong tan an")]
    [InlineData("  XÃ   Phong Điền ", "xa phong dien")]
    [InlineData("Ô Môn", "o mon")]
    public void Folding_removes_vietnamese_diacritics(string input, string expected) =>
        Assert.Equal(expected, TextFolding.Fold(input));

    [Fact]
    public void Consumer_parses_valid_payload_and_rejects_malformed()
    {
        const string valid = """
            {"event_id":"0195f000-0000-7000-8000-0000000000f1","event_name":"ilis.parcel_snapshot_synced","event_version":1,
             "request_id":"req-1","payload":{"ilis_parcel_id":"ILIS-1","parcel_id":null,"sync_job_id":null,"source_updated_at":null,
             "fetched_at":"2026-12-02T03:00:00Z","parcel":{"map_sheet_no":"1","parcel_no":"2","admin_unit_code":null,"address_text":null,
             "area_m2":"10.50","land_type_code":"ODT","term_type":"fixed_term","term_end_date":"2040-01-01"},
             "certificates":[{"ilis_certificate_id":null,"certificate_no":"C-1","issued_date":null,"status":"issued"}],
             "land_users":[{"owner_kind":"organization","owner_ref_hash":null,"owner_ref_masked":null,"owner_name_masked":"C. T.","share_ratio":"0.5"}],
             "restrictions":[]}}
            """;
        var evt = IlisSnapshotConsumer.Parse(ReceivedEvent.Parse(Encoding.UTF8.GetBytes(valid))!);
        Assert.NotNull(evt);
        Assert.Equal(10.50m, evt.Parcel.AreaM2);
        Assert.Equal(LandUseTermType.FixedTerm, evt.Parcel.TermType);
        Assert.Equal(new DateOnly(2040, 1, 1), evt.Parcel.TermEndDate);
        Assert.Equal(PartyKind.Organization, evt.LandUsers[0].OwnerKind);
        Assert.Equal(0.5m, evt.LandUsers[0].ShareRatio);
        Assert.Null(evt.SourceUpdatedAt);

        var malformed = valid.Replace("\"term_type\":\"fixed_term\"", "\"term_type\":\"district\"", StringComparison.Ordinal);
        Assert.Null(IlisSnapshotConsumer.Parse(ReceivedEvent.Parse(Encoding.UTF8.GetBytes(malformed))!));
    }

    [Fact]
    public void Replaced_certificate_links_only_to_a_replacement_on_the_same_parcel()
    {
        // docs/05 mục 5.2 "Giấy chứng nhận bị thay" (T4.C1, G-21).
        var parcelId = Guid.CreateVersion7();
        var old = Certificate.FromIlis(parcelId, "GL-CU", null, null, CertificateStatus.Issued, null, Fetched);
        var replacement = Certificate.FromIlis(parcelId, "GL-MOI", null, null, CertificateStatus.Issued, null, Fetched);
        var foreign = Certificate.FromIlis(Guid.CreateVersion7(), "GL-MOI", null, null, CertificateStatus.Issued, null, Fetched);

        // Chưa replaced theo iLIS thì không gắn liên kết.
        Assert.False(old.LinkReplacement(replacement));
        Assert.Null(old.ReplacedById);

        old.ApplyIlis(null, CertificateStatus.Replaced, null, Fetched);
        Assert.False(old.LinkReplacement(foreign));
        Assert.False(old.LinkReplacement(old));
        Assert.True(old.LinkReplacement(replacement));
        Assert.Equal(replacement.Id, old.ReplacedById);
        Assert.False(old.LinkReplacement(replacement));
    }
}
