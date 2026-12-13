using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Gddd.Document.Application.Signing;
using Gddd.Document.Infrastructure.Signatures;
using Gddd.Document.V1;
using Gddd.Errors;
using Gddd.Testing;
using Google.Protobuf;
using Microsoft.Extensions.Options;

namespace Gddd.Document.Integration.Tests;

/// <summary>GET /document-types: thành phần hồ sơ theo hình thức giao dịch, công khai (T2.C3, T2.5c).</summary>
[Collection(DocumentAppGroup.Name)]
public sealed class PublicDocumentTypeTests(DocumentAppFixture app)
{
    private const string Path = "/document-types";

    private async Task<(HttpStatusCode Status, string Body)> GetAsync(string query, System.Net.Http.Headers.AuthenticationHeaderValue? auth = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/document-types" + query);
        request.Headers.Authorization = auth;
        using var response = await app.Client.SendAsync(request, TestContext.Current.CancellationToken);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private static List<string> Codes(string body) =>
        [.. JsonNode.Parse(body)!["data"]!.AsArray().Select(t => t!["code"]!.GetValue<string>())];

    [Fact]
    public async Task Anonymous_reads_types_of_one_case_type_in_sort_order()
    {
        var (status, body) = await GetAsync("?case_type=inheritance");
        Assert.True(status == HttpStatusCode.OK, body);
        OpenApiContract.AssertResponse(Path, "get", 200, body);
        var codes = Codes(body);
        Assert.Contains("inheritance_document", codes);
        Assert.Contains("death_certificate", codes);
        Assert.Contains("certificate_scan", codes);
        Assert.DoesNotContain("notarized_contract", codes);
        Assert.DoesNotContain("marital_status_cert", codes);
        var items = JsonNode.Parse(body)!["data"]!.AsArray();
        Assert.All(items, t => Assert.True(t!["is_active"]!.GetValue<bool>()));
        var order = items.Select(t => t!["sort_order"]!.GetValue<int>()).ToList();
        Assert.Equal(order.Order(), order);
        Assert.Null(JsonNode.Parse(body)!["meta"]);
    }

    [Fact]
    public async Task Citizen_token_reads_the_same_list()
    {
        var (anonymousStatus, anonymous) = await GetAsync("?case_type=transfer");
        var (status, body) = await GetAsync("?case_type=transfer", app.Citizen(Guid.CreateVersion7()));
        Assert.Equal(HttpStatusCode.OK, anonymousStatus);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(Codes(anonymous), Codes(body));
        Assert.Contains("marital_status_cert", Codes(body));
    }

    [Fact]
    public async Task Inactive_type_is_not_listed()
    {
        await Db.ScalarAsync<int?>(app, "UPDATE document.document_type SET is_active = false WHERE code = 'death_certificate'");
        try
        {
            var (status, body) = await GetAsync("?case_type=inheritance");
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.DoesNotContain("death_certificate", Codes(body));
        }
        finally
        {
            await Db.ScalarAsync<int?>(app, "UPDATE document.document_type SET is_active = true WHERE code = 'death_certificate'");
        }
    }

    [Theory]
    [InlineData("", "required")]
    [InlineData("?case_type=", "required")]
    [InlineData("?case_type=district_transfer", "invalid_value")]
    [InlineData("?case_type=Transfer", "invalid_value")]
    public async Task Missing_or_unknown_case_type_is_validation_error(string query, string issue)
    {
        var (status, body) = await GetAsync(query);
        Assert.Equal(HttpStatusCode.BadRequest, status);
        OpenApiContract.AssertResponse(Path, "get", 400, body);
        OpenApiContract.AssertError(body, "VALIDATION_FAILED");
        var detail = JsonNode.Parse(body)!["error"]!["details"]![0]!;
        Assert.Equal("case_type", detail["field"]!.GetValue<string>());
        Assert.Equal(issue, detail["issue"]!.GetValue<string>());
    }
}

/// <summary>
/// VerifySignature chạy thật với giả lập infra/mocks/ca: ký mã băm JCS của thao tác (docs/09 mục 9.4a) ở
/// POST /ca/v1/signatures, kiểm lại qua GET /ca/v1/signatures/{signature_id}.
/// </summary>
[Collection(DocumentAppGroup.Name)]
public sealed class VerifySignatureWithCaMockTests(DocumentAppFixture app)
{
    private DocumentService.DocumentServiceClient Client => new(app.Channel);

