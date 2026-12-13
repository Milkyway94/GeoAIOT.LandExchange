using System.Globalization;
using System.Net;
using Gddd.Identity.V1;
using Google.Protobuf;
using Grpc.Core;
using Identity.Api.Grpc;

namespace Identity.Integration.Tests;

/// <summary>
/// Bên gọi giả của kiểm thử: lấy tên tài khoản dịch vụ từ metadata <see cref="Header"/> thay cho chứng thư mTLS
/// (TestServer không có TLS). Không có metadata thì null như kết nối không có chứng thư máy khách.
/// </summary>
internal sealed class HeaderCallerResolver : IGrpcCallerResolver
{
    public const string Header = "x-test-caller-service";

    public string? Resolve(ServerCallContext context) => context.RequestHeaders.GetValue(Header);
}

/// <summary>
/// Task T2.2h theo hợp đồng T2.C11: GetCitizenSignerIdentity, national_id_hash ở ResolveCitizenBySubject và
/// ResolveCitizenByNationalId. Công dân là dữ liệu giả lập.
/// </summary>
[Collection(IdentityAppGroup.Name)]
public sealed class SignerIdentityGrpcTests(IdentityAppFixture app)
{
    private AccessService.AccessServiceClient Client => new(app.Channel);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Metadata Caller(string name) => new() { { HeaderCallerResolver.Header, name } };

    [Fact]
    public async Task GetCitizenSignerIdentity_DocumentServiceGetsDecryptedNationalId()
    {
        var (citizenId, nationalId, _) = await LoginCitizenAsync();

        var identity = await Client.GetCitizenSignerIdentityAsync(
            new GetCitizenSignerIdentityRequest { CitizenId = citizenId }, Caller("document-service"), cancellationToken: Ct);

        Assert.Equal(citizenId, identity.CitizenId);
        Assert.Equal(nationalId, identity.NationalId);
        Assert.Equal("Nguyễn Văn Giả Lập", identity.FullName);
        Assert.Equal(AccountStatus.Active, identity.AccountStatus);
    }

    [Fact]
    public async Task GetCitizenSignerIdentity_OtherCallerDenied_BadIdAndMissingCitizen()
    {
        var (citizenId, nationalId, _) = await LoginCitizenAsync();

        var denied = await Assert.ThrowsAsync<RpcException>(async () => await Client.GetCitizenSignerIdentityAsync(
            new GetCitizenSignerIdentityRequest { CitizenId = citizenId }, Caller("transaction-service"), cancellationToken: Ct));
        Assert.Equal(StatusCode.PermissionDenied, denied.StatusCode);
        Assert.DoesNotContain(nationalId, denied.Status.Detail, StringComparison.Ordinal);

        // CẦN CHỐT: CC-106 — không xác định được bên gọi (không có chứng thư máy khách) thì cho qua như RPC nội bộ khác.
        var unidentified = await Client.GetCitizenSignerIdentityAsync(new GetCitizenSignerIdentityRequest { CitizenId = citizenId }, cancellationToken: Ct);
        Assert.Equal(nationalId, unidentified.NationalId);

        var bad = await Assert.ThrowsAsync<RpcException>(async () => await Client.GetCitizenSignerIdentityAsync(
            new GetCitizenSignerIdentityRequest { CitizenId = "khong-phai-uuid" }, Caller("document-service"), cancellationToken: Ct));
        Assert.Equal(StatusCode.InvalidArgument, bad.StatusCode);

        var missing = await Assert.ThrowsAsync<RpcException>(async () => await Client.GetCitizenSignerIdentityAsync(
            new GetCitizenSignerIdentityRequest { CitizenId = Guid.NewGuid().ToString("D") }, Caller("document-service"), cancellationToken: Ct));
        Assert.Equal(StatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task ResolveCitizenBySubject_ReturnsNationalIdHash()
    {
        var (citizenId, _, subject) = await LoginCitizenAsync();
        var stored = (byte[])(await app.ScalarAsync(
            "SELECT national_id_hash FROM identity.citizen WHERE id = @id", ("id", Guid.Parse(citizenId))))!;

        var resolved = await Client.ResolveCitizenBySubjectAsync(new ResolveCitizenBySubjectRequest { VneidSubjectId = subject }, cancellationToken: Ct);

        Assert.True(resolved.HasNationalIdHash);
        Assert.Equal(stored, resolved.NationalIdHash.ToByteArray());
        Assert.Equal(32, resolved.NationalIdHash.Length);
    }

    [Fact]
    public async Task ResolveCitizenByNationalId_ByHash_ReturnsCitizenWithoutFullName()
    {
        var (citizenId, nationalId, _) = await LoginCitizenAsync();
        var stored = (byte[])(await app.ScalarAsync(
            "SELECT national_id_hash FROM identity.citizen WHERE id = @id", ("id", Guid.Parse(citizenId))))!;

        var found = await Client.ResolveCitizenByNationalIdAsync(
            new ResolveCitizenByNationalIdRequest { NationalIdHash = ByteString.CopyFrom(stored) }, cancellationToken: Ct);
        Assert.Equal(citizenId, found.CitizenId);
        Assert.Equal(string.Empty, found.FullName);
        Assert.Equal(AccountStatus.Active, found.AccountStatus);

        var none = await Assert.ThrowsAsync<RpcException>(async () => await Client.ResolveCitizenByNationalIdAsync(
            new ResolveCitizenByNationalIdRequest { NationalIdHash = ByteString.CopyFrom(new byte[32]) }, cancellationToken: Ct));
        Assert.Equal(StatusCode.NotFound, none.StatusCode);

        var both = await Assert.ThrowsAsync<RpcException>(async () => await Client.ResolveCitizenByNationalIdAsync(
            new ResolveCitizenByNationalIdRequest { NationalId = nationalId, NationalIdHash = ByteString.CopyFrom(stored) }, cancellationToken: Ct));
        Assert.Equal(StatusCode.InvalidArgument, both.StatusCode);
        Assert.DoesNotContain(nationalId, both.Status.Detail, StringComparison.Ordinal);

        var neither = await Assert.ThrowsAsync<RpcException>(async () => await Client.ResolveCitizenByNationalIdAsync(
            new ResolveCitizenByNationalIdRequest(), cancellationToken: Ct));
        Assert.Equal(StatusCode.InvalidArgument, neither.StatusCode);

        var shortHash = await Assert.ThrowsAsync<RpcException>(async () => await Client.ResolveCitizenByNationalIdAsync(
            new ResolveCitizenByNationalIdRequest { NationalIdHash = ByteString.CopyFrom(new byte[31]) }, cancellationToken: Ct));
        Assert.Equal(StatusCode.InvalidArgument, shortHash.StatusCode);

        var emptyHash = await Assert.ThrowsAsync<RpcException>(async () => await Client.ResolveCitizenByNationalIdAsync(
            new ResolveCitizenByNationalIdRequest { NationalIdHash = ByteString.Empty }, cancellationToken: Ct));
        Assert.Equal(StatusCode.InvalidArgument, emptyHash.StatusCode);
    }

    private async Task<(string CitizenId, string NationalId, string Subject)> LoginCitizenAsync()
    {
        var nationalId = "0922" + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);
        var subject = "vneid-" + Guid.NewGuid().ToString("N");
        var (login, _) = await CitizenApiTests.LoginAsync(app, subject, nationalId, "level_2");
        using (login)
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        var resolved = await Client.ResolveCitizenBySubjectAsync(new ResolveCitizenBySubjectRequest { VneidSubjectId = subject }, cancellationToken: Ct);
        return (resolved.CitizenId, nationalId, subject);
    }
}
