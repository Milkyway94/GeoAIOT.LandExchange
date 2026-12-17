using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Gddd.DataScope;
using Gddd.Document.Infrastructure.Persistence;
using Gddd.Document.Infrastructure.Signatures;
using Gddd.Document.V1;
using Gddd.Signing;
using Google.Protobuf;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Gddd.Document.Integration.Tests;

/// <summary>
/// Ký từ xa và gắn chứng thư (task T2.5g theo hợp đồng T2.C11; docs/04 mục 3.6a QT-SR1–QT-SR9, QT-SB1–QT-SB5,
/// QT-SIG6). Nhà cung cấp ký từ xa là <see cref="SignRequestScript"/> trên giả lập CA; dữ liệu là dữ liệu giả lập.
/// </summary>
[Collection(DocumentAppGroup.Name)]
public sealed class RemoteSigningTests(DocumentAppFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static int _nationalIdSeed = 100000;

    private static string NewNationalId() =>
        "001099" + Interlocked.Increment(ref _nationalIdSeed).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Công dân giả lập có số định danh giả lập. <paramref name="account"/>: <c>scripted</c> — lời mời theo
    /// <see cref="SignRequestScript"/> (ký bằng chứng thư công dân của giả lập CA); <c>officer-key</c> — ký bằng khoá officer-valid đã khai cho cán bộ; <c>unverifiable-key</c> — ký bằng khoá officer-gl-02 (không khai cho ai, không mang số định danh); <c>none</c> — không có tài khoản ký; <c>real</c> —
    /// giả lập CA thật mở tài khoản, cấp chứng thư mang UID CCCD và tự xác nhận.
    /// </summary>
    private (Guid Citizen, string NationalId) NewCitizen(string account = "scripted")
    {
        var citizen = Guid.CreateVersion7();
        var nationalId = NewNationalId();
        FakeAccessClient.NationalIds[citizen] = nationalId;
        if (account == "scripted")
        {
            // Chứng thư công dân của giả lập CA (UID CCCD:<số định danh>), không phải chứng thư đã khai cho cán bộ (QT-SIG6).
            app.SignRequests.Accounts[nationalId] = SignRequestScript.CitizenKeyPrefix + nationalId;
        }
        else if (account == "officer-key")
        {
            // Nhà cung cấp trả chữ ký bằng chứng thư đã khai cho cán bộ thẩm định (V2 lần 3 G-SEC1).
            app.SignRequests.Accounts[nationalId] = "officer-valid";
        }
        else if (account == "unverifiable-key")
        {
            // Chứng thư không khai cho ai và không mang số định danh (officer-gl-02): QT-SIG6 bước c (task T2.C13).
            app.SignRequests.Accounts[nationalId] = "officer-gl-02";
        }
        else if (account == "none")
        {
            app.SignRequests.NoAccount[nationalId] = true;
        }

        return (citizen, nationalId);
    }

    private static JsonObject Signed(string targetId, string note = "Nộp hồ sơ giả lập", string? version = null) => new()
    {
        ["action_code"] = "case.submit",
        ["target_type"] = "transaction_case",
        ["target_id"] = targetId,
        ["target_version"] = version,
        ["body"] = new JsonObject { ["note"] = note },
    };

    private static byte[] Digest(JsonObject signed) =>
        new SignedAction(
            signed["action_code"]!.GetValue<string>(),
            signed["target_type"]!.GetValue<string>(),
            signed["target_id"]!.GetValue<string>(),
            signed["target_version"]?.GetValue<string>(),
            signed["body"]!.AsObject()).Digest();

    private async Task<(HttpResponseMessage Response, string Body)> SendAsync(
        HttpMethod method, string path, System.Net.Http.Headers.AuthenticationHeaderValue auth, string? json = null, string? idempotencyKey = null, string? ifMatch = null)
    {
        using var request = new HttpRequestMessage(method, "/api/v1" + path);
        request.Headers.Authorization = auth;
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        var response = await app.Client.SendAsync(request, Ct);
        return (response, await response.Content.ReadAsStringAsync(Ct));
    }

    private Task<(HttpResponseMessage Response, string Body)> CreateAsCitizenAsync(Guid citizen, JsonObject payload, string? key = null) =>
        SendAsync(HttpMethod.Post, "/signing-requests", app.Citizen(citizen), payload.ToJsonString(), key ?? Guid.NewGuid().ToString("N"));

    private static Task<JsonObject> DataAsync(HttpResponseMessage response, string body, HttpStatusCode expected, string path, string method)
    {
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {body}");
        OpenApiContract.AssertResponse(path, method, (int)expected, body);
        return Task.FromResult(JsonNode.Parse(body)!["data"]!.AsObject());
    }

    private async Task<JsonObject> PollAsCitizenAsync(Guid citizen, string id)
    {
        var (response, body) = await SendAsync(HttpMethod.Get, "/signing-requests/" + id, app.Citizen(citizen));
        using (response)
        {
            return await DataAsync(response, body, HttpStatusCode.OK, "/signing-requests/{id}", "get");
        }
    }

    private Task<VerifySignatureResponse> VerifyAsync(string signatureId, string serial, JsonObject signed, Guid? citizen = null, Guid? officer = null)
    {
        var request = new VerifySignatureRequest
        {
            SignatureId = signatureId,
            CertificateSerial = serial,
            SignedDigest = ByteString.CopyFrom(Digest(signed)),
            SignedObject = new SignedObject
            {
                ActionCode = signed["action_code"]!.GetValue<string>(),
                TargetType = signed["target_type"]!.GetValue<string>(),
                TargetId = signed["target_id"]!.GetValue<string>(),
                BodyJson = signed["body"]!.ToJsonString(),
            },
        };
        if (signed["target_version"]?.GetValue<string>() is { } version)
        {
            request.SignedObject.TargetVersion = version;
        }

        if (citizen is { } c)
        {
            request.CitizenId = c.ToString("D");
        }

        if (officer is { } o)
        {
            request.OfficerId = o.ToString("D");
        }

        return new DocumentService.DocumentServiceClient(app.Channel).VerifySignatureAsync(request, cancellationToken: Ct).ResponseAsync;
    }

    private Task<string?> EvidenceBindingAsync(string signatureId) =>
        Db.ScalarAsync<string>(app, "SELECT evidence->>'signer_binding' FROM document.officer_signature_verification WHERE signature_id = @s ORDER BY checked_at DESC LIMIT 1", ("s", signatureId));

    private Task<Guid> BindingIdAsync(string providerSignerRef) =>
        Db.ScalarAsync<Guid>(app, "SELECT id FROM document.signer_certificate_binding WHERE provider_signer_ref = @r AND status = 'active'", ("r", providerSignerRef));

    private SigningRequestExpiryWorker Worker => app.Services.GetServices<IHostedService>().OfType<SigningRequestExpiryWorker>().Single();

    [Fact]
    public async Task Citizen_request_lifecycle_pending_then_signed_and_signature_verifies()
    {
        var (citizen, nationalId) = NewCitizen();
        var signed = Signed(Guid.CreateVersion7().ToString("D"));

        var (created, createdBody) = await CreateAsCitizenAsync(citizen, new JsonObject { ["signed_object"] = signed.DeepClone(), ["display_text"] = "Nộp hồ sơ HS-GIA-LAP" });
        JsonObject data;
        using (created)
        {
            data = await DataAsync(created, createdBody, HttpStatusCode.Created, "/signing-requests", "post");
        }

        var id = data["id"]!.GetValue<string>();
        Assert.Equal("pending", data["status"]!.GetValue<string>());
        Assert.Equal(Convert.ToHexStringLower(Digest(signed)), data["signed_digest"]!.GetValue<string>());
        Assert.Equal(2, data["poll_after_seconds"]!.GetValue<int>());
        Assert.Equal("ca_mock", data["provider_code"]!.GetValue<string>());
        Assert.Null(data["signature_id"]);
        var invitation = app.SignRequests.Requests.Values.Single(r => r.SignerRef == nationalId);
        Assert.Equal("Nộp hồ sơ HS-GIA-LAP", invitation.DisplayText);
        Assert.Equal(Convert.ToBase64String(Digest(signed)), invitation.Hash);

        // Lưu chuỗi JCS đúng như đã băm (chk_sr_digest) và gắn với công dân, không gắn cán bộ.
        Assert.Equal(1L, await Db.ScalarAsync<long>(app,
            "SELECT count(*) FROM document.signing_request WHERE id = @id AND citizen_id = @c AND officer_id IS NULL AND binding_id IS NULL AND sha256(canonical_json) = signed_digest",
            ("id", Guid.Parse(id)), ("c", citizen)));

        Assert.Equal("pending", (await PollAsCitizenAsync(citizen, id))["status"]!.GetValue<string>());

        app.SignRequests.Outcomes[nationalId] = SignRequestScript.Confirm;
        var done = await PollAsCitizenAsync(citizen, id);
        Assert.Equal("signed", done["status"]!.GetValue<string>());
        Assert.Null(done["poll_after_seconds"]);
        Assert.NotNull(done["completed_at"]);
        var signatureId = done["signature_id"]!.GetValue<string>();
        var serial = done["certificate_serial"]!.GetValue<string>();
        using (var cert = await app.CaCertificateBySignerAsync(nationalId))
        {
            Assert.Equal(CertificateNames.Serial(cert), serial);
        }

        // Bên gọi (transaction-service) đưa signature_id, certificate_serial vào VerifySignature như QT-SR8.
        var verdict = await VerifyAsync(signatureId, serial, signed, citizen: citizen);
        Assert.True(verdict.Valid, verdict.FailureReason);
        Assert.Equal("national_id", await EvidenceBindingAsync(signatureId));
    }

    [Fact]
    public async Task Citizen_request_answered_with_officer_certificate_is_provider_mismatch()
    {
        // QT-SR6 + QT-SIG6 bước a: chữ ký nhà cung cấp trả bằng chứng thư đang khai cho cán bộ không được trao cho công dân,
        // kể cả khi người thăm dò là công dân (phiên công dân không đọc được bảng gắn; bước a đọc dưới phiên system).
        var (citizen, nationalId) = NewCitizen("officer-key");
        var (created, body) = await CreateAsCitizenAsync(citizen, new JsonObject { ["signed_object"] = Signed(Guid.CreateVersion7().ToString("D")) });
        string id;
        using (created)
        {
            id = (await DataAsync(created, body, HttpStatusCode.Created, "/signing-requests", "post"))["id"]!.GetValue<string>();
        }

        app.SignRequests.Outcomes[nationalId] = SignRequestScript.Confirm;
        var done = await PollAsCitizenAsync(citizen, id);

        Assert.Equal(("rejected", "provider_mismatch"), (done["status"]!.GetValue<string>(), done["status_reason"]!.GetValue<string>()));
        Assert.Null(done["signature_id"]);
    }

    [Fact]
    public async Task Citizen_request_answered_with_certificate_without_identity_is_signer_identity_unverifiable()
    {
        // QT-SR6, QT-SR10 (task T2.C13): QT-SIG6 bước c ghi status_reason = signer_identity_unverifiable, không còn
        // provider_mismatch; chk_sr_status_reason (document V006) nhận mã này, không cần migration.
        var (citizen, nationalId) = NewCitizen("unverifiable-key");
        var (created, body) = await CreateAsCitizenAsync(citizen, new JsonObject { ["signed_object"] = Signed(Guid.CreateVersion7().ToString("D")) });
        string id;
        using (created)
        {
            id = (await DataAsync(created, body, HttpStatusCode.Created, "/signing-requests", "post"))["id"]!.GetValue<string>();
        }

        app.SignRequests.Outcomes[nationalId] = SignRequestScript.Confirm;
        var done = await PollAsCitizenAsync(citizen, id);

        Assert.Equal(("rejected", "signer_identity_unverifiable"), (done["status"]!.GetValue<string>(), done["status_reason"]!.GetValue<string>()));
        Assert.Null(done["signature_id"]);
        Assert.Null(done["certificate_serial"]);
        Assert.Equal(1L, await Db.ScalarAsync<long>(app,
            "SELECT count(*) FROM document.signing_request WHERE id = @id AND status = 'rejected' AND status_reason = 'signer_identity_unverifiable' AND signature_id IS NULL",
            ("id", Guid.Parse(id))));
    }

    [Fact]
    public async Task Citizen_without_national_id_cannot_create_request_no_signer_identity()
    {
        // QT-SR3 bổ sung T2.C12: tài khoản ACTIVE, identity-service không trả số định danh.
        var citizen = Guid.CreateVersion7();
        FakeAccessClient.NationalIds[citizen] = string.Empty;
        var invitations = app.SignRequests.Requests.Count;
        var (response, body) = await CreateAsCitizenAsync(citizen, new JsonObject { ["signed_object"] = Signed(Guid.CreateVersion7().ToString("D")) });
        using (response)
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            OpenApiContract.AssertResponse("/signing-requests", "post", 403, body);
            OpenApiContract.AssertError(body, "PERMISSION_DENIED");
            var detail = JsonNode.Parse(body)!["error"]!["details"]![0]!;
            Assert.Equal(("signer", "no_signer_identity"), (detail["field"]!.GetValue<string>(), detail["issue"]!.GetValue<string>()));
        }

        Assert.Equal(invitations, app.SignRequests.Requests.Count);
        Assert.Equal(0L, await Db.ScalarAsync<long>(app, "SELECT count(*) FROM document.signing_request WHERE citizen_id = @c", ("c", citizen)));
    }

    [Fact]
    public async Task Other_signer_cannot_read_request_through_api_or_database()
    {
        var (citizen, _) = NewCitizen();
        var (created, body) = await CreateAsCitizenAsync(citizen, new JsonObject { ["signed_object"] = Signed(Guid.CreateVersion7().ToString("D")) });
        string id;
        using (created)
        {
            id = (await DataAsync(created, body, HttpStatusCode.Created, "/signing-requests", "post"))["id"]!.GetValue<string>();
        }

        var (otherCitizen, otherBody) = await SendAsync(HttpMethod.Get, "/signing-requests/" + id, app.Citizen(Guid.CreateVersion7()));
        using (otherCitizen)
        {
            Assert.Equal(HttpStatusCode.NotFound, otherCitizen.StatusCode);
            OpenApiContract.AssertResponse("/signing-requests/{id}", "get", 404, otherBody);
        }

        var (asOfficer, officerBody) = await SendAsync(HttpMethod.Get, "/admin/signing-requests/" + id, app.Officer(TestData.SystemAdmin));
        using (asOfficer)
        {
            Assert.Equal(HttpStatusCode.NotFound, asOfficer.StatusCode);
            OpenApiContract.AssertResponse("/admin/signing-requests/{id}", "get", 404, officerBody);
        }

        // Lớp 2 (RLS p_sr_read): bỏ bộ lọc của EF vẫn không thấy yêu cầu của người khác.
        Assert.Equal(0, await CountRequestAsync(DataScopeContext.ForCitizen(Guid.CreateVersion7()), Guid.Parse(id)));
        Assert.Equal(0, await CountRequestAsync(
            DataScopeContext.FromAccessContext(FakeAccessClient.Context(TestData.SystemAdmin, "system_admin", canViewContent: false, cityWide: true)), Guid.Parse(id)));
        Assert.Equal(1, await CountRequestAsync(DataScopeContext.ForCitizen(citizen), Guid.Parse(id)));
    }

    private async Task<int> CountRequestAsync(DataScopeContext scope, Guid id)
    {
        await using var services = app.Services.CreateAsyncScope();
        services.ServiceProvider.GetRequiredService<DataScopeAccessor>().Set(scope);
        var db = services.ServiceProvider.GetRequiredService<DocumentDbContext>();
        return await db.SigningRequests.IgnoreQueryFilters().CountAsync(r => r.Id == id, Ct);
    }

    [Fact]
    public async Task Idempotency_key_replays_rejects_other_body_and_is_required()
    {
        var (citizen, _) = NewCitizen();
        var payload = new JsonObject { ["signed_object"] = Signed(Guid.CreateVersion7().ToString("D")) };
        var key = Guid.NewGuid().ToString("N");

        var (first, firstBody) = await CreateAsCitizenAsync(citizen, payload, key);
        string id;
        using (first)
        {
            id = (await DataAsync(first, firstBody, HttpStatusCode.Created, "/signing-requests", "post"))["id"]!.GetValue<string>();
        }

        var (replay, replayBody) = await CreateAsCitizenAsync(citizen, payload, key);
        using (replay)
        {
            Assert.Equal(id, (await DataAsync(replay, replayBody, HttpStatusCode.OK, "/signing-requests", "post"))["id"]!.GetValue<string>());
            Assert.Equal("true", replay.Headers.GetValues("Idempotent-Replay").Single());
        }

        // Khoá khác, cùng đối tượng: QT-SR4 trả lại yêu cầu pending, không mời ký lần nữa.
        var invitations = app.SignRequests.Requests.Count;
        var (again, againBody) = await CreateAsCitizenAsync(citizen, payload);
        using (again)
        {
            Assert.Equal(id, (await DataAsync(again, againBody, HttpStatusCode.OK, "/signing-requests", "post"))["id"]!.GetValue<string>());
        }

        Assert.Equal(invitations, app.SignRequests.Requests.Count);

        var other = new JsonObject { ["signed_object"] = Signed(Guid.CreateVersion7().ToString("D")) };
        var (reused, reusedBody) = await CreateAsCitizenAsync(citizen, other, key);
        using (reused)
        {
            Assert.Equal(HttpStatusCode.Conflict, reused.StatusCode);
            OpenApiContract.AssertError(reusedBody, "IDEMPOTENCY_KEY_REUSED");
        }

        var (missing, missingBody) = await SendAsync(HttpMethod.Post, "/signing-requests", app.Citizen(citizen), other.ToJsonString());
        using (missing)
        {
            Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
            OpenApiContract.AssertResponse("/signing-requests", "post", 400, missingBody);
            OpenApiContract.AssertError(missingBody, "IDEMPOTENCY_KEY_REQUIRED");
        }
    }

    [Theory]
    [InlineData(SignRequestScript.Decline, "rejected", "declined_by_signer")]
    [InlineData(SignRequestScript.ProviderReject, "rejected", "provider_rejected")]
    [InlineData(SignRequestScript.Expire, "expired", "expired_unconfirmed")]
    [InlineData(SignRequestScript.CancelledByRelyingParty, "expired", "cancelled_by_relying_party")]
    public async Task Provider_outcomes_end_the_request_with_machine_reason(string outcome, string status, string reason)
    {
        var (citizen, nationalId) = NewCitizen();
        var (created, body) = await CreateAsCitizenAsync(citizen, new JsonObject { ["signed_object"] = Signed(Guid.CreateVersion7().ToString("D")) });
        string id;
        using (created)
        {
            id = (await DataAsync(created, body, HttpStatusCode.Created, "/signing-requests", "post"))["id"]!.GetValue<string>();
        }

        app.SignRequests.Outcomes[nationalId] = outcome;
        var done = await PollAsCitizenAsync(citizen, id);

        Assert.Equal((status, reason), (done["status"]!.GetValue<string>(), done["status_reason"]!.GetValue<string>()));
        Assert.Null(done["signature_id"]);
        Assert.Null(done["poll_after_seconds"]);
    }

    [Fact]
    public async Task Background_sweep_expires_overdue_request_and_cancels_invitation()
    {
        var (citizen, nationalId) = NewCitizen();
        app.SignRequests.ProviderLifetimes[nationalId] = TimeSpan.FromSeconds(1);
        var (created, body) = await CreateAsCitizenAsync(citizen, new JsonObject { ["signed_object"] = Signed(Guid.CreateVersion7().ToString("D")) });
        string id;
        using (created)
        {
            id = (await DataAsync(created, body, HttpStatusCode.Created, "/signing-requests", "post"))["id"]!.GetValue<string>();
        }

        var providerRef = await Db.ScalarAsync<string>(app, "SELECT provider_request_ref FROM document.signing_request WHERE id = @id", ("id", Guid.Parse(id)));

        // Chờ có điều kiện thay vì ngủ cố định: dưới tải WSL2 lượt quét có thể chạy khi yêu cầu chưa qua expires_at.
        // Hạn chờ rộng 30 giây; chỉ dừng khi CSDL ghi expired, không nới điều kiện kiểm.
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        var swept = 0;
        string? status = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            swept += await Worker.RunOnceAsync(Ct);
            status = await Db.ScalarAsync<string>(app, "SELECT status FROM document.signing_request WHERE id = @id", ("id", Guid.Parse(id)));
            if (status == "expired")
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), Ct);
        }

        Assert.True(swept >= 1, "Lượt quét chưa kết thúc yêu cầu quá hạn trong thời hạn chờ.");
        Assert.Equal("expired", status);
        Assert.Contains(providerRef, app.SignRequests.Cancelled);
        var read = await PollAsCitizenAsync(citizen, id);
        Assert.Equal(("expired", "expired_unconfirmed"), (read["status"]!.GetValue<string>(), read["status_reason"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Citizen_without_provider_account_gets_signer_certificate_not_registered()
    {
        var (citizen, _) = NewCitizen("none");
        var (response, body) = await CreateAsCitizenAsync(citizen, new JsonObject { ["signed_object"] = Signed(Guid.CreateVersion7().ToString("D")) });
        using (response)
        {
            Assert.Equal((HttpStatusCode)422, response.StatusCode);
            OpenApiContract.AssertResponse("/signing-requests", "post", 422, body);
            OpenApiContract.AssertError(body, "SIGNER_CERTIFICATE_NOT_REGISTERED");
            Assert.StartsWith("Chưa có chứng thư số cá nhân dùng được để ký", JsonNode.Parse(body)!["error"]!["message"]!.GetValue<string>(), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("""{"signed_object":{"action_code":"case.submit","target_type":"t","target_id":"1","target_version":null,"body":{}},"binding_id":"0193b7c2-0000-7000-8000-000000000001"}""", "binding_id")]
    [InlineData("""{"signed_object":{"action_code":"case.submit","target_type":"t","target_id":"1","target_version":null,"body":{}},"extra":1}""", "extra")]
    [InlineData("""{"signed_object":{"action_code":"Case","target_type":"t","target_id":"1","target_version":null,"body":{}}}""", "signed_object.action_code")]
    [InlineData("""{"signed_object":{"action_code":"case.submit","target_type":"t","target_id":"1","body":{}}}""", "signed_object.target_version")]
    [InlineData("""{"signed_object":{"action_code":"case.submit","target_type":"t","target_id":"1","target_version":"03","body":{}}}""", "signed_object.target_version")]
    [InlineData("""{"signed_object":{"action_code":"case.submit","target_type":"t","target_id":"1","target_version":null,"body":{"signature":{}}}}""", "signed_object.body")]
    [InlineData("""{"signed_object":{"action_code":"case.submit","target_type":"t","target_id":"1","target_version":null,"body":{"a":1,"a":2}}}""", "body")]
    public async Task Invalid_create_body_is_validation_failed(string json, string field)
    {
        var (citizen, _) = NewCitizen();
        var (response, body) = await SendAsync(HttpMethod.Post, "/signing-requests", app.Citizen(citizen), json, Guid.NewGuid().ToString("N"));
        using (response)
        {
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, body);
            OpenApiContract.AssertResponse("/signing-requests", "post", 400, body);
            Assert.Equal(field, JsonNode.Parse(body)!["error"]!["details"]![0]!["field"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task Officer_request_uses_chosen_binding_and_signature_verifies_with_registry_evidence()
    {
        var bindingId = await BindingIdAsync("officer-valid");
        var signed = Signed(Guid.CreateVersion7().ToString("D"), "Duyệt hồ sơ giả lập", "4");
        signed["action_code"] = "case.approve";
        var (created, body) = await SendAsync(HttpMethod.Post, "/admin/signing-requests", app.Officer(TestData.Verifier),
            new JsonObject { ["signed_object"] = signed.DeepClone(), ["binding_id"] = bindingId.ToString("D") }.ToJsonString(), Guid.NewGuid().ToString("N"));
        string id;
        using (created)
        {
            id = (await DataAsync(created, body, HttpStatusCode.Created, "/admin/signing-requests", "post"))["id"]!.GetValue<string>();
        }

        Assert.Equal(bindingId, await Db.ScalarAsync<Guid>(app, "SELECT binding_id FROM document.signing_request WHERE id = @id AND officer_id = @o", ("id", Guid.Parse(id)), ("o", TestData.Verifier)));

        app.SignRequests.Outcomes["officer-valid"] = SignRequestScript.Confirm;
        try
        {
            var (polled, polledBody) = await SendAsync(HttpMethod.Get, "/admin/signing-requests/" + id, app.Officer(TestData.Verifier));
            JsonObject done;
            using (polled)
            {
                done = await DataAsync(polled, polledBody, HttpStatusCode.OK, "/admin/signing-requests/{id}", "get");
            }

            Assert.Equal("signed", done["status"]!.GetValue<string>());
            var signatureId = done["signature_id"]!.GetValue<string>();
            var verdict = await VerifyAsync(signatureId, done["certificate_serial"]!.GetValue<string>(), signed, officer: TestData.Verifier);
            Assert.True(verdict.Valid, verdict.FailureReason);
            Assert.Equal("registry", await EvidenceBindingAsync(signatureId));

            // Người khác không dùng được chữ ký của cán bộ này (QT-SIG6).
            var other = await VerifyAsync(signatureId, done["certificate_serial"]!.GetValue<string>(), signed, officer: TestData.Receiver);
            Assert.Equal("signer_mismatch", other.FailureReason);
        }
        finally
        {
            app.SignRequests.Outcomes.TryRemove("officer-valid", out _);
        }
    }

    [Fact]
    public async Task Officer_without_binding_gets_422_and_cannot_use_someone_elses_binding()
    {
        var payload = new JsonObject { ["signed_object"] = Signed(Guid.CreateVersion7().ToString("D")) };
        var (none, noneBody) = await SendAsync(HttpMethod.Post, "/admin/signing-requests", app.Officer(TestData.Receiver), payload.ToJsonString(), Guid.NewGuid().ToString("N"));
        using (none)
        {
            Assert.Equal((HttpStatusCode)422, none.StatusCode);
            OpenApiContract.AssertResponse("/admin/signing-requests", "post", 422, noneBody);
            OpenApiContract.AssertError(noneBody, "SIGNER_CERTIFICATE_NOT_REGISTERED");
        }

        payload["binding_id"] = (await BindingIdAsync("officer-valid")).ToString("D");
        var (borrowed, borrowedBody) = await SendAsync(HttpMethod.Post, "/admin/signing-requests", app.Officer(TestData.Receiver), payload.ToJsonString(), Guid.NewGuid().ToString("N"));
        using (borrowed)
        {
            Assert.Equal((HttpStatusCode)422, borrowed.StatusCode);
            OpenApiContract.AssertError(borrowedBody, "SIGNER_CERTIFICATE_NOT_REGISTERED");
        }
    }

    private async Task<(HttpResponseMessage Response, string Body)> DeclareAsync(Guid actor, Guid officer, string signerRef, string? key = null) =>
        await SendAsync(HttpMethod.Post, "/admin/signer-bindings", app.Officer(actor),
            new JsonObject
            {
                ["officer_id"] = officer.ToString("D"),
                ["provider_code"] = "ca_mock",
                ["provider_signer_ref"] = signerRef,
                ["declare_reason"] = "Quyết định giao chứng thư số (giả lập)",
            }.ToJsonString(),
            key ?? Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Declare_verify_revoke_binding_with_audit_and_version()
    {
        // Khai notary-valid cho cán bộ tiếp nhận.
        var (declared, declaredBody) = await DeclareAsync(TestData.SystemAdmin, TestData.Receiver, "notary-valid");
        JsonObject binding;
        using (declared)
        {
            binding = await DataAsync(declared, declaredBody, HttpStatusCode.Created, "/admin/signer-bindings", "post");
            Assert.Equal("\"1\"", declared.Headers.ETag!.ToString());
        }

        var id = binding["id"]!.GetValue<string>();
        using var notary = await app.CaCertificateAsync("notary-valid");
        Assert.Equal(CertificateNames.Serial(notary), binding["certificate_serial"]!.GetValue<string>());
        Assert.Equal(TestData.Receiver.ToString("D"), binding["officer"]!["id"]!.GetValue<string>());
        Assert.Equal(TestData.SystemAdmin.ToString("D"), binding["declared_by"]!["id"]!.GetValue<string>());
        Assert.Equal(1L, await Db.ScalarAsync<long>(app,
            "SELECT count(*) FROM document.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'action_code' = 'signer_binding.declare' AND payload->>'target_id' = @id",
            ("id", id)));

        try
        {
            // Chữ ký bằng chứng thư vừa khai: hợp lệ, evidence registry.
            var signed = Signed(Guid.CreateVersion7().ToString("D"));
            var (signatureId, serial) = await app.SignAtCaAsync("notary-valid", Digest(signed));
            var verdict = await VerifyAsync(signatureId, serial, signed, officer: TestData.Receiver);
            Assert.True(verdict.Valid, verdict.FailureReason);
            Assert.Equal("registry", await EvidenceBindingAsync(signatureId));

            // Danh sách: quản trị lọc theo cán bộ; cán bộ không có user.manage chỉ thấy dòng của mình.
            var (list, listBody) = await SendAsync(HttpMethod.Get, $"/admin/signer-bindings?officer_id={TestData.Receiver:D}&status=active", app.Officer(TestData.SystemAdmin));
            using (list)
            {
                Assert.Equal(HttpStatusCode.OK, list.StatusCode);
                OpenApiContract.AssertResponse("/admin/signer-bindings", "get", 200, listBody);
                Assert.Contains(JsonNode.Parse(listBody)!["data"]!.AsArray(), b => b!["id"]!.GetValue<string>() == id);
            }

            var (own, ownBody) = await SendAsync(HttpMethod.Get, $"/admin/signer-bindings?officer_id={TestData.Receiver:D}", app.Officer(TestData.Verifier));
            using (own)
            {
                Assert.Equal(HttpStatusCode.OK, own.StatusCode);
                Assert.All(JsonNode.Parse(ownBody)!["data"]!.AsArray(), b => Assert.Equal(TestData.Verifier.ToString("D"), b!["officer"]!["id"]!.GetValue<string>()));
            }

            // Thu hồi với phiên bản cũ: 409; đúng phiên bản: 200, version 2, audit.
            var (stale, staleBody) = await SendAsync(HttpMethod.Post, $"/admin/signer-bindings/{id}/revoke", app.Officer(TestData.SecondAdmin),
                """{"reason":"Cán bộ chuyển công tác (giả lập)"}""", ifMatch: "\"7\"");
            using (stale)
            {
                Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
                OpenApiContract.AssertError(staleBody, "CONFLICT_STALE_VERSION");
            }

            var (revoked, revokedBody) = await SendAsync(HttpMethod.Post, $"/admin/signer-bindings/{id}/revoke", app.Officer(TestData.SecondAdmin),
                """{"reason":"Cán bộ chuyển công tác (giả lập)"}""", ifMatch: "\"1\"");
            using (revoked)
            {
                var after = await DataAsync(revoked, revokedBody, HttpStatusCode.OK, "/admin/signer-bindings/{id}/revoke", "post");
                Assert.Equal(("revoked", 2), (after["status"]!.GetValue<string>(), after["version"]!.GetValue<int>()));
                Assert.Equal(TestData.SecondAdmin.ToString("D"), after["revoked_by"]!["id"]!.GetValue<string>());
            }

            Assert.Equal(1L, await Db.ScalarAsync<long>(app,
                "SELECT count(*) FROM document.outbox_event WHERE payload->>'action_code' = 'signer_binding.revoke' AND payload->>'target_id' = @id",
                ("id", id)));

            // Từ lúc thu hồi: cùng chữ ký không còn gắn với cán bộ (QT-SB5).
            Assert.Equal("signer_mismatch", (await VerifyAsync(signatureId, serial, signed, officer: TestData.Receiver)).FailureReason);

            var (again, againBody) = await SendAsync(HttpMethod.Post, $"/admin/signer-bindings/{id}/revoke", app.Officer(TestData.SecondAdmin),
                """{"reason":"Lần nữa"}""", ifMatch: "\"2\"");
            using (again)
            {
                Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
                OpenApiContract.AssertResponse("/admin/signer-bindings/{id}/revoke", "post", 409, againBody);
                OpenApiContract.AssertError(againBody, "CONFLICT_DUPLICATE");
                Assert.Equal("already_revoked", JsonNode.Parse(againBody)!["error"]!["details"]![0]!["issue"]!.GetValue<string>());
            }
        }
        finally
        {
            await Db.ScalarAsync<int>(app,
                "UPDATE document.signer_certificate_binding SET status = 'revoked', revoked_by = @a, revoked_at = now(), revoke_reason = 'Dọn kiểm thử', version = version + 1 WHERE id = @id AND status = 'active'",
                ("a", TestData.SecondAdmin), ("id", Guid.Parse(id)));
        }
    }

    [Fact]
    public async Task Declare_is_refused_for_self_without_permission_duplicates_and_unusable_certificates()
    {
        var (self, selfBody) = await DeclareAsync(TestData.SystemAdmin, TestData.SystemAdmin, "notary-valid");
        using (self)
        {
            Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
            OpenApiContract.AssertResponse("/admin/signer-bindings", "post", 403, selfBody);
        }

        var (noPermission, _) = await DeclareAsync(TestData.Verifier, TestData.Receiver, "notary-valid");
        using (noPermission)
        {
            Assert.Equal(HttpStatusCode.Forbidden, noPermission.StatusCode);
        }

        // Tài khoản ký đã gắn với cán bộ thẩm định: 409.
        var (duplicate, duplicateBody) = await DeclareAsync(TestData.SystemAdmin, TestData.Receiver, "officer-valid");
        using (duplicate)
        {
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            OpenApiContract.AssertResponse("/admin/signer-bindings", "post", 409, duplicateBody);
            OpenApiContract.AssertError(duplicateBody, "CONFLICT_DUPLICATE");
        }

        foreach (var key in new[] { "untrusted", "officer-no-signing-usage", "khong-co-tai-khoan" })
        {
            var (unusable, unusableBody) = await DeclareAsync(TestData.SystemAdmin, TestData.Receiver, key);
            using (unusable)
            {
                Assert.True(unusable.StatusCode == (HttpStatusCode)422, $"{key}: {unusableBody}");
                OpenApiContract.AssertResponse("/admin/signer-bindings", "post", 422, unusableBody);
            }
        }

        var (missingOfficer, missingBody) = await DeclareAsync(TestData.SystemAdmin, Guid.CreateVersion7(), "notary-valid");
        using (missingOfficer)
        {
            Assert.Equal(HttpStatusCode.NotFound, missingOfficer.StatusCode);
            OpenApiContract.AssertResponse("/admin/signer-bindings", "post", 404, missingBody);
        }

        Assert.Equal(0L, await Db.ScalarAsync<long>(app,
            "SELECT count(*) FROM document.signer_certificate_binding WHERE officer_id IN (@r, @a) AND status = 'active'",
            ("r", TestData.Receiver), ("a", TestData.SystemAdmin)));
    }

    [Fact]
    public async Task Citizen_submitting_with_officer_bound_certificate_is_signer_mismatch()
    {
        // V2 lần 3 G-SEC1, QT-SIG6 bước a: chứng thư officer-valid đang khai cho cán bộ thẩm định; công dân dùng chữ ký
        // đó: signer_mismatch, không gọi identity-service.
        var (citizen, _) = NewCitizen();
        var signed = Signed(Guid.CreateVersion7().ToString("D"));
        var (signatureId, serial) = await app.SignAtCaAsync("officer-valid", Digest(signed));
        var before = FakeAccessClient.SignerIdentityCalls;

        var verdict = await VerifyAsync(signatureId, serial, signed, citizen: citizen);

        Assert.False(verdict.Valid);
        Assert.Equal("signer_mismatch", verdict.FailureReason);
        Assert.Equal(before, FakeAccessClient.SignerIdentityCalls);
    }

    [Fact]
    public async Task Citizen_certificate_without_national_id_is_signer_identity_unverifiable()
    {
        // QT-SIG6 bước c, mặc định required: officer-gl-02 không khai cho ai, không mang số định danh.
        var (citizen, _) = NewCitizen();
        var signed = Signed(Guid.CreateVersion7().ToString("D"));
        var (signatureId, serial) = await app.SignAtCaAsync("officer-gl-02", Digest(signed));

        var verdict = await VerifyAsync(signatureId, serial, signed, citizen: citizen);

        Assert.False(verdict.Valid);
        Assert.Equal("signer_identity_unverifiable", verdict.FailureReason);
    }

    [Fact]
    public async Task Real_ca_mock_citizen_flow_binds_by_national_id_in_certificate()
    {
        var (citizen, nationalId) = NewCitizen("real");
        var signed = Signed(Guid.CreateVersion7().ToString("D"));
        var (created, body) = await CreateAsCitizenAsync(citizen, new JsonObject { ["signed_object"] = signed.DeepClone() });
        string id;
        using (created)
        {
            id = (await DataAsync(created, body, HttpStatusCode.Created, "/signing-requests", "post"))["id"]!.GetValue<string>();
        }

        // Giả lập CA tự xác nhận sau CA_MOCK_SIGN_CONFIRM_DELAY (mặc định 1 giây).
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        JsonObject state;
        do
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
            state = await PollAsCitizenAsync(citizen, id);
        }
        while (state["status"]!.GetValue<string>() == "pending" && DateTimeOffset.UtcNow < deadline);

        Assert.Equal("signed", state["status"]!.GetValue<string>());
        var signatureId = state["signature_id"]!.GetValue<string>();
        var serial = state["certificate_serial"]!.GetValue<string>();

        var verdict = await VerifyAsync(signatureId, serial, signed, citizen: citizen);
        Assert.True(verdict.Valid, verdict.FailureReason);
        Assert.Equal("national_id", await EvidenceBindingAsync(signatureId));
        var evidence = await Db.ScalarAsync<string>(app,
            "SELECT evidence::text FROM document.officer_signature_verification WHERE signature_id = @s ORDER BY checked_at DESC LIMIT 1", ("s", signatureId));
        Assert.DoesNotContain("\"national_id\":", evidence!, StringComparison.Ordinal);

        // Công dân khác (số định danh khác, hoặc identity-service không có) dùng chữ ký này: signer_mismatch.
        var other = Guid.CreateVersion7();
        FakeAccessClient.NationalIds[other] = NewNationalId();
        Assert.Equal("signer_mismatch", (await VerifyAsync(signatureId, serial, signed, citizen: other)).FailureReason);
        Assert.Equal("signer_mismatch", (await VerifyAsync(signatureId, serial, signed, citizen: Guid.CreateVersion7())).FailureReason);
        Assert.Contains(nationalId, (await app.CaCertificateBySignerAsync(nationalId)).Subject, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("go")]
    [InlineData("dotnet")]
    public async Task Officer_binding_matches_issuer_written_as_go_or_dotnet_string(string format)
    {
        // Dev seed của infra ghi tổ chức cấp như Go in (RFC 4514, "," không khoảng trắng); .NET in ", ".
        var officer = Guid.CreateVersion7();
        var signer = await app.Raw.GetStringAsync(new Uri(app.CaBaseUrl, "ca/v1/signers/officer-gl-01"), Ct);
        var goIssuer = JsonNode.Parse(signer)!["issuer"]!.GetValue<string>();
        using var cert = await app.CaCertificateBySignerAsync("officer-gl-01");
        Assert.Contains(",", goIssuer, StringComparison.Ordinal);
        Assert.DoesNotContain(", ", goIssuer, StringComparison.Ordinal);
        Assert.Contains(", ", cert.IssuerName.Name, StringComparison.Ordinal);
        var issuer = format == "go" ? goIssuer : cert.IssuerName.Name;
        var bindingId = await app.SeedBindingAsync(officer, "officer-gl-01", cert, issuer);
        try
        {
            var signed = Signed(Guid.CreateVersion7().ToString("D"));
            var (signatureId, serial) = await app.SignAtCaAsync("officer-gl-01", Digest(signed));
            Assert.Equal("7a0001", CertificateNames.Serial(cert));

            var verdict = await VerifyAsync(signatureId, serial, signed, officer: officer);
            Assert.True(verdict.Valid, verdict.FailureReason);
            Assert.Equal("registry", await EvidenceBindingAsync(signatureId));

            // Khai lại cùng chứng thư cho cán bộ khác khi dòng đang active ghi dạng chuỗi khác: vẫn 409.
            var (duplicate, duplicateBody) = await DeclareAsync(TestData.SystemAdmin, TestData.Receiver, "officer-gl-01");
            using (duplicate)
            {
                Assert.True(duplicate.StatusCode == HttpStatusCode.Conflict, duplicateBody);
            }
        }
        finally
        {
            await app.RevokeSeededBindingAsync(bindingId);
        }
    }
}
