using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Gddd.Document.Application.Signing;
using Gddd.Document.Application.Templates;
using Gddd.Document.Domain;

namespace Gddd.Document.Api.Contracts;

/// <summary>document-service.openapi.yaml#/components/schemas/DocumentTemplateVersion (task T4.C1).</summary>
public sealed record DocumentTemplateVersionDto(
    Guid Id,
    string TemplateCode,
    int VersionNo,
    string Body,
    IReadOnlyList<string> Placeholders,
    JsonObject SampleData,
    string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? ChangeNote,
    OfficerRefDto DraftedBy,
    DateTimeOffset DraftedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] OfficerRefDto? PublishedBy,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? PublishedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? EffectiveFrom,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] OfficerRefDto? WithdrawnBy,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? WithdrawnAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? WithdrawReason,
    int Version)
{
    /// <summary>Dựng từ thực thể.</summary>
    public static DocumentTemplateVersionDto From(DocumentTemplateVersion v, IReadOnlyDictionary<Guid, OfficerName> names)
    {
        ArgumentNullException.ThrowIfNull(v);
        return new DocumentTemplateVersionDto(
            v.Id, v.TemplateCode, v.VersionNo, v.Body, v.Placeholders,
            JsonNode.Parse(v.SampleData) as JsonObject ?? [],
            TemplateText.Status(v.Status), v.ChangeNote,
            RetentionFormat.Officer(v.DraftedByOfficerId, names)!, v.DraftedAt,
            RetentionFormat.Officer(v.PublishedByOfficerId, names), v.PublishedAt, v.EffectiveFrom,
            RetentionFormat.Officer(v.WithdrawnByOfficerId, names), v.WithdrawnAt, v.WithdrawReason, v.Version);
    }

    /// <summary>Mã cán bộ cần tra tên.</summary>
    public static IEnumerable<Guid> Officers(DocumentTemplateVersion v)
    {
        ArgumentNullException.ThrowIfNull(v);
        return new[] { v.DraftedByOfficerId, v.PublishedByOfficerId, v.WithdrawnByOfficerId }.OfType<Guid>();
    }
}

/// <summary>document-service.openapi.yaml#/components/schemas/DocumentTemplate (task T4.C1).</summary>
public sealed record DocumentTemplateDto(
    string Code,
    string Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Description,
    string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? PublishedVersionNo,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? PublishedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] Guid? OpenDraftId,
    IReadOnlyList<DocumentTemplateVersionDto> Versions,
    int Version)
{
    /// <summary>Dựng đầu mục; danh sách trả versions rỗng, chi tiết trả mọi phiên bản mới nhất trước.</summary>
    public static DocumentTemplateDto From(
        DocumentTemplate t, IReadOnlyList<DocumentTemplateVersion> versions, IReadOnlyDictionary<Guid, OfficerName> names, bool includeVersions)
    {
        ArgumentNullException.ThrowIfNull(t);
        ArgumentNullException.ThrowIfNull(versions);
        return new DocumentTemplateDto(
            t.Code, t.Name, t.Description, TemplateText.Status(t.Status), t.PublishedVersionNo, t.PublishedAt,
            versions.FirstOrDefault(v => v.Status == PublishableContentStatus.Draft)?.Id,
            includeVersions ? [.. versions.Select(v => DocumentTemplateVersionDto.From(v, names))] : [],
            t.Version);
    }
}

/// <summary>document-service.openapi.yaml#/components/schemas/DocumentTemplatePreview.</summary>
public sealed record DocumentTemplatePreviewDto(string RenderedBody, IReadOnlyList<string> Placeholders)
{
    /// <summary>Dựng từ kết quả xem trước.</summary>
    public static DocumentTemplatePreviewDto From(TemplatePreview p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new DocumentTemplatePreviewDto(p.RenderedBody, p.Placeholders);
    }
}

/// <summary>Giá trị text của common.publishable_content_status.</summary>
internal static class TemplateText
{
    public static string Status(PublishableContentStatus status) => status switch
    {
        PublishableContentStatus.Draft => "draft",
        PublishableContentStatus.Published => "published",
        PublishableContentStatus.Withdrawn => "withdrawn",
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };
}
