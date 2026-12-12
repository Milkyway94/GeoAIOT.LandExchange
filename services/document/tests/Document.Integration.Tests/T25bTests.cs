using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Gddd.Common.V1;
using Gddd.Document.Application;
using Gddd.Document.Infrastructure.Signatures;
using Gddd.Document.V1;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;

namespace Gddd.Document.Integration.Tests;

/// <summary>Hai bên của cùng hồ sơ tải cùng loại giấy tờ (sửa lỗi 409, T2.C2 hàm case_document_version_head).</summary>
[Collection(DocumentAppGroup.Name)]
public sealed class CoPartyVersionTests(DocumentAppFixture app)
{
    [Fact]
    public async Task Two_citizens_of_same_case_upload_same_type_and_get_consecutive_versions()
    {
        var creator = Guid.CreateVersion7();
        var party = Guid.CreateVersion7();
        var caseId = app.Cases.Create(creator);
        app.Cases.AddParty(caseId, party);

        using var first = await Upload.SendAsync(app, creator, caseId, "certificate_scan", TestPdf.Create("ben lap ho so"));
        var v1 = await Upload.CreatedAsync(first);
        using var second = await Upload.SendAsync(app, party, caseId, "certificate_scan", TestPdf.Create("ben con lai"));
        var v2 = await Upload.CreatedAsync(second);

        Assert.Equal(1, v1["version_no"]!.GetValue<int>());
        Assert.Equal(2, v2["version_no"]!.GetValue<int>());
        var supersedes = await Db.ScalarAsync<Guid>(app, "SELECT supersedes_id FROM document.case_document WHERE id = @id", ("id", Guid.Parse(v2["id"]!.GetValue<string>())));
        Assert.Equal(Guid.Parse(v1["id"]!.GetValue<string>()), supersedes);

        // Bên sau vẫn không thấy nội dung bản của bên trước (chỉ đầu chuỗi phiên bản lộ ra).
        using var third = await Upload.SendAsync(app, creator, caseId, "certificate_scan", TestPdf.Create("ban thu ba"));
        Assert.Equal(3, (await Upload.CreatedAsync(third))["version_no"]!.GetValue<int>());
    }
}

/// <summary>DELETE /cases/{id}/documents/{doc_id}: xoá mềm.</summary>
[Collection(DocumentAppGroup.Name)]
public sealed class WithdrawTests(DocumentAppFixture app)
{
    private const string Path = "/cases/{id}/documents/{doc_id}";