    private static SignedAction Release(string note) => new(
        "parcel_restriction.release",
        "parcel_restriction",
        "0193b7c2-0000-7000-8000-00000000a001",
        "3",
        new JsonObject
        {
            ["release_note"] = note,
            ["signature"] = new JsonObject { ["signature_id"] = "bo-qua", ["certificate_serial"] = "bo-qua" },
        });

    private Task<VerifySignatureResponse> VerifyAsync(string signatureId, string serial, byte[] digest, Guid? officer = null) =>
        Client.VerifySignatureAsync(new VerifySignatureRequest
        {
            SignatureId = signatureId,
            CertificateSerial = serial,
            OfficerId = (officer ?? TestData.Verifier).ToString("D"),
            SignedDigest = ByteString.CopyFrom(digest),
        }, cancellationToken: TestContext.Current.CancellationToken).ResponseAsync;

    [Fact]
    public async Task Jcs_digest_signed_at_ca_mock_is_valid()
    {
        var digest = Release("Gỡ theo văn bản giả lập").Digest();
        var (signatureId, serial) = await app.SignAtCaAsync("officer-valid", digest);

        var result = await VerifyAsync(signatureId, serial, digest);
        Assert.True(result.Valid, result.FailureReason);
        Assert.False(result.HasFailureReason);
        Assert.NotNull(result.SignedAt);

        // Số sê-ri viết khác (hoa, có dấu ':') vẫn khớp.
        var colon = string.Join(':', serial.ToUpperInvariant().Chunk(2).Select(c => new string(c)));
        Assert.True((await VerifyAsync(signatureId, colon, digest)).Valid);
    }

    [Fact]
    public async Task Changed_body_does_not_match_signed_jcs_digest()
    {
        var signed = Release("Gỡ theo văn bản giả lập").Digest();
        var (signatureId, serial) = await app.SignAtCaAsync("officer-valid", signed);

        var tampered = Release("Gỡ theo văn bản khác").Digest();
        var result = await VerifyAsync(signatureId, serial, tampered);
        Assert.False(result.Valid);
        Assert.Equal("digest_mismatch", result.FailureReason);
    }

    [Fact]
    public async Task Wrong_serial_and_wrong_officer_are_invalid()
    {
        var digest = Release("Gỡ").Digest();
        var (signatureId, serial) = await app.SignAtCaAsync("officer-valid", digest);

        Assert.Equal("certificate_serial_mismatch", (await VerifyAsync(signatureId, "01", digest)).FailureReason);
        Assert.Equal("signer_mismatch", (await VerifyAsync(signatureId, serial, digest, TestData.Receiver)).FailureReason);
    }

    [Theory]
    [InlineData("officer-revoked")]
    [InlineData("officer-expired")]
    [InlineData("officer-no-signing-usage")]
    [InlineData("untrusted")]
    public async Task Bad_certificates_are_invalid(string keyId)
    {
        var digest = Release("Gỡ " + keyId).Digest();
        var (signatureId, serial) = await app.SignAtCaAsync(keyId, digest);
        var result = await VerifyAsync(signatureId, serial, digest);
        Assert.False(result.Valid);
        Assert.False(string.IsNullOrEmpty(result.FailureReason));
    }

