using System.Text;
using System.Text.Json.Nodes;
using Gddd.Document.Application;
using Gddd.Document.Application.Queries;
using Gddd.Errors;
using Gddd.Signing;

namespace Gddd.Document.Tests;

/// <summary>Thư viện JCS chung (libs/dotnet/Gddd.Signing) từ chối đầu vào ngoài I-JSON mà bản riêng cũ bỏ qua.</summary>
public sealed class SharedCanonicalizerTests
{
    [Fact]
    public void Duplicate_keys_are_rejected() =>
        Assert.Throws<ArgumentException>(() => JsonCanonicalizer.Canonicalize(Encoding.UTF8.GetBytes("""{"a":1,"a":2}""")));

    [Fact]
    public void Lone_surrogate_is_rejected_in_text_and_in_nodes()
    {
        Assert.Throws<ArgumentException>(() => JsonCanonicalizer.Canonicalize(Encoding.UTF8.GetBytes("""{"a":"\ud800"}""")));
        Assert.Throws<ArgumentException>(() => JsonCanonicalizer.Canonicalize(new JsonObject { ["a"] = "\ud800" }));
        Assert.Throws<ArgumentException>(() => new SignedAction("a", "b", "c", null, new JsonObject { ["x"] = "\udc00" }).Digest());
    }

    [Fact]
    public void Non_finite_number_is_argument_error() =>
        Assert.Throws<ArgumentException>(() => JsonCanonicalizer.FormatNumber(double.NaN));

    [Fact]
    public void Version_label_is_jcs_v1() => Assert.Equal("jcs-v1", JsonCanonicalizer.Version);
}

/// <summary>GetDownloadUrl: khoá phải thuộc đúng hồ sơ, URL có hạn do service đặt (task T2.C5).</summary>
public sealed class GetDownloadUrlHandlerTests
{
    private static readonly DateTimeOffset Now = FixedTime.Now;

    private readonly FakeStorage _storage = new();
    private readonly FixedTime _time = new();

    private GetDownloadUrlHandler Handler() => new(_storage, _time);

    private string Put(Guid caseId, Guid historyId, Dictionary<string, string>? metadata = null)
    {
        var key = DocumentRules.DecisionDocumentKey(caseId, historyId);
        _storage.Objects[key] = [1, 2, 3];
        _storage.Metadata[key] = metadata ?? [];
        return key;
    }

    [Fact]
    public async Task Decision_document_of_the_case_gets_five_minute_url_name_and_signed_at()
    {
        var caseId = Guid.CreateVersion7();
        var signedAt = Now.AddHours(-1);
        var key = Put(caseId, Guid.CreateVersion7(), new Dictionary<string, string>
        {
            ["signed-at"] = signedAt.ToString("O"),
            ["file-name"] = Uri.EscapeDataString("Phiếu tiếp nhận.pdf"),
        });

        var link = await Handler().HandleAsync(new GetDownloadUrlQuery(caseId, key), CancellationToken.None);

        Assert.Equal(new Uri("http://minio.invalid/" + key), link.DownloadUrl);
        Assert.Equal(Now + DocumentRules.DownloadUrlLifetime, link.ExpiresAt);
        Assert.Equal("Phiếu tiếp nhận.pdf", link.FileName);
        Assert.Equal(signedAt, link.SignedAt);
    }

    [Fact]
    public async Task Object_without_name_uses_default_and_no_signed_at()
    {
        var caseId = Guid.CreateVersion7();
        var key = Put(caseId, Guid.CreateVersion7());
        var link = await Handler().HandleAsync(new GetDownloadUrlQuery(caseId, key), CancellationToken.None);
        Assert.Equal(GetDownloadUrlHandler.DefaultFileName, link.FileName);
        Assert.Null(link.SignedAt);
    }

    [Fact]
    public async Task Key_of_other_case_is_not_found()
    {
        var key = Put(Guid.CreateVersion7(), Guid.CreateVersion7());
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            Handler().HandleAsync(new GetDownloadUrlQuery(Guid.CreateVersion7(), key), CancellationToken.None));
        Assert.Equal(ErrorCodes.NotFound, ex.Code);
    }

    [Fact]
    public async Task Missing_object_is_not_found()
    {
        var caseId = Guid.CreateVersion7();
        var ex = await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(
            new GetDownloadUrlQuery(caseId, DocumentRules.DecisionDocumentKey(caseId, Guid.CreateVersion7())), CancellationToken.None));
        Assert.Equal(ErrorCodes.NotFound, ex.Code);
    }

    [Fact]
    public async Task Other_key_families_of_the_case_are_not_found_even_if_stored()
    {
        var caseId = Guid.CreateVersion7();
        var history = Guid.CreateVersion7();
        var decision = DocumentRules.DecisionDocumentKey(caseId, history);
        string[] keys =
        [
            DocumentRules.StorageKey(caseId, Guid.CreateVersion7()),
            "restriction-scans/" + Guid.CreateVersion7().ToString("D") + "/abc",
            decision.ToUpperInvariant(),
            decision.Replace(".pdf", ".PDF", StringComparison.Ordinal),
            "decision-documents/" + caseId.ToString("D") + "/../" + caseId.ToString("D") + "/" + history.ToString("D") + ".pdf",
            "decision-documents/" + caseId.ToString("N") + "/" + history.ToString("D") + ".pdf",
            DocumentRules.DecisionDocumentKey(caseId, Guid.Empty),
        ];
        foreach (var key in keys)
        {
            _storage.Objects[key] = [1];
            _storage.Metadata[key] = new Dictionary<string, string>();
            var ex = await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(new GetDownloadUrlQuery(caseId, key), CancellationToken.None));
            Assert.Equal(ErrorCodes.NotFound, ex.Code);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Missing_key_is_validation_error(string? key)
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(new GetDownloadUrlQuery(Guid.CreateVersion7(), key), CancellationToken.None));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        Assert.Equal("storage_key", Assert.Single(ex.Details!).Field);
    }

    [Fact]
    public async Task Empty_case_is_validation_error()
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() => Handler().HandleAsync(new GetDownloadUrlQuery(Guid.Empty, "x"), CancellationToken.None));
        Assert.Equal("case_id", Assert.Single(ex.Details!).Field);
    }
}

internal sealed class FixedTime : TimeProvider
{
    public static readonly DateTimeOffset Now = new(2026, 12, 13, 3, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
}
