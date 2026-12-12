using System.Text;
using System.Text.Json.Nodes;
using Gddd.Errors;
using LandParcel.Application;
using LandParcel.Domain;
using LandParcel.Infrastructure.Messaging;

namespace LandParcel.UnitTests;

public sealed class ApplicationTests
{
    [Fact]
    public void Enum_text_matches_postgres_values()
    {
        Assert.Equal("not_digitized", EnumText.Of(ParcelTradeStatus.NotDigitized));
        Assert.Equal("mismatched_owner", EnumText.Of(ParcelSyncStatus.MismatchedOwner));
        Assert.Equal("e_addr_unresolved", EnumText.Of(SyncErrorCode.AddrUnresolved));
        Assert.Equal("joint_household", EnumText.Of(OwnershipForm.JointHousehold));
        Assert.True(EnumText.TryParse<ParcelTradeStatus>("in_case", out var s));
        Assert.Equal(ParcelTradeStatus.InCase, s);
        Assert.False(EnumText.TryParse<ParcelTradeStatus>("InCase", out _));
    }

    [Fact]
    public void Record_hash_is_order_independent_lowercase_sha256()
    {
        var a = new JsonObject { ["b"] = 1, ["a"] = "giả-lập" };
        var b = new JsonObject { ["a"] = "giả-lập", ["b"] = 1 };
        var hash = RecordHash.Of(a);

        Assert.Equal(hash, RecordHash.Of(b));
        Assert.Matches("^[0-9a-f]{64}$", hash);
        var canonical = RecordHash.Canonical(a);
        Assert.StartsWith("{\"a\":", canonical, StringComparison.Ordinal);
        Assert.EndsWith(",\"b\":1}", canonical, StringComparison.Ordinal);
        Assert.DoesNotContain(' ', canonical);
    }

    [Fact]
    public void Officer_without_permission_is_denied()
    {
        var actor = new ActorContext();
        actor.SetOfficer(Guid.CreateVersion7(), ["commune_officer"], [Permissions.ParcelRead]);

        actor.Require(Permissions.ParcelRead);
        var ex = Assert.Throws<GdddException>(() => actor.Require(Permissions.ParcelAdminUnitResolve));
        Assert.Equal(ErrorCodes.PermissionDenied, ex.Code);
    }

    [Fact]
    public void Public_and_citizen_actors_never_hold_officer_permissions()
    {
        var pub = new ActorContext();
        pub.SetPublic();
        Assert.Throws<GdddException>(() => pub.Require(Permissions.ParcelRead));
        var citizen = new ActorContext();
        citizen.SetCitizen(Guid.CreateVersion7());
        Assert.Throws<GdddException>(() => citizen.Require(Permissions.ParcelRead));
        Assert.Throws<GdddException>(() => citizen.RequireOfficerId());
    }

    [Fact]
    public void Actor_can_be_set_only_once()
    {
        var actor = new ActorContext();
        actor.SetPublic();
        Assert.Throws<InvalidOperationException>(() => actor.SetSystem("x"));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 20)]
    [InlineData(1, 101)]
    public void Page_bounds_are_validated(int page, int size)
    {
        var ex = Assert.Throws<GdddException>(() => PageRequest.Create(page, size));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
    }

    [Fact]
    public void Spatial_filter_validates_bbox_and_radius()
    {
        var options = new SpatialOptions();
        var f = SpatialFilter.Parse("105.7,10.0,105.8,10.1", 105.75, 10.05, 300, null, options);
        Assert.Equal(4, f.Bbox!.Length);
        Assert.Equal(300, f.RadiusMeters);

        Assert.Throws<GdddException>(() => SpatialFilter.Parse("105.8,10.0,105.7,10.1", null, null, null, null, options));
        Assert.Throws<GdddException>(() => SpatialFilter.Parse("a,b,c,d", null, null, null, null, options));
        Assert.Throws<GdddException>(() => SpatialFilter.Parse(null, 105.75, 10.05, options.MaxRadiusMeters + 1, null, options));
        Assert.Throws<GdddException>(() => SpatialFilter.Parse(null, 105.75, null, null, null, options));
    }

    [Fact]
    public void Sync_error_event_payload_is_parsed()
    {
        var syncErrorId = Guid.CreateVersion7();
        var parcelId = Guid.CreateVersion7();
        var json = $$$"""
            {"event_id":"{{{Guid.CreateVersion7()}}}","event_name":"sync.error_queued","event_version":1,
             "occurred_at":"2026-03-02T01:00:00Z","aggregate_type":"sync_error","aggregate_id":"{{{syncErrorId}}}",
             "actor":{"kind":"system","id":null,"label":"ilis-sync"},"request_id":"r-1",
             "payload":{"sync_error_id":"{{{syncErrorId}}}","error_code":"e_mismatch_owner","parcel_id":"{{{parcelId}}}","occurrence_count":2}}
            """;
        var received = ReceivedEvent.Parse(Encoding.UTF8.GetBytes(json));
        Assert.NotNull(received);
        var evt = SyncErrorConsumer.ParseSyncErrorQueued(received);

        Assert.NotNull(evt);
        Assert.Equal(syncErrorId, evt.SyncErrorId);
        Assert.Equal(parcelId, evt.ParcelId);
        Assert.Equal("e_mismatch_owner", evt.ErrorCode);
        Assert.Equal(2, evt.OccurrenceCount);
        Assert.Equal("r-1", evt.RequestId);
    }

    [Fact]
    public void Malformed_envelope_is_ignored()
    {
        Assert.Null(ReceivedEvent.Parse(Encoding.UTF8.GetBytes("{}")));
        Assert.Null(ReceivedEvent.Parse(Encoding.UTF8.GetBytes("not json")));
    }
}
