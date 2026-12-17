using System.Globalization;
using System.Text.Json.Serialization;
using Gddd.Document.Application.Retention;
using Gddd.Document.Application.Signing;
using Gddd.Document.Domain;

namespace Gddd.Document.Api.Contracts;

/// <summary>Định dạng ngày, tên cán bộ dùng chung cho DTO nhóm thời hạn lưu trữ.</summary>
internal static class RetentionFormat
{
    public static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string? Date(DateOnly? date) => date is { } d ? Date(d) : null;

    public static OfficerRefDto? Officer(Guid? id, IReadOnlyDictionary<Guid, OfficerName> names) =>
        id is { } officer ? OfficerRefDto.From(names.TryGetValue(officer, out var n) ? n : new OfficerName(officer, null, null)) : null;
}

/// <summary>document-service.openapi.yaml#/components/schemas/RetentionPolicy.</summary>
public sealed record RetentionPolicyDto(
    string Code,
    string Name,
    string DocumentGroup,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? RetentionMonths,
    bool IsPermanent,
    string StartEvent,
    string ActionOnExpiry,
    string LegalBasis,
    string EffectiveFrom,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? EffectiveTo,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] OfficerRefDto? UpdatedBy,
    int Version)
{
    /// <summary>Dựng từ thực thể.</summary>
    public static RetentionPolicyDto From(RetentionPolicy p, IReadOnlyDictionary<Guid, OfficerName>? names = null)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new RetentionPolicyDto(
            p.Code, p.Name, p.DocumentGroup, p.RetentionMonths, p.IsPermanent,
            RetentionText.ToText(p.StartEvent), RetentionText.ToText(p.ActionOnExpiry), p.LegalBasis,
            RetentionFormat.Date(p.EffectiveFrom), RetentionFormat.Date(p.EffectiveTo),
            RetentionFormat.Officer(p.UpdatedBy, names ?? new Dictionary<Guid, OfficerName>()), p.Version);
    }
}

/// <summary>document-service.openapi.yaml#/components/schemas/RetentionPolicyVersion.</summary>
public sealed record RetentionPolicyVersionDto(
    string PolicyCode,
    int PolicyVersion,
    string Operation,
    string Name,
    string DocumentGroup,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? RetentionMonths,
    bool IsPermanent,
    string StartEvent,
    string ActionOnExpiry,
    string LegalBasis,
    string EffectiveFrom,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? EffectiveTo,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] OfficerRefDto? ChangedBy,
    DateTimeOffset ChangedAt)
{
    /// <summary>Dựng từ thực thể.</summary>
    public static RetentionPolicyVersionDto From(RetentionPolicyVersion v, IReadOnlyDictionary<Guid, OfficerName> names)
    {
        ArgumentNullException.ThrowIfNull(v);
        return new RetentionPolicyVersionDto(
            v.PolicyCode, v.PolicyVersion, v.Operation, v.Name, v.DocumentGroup, v.RetentionMonths, v.IsPermanent,
            RetentionText.ToText(v.StartEvent), RetentionText.ToText(v.ActionOnExpiry), v.LegalBasis,
            RetentionFormat.Date(v.EffectiveFrom), RetentionFormat.Date(v.EffectiveTo), RetentionFormat.Officer(v.ChangedBy, names), v.ChangedAt);
    }
}

/// <summary>common.yaml#/components/schemas/AdminUnitRef (tên chưa tra từ land-parcel-service: null).</summary>
public sealed record AdminUnitRefDto(string Code, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Name);

/// <summary>document-service.openapi.yaml#/components/schemas/RetentionDueItem.</summary>
public sealed record RetentionDueItemDto(
    Guid Id,
    string PolicyCode,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? PolicyVersion,
    string DocumentGroup,
    string TargetType,
    string ObjectLabel,
    AdminUnitRefDto? AdminUnit,
    string RetentionStartedAt,
    string RetentionExpiredAt,
    string Status,
    bool LegalHold,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] Guid? LegalHoldId,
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
        return new RetentionDueItemDto(
            i.Id,
            i.PolicyCode,
            i.PolicyVersion,
            groups.TryGetValue(i.PolicyCode, out var g) ? g : i.PolicyCode,
            i.TargetType,
            i.TargetLabel,
            i.AdminUnitCode is { } unit ? new AdminUnitRefDto(unit, null) : null,
            RetentionFormat.Date(i.RetentionStartedAt),
            RetentionFormat.Date(i.RetentionExpiredAt),
            RetentionText.ToText(i.Status),
            i.LegalHold,
            i.LegalHoldId,
            RetentionFormat.Officer(i.ConfirmedByOfficerId, names),
            i.DecisionDocumentNo,
            i.DestroyedAt);
    }
}

/// <summary>document-service.openapi.yaml#/components/schemas/RetentionLegalHold.</summary>
public sealed record RetentionLegalHoldDto(
    Guid Id,
    Guid CaseId,
    string CaseCode,
    AdminUnitRefDto AdminUnit,
    string Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? BasisDocumentNo,
    OfficerRefDto SetBy,
    DateTimeOffset SetAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] OfficerRefDto? ReleasedBy,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? ReleasedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? ReleaseReason,
    int HeldItemCount,
    int Version)
{
    /// <summary>Dựng từ cờ kèm số mục đang giữ.</summary>
    public static RetentionLegalHoldDto From(LegalHoldView view, IReadOnlyDictionary<Guid, OfficerName> names)
    {
        ArgumentNullException.ThrowIfNull(view);
        var h = view.Hold;
        return new RetentionLegalHoldDto(
            h.Id, h.CaseId, h.CaseCode, new AdminUnitRefDto(h.AdminUnitCode, null), h.Reason, h.BasisDocumentNo,
            RetentionFormat.Officer(h.SetByOfficerId, names)!, h.SetAt,
            RetentionFormat.Officer(h.ReleasedByOfficerId, names), h.ReleasedAt, h.ReleaseReason, view.HeldItemCount, h.Version);
    }
}
