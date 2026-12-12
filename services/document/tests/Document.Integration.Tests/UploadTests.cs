using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Gddd.Common.V1;

namespace Gddd.Document.Integration.Tests;

[Collection(DocumentAppGroup.Name)]
public sealed class UploadTests(DocumentAppFixture app)
{
    [Fact]
    public async Task Upload_stores_file_in_minio_with_sha256_and_returns_contract_shape()
    {
        var citizen = Guid.CreateVersion7();
        var caseId = app.Cases.Create(citizen);
        var pdf = TestPdf.Create("Giay chung nhan gia lap");

        using var response = await Upload.SendAsync(app, citizen, caseId, "certificate_scan", pdf);
        var data = await Upload.CreatedAsync(response);

        Assert.Equal("certificate_scan", data["document_type"]!["code"]!.GetValue<string>());
        Assert.Equal(1, data["version_no"]!.GetValue<int>());
        Assert.Equal("not_applicable", data["signature_status"]!.GetValue<string>());
        Assert.Equal("pending", data["review_status"]!.GetValue<string>());
        Assert.True(data.ContainsKey("ocr_confidence"));
        Assert.Null(data["ocr_confidence"]);
        Assert.False(data.ContainsKey("storage_key"));

        // Presigned URL tải được đúng tệp, băm khớp cột sha256.
        var url = new Uri(data["download_url"]!.GetValue<string>());
        var downloaded = await app.Raw.GetByteArrayAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(pdf, downloaded);
        var id = Guid.Parse(data["id"]!.GetValue<string>());
        var sha = await Db.ScalarAsync<byte[]>(app, "SELECT sha256 FROM document.case_document WHERE id = @id", ("id", id));
        Assert.Equal(SHA256.HashData(pdf), sha);
    }

    [Fact]
    public async Task Upload_writes_audit_entry_through_outbox_in_same_transaction()
    {
        var citizen = Guid.CreateVersion7();
        var caseId = app.Cases.Create(citizen);
        using var response = await Upload.SendAsync(app, citizen, caseId, "certificate_scan", TestPdf.Create());
        var data = await Upload.CreatedAsync(response);
        var id = data["id"]!.GetValue<string>();

        var count = await Db.ScalarAsync<long>(app,
            "SELECT count(*) FROM document.outbox_event WHERE event_name = 'audit.entry_recorded' AND payload->>'target_id' = @id AND payload->>'action_code' = 'case_document.upload'",
            ("id", id));
        Assert.Equal(1, count);

        // Relay outbox thật phát lên bộ phát; vỏ và payload khớp contracts/events.
        var deadline = DateTime.UtcNow.AddSeconds(15);
        Gddd.Outbox.OutboundEvent? published = null;
        while (published is null && DateTime.UtcNow < deadline)
        {
            published = app.Events.Published.FirstOrDefault(e => Encoding.UTF8.GetString(e.Value.Span).Contains(id, StringComparison.Ordinal));
            await Task.Delay(200, TestContext.Current.CancellationToken);
        }

        Assert.NotNull(published);
        EventSchemas.AssertValid("schemas/audit.entry_recorded.v1.schema.json", published.Value);
    }

    [Fact]
    public async Task Reupload_creates_new_version_and_keeps_previous_object()
    {
        var citizen = Guid.CreateVersion7();
        var caseId = app.Cases.Create(citizen);
        using var first = await Upload.SendAsync(app, citizen, caseId, "certificate_scan", TestPdf.Create("ban mot"));
        var v1 = await Upload.CreatedAsync(first);
        using var second = await Upload.SendAsync(app, citizen, caseId, "certificate_scan", TestPdf.Create("ban hai"));
        var v2 = await Upload.CreatedAsync(second);

        Assert.Equal(2, v2["version_no"]!.GetValue<int>());
        var supersedes = await Db.ScalarAsync<Guid>(app, "SELECT supersedes_id FROM document.case_document WHERE id = @id", ("id", Guid.Parse(v2["id"]!.GetValue<string>())));
        Assert.Equal(Guid.Parse(v1["id"]!.GetValue<string>()), supersedes);
        // Bản cũ vẫn tải được: không ghi đè.
        var old = await app.Raw.GetByteArrayAsync(new Uri(v1["download_url"]!.GetValue<string>()), TestContext.Current.CancellationToken);
        Assert.Equal(TestPdf.Create("ban mot"), old);
    }

