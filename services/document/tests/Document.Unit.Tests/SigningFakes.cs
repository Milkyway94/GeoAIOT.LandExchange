using Gddd.Document.Application;
using Gddd.Document.Application.Signing;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Outbox;

namespace Gddd.Document.Tests;

/// <summary>Đồng hồ chỉnh tay.</summary>
internal sealed class ManualTime(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>
/// signing_request, signer_certificate_binding trong bộ nhớ, giữ đúng chỉ mục duy nhất của V006 và lọc theo người ký
/// như lớp 1 của SigningStore.
/// </summary>
internal sealed class FakeSigningStore : ISigningStore, IOfficerCertificateRegistry
{
    private readonly List<SigningRequest> _newRequests = [];
    private readonly List<SignerCertificateBinding> _newBindings = [];
    private readonly List<AuditEntry> _newAudits = [];

    public List<SigningRequest> Requests { get; } = [];

    public List<SignerCertificateBinding> Bindings { get; } = [];

    public List<AuditEntry> Audits { get; } = [];

    public int Saves { get; private set; }

    /// <summary>Giả lập lần bấm khác thắng trước: lần lưu kế tiếp vi phạm uq_sr_pending_digest, yêu cầu này đã có.</summary>
    public SigningRequest? RaceWinner { get; set; }

    public Task<SigningRequest?> FindRequestAsync(Guid id, SignatureSigner signer, CancellationToken cancellationToken) =>
        Task.FromResult(Requests.FirstOrDefault(r => r.Id == id && Same(r, signer)));

    public Task<SigningRequest?> FindPendingAsync(SignatureSigner signer, byte[] signedDigest, CancellationToken cancellationToken) =>
        Task.FromResult(Requests.FirstOrDefault(r => r.IsPending && Same(r, signer) && r.SignedDigest.SequenceEqual(signedDigest)));

    public Task<IReadOnlyList<SigningRequest>> ListOverdueAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SigningRequest>>([.. Requests.Where(r => r.IsPending && r.ExpiresAt <= now).Take(limit)]);

    public void AddRequest(SigningRequest request) => _newRequests.Add(request);

    public Task<SignerCertificateBinding?> FindBindingAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Bindings.FirstOrDefault(b => b.Id == id));

    public Task<IReadOnlyList<SignerCertificateBinding>> ListActiveBindingsAsync(Guid officerId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SignerCertificateBinding>>([.. Bindings.Where(b => b.OfficerId == officerId && b.IsActive)]);

    public Task<IReadOnlyList<SignerCertificateBinding>> ListActiveBindingsBySerialAsync(string certificateSerial, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SignerCertificateBinding>>([.. Bindings.Where(b => b.CertificateSerial == certificateSerial && b.IsActive)]);

    /// <summary>QT-SIG6 bước a: cùng bảng giả lập, như đọc dưới phiên system.</summary>
    public Task<IReadOnlyList<SignerCertificateBinding>> ListActiveBySerialAsync(string certificateSerial, CancellationToken cancellationToken) =>
        ListActiveBindingsBySerialAsync(certificateSerial, cancellationToken);

    public Task<PageResult<SignerCertificateBinding>> ListBindingsAsync(Guid? officerId, string? status, PageRequest page, CancellationToken cancellationToken)
    {
        var items = Bindings.Where(b => (officerId is null || b.OfficerId == officerId) && (status is null || b.Status == status)).ToList();
        return Task.FromResult(new PageResult<SignerCertificateBinding>([.. items.Skip(page.Skip).Take(page.PageSize)], items.Count));
    }

    public void AddBinding(SignerCertificateBinding binding) => _newBindings.Add(binding);

    public Guid RecordAudit(AuditEntry entry, EventActor actor, string? requestId, DateTimeOffset occurredAt)
    {
        _newAudits.Add(entry);
        return Guid.CreateVersion7();
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        if (RaceWinner is { } winner && _newRequests.Count > 0)
        {
            Requests.Add(winner);
            RaceWinner = null;
            throw new UniqueConstraintException(SigningRequestCommands.PendingDigestIndex, new InvalidOperationException("giả lập"));
        }

        foreach (var b in _newBindings)
        {
            if (Bindings.Any(x => x.IsActive && x.CertificateIssuer == b.CertificateIssuer && x.CertificateSerial == b.CertificateSerial))
            {
                throw new UniqueConstraintException("uq_scb_active_certificate", new InvalidOperationException("giả lập"));
            }

            if (Bindings.Any(x => x.IsActive && x.ProviderCode == b.ProviderCode && x.ProviderSignerRef == b.ProviderSignerRef))
            {
                throw new UniqueConstraintException("uq_scb_active_provider_ref", new InvalidOperationException("giả lập"));
            }
        }

        Saves++;
        Requests.AddRange(_newRequests);
        Bindings.AddRange(_newBindings);
        Audits.AddRange(_newAudits);
        DiscardChanges();
        return Task.CompletedTask;
    }

    public void DiscardChanges()
    {
        _newRequests.Clear();
        _newBindings.Clear();
        _newAudits.Clear();
    }

    private static bool Same(SigningRequest r, SignatureSigner signer) =>
        signer.OfficerId is { } o ? r.OfficerId == o : r.CitizenId == signer.CitizenId;
}

/// <summary>Nhà cung cấp ký từ xa giả lập trong bộ nhớ (không có chữ ký thật; bản ghi chữ ký kiểm qua FakeInspector).</summary>
internal sealed class FakeProvider : IRemoteSigningProvider
{
    public string ProviderCode => "ca_mock";

    /// <summary>Định danh người ký có tài khoản ký.</summary>
    public HashSet<string> Accounts { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, ProviderSignStatus> States { get; } = new(StringComparer.Ordinal);

    public List<(string SignerRef, byte[] Digest, string DisplayText, TimeSpan ExpiresIn)> Created { get; } = [];

    public List<string> Cancelled { get; } = [];

    public bool Down { get; set; }

    /// <summary>Hạn nhà cung cấp trả về; null thì bằng thời hạn được xin.</summary>
    public DateTimeOffset? ProviderExpiresAt { get; set; }

    public Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;

    public Task<ProviderSignRequest?> CreateAsync(string signerRef, ReadOnlyMemory<byte> digest, string displayText, TimeSpan expiresIn, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        if (!Accounts.Contains(signerRef))
        {
            return Task.FromResult<ProviderSignRequest?>(null);
        }

        var id = "sr-" + Guid.NewGuid().ToString("N");
        Created.Add((signerRef, digest.ToArray(), displayText, expiresIn));
        States[id] = new ProviderSignStatus(SigningRequestStatus.PendingStatus, null, null);
        return Task.FromResult<ProviderSignRequest?>(new ProviderSignRequest(id, ProviderExpiresAt ?? Clock() + expiresIn));
    }

    public Task<ProviderSignStatus> GetAsync(string requestRef, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        return Task.FromResult(States[requestRef]);
    }

    public Task CancelAsync(string requestRef, CancellationToken cancellationToken)
    {
        Cancelled.Add(requestRef);
        return Task.CompletedTask;
    }

    private void ThrowIfDown()
    {
        if (Down)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable);
        }
    }
}

/// <summary>Kết quả kiểm bản ghi chữ ký đặt sẵn theo signature_id.</summary>
internal sealed class FakeInspector : ISignatureInspector
{
    public Dictionary<string, SignatureInspection> Results { get; } = new(StringComparer.Ordinal);

    public List<(string SignatureId, SignatureSigner Signer, byte[] Digest)> Calls { get; } = [];

    public Task<SignatureInspection> InspectAsync(string signatureId, SignatureSigner signer, ReadOnlyMemory<byte> signedDigest, CancellationToken cancellationToken)
    {
        Calls.Add((signatureId, signer, signedDigest.ToArray()));
        return Task.FromResult(Results.GetValueOrDefault(signatureId, new SignatureInspection(false, "signature_not_found", null, null)));
    }
}

/// <summary>Số định danh công dân giả lập (không phải số thật).</summary>
internal sealed class FakeCitizenSigners : ICitizenSignerDirectory
{
    public Dictionary<Guid, CitizenSignerIdentity> Identities { get; } = [];

    public bool Down { get; set; }

    public int Calls { get; private set; }

    public Task<CitizenSignerIdentity?> GetAsync(Guid citizenId, CancellationToken cancellationToken)
    {
        Calls++;
        return Down
            ? throw new GdddException(ErrorCodes.IntegrationUnavailable)
            : Task.FromResult(Identities.GetValueOrDefault(citizenId));
    }
}

/// <summary>Cán bộ giả lập.</summary>
internal sealed class FakeOfficers : IOfficerDirectory
{
    public HashSet<Guid> Active { get; } = [];

    public Task<bool> IsActiveAsync(Guid officerId, CancellationToken cancellationToken) => Task.FromResult(Active.Contains(officerId));

    public Task<IReadOnlyDictionary<Guid, OfficerName>> GetNamesAsync(IReadOnlyCollection<Guid> officerIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, OfficerName>>(officerIds.Distinct().ToDictionary(id => id, id => new OfficerName(id, "Cán bộ giả lập", null)));
}

/// <summary>Chứng thư theo provider_signer_ref đặt sẵn.</summary>
internal sealed class FakeCertificateSource : ISignerCertificateSource
{
    public Dictionary<string, CertificateInspection> Results { get; } = new(StringComparer.Ordinal);

    public Task<CertificateInspection> InspectAsync(string providerSignerRef, CancellationToken cancellationToken) =>
        Task.FromResult(Results.GetValueOrDefault(providerSignerRef, new CertificateInspection(ISignerCertificateSource.NotFoundAtProvider, null)));
}
