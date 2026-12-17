using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Outbox;

namespace Gddd.Document.Application.Templates;

/// <summary>Mã quyền quản lý biểu mẫu (docs/06 mục 2.7, PM-3): soạn và phát hành là hai mã khác nhau.</summary>
public static class TemplatePermissions
{
    /// <summary>Xem.</summary>
    public const string Read = "template.read";

    /// <summary>Soạn, sửa bản nháp (quản trị hệ thống).</summary>
    public const string Draft = "template.draft";

    /// <summary>Phát hành, thu hồi (lãnh đạo đơn vị).</summary>
    public const string Publish = "template.publish";
}

/// <summary>Biểu mẫu kèm các phiên bản.</summary>
/// <param name="Template">Đầu mục.</param>
/// <param name="Versions">Phiên bản, mới nhất trước.</param>
public sealed record TemplateDetail(DocumentTemplate Template, IReadOnlyList<DocumentTemplateVersion> Versions);

/// <summary>Sửa từng phần bản nháp; null (hoặc <paramref name="HasChangeNote"/> false) là giữ nguyên.</summary>
/// <param name="Body">body.</param>
/// <param name="SampleData">sample_data.</param>
/// <param name="HasChangeNote">Thân có khoá change_note (kể cả null).</param>
/// <param name="ChangeNote">change_note.</param>
public sealed record TemplateDraftPatch(string? Body, JsonObject? SampleData, bool HasChangeNote, string? ChangeNote);

/// <summary>Kết quả xem trước bản nháp.</summary>
/// <param name="RenderedBody">Nội dung đã thế biến (giá trị đã mã hoá HTML).</param>
/// <param name="Placeholders">Biến của bản nháp.</param>
public sealed record TemplatePreview(string RenderedBody, IReadOnlyList<string> Placeholders);

/// <summary>Đọc ghi document_template, document_template_version.</summary>
public interface ITemplateStore
{
    /// <summary>Biểu mẫu hành chính (kind administrative_form) theo mã, phân trang (QT-TP9).</summary>
    Task<PageResult<DocumentTemplate>> ListFormsAsync(PageRequest page, CancellationToken cancellationToken);

    /// <summary>Đầu mục (theo dõi thay đổi); null khi không có.</summary>
    Task<DocumentTemplate?> FindTemplateAsync(string code, CancellationToken cancellationToken);

    /// <summary>Các phiên bản của biểu mẫu, mới nhất trước (theo dõi thay đổi).</summary>
    Task<IReadOnlyList<DocumentTemplateVersion>> ListVersionsAsync(string code, CancellationToken cancellationToken);

    /// <summary>Thêm đầu mục.</summary>
    void Add(DocumentTemplate head);

    /// <summary>Thêm phiên bản.</summary>
    void Add(DocumentTemplateVersion templateVersion);

    /// <summary>Ghi bản ghi kiểm toán vào outbox, cùng giao dịch.</summary>
    Guid RecordAudit(AuditEntry entry, EventActor actor, string? requestId, DateTimeOffset occurredAt);

    /// <summary>
    /// Lưu. Trùng khoá (mã biểu mẫu, bản nháp thứ hai uq_dtv_open_draft): CONFLICT_DUPLICATE; vi phạm
    /// chk_dtv_no_self_publish: PUBLISH_SELF_APPROVAL_FORBIDDEN.
    /// </summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Biểu mẫu hành chính theo phiên bản (docs/04 mục 3.19, QT-TP1–QT-TP7; AC-006, AC-007). Soạn và phát hành là hai
/// lệnh, hai mã quyền; người phát hành không được là người soạn bản nháp đó, kể cả khi có cả hai quyền.
/// <para>
/// Đường REST <c>/admin/document-templates/**</c> (task T4.C1, QT-TP9) chỉ phục vụ kind administrative_form; dòng
/// notification_template (giữ trong enum tới khi CC-152 có câu trả lời) không trả ở đây: như không có (NOT_FOUND).
/// </para>
/// </summary>
public sealed class TemplateCommands(ITemplateStore store, ActorContext actor, TimeProvider time)
{
    /// <summary>Kích thước tối đa của sample_data khi tuần tự hoá.</summary>
    public const int MaxSampleDataBytes = 64 * 1024;

    /// <summary>Danh sách biểu mẫu hành chính (template.read).</summary>
    public Task<PageResult<DocumentTemplate>> ListAsync(PageRequest page, CancellationToken cancellationToken)
    {
        Require(TemplatePermissions.Read);
        return store.ListFormsAsync(page, cancellationToken);
    }