    [Fact]
    public async Task Disallowed_content_type_is_rejected_even_with_pdf_name()
    {
        var citizen = Guid.CreateVersion7();
        var caseId = app.Cases.Create(citizen);
        var exe = new byte[] { 0x4D, 0x5A, 0x90, 0, 3, 0, 0, 0, 4, 0 };
        using var response = await Upload.SendAsync(app, citizen, caseId, "certificate_scan", exe, "gia-mao.pdf");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        OpenApiContract.AssertError(body, "VALIDATION_FAILED");
        Assert.Contains("mime_type_not_allowed", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Type_not_applicable_to_case_type_is_rejected()
    {
        var citizen = Guid.CreateVersion7();
        var caseId = app.Cases.Create(citizen, CaseType.Mortgage);
        using var response = await Upload.SendAsync(app, citizen, caseId, "marital_status_cert", TestPdf.Create());
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("document_type_not_applicable", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_type_and_missing_file_are_validation_errors()
    {
        var citizen = Guid.CreateVersion7();
        var caseId = app.Cases.Create(citizen);
        using var unknown = await Upload.SendAsync(app, citizen, caseId, "can_cuoc_cong_dan", TestPdf.Create());
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        using var form = new MultipartFormDataContent { { new StringContent("certificate_scan"), "document_type_code" } };
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/cases/{caseId:D}/documents") { Content = form };
        request.Headers.Authorization = app.Citizen(citizen);
        using var missing = await app.Client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        OpenApiContract.AssertError(await missing.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), "VALIDATION_FAILED");
    }

    [Fact]
    public async Task Other_citizen_gets_not_found_and_nothing_is_stored()
    {
        var owner = Guid.CreateVersion7();
        var caseId = app.Cases.Create(owner);
        using var response = await Upload.SendAsync(app, Guid.CreateVersion7(), caseId, "certificate_scan", TestPdf.Create());
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, await Db.ScalarAsync<long>(app, "SELECT count(*) FROM document.case_document WHERE case_id = @id", ("id", caseId)));
    }

    [Fact]
    public async Task Submitted_case_does_not_accept_documents()
    {
        var citizen = Guid.CreateVersion7();
        var caseId = app.Cases.Create(citizen, state: CaseState.Submitted);
        using var response = await Upload.SendAsync(app, citizen, caseId, "certificate_scan", TestPdf.Create());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        OpenApiContract.AssertResponse("/cases/{id}/documents", "post", 422, body);
    }

    [Fact]
    public async Task Missing_or_officer_token_is_unauthorized()
    {
        var citizen = Guid.CreateVersion7();
        var caseId = app.Cases.Create(citizen);
        using var form = new MultipartFormDataContent { { new StringContent("certificate_scan"), "document_type_code" } };
        using var anonymous = await app.Client.PostAsync($"/api/v1/cases/{caseId:D}/documents", form, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/cases/{caseId:D}/documents") { Content = form };
        request.Headers.Authorization = app.Officer(TestData.Verifier);
        using var officer = await app.Client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, officer.StatusCode);
    }

    [Fact]
    public async Task Health_endpoints_report_ready()
    {
        using var live = await app.Client.GetAsync("/healthz", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        using var ready = await app.Client.GetAsync("/readyz", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal("ready", JsonNode.Parse(await ready.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!["status"]!.GetValue<string>());
    }
}
