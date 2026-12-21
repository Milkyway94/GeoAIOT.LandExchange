using System.Globalization;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Time;
using Identity.Domain;

namespace Identity.Application;

/// <summary>Một dòng uỷ quyền trong danh sách của công dân, kèm tên và số định danh đã che của bên kia.</summary>
/// <param name="Delegation">Bản ghi delegation.</param>
/// <param name="Granted">true: công dân gọi là người uỷ quyền; false: người được uỷ quyền.</param>
/// <param name="CounterpartName">Họ tên bên kia (từ citizen, VNeID).</param>
/// <param name="CounterpartNationalIdMasked">Số định danh đã che của bên kia.</param>
public sealed record DelegationListRow(Delegation Delegation, bool Granted, string CounterpartName, string CounterpartNationalIdMasked);

/// <summary>Kết quả trả về cho một thao tác uỷ quyền.</summary>
/// <param name="Delegation">Bản ghi delegation.</param>
/// <param name="Granted">Hướng nhìn (true: cấp đi / false: nhận về; admin xem theo hướng cấp đi).</param>
/// <param name="CounterpartName">Họ tên bên kia.</param>
/// <param name="CounterpartNationalIdMasked">Số định danh đã che của bên kia.</param>
public sealed record DelegationView(Delegation Delegation, bool Granted, string CounterpartName, string CounterpartNationalIdMasked);

/// <summary>Lệnh tạo uỷ quyền từ multipart POST /me/delegations.</summary>
public sealed record CreateDelegationCommand(
    string? AgentNationalId,
    string? Relationship,
    string? ScopeParcelCode,
    IReadOnlyList<string>? ScopeActions,
    string? ValidFrom,
    string? ValidTo,
    byte[]? DeedContent,
    string? DeedMimeType,
    string? DeedFileName);

/// <summary>Thông tin chủ sở hữu thửa để kiểm phạm vi uỷ quyền (không lưu ở identity).</summary>
public sealed record ParcelOwnership(Guid ParcelId, IReadOnlyList<ParcelOwnerRef> Owners);

/// <summary>Chủ sử dụng thửa (chỉ khoá citizen và băm số định danh để kiểm quyền).</summary>
public sealed record ParcelOwnerRef(Guid? CitizenId, byte[]? NationalIdHash);

/// <summary>Tra thửa theo mã qua land-parcel-service.</summary>
public interface IParcelDirectory
{
    /// <summary>Thửa theo parcel_code; null khi không có.</summary>
    Task<ParcelOwnership?> FindByCodeAsync(string parcelCode, CancellationToken cancellationToken);
}

/// <summary>Kết quả lưu/kiểm văn bản công chứng từ document-service.</summary>
public sealed record StoredDelegationDeed(string DeedDocumentKey, byte[] Sha256, string SignatureStatus);

/// <summary>Lưu và kiểm chữ ký số văn bản uỷ quyền qua document-service (StoreDelegationDeed).</summary>
public interface IDelegationDocumentStore
{
    /// <summary>Lưu văn bản công chứng của một uỷ quyền; lỗi tích hợp ném INTEGRATION_UNAVAILABLE.</summary>
    Task<StoredDelegationDeed> StoreAsync(
        Guid delegationId, Guid principalCitizenId, byte[] content, string? mimeType, string? fileName, string idempotencyKey,
        CancellationToken cancellationToken);
}

