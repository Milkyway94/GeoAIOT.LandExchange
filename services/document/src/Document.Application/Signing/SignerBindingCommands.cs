using System.Text.Json.Nodes;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Outbox;

namespace Gddd.Document.Application.Signing;

/// <summary>Yêu cầu khai chứng thư (SignerBindingCreate).</summary>
/// <param name="OfficerId">Cán bộ được khai.</param>
/// <param name="ProviderCode">Mã nhà cung cấp.</param>
/// <param name="ProviderSignerRef">Tài khoản ký ở nhà cung cấp.</param>
/// <param name="DeclareReason">Căn cứ khai.</param>
public sealed record SignerBindingDeclaration(Guid OfficerId, string ProviderCode, string ProviderSignerRef, string DeclareReason);

/// <summary>Một dòng gắn kèm tên các cán bộ liên quan (OfficerRef).</summary>
/// <param name="Binding">Dòng gắn.</param>
/// <param name="Names">Tên theo officer.id; thiếu thì chỉ có id.</param>
public sealed record SignerBindingView(SignerCertificateBinding Binding, IReadOnlyDictionary<Guid, OfficerName> Names)
{
    /// <summary>Tham chiếu một cán bộ.</summary>
    public OfficerName Officer(Guid id) => Names.TryGetValue(id, out var name) ? name : new OfficerName(id, null, null);
}

