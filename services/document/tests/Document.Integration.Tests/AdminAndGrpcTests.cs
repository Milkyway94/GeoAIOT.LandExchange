using System.Net;
using System.Text.Json.Nodes;
using Gddd.Common.V1;
using Gddd.DataScope;
using Gddd.Document.Infrastructure.Persistence;
using Gddd.Document.V1;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Gddd.Document.Integration.Tests;

[Collection(DocumentAppGroup.Name)]
public sealed class AdminDocumentTypeTests(DocumentAppFixture app)
{
    private async Task<HttpResponseMessage> ListAsync(Guid officer, string query = "")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/admin/document-types" + query);
        request.Headers.Authorization = app.Officer(officer);
        return await app.Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("d1")]
    [InlineData("d2")]
    public async Task Admin_and_verifier_read_document_types(string who)
    {
        var officer = who == "d1" ? TestData.SystemAdmin : TestData.Verifier;
        using var response = await ListAsync(officer, "?page=1&page_size=5");
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        OpenApiContract.AssertResponse("/admin/document-types", "get", 200, body);
        var json = JsonNode.Parse(body)!;
        Assert.Equal(5, json["data"]!.AsArray().Count);
        Assert.Equal("certificate_scan", json["data"]![0]!["code"]!.GetValue<string>());
        Assert.Equal(10, json["meta"]!["total_items"]!.GetValue<int>());
        Assert.Equal(2, json["meta"]!["total_pages"]!.GetValue<int>());
    }

    [Fact]
    public async Task Other_roles_are_forbidden_and_locked_accounts_refused()
    {
        using var receiver = await ListAsync(TestData.Receiver);
        Assert.Equal(HttpStatusCode.Forbidden, receiver.StatusCode);
        OpenApiContract.AssertResponse("/admin/document-types", "get", 403, await receiver.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        using var locked = await ListAsync(TestData.LockedOfficer);
        Assert.Equal(HttpStatusCode.Forbidden, locked.StatusCode);
    }

    [Fact]
    public async Task Citizen_token_and_no_token_are_unauthorized()
    {
        using var anonymous = await app.Client.GetAsync("/api/v1/admin/document-types", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        OpenApiContract.AssertResponse("/admin/document-types", "get", 401, await anonymous.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/admin/document-types");
        request.Headers.Authorization = app.Citizen(Guid.CreateVersion7());
        using var citizen = await app.Client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, citizen.StatusCode);
    }

    [Fact]
    public async Task Invalid_page_size_is_validation_error()
    {
        using var response = await ListAsync(TestData.Verifier, "?page_size=1000");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}

[Collection(DocumentAppGroup.Name)]
public sealed class GrpcTests(DocumentAppFixture app)
{
    private DocumentService.DocumentServiceClient Client => new(app.Channel);

    private async Task<(Guid CaseId, Guid V1, Guid V2)> TwoVersionsAsync()
    {
        var citizen = Guid.CreateVersion7();
        var caseId = app.Cases.Create(citizen);
        using var first = await Upload.SendAsync(app, citizen, caseId, "certificate_scan", TestPdf.Create("mot"));
        var v1 = Guid.Parse((await Upload.CreatedAsync(first))["id"]!.GetValue<string>());
        using var second = await Upload.SendAsync(app, citizen, caseId, "certificate_scan", TestPdf.Create("hai"));
        var v2 = Guid.Parse((await Upload.CreatedAsync(second))["id"]!.GetValue<string>());
        using var other = await Upload.SendAsync(app, citizen, caseId, "cadastral_extract", TestPdf.Create("trich luc"));
        await Upload.CreatedAsync(other);
        return (caseId, v1, v2);
    }

    [Fact]
    public async Task List_case_documents_latest_or_all_versions()
    {
        var (caseId, v1, v2) = await TwoVersionsAsync();

        var latest = await Client.ListCaseDocumentsAsync(new ListCaseDocumentsRequest { CaseId = caseId.ToString("D") }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(2, latest.Documents.Count);
        var scan = Assert.Single(latest.Documents, d => d.DocumentTypeCode == "certificate_scan");
        Assert.Equal(v2.ToString("D"), scan.Id);
        Assert.Equal(v1.ToString("D"), scan.SupersedesId);
        Assert.Equal(32, scan.Sha256.Length);
        Assert.Equal(Gddd.Common.V1.DocumentSignatureStatus.NotApplicable, scan.SignatureStatus);
        Assert.Equal(DocumentReviewStatus.Pending, scan.ReviewStatus);

        var all = await Client.ListCaseDocumentsAsync(new ListCaseDocumentsRequest { CaseId = caseId.ToString("D"), IncludeSuperseded = true }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(3, all.Documents.Count);
    }

    [Fact]
    public async Task Get_case_document_and_not_found()
    {
        var (_, v1, _) = await TwoVersionsAsync();
        var found = await Client.GetCaseDocumentAsync(new GetCaseDocumentRequest { DocumentId = v1.ToString("D") }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(1, found.Document.VersionNo);

        var missing = await Assert.ThrowsAsync<RpcException>(() =>
            Client.GetCaseDocumentAsync(new GetCaseDocumentRequest { DocumentId = Guid.CreateVersion7().ToString("D") }, cancellationToken: TestContext.Current.CancellationToken).ResponseAsync);
        Assert.Equal(StatusCode.NotFound, missing.StatusCode);
        var invalid = await Assert.ThrowsAsync<RpcException>(() =>
            Client.GetCaseDocumentAsync(new GetCaseDocumentRequest { DocumentId = "khong-phai-uuid" }, cancellationToken: TestContext.Current.CancellationToken).ResponseAsync);
        Assert.Equal(StatusCode.InvalidArgument, invalid.StatusCode);
    }

    [Fact]
    public async Task List_document_types_filters_by_case_type()
    {
        var mortgage = await Client.ListDocumentTypesAsync(new ListDocumentTypesRequest { CaseType = CaseType.Mortgage }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.DoesNotContain(mortgage.DocumentTypes, t => t.Code == "marital_status_cert");
        Assert.Contains(mortgage.DocumentTypes, t => t.Code == "certificate_scan");
        var transfer = await Client.ListDocumentTypesAsync(new ListDocumentTypesRequest { CaseType = CaseType.Transfer }, cancellationToken: TestContext.Current.CancellationToken);
        var marital = Assert.Single(transfer.DocumentTypes, t => t.Code == "marital_status_cert");
        Assert.Equal([CaseType.Transfer, CaseType.Gift], marital.AppliesToCaseTypes);

        var unspecified = await Assert.ThrowsAsync<RpcException>(() => Client.ListDocumentTypesAsync(new ListDocumentTypesRequest(), cancellationToken: TestContext.Current.CancellationToken).ResponseAsync);
        Assert.Equal(StatusCode.InvalidArgument, unspecified.StatusCode);
    }

    [Fact]
    public async Task Link_supplement_is_idempotent_audited_and_refuses_conflicts()
    {
        var (caseId, v1, v2) = await TwoVersionsAsync();
        var supplement = Guid.CreateVersion7();
        var request = new LinkSupplementDocumentsRequest { CaseId = caseId.ToString("D"), SupplementRequestId = supplement.ToString("D") };
        request.DocumentIds.Add(v2.ToString("D"));

        var linked = await Client.LinkSupplementDocumentsAsync(request, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(supplement.ToString("D"), Assert.Single(linked.Documents).SupplementRequestId);
        await Client.LinkSupplementDocumentsAsync(request, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(1, await Db.ScalarAsync<long>(app,
            "SELECT count(*) FROM document.outbox_event WHERE payload->>'action_code' = 'case_document.link_supplement' AND payload->>'target_id' = @id",
            ("id", v2.ToString("D"))));

        var other = new LinkSupplementDocumentsRequest { CaseId = caseId.ToString("D"), SupplementRequestId = Guid.CreateVersion7().ToString("D") };
        other.DocumentIds.Add(v2.ToString("D"));
        var conflict = await Assert.ThrowsAsync<RpcException>(() => Client.LinkSupplementDocumentsAsync(other, cancellationToken: TestContext.Current.CancellationToken).ResponseAsync);
        Assert.Equal(StatusCode.FailedPrecondition, conflict.StatusCode);

        var wrongCase = new LinkSupplementDocumentsRequest { CaseId = Guid.CreateVersion7().ToString("D"), SupplementRequestId = supplement.ToString("D") };
        wrongCase.DocumentIds.Add(v1.ToString("D"));
        var mismatch = await Assert.ThrowsAsync<RpcException>(() => Client.LinkSupplementDocumentsAsync(wrongCase, cancellationToken: TestContext.Current.CancellationToken).ResponseAsync);
        Assert.Equal(StatusCode.FailedPrecondition, mismatch.StatusCode);
    }
}

/// <summary>Ràng buộc 9 và 10 ở tầng truy vấn: lớp 1 (bộ lọc EF) và lớp 2 (RLS) đều chặn.</summary>
[Collection(DocumentAppGroup.Name)]
public sealed class DataScopeTests(DocumentAppFixture app)
{
    private async Task<Guid> SeedAsync(Guid citizen)
    {
        var caseId = app.Cases.Create(citizen);
        using var response = await Upload.SendAsync(app, citizen, caseId, "certificate_scan", TestPdf.Create());
        await Upload.CreatedAsync(response);
        return caseId;
    }

    private async Task<(int Filtered, int RlsOnly)> CountAsync(DataScopeContext scope, Guid caseId)
    {
        await using var services = app.Services.CreateAsyncScope();
        services.ServiceProvider.GetRequiredService<DataScopeAccessor>().Set(scope);
        var db = services.ServiceProvider.GetRequiredService<DocumentDbContext>();
        var filtered = await db.CaseDocuments.CountAsync(d => d.CaseId == caseId, TestContext.Current.CancellationToken);
        var rlsOnly = await db.CaseDocuments.IgnoreQueryFilters().CountAsync(d => d.CaseId == caseId, TestContext.Current.CancellationToken);
        return (filtered, rlsOnly);
    }

    [Fact]
    public async Task System_admin_sees_no_case_document_even_without_query_filter()
    {
        var caseId = await SeedAsync(Guid.CreateVersion7());
        var scope = DataScopeContext.FromAccessContext(FakeAccessClient.Context(TestData.SystemAdmin, "system_admin", canViewContent: false, cityWide: true));
        var (filtered, rlsOnly) = await CountAsync(scope, caseId);
        Assert.Equal(0, filtered);
        Assert.Equal(0, rlsOnly);
    }

    [Fact]
    public async Task Citizen_sees_only_own_uploads_at_database_layer()
    {
        var owner = Guid.CreateVersion7();
        var caseId = await SeedAsync(owner);
        Assert.Equal(1, (await CountAsync(DataScopeContext.ForCitizen(owner), caseId)).RlsOnly);
        Assert.Equal(0, (await CountAsync(DataScopeContext.ForCitizen(Guid.CreateVersion7()), caseId)).RlsOnly);
    }

    [Fact]
    public async Task Service_account_reads_case_documents()
    {
        var caseId = await SeedAsync(Guid.CreateVersion7());
        Assert.Equal((1, 1), await CountAsync(DataScopeContext.ForServiceAccount("kiem-thu"), caseId));
    }
}