/// <summary>
/// Nghiệp vụ uỷ quyền công dân (docs/04 mục 3.1, docs/06 mục 6): tạo kèm văn bản công chứng (QT-ID7), luôn
/// chờ cán bộ xác nhận mới active (QT-ID8), thu hồi tức thời (AC-043) và tự hết hạn theo valid_to (AC-042).
/// </summary>
public sealed class DelegationService(
    IIdentityStore store,
    IPiiProtector pii,
    IParcelDirectory parcels,
    IDelegationDocumentStore documents,
    TimeProvider time)
{
    private static readonly HashSet<string> AllowedActions = new(StringComparer.Ordinal)
    {
        "submit_case", "upload_document", "pay_fee",
    };

    /// <summary>Danh sách uỷ quyền của chính công dân (cả hai chiều), đã chuyển các uỷ quyền quá hạn sang expired.</summary>
    public async Task<(IReadOnlyList<DelegationListRow> Items, int Total)> ListAsync(
        CitizenPrincipal principal, int page, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var today = Today();
        await store.ExpireDelegationsAsync(today, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        return await store.ListDelegationsAsync(principal.Citizen.Id, page, pageSize, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Tạo uỷ quyền mới; luôn trả status pending_verification kèm deed_signature_status.</summary>
    public async Task<DelegationView> CreateAsync(CitizenPrincipal principal, CreateDelegationCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(command);

        var errors = new List<ErrorDetail>();
        var agentNationalId = command.AgentNationalId?.Trim();
        if (string.IsNullOrEmpty(agentNationalId))
        {
            errors.Add(new ErrorDetail("agent_national_id", "required"));
        }
        else if (agentNationalId.Length != 12 || !agentNationalId.All(char.IsAsciiDigit))
        {
            errors.Add(new ErrorDetail("agent_national_id", "invalid_value"));
        }

        var actions = ValidateActions(command.ScopeActions, errors);
        DateOnly validFrom = default;
        DateOnly validTo = default;
        if (!TryDate(command.ValidFrom, out validFrom))
        {
            errors.Add(new ErrorDetail("valid_from", string.IsNullOrWhiteSpace(command.ValidFrom) ? "required" : "invalid_date"));
        }

        if (!TryDate(command.ValidTo, out validTo))
        {
            errors.Add(new ErrorDetail("valid_to", string.IsNullOrWhiteSpace(command.ValidTo) ? "required" : "invalid_date"));
        }
        else if (TryDate(command.ValidFrom, out var from) && validTo <= from)
        {
            errors.Add(new ErrorDetail("valid_to", "invalid_range"));
        }

        if (command.DeedContent is null || command.DeedContent.Length == 0)
        {
            errors.Add(new ErrorDetail("deed_file", "required"));
        }

        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        var agentHash = pii.HashNationalId(agentNationalId!);
        var agent = await store.FindCitizenByNationalIdHashAsync(agentHash, cancellationToken).ConfigureAwait(false);
        if (agent is null || agent.AccountStatus != AccountStatus.Active || agent.OnboardingCompletedAt is null)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("agent_national_id", "not_registered")]);
        }

        if (agent.Id == principal.Citizen.Id)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("agent_national_id", "same_as_principal")]);
        }

        Guid? scopeParcelId = null;
        var parcelCode = string.IsNullOrWhiteSpace(command.ScopeParcelCode) ? null : command.ScopeParcelCode.Trim();
        if (parcelCode is not null)
        {
            var parcel = await parcels.FindByCodeAsync(parcelCode, cancellationToken).ConfigureAwait(false);
            if (parcel is null)
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("scope_parcel_code", "not_found")]);
            }

            var owns = parcel.Owners.Any(o =>
                o.CitizenId == principal.Citizen.Id
                || (o.NationalIdHash is { Length: > 0 } hash && hash.AsSpan().SequenceEqual(principal.Citizen.NationalIdHash)));
            if (!owns)
            {
                throw new GdddException(ErrorCodes.PermissionDenied);
            }

            scopeParcelId = parcel.ParcelId;
        }

        var now = time.GetUtcNow();
        var today = DateOnly.FromDateTime(VietnamTime.ToDisplay(now).DateTime);
        await store.ExpireDelegationsAsync(today, now, cancellationToken).ConfigureAwait(false);
        var delegationId = Guid.CreateVersion7();
        var stored = await documents.StoreAsync(
            delegationId, principal.Citizen.Id, command.DeedContent!, command.DeedMimeType, command.DeedFileName,
            delegationId.ToString("N"), cancellationToken).ConfigureAwait(false);
        var delegation = new Delegation
        {
            Id = delegationId,
            PrincipalCitizenId = principal.Citizen.Id,
            AgentCitizenId = agent.Id,
            Relationship = string.IsNullOrWhiteSpace(command.Relationship) ? null : command.Relationship.Trim(),
            ScopeParcelId = scopeParcelId,
            ScopeActions = [.. actions],
            DeedDocumentKey = stored.DeedDocumentKey,
            DeedSignatureStatus = ParseSignatureStatus(stored.SignatureStatus),
            ValidFrom = validFrom,
            ValidTo = validTo,
            Status = DelegationStatus.PendingVerification,
            CreatedAt = now,
            UpdatedAt = now,
            Version = 1,
        };
        store.AddDelegation(delegation);
        var actionArray = new JsonArray();
        foreach (var action in delegation.ScopeActions)
        {
            actionArray.Add((JsonNode?)JsonValue.Create(action));
        }

        store.RecordAudit(
            new AuditEntry
            {
                Category = AuditCategory.DataEdit,
                ActionCode = "delegation.create",
                ActionLabel = "Tạo uỷ quyền công dân",
                TargetType = "delegation",
                TargetId = delegation.Id,
                TargetLabel = agent.NationalIdMasked,
                ClientIp = principal.Meta.ClientIp,
                UserAgent = principal.Meta.UserAgent,
                IsSensitive = true,
                Details = new JsonObject
                {
                    ["principal_citizen_id"] = principal.Citizen.Id.ToString("D"),
                    ["agent_citizen_id"] = agent.Id.ToString("D"),
                    ["scope_actions"] = actionArray,
                    ["scope_parcel_id"] = scopeParcelId?.ToString("D"),
                    ["valid_from"] = delegation.ValidFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["valid_to"] = delegation.ValidTo.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["deed_signature_status"] = EnumText.Of(delegation.DeedSignatureStatus),
                },
            },
            principal.Actor,
            principal.Meta.RequestId,
            now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new DelegationView(delegation, true, agent.FullName, agent.NationalIdMasked);
    }

    /// <summary>Thu hồi uỷ quyền của chính người uỷ quyền (AC-043).</summary>
    public async Task<DelegationView> RevokeAsync(CitizenPrincipal principal, Guid delegationId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var now = time.GetUtcNow();
        await store.ExpireDelegationsAsync(Today(), now, cancellationToken).ConfigureAwait(false);
        var delegation = await store.FindDelegationAsync(delegationId, cancellationToken).ConfigureAwait(false);
        if (delegation is null || delegation.PrincipalCitizenId != principal.Citizen.Id)
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        if (delegation.Status != DelegationStatus.Revoked)
        {
            delegation.Revoke(now);
            store.RecordAudit(
                new AuditEntry
                {
                    Category = AuditCategory.DataEdit,
                    ActionCode = "delegation.revoke",
                    ActionLabel = "Thu hồi uỷ quyền công dân",
                    TargetType = "delegation",
                    TargetId = delegation.Id,
                    TargetLabel = delegation.Id.ToString("D"),
                    ClientIp = principal.Meta.ClientIp,
                    UserAgent = principal.Meta.UserAgent,
                    IsSensitive = true,
                    Details = new JsonObject
                    {
                        ["principal_citizen_id"] = delegation.PrincipalCitizenId.ToString("D"),
                        ["agent_citizen_id"] = delegation.AgentCitizenId.ToString("D"),
                        ["revoked_at"] = HttpTime(now),
                    },
                },
                principal.Actor,
                principal.Meta.RequestId,
                now);
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        var agent = await store.FindCitizenAsync(delegation.AgentCitizenId, cancellationToken).ConfigureAwait(false);
        return new DelegationView(delegation, true, agent?.FullName ?? string.Empty, agent?.NationalIdMasked ?? string.Empty);
    }

    /// <summary>Cán bộ xác nhận văn bản công chứng (verified_by/verified_at) để uỷ quyền active (QT-ID8).</summary>
    public async Task<DelegationView> VerifyAsync(OfficerPrincipal officer, Guid delegationId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(officer);
        var now = time.GetUtcNow();
        await store.ExpireDelegationsAsync(Today(), now, cancellationToken).ConfigureAwait(false);
        var delegation = await store.FindDelegationAsync(delegationId, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var before = EnumText.Of(delegation.Status);
        if (delegation.Status is DelegationStatus.Revoked or DelegationStatus.Expired)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition);
        }

        delegation.Activate(officer.Officer.Id, now);
        store.RecordAudit(
            new AuditEntry
            {
                Category = AuditCategory.DataEdit,
                ActionCode = "delegation.verify",
                ActionLabel = "Xác nhận văn bản uỷ quyền công dân",
                ActorRoleCode = officer.Access.PrimaryRole,
                TargetType = "delegation",
                TargetId = delegation.Id,
                TargetLabel = delegation.Id.ToString("D"),
                ClientIp = officer.Meta.ClientIp,
                UserAgent = officer.Meta.UserAgent,
                SessionId = officer.Meta.SessionId,
                IsSensitive = true,
                Details = new JsonObject
                {
                    ["status_before"] = before,
                    ["status_after"] = EnumText.Of(delegation.Status),
                    ["verified_at"] = HttpTime(now),
                },
            },
            officer.Actor,
            officer.Meta.RequestId,
            now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        var agent = await store.FindCitizenAsync(delegation.AgentCitizenId, cancellationToken).ConfigureAwait(false);
        return new DelegationView(delegation, true, agent?.FullName ?? string.Empty, agent?.NationalIdMasked ?? string.Empty);
    }

    private static List<string> ValidateActions(IReadOnlyList<string>? input, List<ErrorDetail> errors)
    {
        var result = new List<string>();
        if (input is null || input.Count == 0)
        {
            errors.Add(new ErrorDetail("scope_actions", "required"));
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in input)
        {
            var action = raw.Trim();
            if (!AllowedActions.Contains(action))
            {
                errors.Add(new ErrorDetail("scope_actions", action == "sign_contract" ? "sign_contract_forbidden" : "invalid_value"));
                continue;
            }

            if (!seen.Add(action))
            {
                errors.Add(new ErrorDetail("scope_actions", "duplicate"));
                continue;
            }

            result.Add(action);
        }

        return result;
    }

    private static bool TryDate(string? text, out DateOnly date)
    {
        date = default;
        return !string.IsNullOrWhiteSpace(text)
            && DateOnly.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    private static DocumentSignatureStatus ParseSignatureStatus(string status) => status switch
    {
        "valid" => DocumentSignatureStatus.Valid,
        "invalid" => DocumentSignatureStatus.Invalid,
        "expired" => DocumentSignatureStatus.Expired,
        _ => DocumentSignatureStatus.NotApplicable,
    };

    private DateOnly Today() => DateOnly.FromDateTime(VietnamTime.ToDisplay(time.GetUtcNow()).DateTime);

    private static string HttpTime(DateTimeOffset value) => VietnamTime.ToDisplayRfc3339(value);
}
