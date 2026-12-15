using System.Text.RegularExpressions;
using Gddd.Errors;

namespace Gddd.Document.Domain;

/// <summary>Loại biểu mẫu (enum Postgres document.document_template_kind).</summary>
public enum DocumentTemplateKind
{
    /// <summary>administrative_form: biểu mẫu hành chính.</summary>
    AdministrativeForm,

    /// <summary>notification_template: mẫu thông báo (từ T2.C2 ở notification-service, CC-152).</summary>
    NotificationTemplate,
}

/// <summary>Trạng thái nội dung phát hành (enum Postgres common.publishable_content_status).</summary>
public enum PublishableContentStatus
{
    /// <summary>draft</summary>
    Draft,

    /// <summary>published</summary>
    Published,

    /// <summary>withdrawn</summary>
    Withdrawn,
}

/// <summary>Nội dung một bản nháp biểu mẫu.</summary>
/// <param name="Body">body.</param>
/// <param name="SampleDataJson">sample_data (đối tượng JSON).</param>
/// <param name="ChangeNote">change_note.</param>
public sealed record TemplateDraftContent(string? Body, string SampleDataJson, string? ChangeNote);

/// <summary>
/// Quy tắc nội dung biểu mẫu (docs/09 mục 9.11): biến thay thế dạng <c>{{ten_bien}}</c> phải thuộc danh sách cố định
/// trong mã nguồn; định dạng chỉ theo danh sách thẻ được phép, không thuộc tính. Không làm sạch ngầm: nội dung sai thì
/// trả VALIDATION_FAILED để người soạn sửa.
/// </summary>
public static partial class FormTemplateRules
{
    /// <summary>Độ dài tối đa của nội dung.</summary>
    public const int MaxBodyLength = 200_000;

    /// <summary>
    /// Biến thay thế được phép. CẦN CHỐT: T4.3-FORM-PLACEHOLDERS — tài liệu chưa có danh sách biến của biểu mẫu hành
    /// chính (docs/09 mục 9.11 chỉ nói danh sách cố định trong mã); tới khi chốt danh sách rỗng, mọi biến bị từ chối.
    /// Người trả lời: Sở Nông nghiệp và Môi trường (bộ phận nghiệp vụ) cùng contract-owner.
    /// </summary>
    public static IReadOnlySet<string> AllowedPlaceholders { get; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// Thẻ định dạng được phép, không thuộc tính. CẦN CHỐT: T4.3-FORM-MARKUP — danh sách thẻ chưa chốt; đây là tập tối
    /// thiểu cho văn bản hành chính (đoạn, nhấn mạnh, danh sách, bảng, tiêu đề).
    /// </summary>
    public static IReadOnlySet<string> AllowedTags { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "p", "br", "strong", "em", "b", "i", "u", "ul", "ol", "li", "table", "thead", "tbody", "tr", "th", "td", "h1", "h2", "h3", "h4",
    };

    /// <summary>Kiểm nội dung; trả danh sách biến (thứ tự xuất hiện, không trùng).</summary>
    public static IReadOnlyList<string> Validate(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            throw Invalid("body", "required");
        }

        if (body.Length > MaxBodyLength)
        {
            throw Invalid("body", "max_length");
        }

        foreach (Match tag in AnyTag().Matches(body))
        {
            var allowed = AllowedTag().Match(tag.Value);
            if (!allowed.Success || !AllowedTags.Contains(allowed.Groups[1].Value.ToLowerInvariant()))
            {
                throw Invalid("body", "markup_not_allowed");
            }
        }

        if (body.Contains('<', StringComparison.Ordinal) && AnyTag().Count(body) != body.Count(c => c == '<'))
        {
            // Dấu < không đóng thành thẻ hợp lệ (ví dụ "<script" bị cắt) cũng từ chối.
            throw Invalid("body", "markup_not_allowed");
        }

        var names = new List<string>();
        foreach (Match m in Placeholder().Matches(body))
        {
            var name = m.Groups[1].Value;
            if (!PlaceholderName().IsMatch(name) || !AllowedPlaceholders.Contains(name))
            {
                throw Invalid("body", "placeholder_not_allowed:" + (name.Length > 64 ? name[..64] : name));
            }

            if (!names.Contains(name, StringComparer.Ordinal))
            {
                names.Add(name);
            }
        }

        return names;
    }

