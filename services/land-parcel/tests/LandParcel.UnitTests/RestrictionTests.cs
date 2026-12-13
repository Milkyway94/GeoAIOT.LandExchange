using System.Text.Json.Nodes;
using Gddd.Errors;
using LandParcel.Application;
using LandParcel.Domain;

namespace LandParcel.UnitTests;

/// <summary>Quy tắc miền M-06: ghi nhận, sửa, gỡ, rà hiệu lực văn bản và trade_status (dữ liệu giả lập).</summary>
public sealed class RestrictionTests
{
    private static readonly DateOnly Today = new(2026, 12, 13);
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 2, 0, 0, TimeSpan.Zero);
    private static readonly Guid Officer = Guid.CreateVersion7();

    private static Parcel NewParcel(ParcelTradeStatus trade = ParcelTradeStatus.Tradable, ParcelSyncStatus sync = ParcelSyncStatus.Matched) =>
        Parcel.Create(Guid.CreateVersion7(), "GL-R-1", "1", "1", "92TA", "ODT", 100m, LandUseTermType.Indefinite, tradeStatus: trade, syncStatus: sync);

    private static ManualRestrictionInput Input(
        RestrictionSource source = RestrictionSource.CourtManual,
        RestrictionImpact impact = RestrictionImpact.BlockAll,
        DateOnly? to = null,
        decimal? area = null,
        IReadOnlyList<VerificationConditionCode>? conditions = null) =>
        new("VB 01/GL", RestrictionType.CourtOrder, "Toà án giả lập", null, new DateOnly(2026, 12, 1), to, "Đến khi có bản án",
            impact, area, conditions ?? [VerificationConditionCode.NoDispute], source);

    private static ParcelRestriction Manual(Parcel parcel, ManualRestrictionInput? input = null) =>
        ParcelRestriction.CreateManual(Guid.CreateVersion7(), parcel.Id, parcel.AreaM2, input ?? Input(), Officer, "scan/gl.pdf", Today);

    private static string[] Fields(GdddException ex) => [.. (ex.Details ?? []).Select(d => d.Field + ":" + d.Issue)];

    [Fact]
    public void Manual_entry_requires_scan_and_manual_source()
    {
        var parcel = NewParcel();
        var noScan = Assert.Throws<GdddException>(() =>
            ParcelRestriction.CreateManual(Guid.CreateVersion7(), parcel.Id, 100m, Input(), Officer, null, Today));
        Assert.Contains("scanned_file:required_for_manual_source", Fields(noScan));

        var automatic = Assert.Throws<GdddException>(() =>
            ParcelRestriction.CreateManual(Guid.CreateVersion7(), parcel.Id, 100m, Input(RestrictionSource.IlisSync), Officer, "k", Today));
        Assert.Contains("source:not_manual_source", Fields(automatic));
    }

    [Fact]
    public void Partial_limit_needs_area_within_parcel_and_conditions_are_required()
    {
        var parcel = NewParcel();
        var ex = Assert.Throws<GdddException>(() => Manual(parcel, Input(impact: RestrictionImpact.PartialLimit, conditions: [])));
        Assert.Contains("affected_area_m2:required_for_partial_limit", Fields(ex));
        Assert.Contains("affects_condition:required", Fields(ex));

        var tooLarge = Assert.Throws<GdddException>(() => Manual(parcel, Input(impact: RestrictionImpact.PartialLimit, area: 100.01m)));
        Assert.Contains("affected_area_m2:must_be_positive_and_within_parcel_area", Fields(tooLarge));

        var ok = Manual(parcel, Input(impact: RestrictionImpact.PartialLimit, area: 40.555m));
        Assert.Equal(40.56m, ok.AffectedAreaM2);
        Assert.False(ok.IsBlockingInForce); // BR-035: hạn chế một phần vẫn giao dịch được
    }

    [Fact]
    public void Block_all_in_force_restricts_parcel_and_release_restores_tradable()
    {
        var parcel = NewParcel();
        var r = Manual(parcel);
        Assert.Equal(RestrictionStatus.Active, r.Status);

        var set = parcel.RefreshRestrictionStatus([r]);
        Assert.Equal(new TradeStatusChange(true, ParcelTradeStatus.Tradable, ParcelTradeStatus.Restricted), set);

        Assert.Equal(RestrictionStatus.Active, r.Release(Officer, "Đã có quyết định huỷ bỏ biện pháp (giả lập).", Now));
        Assert.Equal(RestrictionStatus.Released, r.Status);
        Assert.Equal(Officer, r.ReleasedBy);
        var restored = parcel.RefreshRestrictionStatus([r]);
        Assert.Equal(ParcelTradeStatus.Tradable, restored.Current);
        Assert.Null(parcel.TradeStatusReason);

        var again = Assert.Throws<GdddException>(() => r.Release(Officer, "Gỡ lần hai (giả lập) không được.", Now));
        Assert.Equal(ErrorCodes.RestrictionInvalidTransition, again.Code);
    }

    [Fact]
    public void Release_note_must_have_ten_characters()
    {
        var r = Manual(NewParcel());
        var ex = Assert.Throws<GdddException>(() => r.Release(Officer, "  ngắn  ", Now));
        Assert.Contains("release_note:min_length_10", Fields(ex));
        Assert.Equal(RestrictionStatus.Active, r.Status);
    }

    [Fact]
    public void Expired_or_pending_review_restriction_still_holds_parcel_until_released()
    {
        // BR-033 và docs/05 mục 5.11 nguyên tắc 5: hết hiệu lực hay iLIS không còn ghi nhận đều không tự gỡ.
        var parcel = NewParcel();
        var a = Manual(parcel, Input(to: new DateOnly(2026, 12, 20)));
        var b = ParcelRestriction.FromIlis(parcel.Id, "TC-GL", RestrictionType.Mortgage, "Ngân hàng giả lập", new DateOnly(2026, 1, 1), null, Today, Now);
        parcel.RefreshRestrictionStatus([a, b]);
        Assert.Equal(ParcelTradeStatus.Restricted, parcel.TradeStatus);

        Assert.Equal(RestrictionExpiryTransition.BecameExpired, a.RefreshExpiry(new DateOnly(2026, 12, 21), 30));
        Assert.True(b.MarkMissingFromIlis(Now));
        Assert.False(parcel.RefreshRestrictionStatus([a, b]).Changed);
        Assert.Equal(ParcelTradeStatus.Restricted, parcel.TradeStatus);

        a.Release(Officer, "Văn bản hết hiệu lực, đã đối chiếu (giả lập).", Now);
        Assert.False(parcel.RefreshRestrictionStatus([a, b]).Changed); // b còn chờ rà
        b.Release(Officer, "iLIS không còn ghi nhận, đã xác minh (giả lập).", Now);
        Assert.Equal(ParcelTradeStatus.Tradable, parcel.RefreshRestrictionStatus([a, b]).Current);
    }

    [Fact]
    public void Restore_goes_to_locked_when_ilis_mismatch_is_still_open()
    {
        var parcel = NewParcel(ParcelTradeStatus.Restricted, ParcelSyncStatus.MismatchedArea);
        var r = Manual(parcel);
        r.Release(Officer, "Gỡ chặn, còn lệch diện tích (giả lập).", Now);
        var change = parcel.RefreshRestrictionStatus([r]);
        Assert.Equal(ParcelTradeStatus.Locked, change.Current);
        Assert.Equal(ParcelLockPolicy.ReasonText(SyncErrorCode.AreaDiff), parcel.TradeStatusReason);
    }

    [Fact]
    public void Not_digitized_parcel_is_never_changed()
    {
        var parcel = NewParcel(ParcelTradeStatus.NotDigitized);
        Assert.False(parcel.RefreshRestrictionStatus([Manual(parcel)]).Changed);
        Assert.Equal(ParcelTradeStatus.NotDigitized, parcel.TradeStatus);
    }

    [Fact]
    public void Already_expired_document_is_recorded_expired_and_does_not_restrict()
    {
        var parcel = NewParcel();
        var r = Manual(parcel, Input(to: new DateOnly(2026, 12, 5)));
        Assert.Equal(RestrictionStatus.Expired, r.Status);
        Assert.False(parcel.RefreshRestrictionStatus([r]).Changed);
    }

    [Fact]
    public void Expiry_refresh_marks_expiring_then_expired()
    {
        var r = Manual(NewParcel(), Input(to: new DateOnly(2027, 1, 10)));
        Assert.Equal(RestrictionExpiryTransition.None, r.RefreshExpiry(Today, 20));
        Assert.Equal(RestrictionExpiryTransition.BecameExpiring, r.RefreshExpiry(Today, 30));
        Assert.Equal(RestrictionStatus.Expiring, r.Status);
        Assert.Equal(RestrictionExpiryTransition.None, r.RefreshExpiry(Today, 30));
        Assert.Equal(RestrictionExpiryTransition.BecameExpired, r.RefreshExpiry(new DateOnly(2027, 1, 11), 30));
        Assert.Equal(RestrictionStatus.Expired, r.Status);
        Assert.Equal(RestrictionExpiryTransition.None, r.RefreshExpiry(new DateOnly(2027, 2, 1), 30));
    }

    [Fact]
    public void Edit_changes_manual_document_but_not_ilis_or_released()
    {
        var parcel = NewParcel();
        var r = Manual(parcel);
        var version = r.Version;
        var changed = r.Edit(new RestrictionEdit { IssuingAuthority = PatchValue.Of("Toà án giả lập khu vực 1"), DocumentNo = PatchValue.Of("VB 01/GL") }, 100m, Today);
        Assert.Equal(["issuing_authority"], changed);
        Assert.Equal(version + 1, r.Version);

        var ilis = ParcelRestriction.FromIlis(parcel.Id, "TC-GL", RestrictionType.Mortgage, "Ngân hàng giả lập", new DateOnly(2026, 1, 1), null, Today, Now);
        Assert.Empty(ilis.Edit(new RestrictionEdit { DocumentNo = PatchValue.Of("TC-GL") }, 100m, Today)); // gửi lại nguyên giá trị
        var ex = Assert.Throws<GdddException>(() => ilis.Edit(new RestrictionEdit { DocumentNo = PatchValue.Of("KHÁC") }, 100m, Today));
        Assert.Contains("source:ilis_sync_read_only", Fields(ex));

        r.Release(Officer, "Gỡ chặn trước khi sửa (giả lập).", Now);
        Assert.Equal(ErrorCodes.RestrictionInvalidTransition,
            Assert.Throws<GdddException>(() => r.Edit(new RestrictionEdit { IssuingAuthority = PatchValue.Of("Khác") }, 100m, Today)).Code);
    }

    [Fact]
    public void Pending_review_can_be_confirmed_in_force_only_from_pending_review()
    {
        var parcel = NewParcel();
        var ilis = ParcelRestriction.FromIlis(parcel.Id, "TC-GL", RestrictionType.Mortgage, "Ngân hàng giả lập", new DateOnly(2026, 1, 1), null, Today, Now);
        Assert.Equal(ErrorCodes.RestrictionInvalidTransition, Assert.Throws<GdddException>(() => ilis.ConfirmStillInForce(Today, Now)).Code);
        ilis.MarkMissingFromIlis(Now);
        ilis.ConfirmStillInForce(Today, Now);
        Assert.Equal(RestrictionStatus.Active, ilis.Status);
    }

    [Fact]
    public void Patch_body_follows_restriction_update_request()
    {
        var (edit, status) = RestrictionInput.ParsePatch(new JsonObject
        {
            ["status"] = "active",
            ["effective_to"] = null,
            ["impact"] = "block_all",
        });
        Assert.Equal(RestrictionStatus.Active, status);
        Assert.True(edit.EffectiveTo.IsSet);
        Assert.Null(edit.EffectiveTo.Value);
        Assert.Equal(RestrictionImpact.BlockAll, edit.Impact.Value);
        Assert.False(edit.DocumentNo.IsSet);
        Assert.False(edit.AffectedAreaM2.IsSet);

        // additionalProperties: false — trường chỉ đọc của ParcelRestriction và trường ngoài lược đồ đều bị từ chối.
        var ex = Assert.Throws<GdddException>(() => RestrictionInput.ParsePatch(new JsonObject
        {
            ["district_code"] = "X",
            ["version"] = 3,
            ["released_by"] = "x",
        }));
        var fields = Fields(ex);
        Assert.Contains("district_code:unknown_field", fields);
        Assert.Contains("version:unknown_field", fields);
        Assert.Contains("released_by:unknown_field", fields);

        // minProperties: 1; status chỉ nhận "active".
        Assert.Contains("body:min_properties_1", Fields(Assert.Throws<GdddException>(() => RestrictionInput.ParsePatch(new JsonObject()))));
        Assert.Contains("status:only_active", Fields(Assert.Throws<GdddException>(() => RestrictionInput.ParsePatch(new JsonObject { ["status"] = "released" }))));
    }

    [Fact]
    public void Patch_accepts_affected_area_and_affects_condition_added_in_T2C3()
    {
        var (edit, _) = RestrictionInput.ParsePatch(new JsonObject
        {
            ["affected_area_m2"] = 12.5,
            ["affects_condition"] = new JsonArray("no_dispute", "no_seizure"),
        });
        Assert.True(edit.AffectedAreaM2.IsSet);
        Assert.Equal(12.5m, edit.AffectedAreaM2.Value);
        Assert.Equal([VerificationConditionCode.NoDispute, VerificationConditionCode.NoSeizure], edit.AffectsCondition.Value);

        var (cleared, _) = RestrictionInput.ParsePatch(new JsonObject { ["affected_area_m2"] = null });
        Assert.True(cleared.AffectedAreaM2.IsSet);
        Assert.Null(cleared.AffectedAreaM2.Value);

        var fields = Fields(Assert.Throws<GdddException>(() => RestrictionInput.ParsePatch(new JsonObject
        {
            ["affected_area_m2"] = 1.005,
            ["affects_condition"] = new JsonArray("no_right_restriction"), // kiểm bổ sung thứ năm, không phải khoản Điều 55
        })));
        Assert.Contains("affected_area_m2:multiple_of_0_01", fields);
        Assert.Contains("affects_condition:unknown_value", fields);
        Assert.Contains("affected_area_m2:minimum_0", Fields(Assert.Throws<GdddException>(() => RestrictionInput.ParsePatch(new JsonObject { ["affected_area_m2"] = -1 }))));
        Assert.Contains("affected_area_m2:must_be_number", Fields(Assert.Throws<GdddException>(() => RestrictionInput.ParsePatch(new JsonObject { ["affected_area_m2"] = "12" }))));
        Assert.Contains("affects_condition:must_be_array", Fields(Assert.Throws<GdddException>(() => RestrictionInput.ParsePatch(new JsonObject { ["affects_condition"] = "no_dispute" }))));
    }

    [Fact]
    public void Edit_with_affected_area_and_conditions_is_validated_against_impact()
    {
        var parcel = NewParcel();
        var r = Manual(parcel);
        var changed = r.Edit(new RestrictionEdit
        {
            Impact = PatchValue.Of(RestrictionImpact.PartialLimit),
            AffectedAreaM2 = PatchValue.Of<decimal?>(40m),
            AffectsCondition = PatchValue.Of<IReadOnlyList<VerificationConditionCode>>([VerificationConditionCode.NoSeizure]),
        }, parcel.AreaM2, Today);
        Assert.Contains("affected_area_m2", changed);
        Assert.Contains("affects_condition", changed);
        Assert.Equal([VerificationConditionCode.NoSeizure], r.AffectsCondition);

        // partial_limit mà bỏ diện tích: required_for_partial_limit; danh sách điều kiện rỗng: required.
        var ex = Assert.Throws<GdddException>(() => r.Edit(new RestrictionEdit
        {
            AffectedAreaM2 = PatchValue.Of<decimal?>(null),
            AffectsCondition = PatchValue.Of<IReadOnlyList<VerificationConditionCode>>([]),
        }, parcel.AreaM2, Today));
        Assert.Contains("affected_area_m2:required_for_partial_limit", Fields(ex));
        Assert.Contains("affects_condition:required", Fields(ex));
    }

    [Fact]
    public void Release_digest_is_sha256_of_jcs_object_of_docs_09_9_4a()
    {
        var id = Guid.Parse("0195f000-0000-7000-8000-00000000c001");
        var body = new JsonObject
        {
            ["signature"] = new JsonObject { ["signature_id"] = "SIG-1", ["certificate_serial"] = "CERT-1" },
            ["release_note"] = "Đã có quyết định huỷ bỏ (giả lập).",
        };
        var a = Application.Commands.RestrictionCommands.ReleaseDigest(id, 3, body);

        Assert.Equal(
            "{\"action_code\":\"restriction.release\",\"body\":{\"release_note\":\"Đã có quyết định huỷ bỏ (giả lập).\"},"
            + "\"target_id\":\"0195f000-0000-7000-8000-00000000c001\",\"target_type\":\"parcel_restriction\",\"target_version\":\"3\"}",
            a.Canonical);
        Assert.Equal(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(a.Canonical)), a.Digest);
        Assert.Equal(32, a.Digest.Length);
        Assert.NotNull(body["signature"]); // thân gốc không bị đổi

        // Khối signature không thuộc dữ liệu được ký; version, mã đối tượng, nội dung đều thuộc.
        var otherSignature = new JsonObject { ["release_note"] = "Đã có quyết định huỷ bỏ (giả lập).", ["signature"] = new JsonObject { ["signature_id"] = "SIG-2" } };
        Assert.Equal(a.Digest, Application.Commands.RestrictionCommands.ReleaseDigest(id, 3, otherSignature).Digest);
        Assert.NotEqual(a.Digest, Application.Commands.RestrictionCommands.ReleaseDigest(id, 4, body).Digest);
        Assert.NotEqual(a.Digest, Application.Commands.RestrictionCommands.ReleaseDigest(Guid.CreateVersion7(), 3, body).Digest);
        Assert.NotEqual(a.Digest, Application.Commands.RestrictionCommands.ReleaseDigest(id, 3, new JsonObject { ["release_note"] = "Nội dung khác (giả lập)." }).Digest);
    }

    [Fact]
    public void Release_body_is_parsed_with_typed_signature()
    {
        var (note, sig) = RestrictionInput.ParseRelease(new JsonObject
        {
            ["release_note"] = "Ghi chú gỡ chặn (giả lập).",
            ["signature"] = new JsonObject { ["signature_id"] = "S", ["certificate_serial"] = "C", ["signed_at"] = "2026-12-13T02:00:00Z" },
        });
        Assert.Equal("Ghi chú gỡ chặn (giả lập).", note);
        Assert.Equal(new DateTimeOffset(2026, 12, 13, 2, 0, 0, TimeSpan.Zero), sig!.SignedAt);
        var fields = Fields(Assert.Throws<GdddException>(() => RestrictionInput.ParseRelease(new JsonObject
        {
            ["release_note"] = 5,
            ["signature"] = new JsonObject { ["signature_id"] = "S", ["signed_at"] = "hôm qua" },
        })));
        Assert.Contains("release_note:must_be_string", fields);
        Assert.Contains("signature.signed_at:invalid_format", fields);
        Assert.Null(RestrictionInput.ParseRelease(new JsonObject { ["release_note"] = "x" }).Signature);
    }

    [Fact]
    public void Invalid_signature_maps_to_auth_signature_invalid()
    {
        var ex = SignatureErrors.Invalid("certificate_revoked");
        if (ErrorCatalog.IsKnown(SignatureErrors.AuthSignatureInvalid))
        {
            var known = Assert.IsType<GdddException>(ex);
            Assert.Equal(SignatureErrors.AuthSignatureInvalid, known.Code);
            Assert.Equal(403, known.Definition.HttpStatus);
        }
        else
        {
            Assert.Equal("certificate_revoked", Assert.IsType<SignatureInvalidException>(ex).Reason);
        }
    }

    [Fact]
    public void Create_body_reports_every_invalid_field()
    {
        var ex = Assert.Throws<GdddException>(() => RestrictionInput.ParseCreate(new CreateRestrictionRequest
        {
            RestrictionType = "kê_biên",
            Impact = "block_all",
            Source = "court_manual",
            EffectiveFrom = "01/12/2026",
            AffectsCondition = ["no_right_restriction"],
        }));
        var fields = Fields(ex);
        Assert.Contains("restriction_type:unknown_value", fields);
        Assert.Contains("effective_from:invalid_format", fields);
        Assert.Contains("affects_condition:unknown_value", fields); // Điều 55 đúng bốn khoản
        Assert.Contains("parcel_code:required", fields);
    }

    [Fact]
    public void Signature_is_required_for_release()
    {
        Assert.Equal(ErrorCodes.AuthSignatureRequired,
            Assert.Throws<GdddException>(() => RestrictionInput.RequireSignature(new SignatureInput("sig", " ", null))).Code);
    }

    [Fact]
    public void Idempotency_id_is_per_officer_and_key()
    {
        var a = Application.Commands.RestrictionCommands.IdFor(Officer, "k-1");
        Assert.Equal(a, Application.Commands.RestrictionCommands.IdFor(Officer, "k-1"));
        Assert.NotEqual(a, Application.Commands.RestrictionCommands.IdFor(Officer, "k-2"));
        Assert.NotEqual(a, Application.Commands.RestrictionCommands.IdFor(Guid.CreateVersion7(), "k-1"));
    }
}
