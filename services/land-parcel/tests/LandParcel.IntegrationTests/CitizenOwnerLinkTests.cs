using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using LandParcel.Application;
using LandParcel.Application.Commands;
using LandParcel.Domain;
using LandParcel.Infrastructure;
using LandParcel.Infrastructure.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace LandParcel.IntegrationTests;

/// <summary>
/// Gắn parcel_owner.citizen_id theo docs/04 QT-P1a (task T2.2h theo hợp đồng T2.C11): (a) khi công dân gọi
/// land-parcel-service, (b) khi đồng bộ iLIS tạo dòng chủ sử dụng mới. Không ghi đè dòng đã gắn công dân khác. Mọi
/// thửa, chủ sử dụng, băm là dữ liệu giả lập.
/// </summary>
public sealed class CitizenOwnerLinkTests(ServiceFixture fx)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static byte[] RandomHash() => RandomNumberGenerator.GetBytes(32);

    private static string Suffix() => RandomNumberGenerator.GetInt32(100_000, 999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private async Task<(Guid Id, string Code, string IlisId, string Sheet, string No)> InsertParcelAsync()
    {
        var id = Guid.CreateVersion7();
        var suffix = Suffix();
        var code = "GL-LK-" + suffix;
        var ilis = "GL-ILIS-LK-" + suffix;
        var sheet = "8" + suffix[..2];
        var no = suffix;
        await fx.ScalarAsync<object>(
            """
            INSERT INTO shared.land_parcel (id, parcel_code, ilis_parcel_id, map_sheet_no, parcel_no, admin_unit_code, address_text,
                address_resolution_status, land_type_code, area_m2, term_type, trade_status, sync_status, is_digitized)
            VALUES (@id, @code, @ilis, @sheet, @no, '92TA', 'Số giả lập đường Liên Kết', 'confirmed', 'ODT', 100.00, 'indefinite',
                'tradable', 'matched', true)
            """,
            ("id", id), ("code", code), ("ilis", ilis), ("sheet", sheet), ("no", no));
        return (id, code, ilis, sheet, no);
    }

    private async Task<Guid> InsertOwnerAsync(Guid parcelId, string kind, byte[] hash, Guid? citizenId = null, bool closed = false)
    {
        var id = Guid.CreateVersion7();
        await fx.ScalarAsync<object>(
            """
            INSERT INTO land_parcel.parcel_owner (id, parcel_id, owner_kind, full_name, national_id_hash, national_id_masked, citizen_id,
                is_primary, valid_to, match_status)
            VALUES (@id, @parcel, @kind::common.party_kind, 'Chủ sử dụng giả lập', @hash, '0920•••••000', @citizen, true,
                CASE WHEN @closed THEN current_date ELSE NULL END, 'matched')
            """,
            ("id", id), ("parcel", parcelId), ("kind", kind), ("hash", hash), ("citizen", (object?)citizenId ?? DBNull.Value), ("closed", closed));
        return id;
    }

    private Task<Guid?> CitizenOfAsync(Guid ownerId) =>
        fx.ScalarAsync<Guid?>("SELECT citizen_id FROM land_parcel.parcel_owner WHERE id = @id", ("id", ownerId));

    [Fact]
    public async Task Citizen_request_links_unlinked_current_owner_rows_with_same_hash_without_overwriting()
    {
        var citizen = Guid.CreateVersion7();
        var someoneElse = Guid.CreateVersion7();
        var hash = RandomHash();
        var parcel = await InsertParcelAsync();
        var conflictParcel = await InsertParcelAsync();
        var target = await InsertOwnerAsync(parcel.Id, "citizen", hash);
        var conflicting = await InsertOwnerAsync(conflictParcel.Id, "citizen", hash, someoneElse);
        var closedRow = await InsertOwnerAsync(parcel.Id, "citizen", hash, closed: true);
        var organizationRow = await InsertOwnerAsync(parcel.Id, "organization", hash);
        var otherHashRow = await InsertOwnerAsync(parcel.Id, "citizen", RandomHash());
        var versionBefore = await fx.ScalarAsync<int>("SELECT version FROM land_parcel.parcel_owner WHERE id = @id", ("id", target));

        // Trước khi identity-service trả băm: chưa gắn, công dân không thấy thửa (lớp 2 theo citizen_id).
        using (var before = await fx.Citizen(citizen).GetAsync(new Uri("/api/v1/me/parcels", UriKind.Relative), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, before.StatusCode);
            Assert.DoesNotContain(parcel.Code, await before.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        Assert.Null(await CitizenOfAsync(target));

        fx.Citizens.NationalIdHashes[citizen] = hash;
        using (var after = await fx.Citizen(citizen).GetAsync(new Uri("/api/v1/me/parcels", UriKind.Relative), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, after.StatusCode);
            var body = await after.Content.ReadAsStringAsync(Ct);
            Assert.Contains(parcel.Code, body, StringComparison.Ordinal);
            Assert.DoesNotContain(conflictParcel.Code, body, StringComparison.Ordinal);
        }

        Assert.Equal(citizen, await CitizenOfAsync(target));
        Assert.Equal(someoneElse, await CitizenOfAsync(conflicting));
        Assert.Null(await CitizenOfAsync(closedRow));
        Assert.Null(await CitizenOfAsync(organizationRow));
        Assert.Null(await CitizenOfAsync(otherHashRow));
        Assert.Equal(versionBefore + 1, await fx.ScalarAsync<int>("SELECT version FROM land_parcel.parcel_owner WHERE id = @id", ("id", target)));

        // Lặp lại không đổi gì; không phát sự kiện riêng.
        using (var again = await fx.Citizen(citizen).GetAsync(new Uri("/api/v1/me/parcels/" + parcel.Code, UriKind.Relative), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        Assert.Equal(versionBefore + 1, await fx.ScalarAsync<int>("SELECT version FROM land_parcel.parcel_owner WHERE id = @id", ("id", target)));
        Assert.Equal(0L, await fx.ScalarAsync<long>(
            "SELECT count(*) FROM land_parcel.outbox_event WHERE aggregate_id IN (@a, @b)",
            ("a", parcel.Id.ToString("D")), ("b", conflictParcel.Id.ToString("D"))));
    }

    [Fact]
    public async Task Ilis_sync_links_new_owner_rows_found_by_hash_and_leaves_others_empty()
    {
        var parcel = await InsertParcelAsync();
        await InsertOwnerAsync(parcel.Id, "citizen", RandomHash());
        var known = RandomHash();
        var unknown = RandomHash();
        var unavailable = RandomHash();
        var citizen = Guid.CreateVersion7();
        fx.Citizens.NationalIdHashes[citizen] = known;
        fx.Citizens.UnavailableHashes[Convert.ToHexString(unavailable)] = true;
        fx.LandUsers.Set(parcel.IlisId,
            new IlisLandUserDetail(PartyKind.Citizen, "Chủ mới có tài khoản giả lập", known, 0.5m),
            new IlisLandUserDetail(PartyKind.Citizen, "Chủ mới chưa có tài khoản giả lập", unknown, 0.25m),
            new IlisLandUserDetail(PartyKind.Citizen, "Chủ mới tra lỗi giả lập", unavailable, 0.25m));

        var evt = Parse(Guid.CreateVersion7(), Payload(parcel, [(known, 0.5m), (unknown, 0.25m), (unavailable, 0.25m)]));
        var scopes = fx.Factory.Services.GetRequiredService<IServiceScopeFactory>();
        IlisSnapshotHandling handling;
        await using (var scope = SystemScopes.Create(scopes, IlisSnapshotConsumer.ProcessName, evt.RequestId))
        {
            handling = await scope.ServiceProvider.GetRequiredService<IlisSnapshotCommands>().HandleAsync(evt, Ct);
        }

        Assert.Equal(IlisSnapshotHandling.Applied, handling);
        Assert.Equal(citizen, await OwnerCitizenByHashAsync(parcel.Id, known));
        Assert.Null(await OwnerCitizenByHashAsync(parcel.Id, unknown));
        Assert.Null(await OwnerCitizenByHashAsync(parcel.Id, unavailable));
    }

    private Task<Guid?> OwnerCitizenByHashAsync(Guid parcelId, byte[] hash) => fx.ScalarAsync<Guid?>(
        "SELECT citizen_id FROM land_parcel.parcel_owner WHERE parcel_id = @p AND national_id_hash = @h AND valid_to IS NULL",
        ("p", parcelId), ("h", hash));

    private static JsonObject Payload((Guid Id, string Code, string IlisId, string Sheet, string No) parcel, (byte[] Hash, decimal Share)[] users) => new()
    {
        ["ilis_parcel_id"] = parcel.IlisId,
        ["parcel_id"] = parcel.Id.ToString("D"),
        ["sync_job_id"] = null,
        ["source_updated_at"] = "2026-12-01T03:00:00Z",
        ["fetched_at"] = "2026-12-02T03:00:00Z",
        ["parcel"] = new JsonObject
        {
            ["map_sheet_no"] = parcel.Sheet,
            ["parcel_no"] = parcel.No,
            ["admin_unit_code"] = "92TA",
            ["address_text"] = "Số giả lập đường Liên Kết",
            ["area_m2"] = "100.00",
            ["land_type_code"] = "ODT",
            ["term_type"] = "indefinite",
            ["term_end_date"] = null,
        },
        ["certificates"] = new JsonArray(),
        ["land_users"] = new JsonArray([.. users.Select(u => (JsonNode)new JsonObject
        {
            ["owner_kind"] = "citizen",
            ["owner_ref_hash"] = Convert.ToHexStringLower(u.Hash),
            ["owner_ref_masked"] = "0920•••••000",
            ["owner_name_masked"] = "C. S. D. G. L.",
            ["share_ratio"] = u.Share.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture),
        })]),
        ["restrictions"] = new JsonArray(),
    };

    private static IlisParcelSnapshotEvent Parse(Guid eventId, JsonObject payload) =>
        IlisSnapshotConsumer.Parse(ReceivedEvent.Parse(Encoding.UTF8.GetBytes(new JsonObject
        {
            ["event_id"] = eventId.ToString("D"),
            ["event_name"] = "ilis.parcel_snapshot_synced",
            ["event_version"] = 1,
            ["occurred_at"] = "2026-12-02T03:00:01Z",
            ["aggregate_type"] = "ilis_parcel",
            ["aggregate_id"] = payload["ilis_parcel_id"]!.GetValue<string>(),
            ["actor"] = new JsonObject { ["kind"] = "system", ["id"] = null, ["label"] = "ilis-sync" },
            ["request_id"] = "req-citizen-link",
            ["payload"] = payload,
        }.ToJsonString()))!)
        ?? throw new InvalidOperationException("payload thử sai lược đồ");
}
