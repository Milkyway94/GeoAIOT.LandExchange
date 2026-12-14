using System.Globalization;
using System.Text.Json.Serialization;
using Gddd.Document.Application.Signing;
using Gddd.Document.Domain;

namespace Gddd.Document.Api.Contracts;

/// <summary>document-service.openapi.yaml#/components/schemas/RetentionPolicy.</summary>
public sealed record RetentionPolicyDto(
    string Code,
    string DocumentGroup,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? RetentionMonths,
    bool IsPermanent,
    string LegalBasis,
    string EffectiveFrom,
    int Version)
{
    /// <summary>Dựng từ thực thể.</summary>
    public static RetentionPolicyDto From(RetentionPolicy p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new RetentionPolicyDto(
            p.Code, p.DocumentGroup, p.RetentionMonths, p.IsPermanent, p.LegalBasis,
            p.EffectiveFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), p.Version);
    }
}

/// <summary>common.yaml#/components/schemas/AdminUnitRef (tên chưa tra từ land-parcel-service: null).</summary>
public sealed record AdminUnitRefDto(string Code, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Name);

/// <summary>document-service.openapi.yaml#/components/schemas/RetentionDueItem.</summary>
public sealed record RetentionDueItemDto(
    Guid Id,
    string PolicyCode,
    string DocumentGroup,
    string ObjectLabel,
    AdminUnitRefDto? AdminUnit,
    string RetentionExpiredAt,
    string Status,
    OfficerRefDto? ConfirmedBy,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? DecisionDocumentNo,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? DestroyedAt)
{
    /// <summary>Dựng từ thực thể; <paramref name="groups"/> là document_group theo policy_code.</summary>
    public static RetentionDueItemDto From(
        RetentionDueItem i, IReadOnlyDictionary<string, string> groups, IReadOnlyDictionary<Guid, OfficerName> names)
    {
        ArgumentNullException.ThrowIfNull(i);
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(names);
        OfficerRefDto? confirmedBy = null;
        if (i.ConfirmedByOfficerId is { } officer)
        {
            confirmedBy = OfficerRefDto.From(names.TryGetValue(officer, out var n) ? n : new OfficerName(officer, null, null));
        }

        return new RetentionDueItemDto(
            i.Id,
            i.PolicyCode,
            groups.TryGetValue(i.PolicyCode, out var g) ? g : i.PolicyCode,
            i.TargetLabel,
            i.AdminUnitCode is { } unit ? new AdminUnitRefDto(unit, null) : null,
            i.RetentionExpiredAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            RetentionText.ToText(i.Status),
            confirmedBy,
            i.DecisionDocumentNo,
            i.DestroyedAt);
    }
}
