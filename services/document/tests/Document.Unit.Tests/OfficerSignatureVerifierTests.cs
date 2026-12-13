using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Gddd.Document.Application;
using Gddd.Document.Application.Queries;
using Gddd.Document.Infrastructure.Signatures;
using Gddd.Errors;
using Microsoft.Extensions.Options;

namespace Gddd.Document.Tests;

public sealed class OfficerSignatureVerifierTests : IDisposable
{
    private static readonly Guid Officer = Guid.CreateVersion7();
    private static readonly byte[] Digest = SHA256.HashData("than yeu cau go chan gia lap"u8);

    private readonly TestPki _pki = new();
    private readonly FakeRegistry _registry = new();
    private readonly FakeVerificationLog _log = new();
    private readonly SignatureOptions _options;

    public OfficerSignatureVerifierTests() => _options = new SignatureOptions { TrustAnchorsPem = _pki.RootPem };

    public void Dispose() => _pki.Dispose();

    private VerifyOfficerSignatureHandler Handler()
    {
        var options = Options.Create(_options);
        var http = new HttpClient(_pki.Handler());
        var revocation = new RevocationChecker(new OcspClient(http), new CrlClient(http), options, TimeProvider.System);
        var pades = new PadesVerifier(revocation, options, TimeProvider.System);
        return new VerifyOfficerSignatureHandler(new OfficerSignatureVerifier(_registry, pades, options, TimeProvider.System), _log, TimeProvider.System);
    }

    private X509Certificate2 OfficerCertificate(Guid? uid = null, DateTimeOffset? notAfter = null) =>
        _pki.Issue("CAN BO KIEM THU, OID." + OfficerSignatureVerifier.OidUserId + "=" + (uid ?? Officer).ToString("D"), notAfter);

    private string Register(X509Certificate2 certificate, byte[]? signedHash = null, string keyId = "ca-nhan-gia-lap")
    {
        using var key = certificate.GetRSAPrivateKey()!;
        var hash = signedHash ?? Digest;
        var id = "sig-" + Guid.NewGuid().ToString("N");
        _registry.Records[id] = new RemoteSignatureRecord(
            id, keyId, hash, key.SignHash(hash, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1),
            new SigningCertificate(X509CertificateLoader.LoadCertificate(certificate.RawData), []), DateTimeOffset.UtcNow);
        return id;
    }

    private Task<OfficerSignatureCheck> VerifyAsync(string id, string serial, Guid? officer = null, byte[]? digest = null) =>
        Handler().HandleAsync(new VerifyOfficerSignatureQuery(id, serial, officer ?? Officer, digest ?? Digest), CancellationToken.None);

    [Fact]
    public async Task Valid_signature_of_the_officer_passes_with_revocation_evidence()
    {
        using var cert = OfficerCertificate();
        var id = Register(cert);
        // Số sê-ri khai dạng có dấu ':' và chữ hoa vẫn khớp.
        var serial = string.Join(':', Enumerable.Range(0, cert.SerialNumber.Length / 2).Select(i => cert.SerialNumber.Substring(i * 2, 2)));

        var result = await VerifyAsync(id, serial);
        Assert.True(result.Valid, result.FailureReason);
        Assert.NotNull(result.SignedAt);
        Assert.Equal("crl", result.Evidence["revocation"]![0]!["source"]!.GetValue<string>());
    }

    [Fact]
    public async Task Unknown_signature_serial_digest_and_signer_mismatches_are_invalid()
    {
        using var cert = OfficerCertificate();
        var id = Register(cert);
        Assert.Equal("signature_not_found", (await VerifyAsync("sig-khong-co", cert.SerialNumber)).FailureReason);
        Assert.Equal("certificate_serial_mismatch", (await VerifyAsync(id, "0102")).FailureReason);
        Assert.Equal("digest_mismatch", (await VerifyAsync(id, cert.SerialNumber, digest: SHA256.HashData("khac"u8))).FailureReason);
        Assert.Equal("signer_mismatch", (await VerifyAsync(id, cert.SerialNumber, officer: Guid.CreateVersion7())).FailureReason);
    }

    [Fact]
    public async Task Signature_value_not_matching_hash_is_invalid()
    {
        using var cert = OfficerCertificate();
        var id = Register(cert);
        var record = _registry.Records[id];
        var tampered = (byte[])record.Signature.Clone();
        tampered[^1] ^= 0xFF;
        _registry.Records[id] = record with { Signature = tampered };
        Assert.Equal("signature_mismatch", (await VerifyAsync(id, cert.SerialNumber)).FailureReason);
    }

