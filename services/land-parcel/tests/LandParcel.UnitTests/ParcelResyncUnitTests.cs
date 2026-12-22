using Gddd.Errors;
using Gddd.Integrationgateway.V1;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using LandParcel.Application;
using LandParcel.Domain;
using LandParcel.Infrastructure.Integration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using CommonV1 = Gddd.Common.V1;
using LandParcelV1 = Gddd.Landparcel.V1;

namespace LandParcel.UnitTests;

/// <summary>
/// Đồng bộ lại một thửa: cổng đối chiếu trước khi áp (không tự hoà giải, ràng buộc 3) và client gRPC
/// GetIlisParcelSnapshot (khoá tra, ánh xạ, mã lỗi). Dữ liệu giả lập.
/// </summary>
public sealed class ParcelResyncUnitTests
{
    private static readonly byte[] HashA = Convert.FromHexString(new string('a', 64));
    private static readonly byte[] HashB = Convert.FromHexString(new string('b', 64));
    private static readonly DateTimeOffset At = new(2026, 12, 20, 3, 0, 0, TimeSpan.Zero);

    private static Parcel NewParcel(string? ownerName = "Nguyễn Văn Giả Lập", byte[]? hash = null, string certificateNo = "GL-CERT-1")
    {
        var parcel = Parcel.Create(Guid.CreateVersion7(), "GL-1", "1", "1", "92TA", "ODT", 100.40m, LandUseTermType.Indefinite,
            tradeStatus: ParcelTradeStatus.Tradable, syncStatus: ParcelSyncStatus.Matched);
        parcel.ApplyIlisData("GL-ILIS-1", "1", "1", null, 100.40m, "ODT", LandUseTermType.Indefinite, null, null, At);
        if (ownerName is not null)
        {
            parcel.Owners.Add(ParcelOwner.FromIlis(parcel.Id, PartyKind.Citizen, ownerName, hash ?? HashA, null, null, true, new DateOnly(2020, 1, 1), At));
        }

        parcel.Certificates.Add(Certificate.FromIlis(parcel.Id, certificateNo, null, null, CertificateStatus.Issued, null, At));
        return parcel;
    }

    private static IlisOnDemandSnapshot Snap(
        string ownerName = "Nguyễn Văn Giả Lập", byte[]? hash = null, decimal area = 100.40m, string? adminUnit = "92TA", string certificateNo = "GL-CERT-1") =>
        new("GL-ILIS-1", At,
            new IlisSnapshotParcel("1", "1", adminUnit, null, area, "ODT", LandUseTermType.Indefinite, null),
            [new IlisSnapshotCertificate(null, certificateNo, null, CertificateStatus.Issued)],
            [new IlisLandUserDetail(PartyKind.Citizen, ownerName, hash ?? HashA, null)],
            []);

    private static IReadOnlyList<string> Issues(Parcel parcel, IlisOnDemandSnapshot snapshot) =>
        [.. ParcelResyncGate.Check(parcel, snapshot, code => code == "ODT").Select(i => i.Field + ":" + i.Issue)];

    [Fact]
    public void Gate_passes_matching_snapshot_even_with_spacing_and_case_differences_in_names()
    {
        Assert.Empty(Issues(NewParcel(), Snap(ownerName: "  nguyễn  văn GIẢ lập ")));
    }

    [Fact]
    public void Gate_flags_each_mismatch_class_without_applying()
    {
        Assert.Contains("owners:differs_from_ilis", Issues(NewParcel(), Snap(ownerName: "Người Khác Giả Lập")));
        Assert.Contains("owners:differs_from_ilis", Issues(NewParcel(), Snap(hash: HashB)));
        Assert.Contains("area_m2_cadastral:differs_from_ilis", Issues(NewParcel(), Snap(area: 100.41m)));
        Assert.Contains("admin_unit_code:unresolved_on_ilis", Issues(NewParcel(), Snap(adminUnit: null)));
        Assert.Contains("admin_unit_code:differs_from_replica", Issues(NewParcel(), Snap(adminUnit: "92NK")));
        Assert.Contains("certificates:missing_on_ilis", Issues(NewParcel(), Snap(certificateNo: "GL-CERT-KHAC")));
    }

    [Fact]
    public void Gate_does_not_compare_owners_when_replica_has_none()
    {
        Assert.Empty(Issues(NewParcel(ownerName: null), Snap(ownerName: "Bất Kỳ Giả Lập")));
    }

