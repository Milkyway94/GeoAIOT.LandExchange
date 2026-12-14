using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Gddd.DataScope;
using Gddd.Document.Infrastructure.Persistence;
using Gddd.Document.V1;
using Gddd.Signing;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Gddd.Document.Integration.Tests;

/// <summary>
/// VerifySignature lưu mỗi lần kiểm có signed_object và có kết luận vào document.officer_signature_verification
/// (task T2.5e theo hợp đồng T2.C8: V004, docs/03 mục 6.4a, docs/09 mục 9.4a).
/// </summary>
[Collection(DocumentAppGroup.Name)]
public sealed class SignatureVerificationRecordTests(DocumentAppFixture app)
{
    private const string Body = """{"release_note":"Gỡ theo văn bản giả lập","signature":{"signature_id":"bo-qua"}}""";

    private DocumentService.DocumentServiceClient Client => new(app.Channel);

    private static SignedObject Object(string targetId, string bodyJson, string? version = "7")
    {
        var signed = new SignedObject
        {
            ActionCode = "restriction.release",
            TargetType = "parcel_restriction",
            TargetId = targetId,
            BodyJson = bodyJson,
        };
        if (version is not null)
        {
            signed.TargetVersion = version;
        }

        return signed;
    }

    private static byte[] Digest(string targetId, string bodyJson, string? version = "7") =>
        new SignedAction("restriction.release", "parcel_restriction", targetId, version, (JsonObject)JsonNode.Parse(bodyJson)!).Digest();

    private Task<VerifySignatureResponse> VerifyAsync(string signatureId, string serial, byte[] digest, SignedObject? signed)
    {
        var request = new VerifySignatureRequest
        {
            SignatureId = signatureId,
            CertificateSerial = serial,
            OfficerId = TestData.Verifier.ToString("D"),
            SignedDigest = ByteString.CopyFrom(digest),
        };
        if (signed is not null)
        {
            request.SignedObject = signed;
        }

        return Client.VerifySignatureAsync(request, cancellationToken: TestContext.Current.CancellationToken).ResponseAsync;
    }

    private Task<long> CountAsync(string signatureId) =>
        Db.ScalarAsync<long>(app, "SELECT count(*) FROM document.officer_signature_verification WHERE signature_id = @s", ("s", signatureId));

