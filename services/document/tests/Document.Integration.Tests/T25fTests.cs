using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Document.V1;
using Gddd.Signing;
using Google.Protobuf;
using Grpc.Core;
using Npgsql;

namespace Gddd.Document.Integration.Tests;

/// <summary>
/// VerifySignature với người ký là công dân (task T2.5f theo hợp đồng T2.C10: proto VerifySignatureRequest
/// citizen_id, document V005 chk_osv_signer, docs/04 QT-C18a). Công dân ký bằng chứng thư công dân của giả lập CA (UID
/// CCCD), evidence signer_binding = national_id; chứng thư đã khai cho cán bộ thì signer_mismatch (QT-SIG6 nhánh công dân,
/// T2.C12; CẦN CHỐT: CC-189).
/// </summary>
[Collection(DocumentAppGroup.Name)]
public sealed class CitizenSignatureVerificationTests(DocumentAppFixture app)
{
    private static int _nationalIdSeed;

    // Số định danh giả lập, khác dải của T25gTests.
    private static string NewNationalId() =>
        "002099" + Interlocked.Increment(ref _nationalIdSeed).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);

    private const string Body = """{"note":"Nộp hồ sơ giả lập","signature":{"signature_id":"bo-qua"}}""";

    private DocumentService.DocumentServiceClient Client => new(app.Channel);

    private static SignedObject Object(string targetId, string bodyJson = Body) => new()
    {
        ActionCode = "case.submit",
        TargetType = "transaction_case",
        TargetId = targetId,
        BodyJson = bodyJson,
    };

    private static byte[] Digest(string targetId, string bodyJson = Body) =>
        new SignedAction("case.submit", "transaction_case", targetId, null, (JsonObject)JsonNode.Parse(bodyJson)!).Digest();

    private Task<VerifySignatureResponse> VerifyAsync(
        string signatureId, string serial, byte[] digest, SignedObject signed, Guid? citizen, Guid? officer = null)
    {
        var request = new VerifySignatureRequest
        {
            SignatureId = signatureId,
            CertificateSerial = serial,
            SignedDigest = ByteString.CopyFrom(digest),
            SignedObject = signed,
        };
        if (citizen is { } c)
        {
            request.CitizenId = c.ToString("D");
        }

        if (officer is { } o)
        {
            request.OfficerId = o.ToString("D");
        }

        return Client.VerifySignatureAsync(request, cancellationToken: TestContext.Current.CancellationToken).ResponseAsync;
    }

    private async Task<(Guid? Officer, Guid? Citizen, bool Valid, string? Reason, string Evidence, string ActionCode)> RowAsync(string signatureId)
    {
        await using var connection = new NpgsqlConnection(app.Database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT officer_id, citizen_id, is_valid, failure_reason, evidence::text, action_code
              FROM document.officer_signature_verification WHERE signature_id = @s
            """, connection);
        command.Parameters.AddWithValue("s", signatureId);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
        var row = (
            reader.IsDBNull(0) ? (Guid?)null : reader.GetGuid(0),
            reader.IsDBNull(1) ? (Guid?)null : reader.GetGuid(1),
            reader.GetBoolean(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5));
        Assert.False(await reader.ReadAsync(TestContext.Current.CancellationToken), "Một lần kiểm chỉ ghi một dòng.");
        return row;
    }

    private Task<long> CountAsync(string signatureId) =>
        Db.ScalarAsync<long>(app, "SELECT count(*) FROM document.officer_signature_verification WHERE signature_id = @s", ("s", signatureId));

    private static string? SignerBinding(string evidence) =>
        JsonDocument.Parse(evidence).RootElement.TryGetProperty("signer_binding", out var value) ? value.GetString() : null;

    [Fact]
    public async Task Citizen_signature_is_recorded_with_citizen_id_and_national_id_binding()
    {
        var citizen = Guid.CreateVersion7();
        var nationalId = NewNationalId();
        FakeAccessClient.NationalIds[citizen] = nationalId;
        var caseId = Guid.CreateVersion7().ToString("D");
        var digest = Digest(caseId);
        var (signatureId, serial) = await app.SignAsCitizenAtCaAsync(nationalId, digest);

        var result = await VerifyAsync(signatureId, serial, digest, Object(caseId), citizen);

        Assert.True(result.Valid, result.FailureReason);
        var row = await RowAsync(signatureId);
        Assert.Null(row.Officer);
        Assert.Equal(citizen, row.Citizen);
        Assert.True(row.Valid);
        Assert.Equal("case.submit", row.ActionCode);
        Assert.Equal("national_id", SignerBinding(row.Evidence));
    }

    [Fact]
    public async Task Citizen_digest_mismatch_is_recorded_invalid_with_binding_marker()
    {
        var citizen = Guid.CreateVersion7();
        var caseId = Guid.CreateVersion7().ToString("D");
        var digest = Digest(caseId);
        var (signatureId, serial) = await app.SignAtCaAsync("officer-valid", digest);

        var result = await VerifyAsync(signatureId, serial, digest, Object(caseId, """{"note":"Khác"}"""), citizen);

        Assert.False(result.Valid);
        Assert.Equal("digest_mismatch", result.FailureReason);
        var row = await RowAsync(signatureId);
        Assert.Equal((null, citizen, false, "digest_mismatch"), (row.Officer, row.Citizen, row.Valid, row.Reason));
        Assert.Equal("not_checked_cc189", SignerBinding(row.Evidence));
    }

    [Fact]
    public async Task Citizen_signature_with_officer_bound_revoked_certificate_is_invalid()
    {
        // officer-revoked đang khai cho cán bộ thẩm định: bước a của QT-SIG6 trả signer_mismatch trước khi kiểm thu hồi.
        var caseId = Guid.CreateVersion7().ToString("D");
        var digest = Digest(caseId);
        var (signatureId, serial) = await app.SignAtCaAsync("officer-revoked", digest);

        var result = await VerifyAsync(signatureId, serial, digest, Object(caseId), Guid.CreateVersion7());

        Assert.False(result.Valid);
        Assert.Equal("signer_mismatch", result.FailureReason);
        Assert.Null((await RowAsync(signatureId)).Officer);
    }

    [Fact]
    public async Task Officer_signature_keeps_officer_id_and_registry_binding()
    {
        var caseId = Guid.CreateVersion7().ToString("D");
        var digest = Digest(caseId);
        var (signatureId, serial) = await app.SignAtCaAsync("officer-valid", digest);

        Assert.True((await VerifyAsync(signatureId, serial, digest, Object(caseId), citizen: null, officer: TestData.Verifier)).Valid);

        var row = await RowAsync(signatureId);
        Assert.Equal((TestData.Verifier, (Guid?)null), (row.Officer, row.Citizen));
        // QT-SIG6 (T2.5g): khớp dòng signer_certificate_binding active của chính cán bộ.
        Assert.Equal("registry", SignerBinding(row.Evidence));
    }

    [Fact]
    public async Task Both_or_neither_signer_is_invalid_argument_and_not_recorded()
    {
        var caseId = Guid.CreateVersion7().ToString("D");
        var digest = Digest(caseId);
        var (signatureId, serial) = await app.SignAtCaAsync("officer-valid", digest);

        var both = await Assert.ThrowsAsync<RpcException>(() =>
            VerifyAsync(signatureId, serial, digest, Object(caseId), Guid.CreateVersion7(), TestData.Verifier));
        var neither = await Assert.ThrowsAsync<RpcException>(() =>
            VerifyAsync(signatureId, serial, digest, Object(caseId), citizen: null));

        Assert.Equal(StatusCode.InvalidArgument, both.StatusCode);
        Assert.Equal(StatusCode.InvalidArgument, neither.StatusCode);
        Assert.Equal(0, await CountAsync(signatureId));
    }
}
