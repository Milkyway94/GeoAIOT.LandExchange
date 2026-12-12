using System.Net;
using System.Text.Json.Nodes;
using Gddd.Document.Infrastructure.Signatures;
using Microsoft.Extensions.DependencyInjection;

namespace Gddd.Document.Integration.Tests;

/// <summary>
/// Ký PAdES qua dịch vụ ký từ xa (giả lập CA) rồi tải lên loại giấy tờ yêu cầu ký số
/// (change_registration_form): kiểm chuỗi tới gốc giả lập, thu hồi qua OCSP rồi CRL.
/// </summary>
[Collection(DocumentAppGroup.Name)]
public sealed class SignatureFlowTests(DocumentAppFixture app) : IAsyncLifetime
{
    private const string SignedType = "change_registration_form";

    public ValueTask InitializeAsync() => new(app.SetCaScenarioAsync("normal"));

    public ValueTask DisposeAsync() => new(app.SetCaScenarioAsync("normal"));

    private async Task<byte[]> SignAsync(string keyId)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var signer = scope.ServiceProvider.GetRequiredService<PadesSigner>();
        return await signer.SignAsync(TestPdf.Create("Don dang ky bien dong gia lap"), keyId, "Ký đơn (giả lập)", DateTimeOffset.UtcNow, CancellationToken.None);
    }

    private async Task<(HttpResponseMessage Response, Guid CaseId)> UploadSignedAsync(string keyId)
    {
        var signed = await SignAsync(keyId);
        var citizen = Guid.CreateVersion7();
        var caseId = app.Cases.Create(citizen);
        return (await Upload.SendAsync(app, citizen, caseId, SignedType, signed), caseId);
    }

    private async Task<JsonObject> SignatureInfoAsync(JsonObject data) =>
        JsonNode.Parse((await Db.ScalarAsync<string>(app, "SELECT signature_info::text FROM document.case_document WHERE id = @id",
            ("id", Guid.Parse(data["id"]!.GetValue<string>()))))!)!.AsObject();

    [Fact]
    public async Task Valid_signature_checked_by_ocsp_is_valid_and_evidence_is_stored()
    {
        var (response, _) = await UploadSignedAsync("officer-valid");
        using (response)
        {
            var data = await Upload.CreatedAsync(response);
            Assert.Equal("valid", data["signature_status"]!.GetValue<string>());
            var info = await SignatureInfoAsync(data);
            var revocation = info["signatures"]![0]!["revocation"]!.AsArray();
            Assert.True(revocation.All(r => r!["source"]!.GetValue<string>() == "ocsp"), info.ToJsonString());
            Assert.False(string.IsNullOrEmpty(revocation[0]!["ocsp_response_base64"]!.GetValue<string>()));
        }
    }

    [Fact]
    public async Task Revoked_certificate_is_invalid()
    {
        var (response, _) = await UploadSignedAsync("officer-revoked");
        using (response)
        {
            var data = await Upload.CreatedAsync(response);
            Assert.Equal("invalid", data["signature_status"]!.GetValue<string>());
            Assert.Equal("certificate_revoked", (await SignatureInfoAsync(data))["signatures"]![0]!["reason"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task Expired_certificate_requires_resubmission()
    {
        var (response, _) = await UploadSignedAsync("officer-expired");
        using (response)
        {
            var data = await Upload.CreatedAsync(response);
            Assert.Equal("expired", data["signature_status"]!.GetValue<string>());
            Assert.Equal("resubmit_required", data["review_status"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task Untrusted_issuer_is_invalid()
    {
        var (response, _) = await UploadSignedAsync("untrusted");
        using (response)
        {
            var data = await Upload.CreatedAsync(response);
            Assert.Equal("invalid", data["signature_status"]!.GetValue<string>());
            Assert.Equal("untrusted_chain", (await SignatureInfoAsync(data))["signatures"]![0]!["reason"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task Key_without_signing_usage_is_invalid()
    {
        var (response, _) = await UploadSignedAsync("officer-no-signing-usage");
        using (response)
        {
            var data = await Upload.CreatedAsync(response);
            Assert.Equal("invalid", data["signature_status"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task Ocsp_down_falls_back_to_crl()
    {
        var signed = await SignAsync("officer-valid");
        await app.SetCaScenarioAsync("ocsp_down");
        var citizen = Guid.CreateVersion7();
        using var response = await Upload.SendAsync(app, citizen, app.Cases.Create(citizen), SignedType, signed);
        var data = await Upload.CreatedAsync(response);
        Assert.Equal("valid", data["signature_status"]!.GetValue<string>());
        var revocation = (await SignatureInfoAsync(data))["signatures"]![0]!["revocation"]![0]!;
        Assert.Equal("crl", revocation["source"]!.GetValue<string>());
        Assert.False(string.IsNullOrEmpty(revocation["crl_sha256"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Ocsp_down_still_detects_revocation_through_crl()
    {
        var signed = await SignAsync("officer-revoked");
        await app.SetCaScenarioAsync("ocsp_down");
        var citizen = Guid.CreateVersion7();
        using var response = await Upload.SendAsync(app, citizen, app.Cases.Create(citizen), SignedType, signed);
        var data = await Upload.CreatedAsync(response);
        Assert.Equal("invalid", data["signature_status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Revocation_sources_down_refuse_upload_and_store_nothing()
    {
        var signed = await SignAsync("officer-valid");
        await app.SetCaScenarioAsync("revocation_down");
        var citizen = Guid.CreateVersion7();
        var caseId = app.Cases.Create(citizen);
        using var response = await Upload.SendAsync(app, citizen, caseId, SignedType, signed);
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        OpenApiContract.AssertError(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "INTEGRATION_UNAVAILABLE");
        Assert.Equal(0, await Db.ScalarAsync<long>(app, "SELECT count(*) FROM document.case_document WHERE case_id = @id", ("id", caseId)));
    }

    [Fact]
    public async Task Unsigned_pdf_for_signature_type_is_invalid()
    {
        var citizen = Guid.CreateVersion7();
        using var response = await Upload.SendAsync(app, citizen, app.Cases.Create(citizen), SignedType, TestPdf.Create());
        var data = await Upload.CreatedAsync(response);
        Assert.Equal("invalid", data["signature_status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Signing_service_down_raises_integration_unavailable()
    {
        await app.SetCaScenarioAsync("signing_down");
        var ex = await Assert.ThrowsAsync<Gddd.Errors.GdddException>(() => SignAsync("officer-valid"));
        Assert.Equal(Gddd.Errors.ErrorCodes.IntegrationUnavailable, ex.Code);
    }
}