    private async Task<Dictionary<string, object?>> RowAsync(string signatureId)
    {
        await using var connection = new NpgsqlConnection(app.Database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT officer_id, certificate_serial, action_code, target_type, target_id, target_version, signed_digest,
                   canonical_json, canonical_sha256, canonicalization_version, is_valid, failure_reason, evidence::text AS evidence,
                   signed_at, checked_at, canonical_sha256 = sha256(canonical_json) AS hash_ok
              FROM document.officer_signature_verification WHERE signature_id = @s
            """, connection);
        command.Parameters.AddWithValue("s", signatureId);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
        var row = new Dictionary<string, object?>(StringComparer.Ordinal);
        for (var i = 0; i < reader.FieldCount; i++)
        {
            row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
        }

        Assert.False(await reader.ReadAsync(TestContext.Current.CancellationToken), "Một lần kiểm chỉ ghi một dòng.");
        return row;
    }

    [Fact]
    public async Task Valid_check_records_canonical_json_before_responding()
    {
        var targetId = Guid.CreateVersion7().ToString("D");
        var digest = Digest(targetId, Body);
        var (signatureId, serial) = await app.SignAtCaAsync("officer-valid", digest);

        var result = await VerifyAsync(signatureId, serial, digest, Object(targetId, """ { "release_note" : "Gỡ theo văn bản giả lập" } """));

        Assert.True(result.Valid, result.FailureReason);
        var row = await RowAsync(signatureId);
        Assert.Equal(TestData.Verifier, row["officer_id"]);
        Assert.Equal(serial, row["certificate_serial"]);
        Assert.Equal(("restriction.release", "parcel_restriction", targetId, "7"),
            ((string)row["action_code"]!, (string)row["target_type"]!, (string)row["target_id"]!, (string)row["target_version"]!));
        Assert.True((bool)row["is_valid"]!);
        Assert.Null(row["failure_reason"]);
        Assert.Equal(digest, (byte[])row["signed_digest"]!);
        Assert.Equal(digest, (byte[])row["canonical_sha256"]!);
        Assert.True((bool)row["hash_ok"]!);
        Assert.Equal("jcs-v1", row["canonicalization_version"]);
        // Chuỗi lưu là đúng chuỗi JCS mà người ký băm (khối signature đã bỏ, khoá theo thứ tự).
        var canonical = (byte[])row["canonical_json"]!;
        Assert.Equal(digest, SHA256.HashData(canonical));
        Assert.Equal(new SignedAction("restriction.release", "parcel_restriction", targetId, "7", (JsonObject)JsonNode.Parse(Body)!).ToCanonicalJson(), canonical);
        Assert.Equal(result.SignedAt.ToDateTimeOffset(), ((DateTime)row["signed_at"]!).ToUniversalTime(), TimeSpan.FromMilliseconds(1));
        Assert.Contains("\"signed_object\"", (string)row["evidence"]!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Digest_mismatch_is_recorded_as_invalid()
    {
        var targetId = Guid.CreateVersion7().ToString("D");
        var digest = Digest(targetId, """{"release_note":"Gỡ"}""");
        var (signatureId, serial) = await app.SignAtCaAsync("officer-valid", digest);

        var result = await VerifyAsync(signatureId, serial, digest, Object(targetId, """{"release_note":"Gỡ khác"}"""));

        Assert.Equal("digest_mismatch", result.FailureReason);
        var row = await RowAsync(signatureId);
        Assert.False((bool)row["is_valid"]!);
        Assert.Equal("digest_mismatch", row["failure_reason"]);
        Assert.Equal(digest, (byte[])row["signed_digest"]!);
        Assert.NotEqual(digest, (byte[])row["canonical_sha256"]!);
        Assert.True((bool)row["hash_ok"]!);
        Assert.Null(row["signed_at"]);
    }

    [Fact]
    public async Task Version_without_optimistic_lock_is_recorded_as_null()
    {
        var targetId = Guid.CreateVersion7().ToString("D");
        var digest = Digest(targetId, Body, version: null);
        var (signatureId, serial) = await app.SignAtCaAsync("officer-valid", digest);

        Assert.True((await VerifyAsync(signatureId, serial, digest, Object(targetId, Body, version: null))).Valid);

        Assert.Null((await RowAsync(signatureId))["target_version"]);
    }

    [Theory]
    [InlineData("""{"a":1,"a":2}""", "7")]
    [InlineData("[]", "7")]
    [InlineData("{}", "007")]
    [InlineData("{}", "00")]
    public async Task Invalid_argument_is_not_recorded(string body, string version)
    {
        var signatureId = "sig-sai-dau-vao-" + Guid.NewGuid().ToString("N");

        var ex = await Assert.ThrowsAsync<RpcException>(() =>
            VerifyAsync(signatureId, "01", new byte[32], Object(Guid.CreateVersion7().ToString("D"), body, version)));

        Assert.Equal(StatusCode.InvalidArgument, ex.StatusCode);
        Assert.Equal(0, await CountAsync(signatureId));
    }

    [Fact]
    public async Task Leading_zero_version_is_rejected_even_when_digest_was_computed_over_it()
    {
        // Người ký đã băm "007": không chuẩn hoá thành "7" mà từ chối (docs/09 mục 9.4a, T2.C8).
        var targetId = Guid.CreateVersion7().ToString("D");
        // Gddd.Signing từ chối "007" (T2.16), nên dựng tay đối tượng năm khoá như một người ký không tuân quy tắc.
        var digest = SHA256.HashData(JsonCanonicalizer.Canonicalize(new JsonObject
        {
            ["action_code"] = "restriction.release",
            ["target_type"] = "parcel_restriction",
            ["target_id"] = targetId,
            ["target_version"] = "007",
            ["body"] = JsonNode.Parse(Body),
        }));
        var (signatureId, serial) = await app.SignAtCaAsync("officer-valid", digest);

        var ex = await Assert.ThrowsAsync<RpcException>(() => VerifyAsync(signatureId, serial, digest, Object(targetId, Body, "007")));

        Assert.Equal(StatusCode.InvalidArgument, ex.StatusCode);
        Assert.Equal(0, await CountAsync(signatureId));
    }

    [Fact]
    public async Task Check_without_signed_object_is_not_recorded()
    {
        var digest = SHA256.HashData(Guid.NewGuid().ToByteArray());
        var (signatureId, serial) = await app.SignAtCaAsync("officer-valid", digest);

        Assert.True((await VerifyAsync(signatureId, serial, digest, null)).Valid);

        Assert.Equal(0, await CountAsync(signatureId));
    }

    [Fact]
    public async Task System_admin_reads_no_row_even_without_query_filter_while_content_readers_do()
    {
        var targetId = Guid.CreateVersion7().ToString("D");
        var digest = Digest(targetId, Body);
        var (signatureId, serial) = await app.SignAtCaAsync("officer-valid", digest);
        Assert.True((await VerifyAsync(signatureId, serial, digest, Object(targetId, Body))).Valid);

        var admin = DataScopeContext.FromAccessContext(FakeAccessClient.Context(TestData.SystemAdmin, "system_admin", canViewContent: false, cityWide: true));
        Assert.Equal((0, 0), await CountAsAsync(admin, signatureId));

        var verifier = DataScopeContext.FromAccessContext(FakeAccessClient.Context(TestData.Verifier, "verification_officer", canViewContent: true, cityWide: true));
        Assert.Equal((1, 1), await CountAsAsync(verifier, signatureId));
        Assert.Equal((1, 1), await CountAsAsync(DataScopeContext.ForServiceAccount("kiem-thu"), signatureId));
    }

    [Fact]
    public async Task Recorded_check_is_immutable()
    {
        var targetId = Guid.CreateVersion7().ToString("D");
        var digest = Digest(targetId, """{"release_note":"Gỡ"}""");
        var (signatureId, serial) = await app.SignAtCaAsync("officer-valid", digest);
        await VerifyAsync(signatureId, serial, digest, Object(targetId, """{"release_note":"Khác"}"""));
        Assert.Equal(1, await CountAsync(signatureId));

        // Kể cả siêu người dùng (trigger trg_osv_immutable) và tài khoản svc_document (chỉ SELECT, INSERT).
        var svc = await app.Database.ConnectionStringForRoleAsync("svc_document");
        foreach (var connectionString in new[] { app.Database.ConnectionString, svc })
        {
            foreach (var sql in new[]
            {
                "UPDATE document.officer_signature_verification SET failure_reason = 'sua' WHERE signature_id = @s",
                "DELETE FROM document.officer_signature_verification WHERE signature_id = @s",
            })
            {
                await using var connection = new NpgsqlConnection(connectionString);
                await connection.OpenAsync(TestContext.Current.CancellationToken);
                await using var command = new NpgsqlCommand(sql, connection);
                command.Parameters.AddWithValue("s", signatureId);
                await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));
            }
        }

        Assert.Equal(1, await CountAsync(signatureId));
        Assert.Equal("digest_mismatch", (await RowAsync(signatureId))["failure_reason"]);
    }

    private async Task<(int Filtered, int RlsOnly)> CountAsAsync(DataScopeContext scope, string signatureId)
    {
        await using var services = app.Services.CreateAsyncScope();
        services.ServiceProvider.GetRequiredService<DataScopeAccessor>().Set(scope);
        var db = services.ServiceProvider.GetRequiredService<DocumentDbContext>();
        var filtered = await db.OfficerSignatureVerifications.CountAsync(v => v.SignatureId == signatureId, TestContext.Current.CancellationToken);
        var rlsOnly = await db.OfficerSignatureVerifications.IgnoreQueryFilters()
            .CountAsync(v => v.SignatureId == signatureId, TestContext.Current.CancellationToken);
        return (filtered, rlsOnly);
    }
}