    [Fact]
    public async Task Configured_binding_accepts_certificate_without_uid()
    {
        using var cert = _pki.Issue("CAN BO KHONG UID");
        var id = Register(cert, keyId: "officer-valid");
        Assert.Equal("signer_mismatch", (await VerifyAsync(id, cert.SerialNumber)).FailureReason);

        _options.SignerBindings[Officer.ToString("D")] = ["officer-valid"];
        Assert.True((await VerifyAsync(id, cert.SerialNumber)).Valid);
    }

    [Fact]
    public async Task Revoked_and_expired_certificates_are_invalid()
    {
        using var revoked = OfficerCertificate();
        var revokedId = Register(revoked);
        _pki.Revoke(revoked);
        Assert.Equal("certificate_revoked", (await VerifyAsync(revokedId, revoked.SerialNumber)).FailureReason);

        using var expired = OfficerCertificate(notAfter: DateTimeOffset.UtcNow.AddDays(-1));
        var expiredId = Register(expired);
        Assert.Equal("certificate_expired", (await VerifyAsync(expiredId, expired.SerialNumber)).FailureReason);
    }

    [Fact]
    public async Task Untrusted_root_is_invalid()
    {
        using var other = new TestPki("CA LA");
        using var cert = other.Issue("CAN BO, OID." + OfficerSignatureVerifier.OidUserId + "=" + Officer.ToString("D"));
        var id = Register(cert);
        Assert.Equal("untrusted_chain", (await VerifyAsync(id, cert.SerialNumber)).FailureReason);
    }

    [Fact]
    public async Task Revocation_unavailable_is_integration_unavailable()
    {
        using var cert = OfficerCertificate();
        var id = Register(cert);
        _pki.CrlUnavailable = true;
        var ex = await Assert.ThrowsAsync<GdddException>(() => VerifyAsync(id, cert.SerialNumber));
        Assert.Equal(ErrorCodes.IntegrationUnavailable, ex.Code);
    }

