using System.Security.Cryptography;
using Gddd.Document.Application;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Outbox;

namespace Gddd.Document.Tests;

internal sealed class FakeCases : ICaseAccessDirectory
{
    public CaseAccess? Case { get; set; }

    public Task<CaseAccess?> FindAsync(Guid caseId, CancellationToken cancellationToken) =>
        Task.FromResult(Case?.CaseId == caseId ? Case : null);
}

internal sealed class FakeStorage : IObjectStorage
{
    public Dictionary<string, byte[]> Objects { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, IReadOnlyDictionary<string, string>> Metadata { get; } = new(StringComparer.Ordinal);

    public int Puts { get; private set; }

    /// <summary>Giả lập lời ghi đồng thời thắng trước: lần ghi kế tiếp thấy đối tượng này đã có.</summary>
    public (string Key, byte[] Content, IReadOnlyDictionary<string, string> Metadata)? RaceWinner { get; set; }

    public async Task PutAsync(
        string key, Stream content, long length, string contentType, ReadOnlyMemory<byte> sha256,
        IReadOnlyDictionary<string, string>? metadata, CancellationToken cancellationToken)
    {
        Puts++;
        if (RaceWinner is { } winner && winner.Key == key)
        {
            Objects[key] = winner.Content;
            Metadata[key] = winner.Metadata;
            RaceWinner = null;
        }

        if (Objects.ContainsKey(key))
        {
            throw new GdddException(ErrorCodes.ConflictDuplicate);
        }

        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, cancellationToken);
        Assert.Equal(SHA256.HashData(copy.ToArray()), sha256.ToArray());
        Objects.Add(key, copy.ToArray());
        Metadata[key] = new Dictionary<string, string>(metadata ?? new Dictionary<string, string>(), StringComparer.Ordinal);
    }

    public Task<StoredObjectInfo?> HeadAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult(Objects.TryGetValue(key, out var bytes) ? new StoredObjectInfo(bytes.Length, Metadata[key]) : null);

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        Objects.Remove(key);
        Metadata.Remove(key);
        return Task.CompletedTask;
    }

    public Task<byte[]> GetAsync(string key, CancellationToken cancellationToken) => Task.FromResult(Objects[key]);

    public Uri PresignGet(string key, TimeSpan lifetime, DateTimeOffset now) => new("http://minio.invalid/" + key);

    public Task<bool> IsReadyAsync(CancellationToken cancellationToken) => Task.FromResult(true);
}

/// <summary>
/// Kho giấy tờ trong bộ nhớ. Đầu chuỗi phiên bản tính mọi dòng (như hàm SECURITY DEFINER), còn danh sách
/// theo ngữ cảnh: công dân chỉ thấy tệp mình tải khi đặt <see cref="VisibleToCitizen"/>.
/// </summary>
internal sealed class FakeStore : IDocumentStore
{
    private readonly List<CaseDocument> _pending = [];

    public List<DocumentType> Types { get; } = [];

    public List<CaseDocument> Documents { get; } = [];

    public List<AuditEntry> Audits { get; } = [];

    public int Saves { get; private set; }

    public bool FailSave { get; set; }

    public Guid? VisibleToCitizen { get; set; }

    public HashSet<string> RetentionPolicies { get; } = new(StringComparer.Ordinal);

    public Task<DocumentType?> FindDocumentTypeAsync(string code, CancellationToken cancellationToken) =>
        Task.FromResult(Types.FirstOrDefault(t => t.Code == code));

    public Task<DocumentType?> FindDocumentTypeForUpdateAsync(string code, CancellationToken cancellationToken) =>
        Task.FromResult(Types.FirstOrDefault(t => t.Code == code));

    public Task<bool> RetentionPolicyExistsAsync(string code, CancellationToken cancellationToken) =>
        Task.FromResult(RetentionPolicies.Contains(code));

    public Task<PageResult<DocumentType>> ListDocumentTypesAsync(PageRequest page, CancellationToken cancellationToken) =>
        Task.FromResult(new PageResult<DocumentType>(Types, Types.Count));

    public Task<IReadOnlyList<DocumentType>> ListDocumentTypesForAsync(CaseType caseType, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DocumentType>>([.. Types.Where(t => t.AppliesTo(caseType))]);

    public Task<VersionHead> GetVersionHeadAsync(Guid caseId, string documentTypeCode, CancellationToken cancellationToken)
    {
        var latest = Documents.Where(d => d.CaseId == caseId && d.DocumentTypeCode == documentTypeCode).MaxBy(d => d.VersionNo);
        return Task.FromResult(latest is null ? VersionHead.Empty : new VersionHead(latest.Id, latest.VersionNo));
    }

    public Task<IReadOnlyList<CaseDocument>> ListCaseDocumentsAsync(Guid caseId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CaseDocument>>([.. Visible().Where(d => d.CaseId == caseId && !d.IsWithdrawn)]);

    public Task<IReadOnlyList<CaseDocument>> FindDocumentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CaseDocument>>([.. Visible().Where(d => ids.Contains(d.Id))]);

    public void Add(CaseDocument document) => _pending.Add(document);

    public Guid RecordAudit(AuditEntry entry, EventActor actor, string? requestId, DateTimeOffset occurredAt)
    {
        Audits.Add(entry);
        return Guid.CreateVersion7();
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        if (FailSave)
        {
            Audits.Clear();
            throw new GdddException(ErrorCodes.ConflictDuplicate);
        }

        Saves++;
        Documents.AddRange(_pending);
        _pending.Clear();
        return Task.CompletedTask;
    }

    private IEnumerable<CaseDocument> Visible() =>
        VisibleToCitizen is { } citizen ? Documents.Where(d => d.UploadedByCitizenId == citizen) : Documents;
}

/// <summary>Sổ lần kiểm chữ ký trong bộ nhớ; <see cref="Fail"/> giả lập CSDL không ghi được.</summary>
internal sealed class FakeVerificationLog : ISignatureVerificationLog
{
    public List<OfficerSignatureVerification> Rows { get; } = [];

    public bool Fail { get; set; }

    public Task RecordAsync(OfficerSignatureVerification verification, CancellationToken cancellationToken)
    {
        if (Fail)
        {
            throw new InvalidOperationException("CSDL giả lập không ghi được.");
        }

        Rows.Add(verification);
        return Task.CompletedTask;
    }
}