    private static GdddException Invalid(string field, string issue) =>
        new(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, issue)]);

    [GeneratedRegex("<[^<>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex AnyTag();

    [GeneratedRegex(@"^</?([A-Za-z][A-Za-z0-9]*)\s*/?>$", RegexOptions.CultureInvariant)]
    private static partial Regex AllowedTag();

    [GeneratedRegex(@"\{\{\s*([^{}]*?)\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    [GeneratedRegex("^[a-z][a-z0-9_]{0,62}$", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderName();
}

/// <summary>Đầu mục biểu mẫu (document.document_template, docs/03 mục 10.16).</summary>
public sealed partial class DocumentTemplate
{
    private DocumentTemplate()
    {
        Code = string.Empty;
        Name = string.Empty;
    }

    /// <summary>code.</summary>
    public string Code { get; private set; }

    /// <summary>name.</summary>
    public string Name { get; private set; }

    /// <summary>kind.</summary>
    public DocumentTemplateKind Kind { get; private set; }

    /// <summary>description.</summary>
    public string? Description { get; private set; }

    /// <summary>status.</summary>
    public PublishableContentStatus Status { get; private set; }

    /// <summary>published_version_no.</summary>
    public int? PublishedVersionNo { get; private set; }

    /// <summary>published_at.</summary>
    public DateTimeOffset? PublishedAt { get; private set; }

    /// <summary>version (khoá lạc quan).</summary>
    public int Version { get; private set; }

    /// <summary>Tạo đầu mục biểu mẫu hành chính ở trạng thái draft, chưa có phiên bản.</summary>
    public static DocumentTemplate CreateForm(string? code, string? name, string? description)
    {
        if (code is null || !CodePattern().IsMatch(code))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("code", "invalid_value")]);
        }

        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 500)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("name", string.IsNullOrWhiteSpace(name) ? "required" : "max_length")]);
        }

        return new DocumentTemplate
        {
            Code = code,
            Name = name.Trim(),
            Kind = DocumentTemplateKind.AdministrativeForm,
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            Status = PublishableContentStatus.Draft,
            Version = 1,
        };
    }

    /// <summary>Chỉ biểu mẫu hành chính soạn ở đây; mẫu thông báo thuộc notification-service (CC-152).</summary>
    public void EnsureAdministrativeForm()
    {
        if (Kind != DocumentTemplateKind.AdministrativeForm)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, details: [new ErrorDetail("kind", "notification_template_not_served_here")]);
        }
    }

    /// <summary>Trỏ đầu mục sang phiên bản đang phát hành; null thì đầu mục thành withdrawn (hết phiên bản phát hành).</summary>
    public void PointTo(DocumentTemplateVersion? published)
    {
        if (published is { Status: PublishableContentStatus.Published })
        {
            Status = PublishableContentStatus.Published;
            PublishedVersionNo = published.VersionNo;
            PublishedAt = published.PublishedAt;
        }
        else
        {
            Status = PublishedVersionNo is null ? Status : PublishableContentStatus.Withdrawn;
            PublishedVersionNo = null;
            PublishedAt = null;
        }

        Version++;
    }

    [GeneratedRegex("^[a-z][a-z0-9_]{0,62}$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
}

/// <summary>
/// Phiên bản biểu mẫu (document.document_template_version, docs/03 mục 10.17). Người soạn không tự phát hành được
/// (AC-006, QT-TP2): so theo drafted_by_officer_id của bản nháp, không theo vai trò; CSDL chặn thêm bằng
/// chk_dtv_no_self_publish. Phiên bản đã rời trạng thái nháp không sửa (QT-TP4, AC-007).
/// </summary>
public sealed class DocumentTemplateVersion
{
    private DocumentTemplateVersion()
    {
        TemplateCode = string.Empty;
        Body = string.Empty;
        Placeholders = [];
        SampleData = "{}";
    }

    /// <summary>id.</summary>
    public Guid Id { get; private set; }

    /// <summary>template_code.</summary>
    public string TemplateCode { get; private set; }

    /// <summary>version_no.</summary>
    public int VersionNo { get; private set; }

    /// <summary>body.</summary>
    public string Body { get; private set; }

    /// <summary>placeholders.</summary>
    public string[] Placeholders { get; private set; }

    /// <summary>sample_data (jsonb).</summary>
    public string SampleData { get; private set; }

    /// <summary>status.</summary>
    public PublishableContentStatus Status { get; private set; }

    /// <summary>change_note.</summary>
    public string? ChangeNote { get; private set; }

    /// <summary>drafted_by_officer_id.</summary>
    public Guid DraftedByOfficerId { get; private set; }

    /// <summary>drafted_at.</summary>
    public DateTimeOffset DraftedAt { get; private set; }

    /// <summary>published_by_officer_id.</summary>
    public Guid? PublishedByOfficerId { get; private set; }

    /// <summary>published_at.</summary>
    public DateTimeOffset? PublishedAt { get; private set; }

    /// <summary>effective_from.</summary>
    public DateTimeOffset? EffectiveFrom { get; private set; }

    /// <summary>withdrawn_by_officer_id.</summary>
    public Guid? WithdrawnByOfficerId { get; private set; }

    /// <summary>withdrawn_at.</summary>
    public DateTimeOffset? WithdrawnAt { get; private set; }

    /// <summary>withdraw_reason.</summary>
    public string? WithdrawReason { get; private set; }

    /// <summary>version (khoá lạc quan).</summary>
    public int Version { get; private set; }

    /// <summary>Tạo bản nháp phiên bản <paramref name="versionNo"/> do <paramref name="officerId"/> soạn.</summary>
    public static DocumentTemplateVersion Draft(string templateCode, int versionNo, TemplateDraftContent content, Guid officerId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(content);
        var placeholders = FormTemplateRules.Validate(content.Body);
        return new DocumentTemplateVersion
        {
            Id = Guid.CreateVersion7(),
            TemplateCode = templateCode,
            VersionNo = versionNo,
            Body = content.Body!,
            Placeholders = [.. placeholders],
            SampleData = content.SampleDataJson,
            ChangeNote = NullIfBlank(content.ChangeNote),
            Status = PublishableContentStatus.Draft,
            DraftedByOfficerId = officerId,
            DraftedAt = now,
            Version = 1,
        };
    }

    /// <summary>
    /// Sửa bản nháp (QT-TP4: phiên bản đã phát hành hay đã thu hồi trả CASE_INVALID_TRANSITION). Người sửa trở thành
    /// người soạn: người đã sửa nội dung không phát hành được phiên bản đó.
    /// </summary>
    public void Revise(TemplateDraftContent content, Guid officerId, int expectedVersion, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (Status != PublishableContentStatus.Draft)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, details: [new ErrorDetail("status", "not_draft")]);
        }

        if (expectedVersion != Version)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion);
        }

        Placeholders = [.. FormTemplateRules.Validate(content.Body)];
        Body = content.Body!;
        SampleData = content.SampleDataJson;
        ChangeNote = NullIfBlank(content.ChangeNote);
        DraftedByOfficerId = officerId;
        DraftedAt = now;
        Version++;
    }

    /// <summary>
    /// Lỗi 403 của luật hai người (QT-TP2, docs/04 mục 1.5 từ T4.C3): <c>details</c> trỏ <c>drafted_by</c>,
    /// <c>same_as_drafter</c>, giống nhau ở mọi service. Dùng chung cho lớp miền và lớp CSDL (<c>chk_dtv_no_self_publish</c>).
    /// </summary>
    /// <param name="innerException">Lỗi gốc của CSDL, nếu có.</param>
    /// <returns>Lỗi <c>PUBLISH_SELF_APPROVAL_FORBIDDEN</c> kèm chi tiết.</returns>
    public static GdddException SelfPublishForbidden(Exception? innerException = null) =>
        new(ErrorCodes.PublishSelfApprovalForbidden, details: [new ErrorDetail("drafted_by", "same_as_drafter")], innerException: innerException);

    /// <summary>
    /// Phát hành (QT-TP1, QT-TP2): chỉ bản nháp; người phát hành khác người soạn, kể cả khi tài khoản có cả hai quyền.
    /// </summary>
    public void Publish(Guid publisherId, DateTimeOffset now, DateTimeOffset? effectiveFrom)
    {
        if (Status != PublishableContentStatus.Draft)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, details: [new ErrorDetail("status", "not_draft")]);
        }

        if (publisherId == DraftedByOfficerId)
        {
            throw SelfPublishForbidden();
        }

        Status = PublishableContentStatus.Published;
        PublishedByOfficerId = publisherId;
        PublishedAt = now;
        EffectiveFrom = effectiveFrom ?? now;
        Version++;
    }

    /// <summary>Thu hồi phiên bản đã phát hành; bắt buộc lý do.</summary>
    public void Withdraw(Guid officerId, string? reason, DateTimeOffset now)
    {
        var why = reason?.Trim();
        if (string.IsNullOrEmpty(why))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("reason", "required")]);
        }

        if (Status != PublishableContentStatus.Published)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, details: [new ErrorDetail("status", "not_published")]);
        }

        Status = PublishableContentStatus.Withdrawn;
        WithdrawnByOfficerId = officerId;
        WithdrawnAt = now;
        WithdrawReason = why;
        Version++;
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
