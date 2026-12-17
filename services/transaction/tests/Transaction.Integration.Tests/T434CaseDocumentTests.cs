using System.Globalization;
using System.Text.Json.Nodes;
using Transaction.Application;

namespace Transaction.Integration.Tests;

/// <summary>
/// Task T4.34 (G-04 V4 lần 2): mọi đường đọc giấy tờ của hồ sơ trả đủ <c>destroyed_at</c> (null khi chưa tiêu huỷ)
/// và <c>download_url</c> null cho giấy tờ đã tiêu huỷ (docs/04 QT-RT11); không trả đường tải cho tệp đã xoá.
/// </summary>
public sealed class T434CaseDocumentTests(ServiceFixture fixture)
{
    [Fact]
    public async Task Case_documents_expose_destroyed_at_and_no_download_url_for_destroyed_file()
    {
        var (id, citizen, _) = await CaseFlowTests.DraftAsync(fixture);
        var caseId = Guid.Parse(id);
        var liveId = Guid.CreateVersion7();
        var destroyedId = Guid.CreateVersion7();
        var destroyedAt = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeSeconds());
        var uploadedAt = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddHours(-2).ToUnixTimeSeconds());
        fixture.Documents.CaseDocuments[caseId] =
        [
            new CaseDocumentInfo(liveId, FakeDocuments.RequiredType, "du-thao.pdf", 1, 1024, "application/pdf", "valid", "pending", null, uploadedAt, 1),
            new CaseDocumentInfo(destroyedId, FakeDocuments.RequiredType, "giay-da-tieu-huy.pdf", 1, 2048, "application/pdf", "valid", "accepted", null, uploadedAt, 1, destroyedAt),
        ];

        (string Url, HttpClient Client, string ContractPath)[] reads =
        [
            ($"/api/v1/cases/{id}", fixture.Citizen(citizen), "/cases/{id}"),
            ($"/api/v1/admin/cases/{id}", fixture.Officer(FakeOfficerAccess.OfficerTa), "/admin/cases/{id}"),
        ];
        foreach (var (url, client, contractPath) in reads)
        {
            var detail = await Api.GetAsync(client, url);
            Assert.True(detail.Status == 200, detail.Body);
            OpenApiContract.AssertResponse(contractPath, "get", 200, detail.Body);
            var documents = detail.Data["documents"]!.AsArray();
            Assert.Equal(2, documents.Count);

            var live = Find(documents, liveId);
            Assert.True(live.AsObject().ContainsKey("destroyed_at"));
            Assert.Null(live["destroyed_at"]);
            Assert.True(live.AsObject().ContainsKey("download_url"));
            Assert.Null(live["download_url"]);

            var destroyed = Find(documents, destroyedId);
            Assert.True(destroyed.AsObject().ContainsKey("destroyed_at"));
            Assert.Equal(
                destroyedAt.ToUniversalTime(),
                DateTimeOffset.Parse(destroyed["destroyed_at"]!.GetValue<string>(), CultureInfo.InvariantCulture).ToUniversalTime());
            Assert.True(destroyed.AsObject().ContainsKey("download_url"));
            Assert.Null(destroyed["download_url"]);
        }
    }

    private static JsonNode Find(JsonArray documents, Guid documentId)
    {
        var expected = documentId.ToString("D");
        return Assert.Single(documents, d => d is not null && d["id"]!.GetValue<string>() == expected)!;
    }
}
