using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Gddd.Document.Application;
using Gddd.Document.V1;
using Gddd.Signing;
using Google.Protobuf;
using Grpc.Core;

namespace Gddd.Document.Integration.Tests;

/// <summary>GetDownloadUrl qua MinIO thật: phiếu đã ký tải được bằng presigned URL, khoá lạ hay của hồ sơ khác là NOT_FOUND.</summary>
[Collection(DocumentAppGroup.Name)]
public sealed class GetDownloadUrlTests(DocumentAppFixture app)
{
    private DocumentService.DocumentServiceClient Client => new(app.Channel);

    private async Task<(Guid CaseId, SignDocumentResponse Signed)> SignAsync(string fileName)
    {
        var caseId = Guid.CreateVersion7();
        var signed = await Client.SignDocumentAsync(new SignDocumentRequest
        {
            CaseId = caseId.ToString("D"),
            CaseStateHistoryId = Guid.CreateVersion7().ToString("D"),
            DecidedByOfficerId = TestData.Verifier.ToString("D"),
            Pdf = ByteString.CopyFrom(TestPdf.Create("Giay tiep nhan gia lap")),
            FileName = fileName,
            IdempotencyKey = "tai-" + Guid.NewGuid().ToString("N"),
        }, cancellationToken: TestContext.Current.CancellationToken);
        return (caseId, signed);
    }

    private Task<GetDownloadUrlResponse> GetAsync(Guid caseId, string key) =>
        Client.GetDownloadUrlAsync(new GetDownloadUrlRequest { CaseId = caseId.ToString("D"), StorageKey = key },
            cancellationToken: TestContext.Current.CancellationToken).ResponseAsync;

    [Fact]
    public async Task Signed_document_downloads_through_short_lived_url()
    {
        var (caseId, signed) = await SignAsync("Giấy tiếp nhận hồ sơ.pdf");

        var link = await GetAsync(caseId, signed.SignedDocumentKey);

        Assert.Equal("Giấy tiếp nhận hồ sơ.pdf", link.FileName);
        Assert.Equal(signed.SignedAt, link.SignedAt);
        var lifetime = link.ExpiresAt.ToDateTimeOffset() - DateTimeOffset.UtcNow;
        Assert.InRange(lifetime, TimeSpan.Zero, DocumentRules.DownloadUrlLifetime);

        using var http = new HttpClient();
        var bytes = await http.GetByteArrayAsync(new Uri(link.DownloadUrl), TestContext.Current.CancellationToken);
        Assert.Equal(signed.Sha256.ToByteArray(), SHA256.HashData(bytes));
    }

    [Fact]
    public async Task Key_of_another_case_or_unknown_key_is_not_found()
    {
        var (caseId, signed) = await SignAsync("phieu.pdf");

        var otherCase = await Assert.ThrowsAsync<RpcException>(() => GetAsync(Guid.CreateVersion7(), signed.SignedDocumentKey));
        Assert.Equal(StatusCode.NotFound, otherCase.StatusCode);

        var unknown = await Assert.ThrowsAsync<RpcException>(() => GetAsync(caseId, DocumentRules.DecisionDocumentKey(caseId, Guid.CreateVersion7())));
        Assert.Equal(StatusCode.NotFound, unknown.StatusCode);

        var citizenFile = await Assert.ThrowsAsync<RpcException>(() => GetAsync(caseId, DocumentRules.StorageKey(caseId, Guid.CreateVersion7())));
        Assert.Equal(StatusCode.NotFound, citizenFile.StatusCode);
    }

    [Fact]
    public async Task Missing_key_or_bad_case_id_is_invalid_argument()
    {
        var noKey = await Assert.ThrowsAsync<RpcException>(() => GetAsync(Guid.CreateVersion7(), ""));
        Assert.Equal(StatusCode.InvalidArgument, noKey.StatusCode);

        var badCase = await Assert.ThrowsAsync<RpcException>(() =>
            Client.GetDownloadUrlAsync(new GetDownloadUrlRequest { CaseId = "khong-phai-uuid", StorageKey = "x" },
                cancellationToken: TestContext.Current.CancellationToken).ResponseAsync);
        Assert.Equal(StatusCode.InvalidArgument, badCase.StatusCode);
    }
}

/// <summary>VerifySignature có signed_object: document-service tự băm JCS và so với signed_digest (task T2.C5).</summary>
[Collection(DocumentAppGroup.Name)]
public sealed class VerifySignedObjectTests(DocumentAppFixture app)
{
    private const string TargetId = "0193b7c2-0000-7000-8000-00000000a002";

    private DocumentService.DocumentServiceClient Client => new(app.Channel);

    private static SignedObject Object(string bodyJson, string? version = "7")
    {
        var signed = new SignedObject
        {
            ActionCode = "restriction.release",
            TargetType = "parcel_restriction",
            TargetId = TargetId,
            BodyJson = bodyJson,
        };
        if (version is not null)
        {
            signed.TargetVersion = version;
        }

        return signed;
    }

    private static byte[] Digest(string bodyJson, string? version = "7") =>
        new SignedAction("restriction.release", "parcel_restriction", TargetId, version, (JsonObject)JsonNode.Parse(bodyJson)!).Digest();

    private Task<VerifySignatureResponse> VerifyAsync(string signatureId, string serial, byte[] digest, SignedObject signed) =>
        Client.VerifySignatureAsync(new VerifySignatureRequest
        {
            SignatureId = signatureId,
            CertificateSerial = serial,
            OfficerId = TestData.Verifier.ToString("D"),
            SignedDigest = ByteString.CopyFrom(digest),
            SignedObject = signed,
        }, cancellationToken: TestContext.Current.CancellationToken).ResponseAsync;

    [Fact]
    public async Task Matching_signed_object_is_valid_with_and_without_version()
    {
        const string body = """{"release_note":"Gỡ theo văn bản giả lập","signature":{"signature_id":"bo-qua"}}""";
        foreach (var version in new[] { "7", null })
        {
            var digest = Digest(body, version);
            var (signatureId, serial) = await app.SignAtCaAsync("officer-valid", digest);
            var result = await VerifyAsync(signatureId, serial, digest, Object(""" { "release_note" : "Gỡ theo văn bản giả lập" } """, version));
            Assert.True(result.Valid, result.FailureReason);
        }
    }

    [Fact]
    public async Task Signed_object_not_matching_digest_is_digest_mismatch()
    {
        var digest = Digest("""{"release_note":"Gỡ"}""");
        var (signatureId, serial) = await app.SignAtCaAsync("officer-valid", digest);

        var result = await VerifyAsync(signatureId, serial, digest, Object("""{"release_note":"Gỡ khác"}"""));
        Assert.False(result.Valid);
        Assert.Equal("digest_mismatch", result.FailureReason);

        var otherVersion = await VerifyAsync(signatureId, serial, digest, Object("""{"release_note":"Gỡ"}""", "8"));
        Assert.Equal("digest_mismatch", otherVersion.FailureReason);
    }

    [Theory]
    [InlineData("""{"a":1,"a":2}""")]
    [InlineData("""[]""")]
    [InlineData("")]
    public async Task Malformed_body_json_is_invalid_argument(string body)
    {
        var ex = await Assert.ThrowsAsync<RpcException>(() => VerifyAsync("sig", "01", new byte[32], Object(body)));
        Assert.Equal(StatusCode.InvalidArgument, ex.StatusCode);
    }
}