    /// <summary>Biểu mẫu kèm lịch sử phiên bản.</summary>
    public async Task<TemplateDetail> GetAsync(string code, CancellationToken cancellationToken)
    {
        Require(TemplatePermissions.Read);
        var template = await FindFormAsync(code, cancellationToken).ConfigureAwait(false);
        return new TemplateDetail(template, await store.ListVersionsAsync(code, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Kết xuất thử bản nháp (template.draft), không ghi gì. Dữ liệu mẫu vắng thì dùng sample_data đã lưu. Thiếu giá
    /// trị cho một biến: VALIDATION_FAILED, mỗi biến thiếu một phần tử details (field sample_data.&lt;biến&gt;).
    /// </summary>
    public async Task<TemplatePreview> PreviewAsync(string code, Guid draftId, JsonObject? sampleData, CancellationToken cancellationToken)
    {
        Require(TemplatePermissions.Draft);
        var (_, draft) = await FindVersionAsync(code, v => v.Id == draftId, cancellationToken).ConfigureAwait(false);
        if (draft.Status != PublishableContentStatus.Draft)
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        var data = sampleData ?? JsonNode.Parse(draft.SampleData) as JsonObject ?? [];
        return new TemplatePreview(TemplateRenderer.Render(draft.Body, draft.Placeholders, data), draft.Placeholders);
    }

    private async Task<DocumentTemplate> FindFormAsync(string code, CancellationToken cancellationToken)
    {
        var template = await store.FindTemplateAsync(code, cancellationToken).ConfigureAwait(false);
        return template is { Kind: DocumentTemplateKind.AdministrativeForm } ? template : throw new GdddException(ErrorCodes.NotFound);
    }

    /// <summary>Tạo đầu mục biểu mẫu hành chính (template.draft). Trùng mã: CONFLICT_DUPLICATE.</summary>
    public async Task<DocumentTemplate> CreateTemplateAsync(string? code, string? name, string? description, CancellationToken cancellationToken)
    {
        Require(TemplatePermissions.Draft);
        var template = DocumentTemplate.CreateForm(code, name, description);
        if (await store.FindTemplateAsync(template.Code, cancellationToken).ConfigureAwait(false) is not null)
        {
            throw new GdddException(ErrorCodes.ConflictDuplicate, details: [new ErrorDetail("code", "duplicate")]);
        }

        store.Add(template);
        Audit("template.create", "Tạo biểu mẫu hành chính", template.Code, null, new JsonObject { ["code"] = template.Code });
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return template;
    }

    /// <summary>Tạo bản nháp phiên bản mới (QT-TP6: tối đa một bản nháp mở, trùng trả CONFLICT_DUPLICATE kèm draft_id).</summary>
    public async Task<DocumentTemplateVersion> CreateDraftAsync(
        string code, string? body, JsonObject? sampleData, string? changeNote, CancellationToken cancellationToken)
    {
        Require(TemplatePermissions.Draft);
        var officerId = actor.RequireOfficerId();
        var template = await FindFormAsync(code, cancellationToken).ConfigureAwait(false);
        var versions = await store.ListVersionsAsync(template.Code, cancellationToken).ConfigureAwait(false);
        if (versions.FirstOrDefault(v => v.Status == PublishableContentStatus.Draft) is { } open)
        {
            throw new GdddException(ErrorCodes.ConflictDuplicate, details: [new ErrorDetail("draft_id", open.Id.ToString("D"))]);
        }

        var nextNo = versions.Count == 0 ? 1 : versions.Max(v => v.VersionNo) + 1;
        var draft = DocumentTemplateVersion.Draft(code, nextNo, Content(body, sampleData, changeNote), officerId, time.GetUtcNow());
        store.Add(draft);
        Audit("template.draft_create", "Tạo bản nháp biểu mẫu", code, draft.Id, Details(draft));
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return draft;
    }

    /// <summary>Sửa bản nháp, thay cả ba trường (If-Match bắt buộc; phiên bản đã phát hành trả CASE_INVALID_TRANSITION, QT-TP4).</summary>
    public Task<DocumentTemplateVersion> UpdateDraftAsync(
        string code, Guid draftId, string? body, JsonObject? sampleData, string? changeNote, int expectedVersion, CancellationToken cancellationToken) =>
        UpdateDraftAsync(code, draftId, new TemplateDraftPatch(body ?? string.Empty, sampleData ?? [], true, changeNote), expectedVersion, cancellationToken);

    /// <summary>
    /// Sửa từng phần bản nháp (PATCH, If-Match bắt buộc): trường vắng mặt giữ nguyên. Phiên bản đã phát hành trả
    /// CASE_INVALID_TRANSITION (QT-TP4).
    /// </summary>
    public async Task<DocumentTemplateVersion> UpdateDraftAsync(
        string code, Guid draftId, TemplateDraftPatch patch, int expectedVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(patch);
        Require(TemplatePermissions.Draft);
        var officerId = actor.RequireOfficerId();
        var (_, draft) = await FindVersionAsync(code, v => v.Id == draftId, cancellationToken).ConfigureAwait(false);
        var sample = patch.SampleData ?? JsonNode.Parse(draft.SampleData) as JsonObject;
        var content = Content(patch.Body ?? draft.Body, sample, patch.HasChangeNote ? patch.ChangeNote : draft.ChangeNote);
        draft.Revise(content, officerId, expectedVersion, time.GetUtcNow());
        Audit("template.draft_update", "Sửa bản nháp biểu mẫu", code, draft.Id, Details(draft));
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return draft;
    }

    /// <summary>
    /// Phát hành bản nháp (template.publish, QT-TP1–QT-TP3). Người phát hành là người soạn: 403
    /// PUBLISH_SELF_APPROVAL_FORBIDDEN. Nhật ký kiểm toán ghi cả người soạn và người phát hành (QT-TP5).
    /// </summary>
    public async Task<DocumentTemplateVersion> PublishAsync(string code, Guid draftId, DateTimeOffset? effectiveFrom, CancellationToken cancellationToken)
    {
        Require(TemplatePermissions.Publish);
        var officerId = actor.RequireOfficerId();
        var (template, draft) = await FindVersionAsync(code, v => v.Id == draftId, cancellationToken).ConfigureAwait(false);
        draft.Publish(officerId, time.GetUtcNow(), effectiveFrom);
        template.PointTo(draft);
        Audit("template.publish", "Phát hành biểu mẫu", code, draft.Id, Details(draft));
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return draft;
    }

    /// <summary>Thu hồi một phiên bản đã phát hành (template.publish, bắt buộc lý do). Đầu mục trỏ sang bản phát hành còn lại mới nhất.</summary>
    public async Task<DocumentTemplateVersion> WithdrawAsync(string code, int versionNo, string? reason, CancellationToken cancellationToken)
    {
        Require(TemplatePermissions.Publish);
        var officerId = actor.RequireOfficerId();
        var (template, version) = await FindVersionAsync(code, v => v.VersionNo == versionNo, cancellationToken).ConfigureAwait(false);
        version.Withdraw(officerId, reason, time.GetUtcNow());
        var versions = await store.ListVersionsAsync(code, cancellationToken).ConfigureAwait(false);
        template.PointTo(versions.Where(v => v.Status == PublishableContentStatus.Published).MaxBy(v => v.VersionNo));
        var details = Details(version);
        details["reason"] = version.WithdrawReason;
        details["withdrawn_by"] = officerId.ToString("D");
        Audit("template.withdraw", "Thu hồi phiên bản biểu mẫu", code, version.Id, details);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return version;
    }

    private async Task<(DocumentTemplate Template, DocumentTemplateVersion Version)> FindVersionAsync(
        string code, Func<DocumentTemplateVersion, bool> match, CancellationToken cancellationToken)
    {
        var template = await FindFormAsync(code, cancellationToken).ConfigureAwait(false);
        var versions = await store.ListVersionsAsync(code, cancellationToken).ConfigureAwait(false);
        return (template, versions.FirstOrDefault(match) ?? throw new GdddException(ErrorCodes.NotFound));
    }

    private static TemplateDraftContent Content(string? body, JsonObject? sampleData, string? changeNote)
    {
        var json = (sampleData ?? []).ToJsonString();
        if (json.Length > MaxSampleDataBytes)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("sample_data", "too_large")]);
        }

        return new TemplateDraftContent(body, json, changeNote);
    }

