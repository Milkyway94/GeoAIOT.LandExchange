using System.Text.Json.Serialization;
using Gddd.Document.Application.Signing;
using Gddd.Document.Domain;

namespace Gddd.Document.Api.Contracts;

/// <summary>
/// document-service.openapi.yaml#/components/schemas/SigningRequest (T2.C11). Không có canonical_json: chuỗi JCS ở lại
/// trong service. signature_id, certificate_serial chỉ có khi signed.
/// </summary>
public sealed record SigningRequestDto(
    Guid Id,
    string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? StatusReason,
    string ActionCode,
    string TargetType,
    string TargetId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? TargetVersion,
    string SignedDigest,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? DisplayText,
    string ProviderCode,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? SignatureId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? CertificateSerial,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? SignedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset CreatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? CompletedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? PollAfterSeconds)
{
    /// <summary>Dựng từ thực thể; <paramref name="pollAfterSeconds"/> chỉ trả khi còn pending.</summary>
    public static SigningRequestDto From(SigningRequest r, int pollAfterSeconds)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new SigningRequestDto(
            r.Id,
            r.Status,
            r.StatusReason,
            r.ActionCode,
            r.TargetType,
            r.TargetId,
            r.TargetVersion,
            Convert.ToHexStringLower(r.SignedDigest),
            r.DisplayText,
            r.ProviderCode,
            r.SignatureId,
            r.CertificateSerial,
            r.SignedAt,
            r.ExpiresAt,
            r.CreatedAt,
            r.CompletedAt,
            r.IsPending ? pollAfterSeconds : null);
    }
}

/// <summary>common.yaml#/components/schemas/OfficerRef: không tra được tên thì chỉ có id.</summary>
public sealed record OfficerRefDto(Guid Id, string? FullName, string? UnitName)
{
    /// <summary>Dựng từ tên tra được.</summary>
    public static OfficerRefDto From(OfficerName name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return new OfficerRefDto(name.Id, name.FullName, name.UnitName);
    }
}

/// <summary>document-service.openapi.yaml#/components/schemas/SignerBinding (T2.C11, docs/03 mục 6.4b).</summary>
public sealed record SignerBindingDto(
    Guid Id,
    OfficerRefDto Officer,
    string ProviderCode,
    string ProviderSignerRef,
    string CertificateSerial,
    string CertificateIssuer,
    string CertificateSubject,
    DateTimeOffset CertificateValidFrom,
    DateTimeOffset CertificateValidTo,
    string Status,
    OfficerRefDto DeclaredBy,
    DateTimeOffset DeclaredAt,
    string DeclareReason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] OfficerRefDto? RevokedBy,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? RevokedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? RevokeReason,
    int Version)
{
    /// <summary>Dựng từ view.</summary>
    public static SignerBindingDto From(SignerBindingView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var b = view.Binding;
        return new SignerBindingDto(
            b.Id,
            OfficerRefDto.From(view.Officer(b.OfficerId)),
            b.ProviderCode,
            b.ProviderSignerRef,
            b.CertificateSerial,
            b.CertificateIssuer,
            b.CertificateSubject,
            b.CertificateValidFrom,
            b.CertificateValidTo,
            b.Status,
            OfficerRefDto.From(view.Officer(b.DeclaredBy)),
            b.DeclaredAt,
            b.DeclareReason,
            b.RevokedBy is { } revokedBy ? OfficerRefDto.From(view.Officer(revokedBy)) : null,
            b.RevokedAt,
            b.RevokeReason,
            b.Version);
    }
}