    [Fact]
    public async Task Malformed_request_is_validation_error()
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            Handler().HandleAsync(new VerifyOfficerSignatureQuery(" ", "", Guid.Empty, [1, 2]), CancellationToken.None));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        Assert.Equal(4, ex.Details!.Count);
    }

    private static SignedObjectInput Release(string body, string? version = "3") =>
        new("restriction.release", "parcel_restriction", "0193b7c2-0000-7000-8000-00000000a001", version, body);

    private static byte[] JcsDigest(SignedObjectInput input) =>
        new Gddd.Signing.SignedAction(input.ActionCode!, input.TargetType!, input.TargetId!, input.TargetVersion,
            (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(input.BodyJson!)!).Digest();

    private Task<OfficerSignatureCheck> VerifyObjectAsync(string id, string serial, byte[] digest, SignedObjectInput signed) =>
        Handler().HandleAsync(new VerifyOfficerSignatureQuery(id, serial, Officer, digest, signed), CancellationToken.None);

    [Fact]
    public async Task Signed_object_hashed_by_service_matches_digest_and_records_jcs_version()
    {
        var signed = Release("""{ "release_note": "Gỡ theo văn bản giả lập", "signature": { "signature_id": "bo-qua" } }""");
        var digest = JcsDigest(signed);
        using var cert = OfficerCertificate();
        var id = Register(cert, digest);

        // Khoảng trắng, thứ tự khoá và khối signature không đổi mã băm.
        var reordered = signed with { BodyJson = """{"signature":{"signature_id":"khac"},"release_note":"Gỡ theo văn bản giả lập"}""" };
        var result = await VerifyObjectAsync(id, cert.SerialNumber, digest, reordered);

        Assert.True(result.Valid, result.FailureReason);
        Assert.Equal("jcs-v1", result.Evidence["signed_object"]!["canonicalization"]!.GetValue<string>());
        Assert.Equal(Convert.ToHexStringLower(digest), result.Evidence["signed_object"]!["jcs_sha256"]!.GetValue<string>());
    }

    [Fact]
    public async Task Signed_object_not_matching_digest_is_digest_mismatch_without_asking_ca()
    {
        var signed = Release("""{"release_note":"Gỡ"}""");
        var digest = JcsDigest(signed);

        var changedBody = await VerifyObjectAsync("sig-khong-hoi", "01", digest, signed with { BodyJson = """{"release_note":"Gỡ khác"}""" });
        var changedVersion = await VerifyObjectAsync("sig-khong-hoi", "01", digest, signed with { TargetVersion = "4" });
        var noVersion = await VerifyObjectAsync("sig-khong-hoi", "01", digest, signed with { TargetVersion = null });

        Assert.All([changedBody, changedVersion, noVersion], r =>
        {
            Assert.False(r.Valid);
            Assert.Equal(VerifyOfficerSignatureHandler.DigestMismatch, r.FailureReason);
        });
        // Không tới dịch vụ ký: signature_not_found sẽ xuất hiện nếu có tra.
        Assert.Empty(_registry.Records);
    }

    [Theory]
    [InlineData("", "required")]
    [InlineData("[1,2]", "not_object")]
    [InlineData("{\"a\":", "invalid_json")]
    [InlineData("{\"a\":1,\"a\":2}", "invalid_json")]
    [InlineData("{\"a\":\"\\ud800\"}", "invalid_json")]
    [InlineData("{\"a\":1e400}", "invalid_json")]
    public async Task Malformed_body_json_is_validation_error(string body, string issue)
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() => VerifyObjectAsync("sig", "01", new byte[32], Release(body)));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        var detail = Assert.Single(ex.Details!);
        Assert.Equal("signed_object.body_json", detail.Field);
        Assert.Equal(issue, detail.Issue);
    }

    [Theory]
    [InlineData("W/\"3\"")]
    [InlineData("\"3\"")]
    [InlineData("")]
    [InlineData("*")]
    [InlineData("007")]
    [InlineData("00")]
    [InlineData("-1")]
    public async Task Target_version_must_already_be_decimal(string version)
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() => VerifyObjectAsync("sig", "01", new byte[32], Release("{}", version)));
        var detail = Assert.Single(ex.Details!);
        Assert.Equal("signed_object.target_version", detail.Field);
        Assert.Equal("invalid_value", detail.Issue);
        Assert.Empty(_log.Rows);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("10")]
    public async Task Shortest_decimal_target_version_is_accepted(string version)
    {
        var signed = Release("{}", version);
        var result = await VerifyObjectAsync("sig-khong-hoi", "01", new byte[32], signed);
        Assert.Equal(VerifyOfficerSignatureHandler.DigestMismatch, result.FailureReason);
        Assert.Equal(version, Assert.Single(_log.Rows).TargetVersion);
    }

    [Fact]
    public async Task Valid_signed_object_is_recorded_with_canonical_json()
    {
        var signed = Release("""{"release_note":"Gỡ","signature":{"signature_id":"bo-qua"}}""");
        var digest = JcsDigest(signed);
        using var cert = OfficerCertificate();
        var id = Register(cert, digest);

        var result = await VerifyObjectAsync(id, " " + cert.SerialNumber + " ", digest, signed);

        Assert.True(result.Valid, result.FailureReason);
        var row = Assert.Single(_log.Rows);
        Assert.True(row.IsValid);
        Assert.Null(row.FailureReason);
        Assert.Equal(id, row.SignatureId);
        Assert.Equal(cert.SerialNumber, row.CertificateSerial);
        Assert.Equal(Officer, row.OfficerId);
        Assert.Equal(("restriction.release", "parcel_restriction", "3"), (row.ActionCode, row.TargetType, row.TargetVersion));
        Assert.Equal(digest, row.SignedDigest);
        Assert.Equal(digest, row.CanonicalSha256);
        Assert.Equal(SHA256.HashData(row.CanonicalJson), row.CanonicalSha256);
        Assert.DoesNotContain("signature", System.Text.Encoding.UTF8.GetString(row.CanonicalJson).Replace("signature_id", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Equal("jcs-v1", row.CanonicalizationVersion);
        Assert.Equal(result.SignedAt, row.SignedAt);
        Assert.Contains("\"signed_object\"", row.Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Digest_mismatch_is_recorded_as_invalid()
    {
        var signed = Release("""{"release_note":"Gỡ"}""");
        var digest = JcsDigest(signed);

        var result = await VerifyObjectAsync("sig-khong-hoi", "01", digest, signed with { TargetVersion = "4" });

        Assert.False(result.Valid);
        var row = Assert.Single(_log.Rows);
        Assert.False(row.IsValid);
        Assert.Equal(VerifyOfficerSignatureHandler.DigestMismatch, row.FailureReason);
        Assert.Equal(digest, row.SignedDigest);
        Assert.NotEqual(digest, row.CanonicalSha256);
        Assert.Equal(SHA256.HashData(row.CanonicalJson), row.CanonicalSha256);
    }

    [Fact]
    public async Task Invalid_signature_from_ca_is_recorded_with_reason()
    {
        var signed = Release("""{"release_note":"Gỡ"}""");
        var digest = JcsDigest(signed);

        var result = await VerifyObjectAsync("sig-khong-co", "01", digest, signed);

        Assert.False(result.Valid);
        var row = Assert.Single(_log.Rows);
        Assert.False(row.IsValid);
        Assert.Equal(result.FailureReason, row.FailureReason);
    }

    [Fact]
    public async Task Nothing_is_recorded_without_signed_object_or_without_conclusion()
    {
        using var cert = OfficerCertificate();
        var id = Register(cert);
        Assert.True((await VerifyAsync(id, cert.SerialNumber)).Valid);

        var signed = Release("""{"release_note":"Gỡ"}""");
        var digest = JcsDigest(signed);
        var unreachable = Register(cert, digest);
        _pki.CrlUnavailable = true;
        var ex = await Assert.ThrowsAsync<GdddException>(() => VerifyObjectAsync(unreachable, cert.SerialNumber, digest, signed));
        Assert.Equal(ErrorCodes.IntegrationUnavailable, ex.Code);

        Assert.Empty(_log.Rows);
    }

    [Fact]
    public async Task Failure_to_record_is_unavailable_not_a_verdict()
    {
        _log.Fail = true;
        var signed = Release("""{"release_note":"Gỡ"}""");

        var ex = await Assert.ThrowsAsync<GdddException>(() => VerifyObjectAsync("sig-khong-hoi", "01", new byte[32], signed));

        Assert.Equal(ErrorCodes.IntegrationUnavailable, ex.Code);
        Assert.IsType<InvalidOperationException>(ex.InnerException);
    }

    [Fact]
    public async Task Missing_signed_object_codes_are_validation_errors()
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            VerifyObjectAsync("sig", "01", new byte[32], new SignedObjectInput(" ", null, "", null, "{}")));
        Assert.Equal(
            ["signed_object.action_code", "signed_object.target_type", "signed_object.target_id"],
            ex.Details!.Select(d => d.Field));
    }

    [Fact]
    public async Task Citizen_signer_skips_officer_binding_and_marks_evidence_cc189()
    {
        // Chứng thư mang UID của một cán bộ khác: với cán bộ là signer_mismatch, với công dân chưa kiểm (CC-189).
        var signed = Release("""{"release_note":"Nộp"}""", version: null);
        var digest = JcsDigest(signed);
        using var cert = OfficerCertificate(uid: Guid.CreateVersion7());
        var id = Register(cert, digest);
        var citizen = Guid.CreateVersion7();

        var result = await Handler().HandleAsync(
            new VerifyOfficerSignatureQuery(id, cert.SerialNumber, null, digest, signed, citizen), CancellationToken.None);

        Assert.True(result.Valid, result.FailureReason);
        Assert.Equal("not_checked_cc189", result.Evidence["signer_binding"]!.GetValue<string>());
        var row = Assert.Single(_log.Rows);
        Assert.Null(row.OfficerId);
        Assert.Equal(citizen, row.CitizenId);
        Assert.Equal("signer_mismatch", (await VerifyObjectAsync(id, cert.SerialNumber, digest, signed)).FailureReason);
    }

    [Theory]
    [InlineData(true, true, "citizen_id", "conflicts_with_officer_id")]
    [InlineData(false, false, "officer_id", "invalid_uuid")]
    public async Task Exactly_one_signer_is_required(bool officer, bool citizen, string field, string issue)
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(
            new VerifyOfficerSignatureQuery("sig", "01", officer ? Officer : null, Digest, null, citizen ? Guid.CreateVersion7() : null),
            CancellationToken.None));

        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        var detail = Assert.Single(ex.Details!);
        Assert.Equal((field, issue), (detail.Field, detail.Issue));
        Assert.Empty(_log.Rows);
    }

    private sealed class FakeRegistry : IRemoteSignatureRegistry
    {
        public Dictionary<string, RemoteSignatureRecord> Records { get; } = new(StringComparer.Ordinal);

        public Task<RemoteSignatureRecord?> FindAsync(string signatureId, CancellationToken cancellationToken) =>
            Task.FromResult(Records.GetValueOrDefault(signatureId));
    }
}