    private static JsonObject Details(DocumentTemplateVersion v) => new()
    {
        ["template_code"] = v.TemplateCode,
        ["version_no"] = v.VersionNo,
        ["status"] = v.Status.ToString().ToLowerInvariant(),
        ["drafted_by"] = v.DraftedByOfficerId.ToString("D"),
        ["published_by"] = v.PublishedByOfficerId?.ToString("D"),
        ["placeholders"] = JsonSerializer.SerializeToNode(v.Placeholders, TemplateJsonContext.Default.StringArray),
    };

    private void Audit(string action, string label, string code, Guid? targetId, JsonObject details) =>
        store.RecordAudit(new AuditEntry
        {
            Category = AuditCategory.ConfigChange,
            ActionCode = action,
            ActionLabel = label,
            ActorRoleCode = actor.PrimaryRole,
            TargetType = targetId is null ? "document_template" : "document_template_version",
            TargetId = targetId,
            TargetLabel = code,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = AuditSource.ServiceName,
            Details = details,
        }, actor.ToEventActor(), actor.RequestId, time.GetUtcNow());

    private void Require(string permission)
    {
        if (actor.Kind != ActorKind.Officer)
        {
            throw new GdddException(ErrorCodes.AuthRequired);
        }

        if (!actor.HasPermission(permission))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }
    }
}

/// <summary>Tuần tự hoá sinh sẵn (AOT) cho chi tiết nhật ký.</summary>
[System.Text.Json.Serialization.JsonSerializable(typeof(string[]))]
internal sealed partial class TemplateJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