    [Fact]
    public async Task Revocation_unavailable_is_unavailable_not_invalid()
    {
        var digest = Release("Gỡ khi CA lỗi").Digest();
        var (signatureId, serial) = await app.SignAtCaAsync("officer-valid", digest);
        await app.SetCaScenarioAsync("revocation_down");
        try
        {
            var ex = await Assert.ThrowsAsync<Grpc.Core.RpcException>(() => VerifyAsync(signatureId, serial, digest));
            Assert.Equal(Grpc.Core.StatusCode.Unavailable, ex.StatusCode);
        }
        finally
        {
            await app.SetCaScenarioAsync("normal");
        }
    }
}

/// <summary>Giả lập infra/mocks/tsa (EKU critical, /tsa.pem từ T2.12) được bộ kiểm .NET chấp nhận.</summary>
[Collection(DocumentAppGroup.Name)]
public sealed class TsaMockTests(DocumentAppFixture app)
{
    private static System.Security.Cryptography.Pkcs.SignerInfo Signer()
    {
        using var key = RSA.Create(2048);
        using var self = new System.Security.Cryptography.X509Certificates.CertificateRequest(
            "CN=KY THU GIA LAP", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var cms = new System.Security.Cryptography.Pkcs.SignedCms(new System.Security.Cryptography.Pkcs.ContentInfo("noi dung"u8.ToArray()), detached: true);
        cms.ComputeSignature(new System.Security.Cryptography.Pkcs.CmsSigner(self), silent: true);
        return cms.SignerInfos[0];
    }

    private TimestampAuthorityClient Client(HttpClient http, string? anchors = null) => new(http, Options.Create(new SignatureOptions
    {
        TsaUrl = new Uri(app.TsaUrl, "tsa"),
        TrustAnchorsPem = anchors ?? app.TsaRootPem,
        TsaCertificatesPem = app.MockTsaCertificatePem,
    }));

    [Fact]
    public async Task Mock_tsa_token_is_accepted_and_chains_to_mock_root()
    {
        using var http = new HttpClient();
        var result = await Client(http).TimestampAsync(Signer(), TestContext.Current.CancellationToken);
        Assert.True(Math.Abs((result.Token.TokenInfo.Timestamp - DateTimeOffset.UtcNow).TotalMinutes) < 5);
        Assert.Equal(System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPem(app.MockTsaCertificatePem).Thumbprint, result.TsaCertificate.Thumbprint);
    }

    [Fact]
    public async Task Untrusted_root_is_refused()
    {
        using var http = new HttpClient();
        var ex = await Assert.ThrowsAsync<GdddException>(() => Client(http, app.CaRootPem).TimestampAsync(Signer(), TestContext.Current.CancellationToken));
        Assert.Equal(ErrorCodes.IntegrationUnavailable, ex.Code);
    }

    [Theory]
    [InlineData("wrong_nonce")]
    [InlineData("wrong_imprint")]
    [InlineData("untrusted_signer")]
    [InlineData("rejection")]
    [InlineData("unavailable")]
    public async Task Bad_mock_scenarios_are_integration_unavailable(string scenario)
    {
        await app.SetTsaScenarioAsync(scenario);
        try
        {
            using var http = new HttpClient();
            var ex = await Assert.ThrowsAsync<GdddException>(() => Client(http).TimestampAsync(Signer(), TestContext.Current.CancellationToken));
            Assert.Equal(ErrorCodes.IntegrationUnavailable, ex.Code);
        }
        finally
        {
            await app.SetTsaScenarioAsync("normal");
        }
    }
}

/// <summary>appsettings.json của service: aud theo docs/04 mục 2.3, hồ sơ khoá ký phiếu quyết định (CC-150).</summary>
public sealed class AppSettingsTests
{
    private static JsonNode Settings() =>
        JsonNode.Parse(File.ReadAllText(System.IO.Path.Combine(RepoPaths.Root, "services", "document", "src", "Document.Api", "appsettings.json")))!;

    [Fact]
    public void Audiences_match_keycloak_realm_clients()
    {
        var auth = Settings()["Auth"]!;
        Assert.Equal("gddd-admin-api", auth["Officer"]!["Audience"]!.GetValue<string>());
        Assert.Equal("gddd-public-api", auth["Citizen"]!["Audience"]!.GetValue<string>());
    }

    [Fact]
    public void Decision_signing_key_defaults_to_registry_office()
    {
        Assert.Equal("registry-office-org", Settings()["Signatures"]!["DecisionSigningKeyId"]!.GetValue<string>());
    }
}
