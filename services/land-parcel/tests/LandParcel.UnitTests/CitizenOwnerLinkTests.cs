using Gddd.Errors;
using Gddd.Identity.V1;
using Grpc.Core;
using LandParcel.Application;
using LandParcel.Domain;
using LandParcel.Infrastructure.Identity;
using Microsoft.Extensions.Logging.Abstractions;

namespace LandParcel.UnitTests;

/// <summary>Gắn parcel_owner.citizen_id theo docs/04 QT-P1a (task T2.2h theo hợp đồng T2.C11). Dữ liệu giả lập.</summary>
public sealed class CitizenOwnerLinkTests
{
    private static readonly byte[] HashA = Enumerable.Repeat((byte)0xA1, 32).ToArray();
    private static readonly byte[] HashB = Enumerable.Repeat((byte)0xB2, 32).ToArray();
    private static readonly Guid CitizenA = Guid.Parse("0195f000-0000-7000-8000-0000000c1a01");
    private static readonly DateOnly Today = new(2026, 12, 13);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ParcelOwner Owner(PartyKind kind, byte[]? hash) =>
        ParcelOwner.FromIlis(Guid.CreateVersion7(), kind, "Chủ sử dụng giả lập", hash, null, null, true, Today, DateTimeOffset.UnixEpoch);

    [Fact]
    public void LinkCitizen_sets_once_and_never_overwrites()
    {
        var owner = Owner(PartyKind.Citizen, HashA);
        Assert.True(owner.NeedsCitizenLink);
        var version = owner.Version;

        Assert.True(owner.LinkCitizen(CitizenA));
        Assert.Equal(CitizenA, owner.CitizenId);
        Assert.Equal(version + 1, owner.Version);
        Assert.False(owner.NeedsCitizenLink);

        Assert.False(owner.LinkCitizen(Guid.CreateVersion7()));
        Assert.Equal(CitizenA, owner.CitizenId);
    }

    [Fact]
    public void NeedsCitizenLink_only_for_current_citizen_with_full_hash()
    {
        Assert.False(Owner(PartyKind.Organization, HashA).NeedsCitizenLink);
        Assert.False(Owner(PartyKind.Citizen, null).NeedsCitizenLink);
        Assert.False(Owner(PartyKind.Citizen, new byte[31]).NeedsCitizenLink);
        var closed = Owner(PartyKind.Citizen, HashA);
        closed.Close(Today, DateTimeOffset.UnixEpoch);
        Assert.False(closed.NeedsCitizenLink);
    }

    [Fact]
    public async Task LinkNewOwners_links_found_leaves_not_found_and_skips_organizations()
    {
        var directory = new FakeDirectory { [Convert.ToHexString(HashA)] = CitizenA };
        var linker = new CitizenOwnerLinker(null!, directory, NullLogger<CitizenOwnerLinker>.Instance);
        var found = Owner(PartyKind.Citizen, HashA);
        var notFound = Owner(PartyKind.Citizen, HashB);
        var organization = Owner(PartyKind.Organization, HashA);

        var linked = await linker.LinkNewOwnersAsync([found, notFound, organization], Ct);

        Assert.Equal(1, linked);
        Assert.Equal(CitizenA, found.CitizenId);
        Assert.Null(notFound.CitizenId);
        Assert.Null(organization.CitizenId);
        Assert.Equal(2, directory.Calls);
    }

    [Fact]
    public async Task LinkNewOwners_identity_unavailable_leaves_rows_empty_without_throwing()
    {
        var directory = new FakeDirectory { Unavailable = true };
        var linker = new CitizenOwnerLinker(null!, directory, NullLogger<CitizenOwnerLinker>.Instance);
        var owner = Owner(PartyKind.Citizen, HashA);

        Assert.Equal(0, await linker.LinkNewOwnersAsync([owner, Owner(PartyKind.Citizen, HashB)], Ct));
        Assert.Null(owner.CitizenId);
        Assert.Equal(1, directory.Calls);
    }

    [Fact]
    public async Task Grpc_directory_sends_hash_only_and_maps_not_found_to_null()
    {
        var invoker = new FakeCallInvoker();
        invoker.On<ResolveCitizenByNationalIdRequest, ResolveCitizenByNationalIdResponse>("ResolveCitizenByNationalId",
            r => r.NationalIdHash.ToByteArray().SequenceEqual(HashA)
                ? new ResolveCitizenByNationalIdResponse { CitizenId = CitizenA.ToString("D"), AccountStatus = AccountStatus.Active }
                : throw new RpcException(new Status(StatusCode.NotFound, "giả lập")));
        var provider = new GrpcOfficerAccessProvider(new AccessService.AccessServiceClient(invoker));

        Assert.Equal(CitizenA, await provider.FindCitizenIdByNationalIdHashAsync(HashA, Ct));
        Assert.Null(await provider.FindCitizenIdByNationalIdHashAsync(HashB, Ct));
        var sent = Assert.IsType<ResolveCitizenByNationalIdRequest>(invoker.Requests[0]);
        Assert.True(sent.HasNationalIdHash);
        Assert.Equal(string.Empty, sent.NationalId);
    }

    [Theory]
    [InlineData(StatusCode.Unavailable)]
    [InlineData(StatusCode.DeadlineExceeded)]
    public async Task Grpc_directory_unavailable_throws_gddd_exception(StatusCode code)
    {
        var invoker = new FakeCallInvoker();
        invoker.On<ResolveCitizenByNationalIdRequest, ResolveCitizenByNationalIdResponse>("ResolveCitizenByNationalId",
            _ => throw new RpcException(new Status(code, "giả lập")));
        var provider = new GrpcOfficerAccessProvider(new AccessService.AccessServiceClient(invoker));

        await Assert.ThrowsAsync<GdddException>(() => provider.FindCitizenIdByNationalIdHashAsync(HashA, Ct));
    }

    [Fact]
    public async Task Grpc_resolver_returns_national_id_hash_when_present()
    {
        var invoker = new FakeCallInvoker();
        invoker.On<ResolveCitizenBySubjectRequest, ResolveCitizenBySubjectResponse>("ResolveCitizenBySubject", r => r.VneidSubjectId == "co-bam"
            ? new ResolveCitizenBySubjectResponse { CitizenId = CitizenA.ToString("D"), AccountStatus = AccountStatus.Active, NationalIdHash = Google.Protobuf.ByteString.CopyFrom(HashA) }
            : new ResolveCitizenBySubjectResponse { CitizenId = CitizenA.ToString("D"), AccountStatus = AccountStatus.Active });
        var provider = new GrpcOfficerAccessProvider(new AccessService.AccessServiceClient(invoker));

        var withHash = await provider.ResolveAsync("co-bam", Ct);
        Assert.Equal(HashA, withHash.NationalIdHash);
        var withoutHash = await provider.ResolveAsync("khong-bam", Ct);
        Assert.Null(withoutHash.NationalIdHash);
    }

    private sealed class FakeDirectory : Dictionary<string, Guid>, ICitizenDirectory
    {
        public bool Unavailable { get; init; }

        public int Calls { get; private set; }

        public Task<Guid?> FindCitizenIdByNationalIdHashAsync(byte[] nationalIdHash, CancellationToken cancellationToken)
        {
            Calls++;
            if (Unavailable)
            {
                throw new GdddException(ErrorCodes.IntegrationUnavailable);
            }

            return Task.FromResult(TryGetValue(Convert.ToHexString(nationalIdHash), out var id) ? id : (Guid?)null);
        }
    }
}