    [Fact]
    public void BuildRequest_uses_ilis_id_or_falls_back_to_location()
    {
        Assert.Equal("GL-ILIS-1", GrpcIlisSnapshotSource.BuildRequest(new IlisParcelLookup("GL-ILIS-1", "1", "2", "92TA")).IlisParcelId);
        var byLocation = GrpcIlisSnapshotSource.BuildRequest(new IlisParcelLookup(null, "1", "2", "92TA"));
        Assert.Equal(GetIlisParcelSnapshotRequest.ParcelKeyOneofCase.Location, byLocation.ParcelKeyCase);
        Assert.Equal("92TA", byLocation.Location.AdminUnitCode);
    }

    [Fact]
    public async Task Source_maps_snapshot_and_translates_grpc_errors()
    {
        var invoker = new FakeCallInvoker();
        var source = new GrpcIlisSnapshotSource(new IlisService.IlisServiceClient(invoker), Options.Create(new IntegrationGatewayOptions()),
            NullLogger<GrpcIlisSnapshotSource>.Instance);
        var lookup = new IlisParcelLookup("GL-ILIS-1", "1", "1", "92TA");
        var ct = TestContext.Current.CancellationToken;

        invoker.On<GetIlisParcelSnapshotRequest, GetIlisParcelSnapshotResponse>("GetIlisParcelSnapshot", _ =>
        {
            var r = new GetIlisParcelSnapshotResponse
            {
                FetchedAt = Timestamp.FromDateTimeOffset(At),
                Parcel = new IlisParcel
                {
                    IlisParcelId = "GL-ILIS-1",
                    MapSheetNo = "1",
                    ParcelNo = "1",
                    AdminUnitCode = "92TA",
                    AreaM2 = "100.40",
                    LandTypeCode = "ODT",
                    TermType = CommonV1.LandUseTermType.Indefinite,
                },
            };
            r.Certificates.Add(new IlisCertificate { CertificateNo = "GL-CERT-1", Status = LandParcelV1.CertificateStatus.Replaced, ReplacedByCertificateNo = "GL-CERT-2" });
            r.LandUsers.Add(new IlisLandUser { OwnerKind = CommonV1.PartyKind.Citizen, FullName = "Giả Lập", NationalIdHash = ByteString.CopyFrom(HashA), ShareRatio = "0.5000" });
            r.Restrictions.Add(new IlisRestriction
            {
                DocumentNo = "GL-KB-1",
                RestrictionType = LandParcelV1.RestrictionType.Seizure,
                IssuingAuthority = "Giả Lập",
                EffectiveFrom = new CommonV1.CalendarDate { Year = 2026, Month = 1, Day = 2 },
            });
            return r;
        });
        var snapshot = await source.GetAsync(lookup, ct);
        Assert.NotNull(snapshot);
        Assert.Equal(100.40m, snapshot.Parcel.AreaM2);
        Assert.Equal(CertificateStatus.Replaced, snapshot.Certificates[0].Status);
        Assert.Equal("GL-CERT-2", snapshot.Certificates[0].ReplacedByCertificateNo);
        Assert.Equal(0.5m, snapshot.LandUsers[0].ShareRatio);
        Assert.Equal(new DateOnly(2026, 1, 2), snapshot.Restrictions[0].EffectiveFrom);

        invoker.On<GetIlisParcelSnapshotRequest, GetIlisParcelSnapshotResponse>("GetIlisParcelSnapshot",
            _ => throw new RpcException(new Status(StatusCode.NotFound, "giả lập")));
        Assert.Null(await source.GetAsync(lookup, ct));

        invoker.On<GetIlisParcelSnapshotRequest, GetIlisParcelSnapshotResponse>("GetIlisParcelSnapshot",
            _ => throw GrpcErrors.ToRpcException(new GdddException(ErrorCodes.IntegrationUnavailable)));
        var unavailable = await Assert.ThrowsAsync<GdddException>(() => source.GetAsync(lookup, ct));
        Assert.Equal(ErrorCodes.IntegrationUnavailable, unavailable.Code);

        invoker.On<GetIlisParcelSnapshotRequest, GetIlisParcelSnapshotResponse>("GetIlisParcelSnapshot",
            _ => new GetIlisParcelSnapshotResponse { FetchedAt = Timestamp.FromDateTimeOffset(At) });
        var malformed = await Assert.ThrowsAsync<GdddException>(() => source.GetAsync(lookup, ct));
        Assert.Equal(ErrorCodes.IntegrationUnavailable, malformed.Code);
    }
}
