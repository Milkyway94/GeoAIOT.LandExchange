using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Gddd.Errors;
using LandParcel.Application;
using LandParcel.Infrastructure.Storage;
using Microsoft.Extensions.Options;

namespace LandParcel.IntegrationTests;

/// <summary>Kho bản scan văn bản ngăn chặn ghi thật vào MinIO (ký SigV4); khoá sai thì MinIO từ chối.</summary>
public sealed class ScanStoreTests : IAsyncLifetime
{
    private const string AccessKey = "kiemthu";
    private const string SecretKey = "kiemthu-mat-khau-gia-lap";

    private readonly IContainer _minio = new ContainerBuilder("cgr.dev/chainguard/minio@sha256:8f5871e8b468f4495c6c25abd7823e8b41dd8e74eb3c6befc0447a22bcb24ad5")
        .WithCommand("server", "/data")
        .WithEnvironment("MINIO_ROOT_USER", AccessKey)
        .WithEnvironment("MINIO_ROOT_PASSWORD", SecretKey)
        .WithPortBinding(9000, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(9000).ForPath("/minio/health/ready")))
        .Build();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await _minio.StartAsync();

    public async ValueTask DisposeAsync() => await _minio.DisposeAsync();

    private S3RestrictionScanStore Store(HttpClient http, string secret) => new(http, Options.Create(new RestrictionScanOptions
    {
        Endpoint = new Uri($"http://{_minio.Hostname}:{_minio.GetMappedPublicPort(9000)}"),
        Bucket = "kiem-thu-ban-scan",
        AccessKey = AccessKey,
        SecretKey = secret,
    }), TimeProvider.System);

    [Fact]
    public async Task Put_creates_bucket_and_stores_object_with_sigv4()
    {
        using var http = new HttpClient();
        var file = new ScanUpload("qd.pdf", "application/pdf", "%PDF-1.4 ban scan gia lap"u8.ToArray());
        await Store(http, SecretKey).PutAsync("restriction-scans/p/r/" + file.Sha256Hex(), file, Ct);
        await Store(http, SecretKey).PutAsync("restriction-scans/p/r2/" + file.Sha256Hex(), file, Ct); // bucket đã có

        var ex = await Assert.ThrowsAsync<GdddException>(() => Store(http, "sai-khoa").PutAsync("restriction-scans/x", file, Ct));
        Assert.Equal(ErrorCodes.IntegrationUnavailable, ex.Code);
    }
}