/// <summary>
/// Khai, thu hồi và đọc gắn chứng thư cá nhân với tài khoản cán bộ (docs/04 QT-SB1–QT-SB5). Đề xuất của tài liệu,
/// CẦN CHỐT: CC-176 còn mở; thay cách gắn tạm của task T2.5b. Mỗi lần khai, thu hồi ghi audit_log
/// (<c>signer_binding.declare</c>, <c>signer_binding.revoke</c>, docs/09 mục 9.5) qua outbox trong cùng giao dịch;
/// không thuộc ledger_record_type nên không ghi mốc.
/// </summary>
public sealed class SignerBindingCommands(
    ISigningStore store,
    IRemoteSigningProvider provider,
    ISignerCertificateSource certificates,
    IOfficerDirectory officers,
    ActorContext actor,
    TimeProvider time)
{
    /// <summary>Mã quyền quản lý tài khoản (docs/06 mục 2.8).</summary>
    public const string UserManagePermission = "user.manage";

    /// <summary>Mã thao tác kiểm toán khi khai.</summary>
    public const string DeclareAction = "signer_binding.declare";

    /// <summary>Mã thao tác kiểm toán khi thu hồi.</summary>
    public const string RevokeAction = "signer_binding.revoke";

    /// <summary>Loại đối tượng của bản ghi kiểm toán.</summary>
    public const string TargetType = "signer_certificate_binding";

    /// <summary>
    /// QT-SB1: có user.manage thì mọi dòng, lọc theo <paramref name="officerId"/>, <paramref name="status"/>; không
    /// có thì chỉ dòng của chính mình (officer_id khác mình bị bỏ qua, không lỗi).
    /// </summary>
    public async Task<(IReadOnlyList<SignerBindingView> Items, int Total)> ListAsync(
        Guid? officerId, string? status, PageRequest page, CancellationToken cancellationToken)
    {
        var self = actor.RequireOfficerId();
        var filter = actor.HasPermission(UserManagePermission) ? officerId : self;
        var result = await store.ListBindingsAsync(filter, status, page, cancellationToken).ConfigureAwait(false);
        var names = await NamesAsync(result.Items, cancellationToken).ConfigureAwait(false);
        return ([.. result.Items.Select(b => new SignerBindingView(b, names))], result.TotalItems);
    }

    /// <summary>QT-SB2–QT-SB4: khai chứng thư cho một cán bộ khác.</summary>
    public async Task<SignerBindingView> DeclareAsync(SignerBindingDeclaration input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var self = RequireManager();
        if (input.OfficerId == self)
        {
            throw new GdddException(ErrorCodes.PermissionDenied, "Không được tự khai chứng thư số cho chính mình.");
        }

        if (input.ProviderCode != provider.ProviderCode)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("provider_code", "unknown_provider")]);
        }

        if (!await officers.IsActiveAsync(input.OfficerId, cancellationToken).ConfigureAwait(false))
        {
            throw new GdddException(ErrorCodes.NotFound, details: [new ErrorDetail("officer_id", "not_found_or_inactive")]);
        }

        var inspection = await certificates.InspectAsync(input.ProviderSignerRef, cancellationToken).ConfigureAwait(false);
        if (inspection.FailureReason is { } reason || inspection.Certificate is null)
        {
            throw new GdddException(ErrorCodes.SignerCertificateNotRegistered, details:
                [new ErrorDetail("provider_signer_ref", inspection.FailureReason ?? "certificate_invalid")]);
        }

        // uq_scb_active_certificate so chuỗi; dòng ghi ở nơi khác có thể mang cùng tổ chức cấp dạng chuỗi khác (Go ","
        // với .NET ", ") nên kiểm thêm theo DN đã chuẩn hoá.
        var sameSerial = await store.ListActiveBindingsBySerialAsync(inspection.Certificate.Serial, cancellationToken).ConfigureAwait(false);
        if (sameSerial.Any(b => DistinguishedName.Equivalent(b.CertificateIssuer, inspection.Certificate.Issuer)))
        {
            throw new GdddException(ErrorCodes.ConflictDuplicate, details: [new ErrorDetail("certificate_serial", "already_bound")]);
        }

        var now = time.GetUtcNow();
        var binding = SignerCertificateBinding.Declare(
            input.OfficerId, input.ProviderCode, input.ProviderSignerRef, inspection.Certificate, self, input.DeclareReason, now);
        store.AddBinding(binding);
        Audit(binding, DeclareAction, "Khai chứng thư số cá nhân cho cán bộ", now, new JsonObject
        {
            ["officer_id"] = binding.OfficerId.ToString("D"),
            ["provider_code"] = binding.ProviderCode,
            ["certificate_serial"] = binding.CertificateSerial,
            ["certificate_issuer"] = binding.CertificateIssuer,
            ["certificate_valid_to"] = binding.CertificateValidTo.ToString("O"),
        });
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        return new SignerBindingView(binding, await NamesAsync([binding], cancellationToken).ConfigureAwait(false));
    }

    /// <summary>QT-SB5: thu hồi; <paramref name="expectedVersion"/> là If-Match.</summary>
    public async Task<SignerBindingView> RevokeAsync(Guid id, int expectedVersion, string reason, CancellationToken cancellationToken)
    {
        var self = RequireManager();
        var binding = await store.FindBindingAsync(id, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);

        // QT-SB5 (T2.C12): dòng đã thu hồi trả 409 CONFLICT_DUPLICATE already_revoked trước khi so If-Match, vì thao tác
        // lặp mang If-Match của lần đầu (đã cũ) mà dòng vẫn đã thu hồi; không ghi audit_log.
        if (!binding.IsActive)
        {
            throw SignerCertificateBinding.AlreadyRevoked();
        }

        if (binding.Version != expectedVersion)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion);
        }

        var now = time.GetUtcNow();
        binding.Revoke(self, reason, now);
        Audit(binding, RevokeAction, "Thu hồi chứng thư số cá nhân của cán bộ", now, new JsonObject
        {
            ["officer_id"] = binding.OfficerId.ToString("D"),
            ["provider_code"] = binding.ProviderCode,
            ["certificate_serial"] = binding.CertificateSerial,
            ["certificate_issuer"] = binding.CertificateIssuer,
        });
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        return new SignerBindingView(binding, await NamesAsync([binding], cancellationToken).ConfigureAwait(false));
    }

    private Guid RequireManager()
    {
        var self = actor.RequireOfficerId();
        return actor.HasPermission(UserManagePermission) ? self : throw new GdddException(ErrorCodes.PermissionDenied);
    }

    // Không ghi khoá, không ghi số định danh (QT-SB4).
    private void Audit(SignerCertificateBinding binding, string actionCode, string label, DateTimeOffset now, JsonObject details) =>
        store.RecordAudit(new AuditEntry
        {
            Category = AuditCategory.PermissionChange,
            ActionCode = actionCode,
            ActionLabel = label,
            ActorRoleCode = actor.Roles.Contains(Roles.SystemAdmin, StringComparer.Ordinal) ? Roles.SystemAdmin : actor.PrimaryRole,
            TargetType = TargetType,
            TargetId = binding.Id,
            TargetLabel = "Chứng thư " + binding.CertificateSerial,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = AuditSource.ServiceName,
            IsSensitive = true,
            Details = details,
        }, actor.ToEventActor(), actor.RequestId, now);

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (UniqueConstraintException ex)
        {
            store.DiscardChanges();
            var field = ex.ConstraintName == "uq_scb_active_provider_ref" ? "provider_signer_ref" : "certificate_serial";
            throw new GdddException(ErrorCodes.ConflictDuplicate, "Chứng thư hoặc tài khoản ký đã gắn với một cán bộ khác đang hiệu lực.",
                details: [new ErrorDetail(field, "already_bound")], innerException: ex);
        }
    }

    private Task<IReadOnlyDictionary<Guid, OfficerName>> NamesAsync(IEnumerable<SignerCertificateBinding> bindings, CancellationToken cancellationToken)
    {
        var ids = bindings.SelectMany(b => b.RevokedBy is { } r ? new[] { b.OfficerId, b.DeclaredBy, r } : [b.OfficerId, b.DeclaredBy])
            .Distinct().ToList();
        return officers.GetNamesAsync(ids, cancellationToken);
    }
}