    private async Task<HttpResponseMessage> DeleteAsync(Guid citizen, Guid caseId, string docId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/cases/{caseId:D}/documents/{docId}");
        request.Headers.Authorization = app.Citizen(citizen);
        return await app.Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private async Task<(Guid Citizen, Guid CaseId, Guid DocumentId)> UploadedAsync()
    {
        var citizen = Guid.CreateVersion7();
        var caseId = app.Cases.Create(citizen);
        using var response = await Upload.SendAsync(app, citizen, caseId, "certificate_scan", TestPdf.Create("se rut"));
        return (citizen, caseId, Guid.Parse((await Upload.CreatedAsync(response))["id"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Uploader_withdraws_softly_with_audit_and_document_leaves_the_list()
    {
        var (citizen, caseId, docId) = await UploadedAsync();

        using var response = await DeleteAsync(citizen, caseId, docId.ToString("D"));
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        OpenApiContract.AssertResponse(Path, "delete", 200, body);
        Assert.Equal(docId.ToString("D"), JsonNode.Parse(body)!["data"]!["id"]!.GetValue<string>());

        // Dòng vẫn còn, có người rút; tệp trong kho giữ nguyên.
        Assert.Equal(citizen, await Db.ScalarAsync<Guid>(app, "SELECT withdrawn_by_citizen_id FROM document.case_document WHERE id = @id", ("id", docId)));
        var key = await Db.ScalarAsync<string>(app, "SELECT storage_key FROM document.case_document WHERE id = @id", ("id", docId));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            Assert.NotNull(await scope.ServiceProvider.GetRequiredService<IObjectStorage>().HeadAsync(key!, TestContext.Current.CancellationToken));
        }

        var audit = await Db.ScalarAsync<string>(app,
            "SELECT payload::text FROM document.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id AND payload->>'action_code' = 'case_document.withdraw'",
            ("id", docId.ToString("D")));
        Assert.Equal("document-service", JsonNode.Parse(audit!)!["source_service"]!.GetValue<string>());

        var grpc = new DocumentService.DocumentServiceClient(app.Channel);
        var list = await grpc.ListCaseDocumentsAsync(new ListCaseDocumentsRequest { CaseId = caseId.ToString("D"), IncludeSuperseded = true }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Empty(list.Documents);
        var single = await grpc.GetCaseDocumentAsync(new GetCaseDocumentRequest { DocumentId = docId.ToString("D") }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(single.Document.WithdrawnAt);

        using var again = await DeleteAsync(citizen, caseId, docId.ToString("D"));
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);

        // Số phiên bản không dùng lại sau khi rút.
        using var reupload = await Upload.SendAsync(app, citizen, caseId, "certificate_scan", TestPdf.Create("tai lai"));
        Assert.Equal(2, (await Upload.CreatedAsync(reupload))["version_no"]!.GetValue<int>());
    }

    [Fact]
    public async Task Co_party_and_strangers_get_not_found()
    {
        var (_, caseId, docId) = await UploadedAsync();
        var party = Guid.CreateVersion7();
        app.Cases.AddParty(caseId, party);

        using var byParty = await DeleteAsync(party, caseId, docId.ToString("D"));
        Assert.Equal(HttpStatusCode.NotFound, byParty.StatusCode);
        OpenApiContract.AssertResponse(Path, "delete", 404, await byParty.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        using var byStranger = await DeleteAsync(Guid.CreateVersion7(), caseId, docId.ToString("D"));
        Assert.Equal(HttpStatusCode.NotFound, byStranger.StatusCode);
        using var notUuid = await DeleteAsync(party, caseId, "khong-phai-uuid");
        Assert.Equal(HttpStatusCode.NotFound, notUuid.StatusCode);
        Assert.Null(await Db.ScalarAsync<DateTime?>(app, "SELECT withdrawn_at FROM document.case_document WHERE id = @id", ("id", docId)));
    }

    [Fact]
    public async Task Only_draft_or_awaiting_supplement_and_not_reviewed()
    {
        var (citizen, caseId, docId) = await UploadedAsync();
        app.Cases.SetState(caseId, CaseState.Submitted);
        using var submitted = await DeleteAsync(citizen, caseId, docId.ToString("D"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, submitted.StatusCode);
        OpenApiContract.AssertError(await submitted.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "CASE_INVALID_TRANSITION");

        app.Cases.SetState(caseId, CaseState.AwaitingSupplement);
        await Db.ScalarAsync<int?>(app, "UPDATE document.case_document SET review_status = 'accepted', reviewed_by = gen_random_uuid(), reviewed_at = now() WHERE id = @id", ("id", docId));
        using var reviewed = await DeleteAsync(citizen, caseId, docId.ToString("D"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, reviewed.StatusCode);
    }

    [Fact]
    public async Task Withdraw_in_awaiting_supplement_succeeds()
    {
        var (citizen, caseId, docId) = await UploadedAsync();
        app.Cases.SetState(caseId, CaseState.AwaitingSupplement);
        using var response = await DeleteAsync(citizen, caseId, docId.ToString("D"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}

/// <summary>Tra người gọi theo chủ thể token qua identity-service (T2.C2).</summary>
[Collection(DocumentAppGroup.Name)]
public sealed class SubjectResolutionTests(DocumentAppFixture app)
{
    [Fact]
    public async Task Officer_with_revoked_session_is_unauthorized()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/admin/document-types");
        request.Headers.Authorization = app.Officer(TestData.Verifier, FakeAccessClient.RevokedSid);
        using var response = await app.Client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_officer_subject_is_unauthorized()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/admin/document-types");
        request.Headers.Authorization = app.Officer(Guid.CreateVersion7());
        using var response = await app.Client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Citizen_not_known_is_unauthorized_and_locked_is_forbidden()
    {
        var citizen = Guid.CreateVersion7();
        var caseId = app.Cases.Create(citizen);
        foreach (var (subject, expected) in new[] { (FakeAccessClient.UnknownSubject, HttpStatusCode.Unauthorized), (FakeAccessClient.LockedCitizenSubject(citizen), HttpStatusCode.Forbidden) })
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/cases/{caseId:D}/documents/{Guid.CreateVersion7():D}");
            request.Headers.Authorization = app.Citizen(citizen, subject);
            using var response = await app.Client.SendAsync(request, TestContext.Current.CancellationToken);
            Assert.Equal(expected, response.StatusCode);
        }
    }
}

/// <summary>SignDocument, StoreRestrictionScan, VerifySignature qua giả lập CA và TSA.</summary>
[Collection(DocumentAppGroup.Name)]
public sealed class InternalRpcTests(DocumentAppFixture app)
{
    private DocumentService.DocumentServiceClient Client => new(app.Channel);

    private static SignDocumentRequest SignRequest(Guid caseId, Guid historyId, string key) => new()
    {
        CaseId = caseId.ToString("D"),
        CaseStateHistoryId = historyId.ToString("D"),
        DecidedByOfficerId = TestData.Verifier.ToString("D"),
        Pdf = ByteString.CopyFrom(TestPdf.Create("Phieu quyet dinh gia lap")),
        FileName = "phieu-quyet-dinh.pdf",
        IdempotencyKey = key,
    };

    [Fact]
    public async Task Sign_document_produces_timestamped_pades_and_is_idempotent()
    {
        var caseId = Guid.CreateVersion7();
        var historyId = Guid.CreateVersion7();
        var ct = TestContext.Current.CancellationToken;
        var first = await Client.SignDocumentAsync(SignRequest(caseId, historyId, "ky-1"), cancellationToken: ct);

        Assert.Equal(DocumentRules.DecisionDocumentKey(caseId, historyId), first.SignedDocumentKey);
        Assert.Equal(32, first.Sha256.Length);
        Assert.True(Math.Abs((first.SignedAt.ToDateTimeOffset() - DateTimeOffset.UtcNow).TotalMinutes) < 5);

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var stored = await scope.ServiceProvider.GetRequiredService<IObjectStorage>().GetAsync(first.SignedDocumentKey, ct);
            Assert.Equal(first.Sha256.ToByteArray(), SHA256.HashData(stored));
            var verified = await scope.ServiceProvider.GetRequiredService<PadesVerifier>().VerifyAsync(stored, ct);
            Assert.Equal(PdfSignatureOutcome.Valid, verified.Outcome);
            var item = verified.Info["signatures"]![0]!;
            Assert.True(item["timestamp"]!["trusted"]!.GetValue<bool>());
        }

        var issued = app.Tsa.Issued;
        var replay = await Client.SignDocumentAsync(SignRequest(caseId, historyId, "ky-1"), cancellationToken: ct);
        Assert.Equal(issued, app.Tsa.Issued);
        Assert.Equal(first.Sha256, replay.Sha256);
        Assert.Equal(first.SignedAt, replay.SignedAt);

        var conflict = await Assert.ThrowsAsync<RpcException>(() => Client.SignDocumentAsync(SignRequest(caseId, historyId, "ky-2"), cancellationToken: ct).ResponseAsync);
        Assert.Equal(StatusCode.AlreadyExists, conflict.StatusCode);

        var audits = await Db.ScalarAsync<long>(app,
            "SELECT count(*) FROM document.outbox_event WHERE payload->>'action_code' = 'decision_document.sign' AND payload->>'target_id' = @id AND payload->>'source_service' = 'document-service' AND payload->'details'->>'certificate_serial' IS NOT NULL",
            ("id", historyId.ToString("D")));
        Assert.Equal(1, audits);
    }

    [Fact]
    public async Task Mock_tsa_token_with_non_critical_eku_is_refused()
    {
        // Giả lập infra/mocks/tsa cấp chứng thư TSA có EKU không critical, trái RFC 3161 mục 2.3; bộ kiểm không
        // nới quy tắc này mà báo INTEGRATION_UNAVAILABLE (việc sửa giả lập ghi trong báo cáo T2.5b).
        using var key = System.Security.Cryptography.RSA.Create(2048);
        using var self = new System.Security.Cryptography.X509Certificates.CertificateRequest(
            "CN=KY THU", key, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var cms = new System.Security.Cryptography.Pkcs.SignedCms(new System.Security.Cryptography.Pkcs.ContentInfo("noi dung"u8.ToArray()), detached: true);
        cms.ComputeSignature(new System.Security.Cryptography.Pkcs.CmsSigner(self), silent: true);
        var options = Microsoft.Extensions.Options.Options.Create(new SignatureOptions
        {
            TsaUrl = new Uri(app.TsaUrl, "tsa"),
            TrustAnchorsPem = app.TsaRootPem,
            TsaCertificatesPem = app.MockTsaCertificatePem,
        });
        using var http = new HttpClient();
        var ex = await Assert.ThrowsAsync<Gddd.Errors.GdddException>(() =>
            new TimestampAuthorityClient(http, options).TimestampAsync(cms.SignerInfos[0], TestContext.Current.CancellationToken));
        Assert.Equal(Gddd.Errors.ErrorCodes.IntegrationUnavailable, ex.Code);
    }

    [Fact]
    public async Task Sign_document_fails_unavailable_when_remote_signing_is_down()
    {
        await app.SetCaScenarioAsync("signing_down");
        try
        {
            var ex = await Assert.ThrowsAsync<RpcException>(() =>
                Client.SignDocumentAsync(SignRequest(Guid.CreateVersion7(), Guid.CreateVersion7(), "ky-loi"), cancellationToken: TestContext.Current.CancellationToken).ResponseAsync);
            Assert.Equal(StatusCode.Unavailable, ex.StatusCode);
        }
        finally
        {
            await app.SetCaScenarioAsync("normal");
        }
    }

    [Fact]
    public async Task Store_restriction_scan_is_stored_hashed_idempotent_and_limited()
    {
        var ct = TestContext.Current.CancellationToken;
        var restriction = Guid.CreateVersion7();
        var pdf = TestPdf.Create("Van ban ngan chan gia lap");
        var request = new StoreRestrictionScanRequest
        {
            RestrictionId = restriction.ToString("D"),
            Content = ByteString.CopyFrom(pdf),
            MimeType = "application/pdf",
            FileName = "qd-ngan-chan.pdf",
            EnteredByOfficerId = TestData.Receiver.ToString("D"),
            IdempotencyKey = "scan-1",
        };
        var stored = await Client.StoreRestrictionScanAsync(request, cancellationToken: ct);
        Assert.Equal(SHA256.HashData(pdf), stored.Sha256.ToByteArray());
        await using (var scope = app.Services.CreateAsyncScope())
        {
            Assert.Equal(pdf, await scope.ServiceProvider.GetRequiredService<IObjectStorage>().GetAsync(stored.ScannedDocumentKey, ct));
        }

        var replay = await Client.StoreRestrictionScanAsync(request, cancellationToken: ct);
        Assert.Equal(stored.ScannedDocumentKey, replay.ScannedDocumentKey);
        Assert.Equal(1, await Db.ScalarAsync<long>(app,
            "SELECT count(*) FROM document.outbox_event WHERE payload->>'action_code' = 'parcel_restriction.store_scan' AND payload->>'target_id' = @id AND payload->>'source_service' = 'document-service'",
            ("id", restriction.ToString("D"))));

        var large = request.Clone();
        large.IdempotencyKey = "scan-lon";
        large.Content = ByteString.CopyFrom([.. pdf, .. new byte[DocumentAppFixture.ScanLimitBytes]]);
        var tooLarge = await Assert.ThrowsAsync<RpcException>(() => Client.StoreRestrictionScanAsync(large, cancellationToken: ct).ResponseAsync);
        Assert.Equal(StatusCode.InvalidArgument, tooLarge.StatusCode);

        var text = request.Clone();
        text.IdempotencyKey = "scan-van-ban";
        text.Content = ByteString.CopyFromUtf8("khong phai pdf");
        text.MimeType = string.Empty;
        var unsupported = await Assert.ThrowsAsync<RpcException>(() => Client.StoreRestrictionScanAsync(text, cancellationToken: ct).ResponseAsync);
        Assert.Equal(StatusCode.InvalidArgument, unsupported.StatusCode);
    }

    [Fact]
    public async Task Verify_signature_reports_unknown_signature_and_rejects_bad_digest()
    {
        var ct = TestContext.Current.CancellationToken;
        // Giả lập CA chưa có GET /ca/v1/signatures/{id} (việc cho platform-infra): mọi mã đều là không tìm thấy.
        var result = await Client.VerifySignatureAsync(new VerifySignatureRequest
        {
            SignatureId = "sig-gia-lap-khong-co",
            CertificateSerial = "0a",
            OfficerId = TestData.Verifier.ToString("D"),
            SignedDigest = ByteString.CopyFrom(SHA256.HashData("than yeu cau"u8)),
        }, cancellationToken: ct);
        Assert.False(result.Valid);
        Assert.Equal("signature_not_found", result.FailureReason);

        var bad = await Assert.ThrowsAsync<RpcException>(() => Client.VerifySignatureAsync(new VerifySignatureRequest
        {
            SignatureId = "sig",
            CertificateSerial = "0a",
            OfficerId = TestData.Verifier.ToString("D"),
            SignedDigest = ByteString.CopyFrom([1, 2, 3]),
        }, cancellationToken: ct).ResponseAsync);
        Assert.Equal(StatusCode.InvalidArgument, bad.StatusCode);
    }
}
