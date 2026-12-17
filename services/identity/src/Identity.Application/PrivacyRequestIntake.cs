using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Signing;
using Gddd.Time;
using Identity.Domain;

namespace Identity.Application;

/// <summary>Cán bộ được phân công, để hiển thị (OfficerRef).</summary>
public sealed record AssignedOfficerName(Guid Id, string FullName, string UnitName);

/// <summary>Một yêu cầu kèm mốc nhắc hiện hành và cán bộ được phân công (PrivacyRequest).</summary>
/// <param name="Request">Bản ghi.</param>
/// <param name="ReminderBeforeHours">privacy_request_reminder_hours hiện hành (không đổi due_at).</param>
/// <param name="AssignedOfficer">Cán bộ được phân công; null khi chưa phân công hoặc khi người xem là công dân.</param>
/// <param name="Now">Thời điểm tính is_overdue.</param>
/// <param name="RelatedCaseCode">Mã hồ sơ của related_case_id (gRPC lúc đọc); null khi không có hoặc không gọi được.</param>
/// <param name="Subject">Chủ thể dữ liệu; chỉ có ở bản xem của cán bộ (QT-PR14).</param>
public sealed record PrivacyRequestView(
    DataSubjectRequest Request,
    int ReminderBeforeHours,
    AssignedOfficerName? AssignedOfficer,
    DateTimeOffset Now,
    string? RelatedCaseCode = null,
    PrivacySubject? Subject = null);

/// <summary>Thân POST /me/privacy-requests (PrivacyRequestCreate; related_case_id thay related_case_code ở T4.C0).</summary>
public sealed record SubmitPrivacyRequestCommand(DataSubjectRequestType? RequestType, string? SubjectScope, string? RequestText, Guid? RelatedCaseId);

/// <summary>
/// Tiếp nhận yêu cầu của chủ thể dữ liệu từ cổng công dân (docs/04 mục 3.21, QT-PR9): POST /me/privacy-requests và hai
/// đường rút gọn /me/data-export, /me/deletion-request ghi vào CÙNG một bảng, cùng thời hạn 72 giờ; không có hai hàng
/// đợi. Mỗi yêu cầu ghi một dòng data_subject_request_action "received" và một bản ghi kiểm toán trong cùng giao dịch
/// (docs/09 mục 9.5 "Dữ liệu cá nhân"). Chủ thể chỉ đọc được yêu cầu của chính mình, lọc ở tầng truy vấn.
/// </summary>
public sealed class PrivacyRequestIntakeService(
    IIdentityStore store,
    IPrivacyRequestStore requests,
    SubjectScopeValidator scopes,
    ICaseReferenceLookup cases,
    PrivacyRequestViewFactory views,
    TimeProvider time)
{
    /// <summary>Tiền tố request_code (docs/03 mục 10.11: YC-CTDL-2026-00418).</summary>
    public const string CodePrefix = "YC-CTDL-";

    /// <summary>Nội dung yêu cầu của đường rút gọn /me/data-export (công dân không nhập chữ).</summary>
    public const string ExportRequestText = "Yêu cầu cung cấp bản sao dữ liệu cá nhân sàn đang lưu.";

    private const int CodeAttempts = 5;

    /// <summary>Gửi yêu cầu (POST /me/privacy-requests, POST /me/deletion-request).</summary>
    public async Task<PrivacyRequestView> SubmitAsync(CitizenPrincipal principal, SubmitPrivacyRequestCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<ErrorDetail>();
        if (command.RequestType is null)
        {
            errors.Add(new ErrorDetail("request_type", "required"));
        }

        if (string.IsNullOrWhiteSpace(command.RequestText))
        {
            errors.Add(new ErrorDetail("request_text", "required"));
        }

        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        var subjectScope = await scopes.ValidateAsync(command.SubjectScope, cancellationToken).ConfigureAwait(false);
        var relatedCaseId = await CheckRelatedCaseAsync(principal, command.RelatedCaseId, cancellationToken).ConfigureAwait(false);
        return await CreateAsync(principal, command.RequestType!.Value, subjectScope, command.RequestText!.Trim(), relatedCaseId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// QT-PR14: hồ sơ liên quan phải tồn tại và công dân là người lập hoặc một bên, kiểm bằng gRPC
    /// CaseAccessService.GetCaseAccessContext. Không có và không liên quan trả cùng một lỗi (không lộ hồ sơ của người
    /// khác có tồn tại hay không). Không gọi được transaction-service thì INTEGRATION_UNAVAILABLE, không ghi gì.
    /// Lỗi là 422 PRIVACY_REQUEST_INVALID_TRANSITION, issue related_case_not_accessible (QT-PR14, T4.C1).
    /// </summary>
    private async Task<Guid?> CheckRelatedCaseAsync(CitizenPrincipal principal, Guid? relatedCaseId, CancellationToken cancellationToken)
    {
        if (relatedCaseId is not { } caseId)
        {
            return null;
        }

        var found = await cases.FindAsync(caseId, cancellationToken).ConfigureAwait(false);
        if (found is null || !found.Involves(principal.Citizen.Id))
        {
            throw new GdddException(ErrorCodes.PrivacyRequestInvalidTransition, details: [new ErrorDetail("related_case_id", "related_case_not_accessible")]);
        }

        return caseId;
    }

    /// <summary>
    /// GET /me/data-export (QT-PR9): trả yêu cầu export đang mở của chính mình, hoặc tạo đúng một yêu cầu export với
    /// subject_scope = all và thời hạn 72 giờ.
    /// </summary>
    public async Task<PrivacyRequestView> RequestExportAsync(CitizenPrincipal principal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var open = await requests.FindOpenOwnAsync(principal.Citizen.Id, DataSubjectRequestType.Export, cancellationToken).ConfigureAwait(false);
        if (open is not null)
        {
            return await ViewAsync(open, cancellationToken).ConfigureAwait(false);
        }

        return await CreateAsync(principal, DataSubjectRequestType.Export, SubjectScopeValidator.All, ExportRequestText, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Yêu cầu của chính mình, mới nhất trước.</summary>
    public async Task<(IReadOnlyList<PrivacyRequestView> Items, int Total)> ListOwnAsync(
        CitizenPrincipal principal, int page, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var (items, total) = await requests.ListOwnAsync(principal.Citizen.Id, page, pageSize, cancellationToken).ConfigureAwait(false);
        return (await views.ForCitizenAsync(items, cancellationToken).ConfigureAwait(false), total);
    }

    /// <summary>Một yêu cầu của chính mình; của người khác thì NOT_FOUND như không tồn tại.</summary>
    public async Task<PrivacyRequestView> GetOwnAsync(CitizenPrincipal principal, Guid requestId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var request = await requests.FindOwnAsync(principal.Citizen.Id, requestId, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        return await ViewAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private async Task<PrivacyRequestView> ViewAsync(DataSubjectRequest request, CancellationToken cancellationToken) =>
        (await views.ForCitizenAsync([request], cancellationToken).ConfigureAwait(false))[0];

    private async Task<PrivacyRequestView> CreateAsync(
        CitizenPrincipal principal, DataSubjectRequestType type, string subjectScope, string requestText, Guid? relatedCaseId,
        CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        // CẦN CHỐT: T4.2-DSR-SCOPE — địa bàn của yêu cầu lấy theo phường, xã thường trú của công dân; không có thì để
        // trống và chỉ người xem toàn thành phố thấy (docs/03 mục 10.11 chỉ nói cột dùng để áp phạm vi).
        var request = DataSubjectRequest.Receive(principal.Citizen.Id, type, subjectScope, requestText, principal.Citizen.ResidenceAdminUnitCode, now);
        request.RelatedCaseId = relatedCaseId;
        var year = VietnamTime.ToDisplay(request.ReceivedAt).Year;
        requests.Add(request);
        var action = new DataSubjectRequestAction
        {
            Id = Guid.CreateVersion7(),
            RequestId = request.Id,
            ActionCode = DataSubjectRequestActionCode.Received,
            OccurredAt = request.ReceivedAt,
        };
        action.AuditLogId = store.RecordAudit(
            new AuditEntry
            {
                Category = AuditCategory.DataEdit,
                ActionCode = "privacy.request.submit",
                ActionLabel = "Công dân gửi yêu cầu của chủ thể dữ liệu",
                TargetType = "data_subject_request",
                TargetId = request.Id,
                AdminUnitCode = request.AdminUnitCode,
                ClientIp = principal.Meta.ClientIp,
                UserAgent = principal.Meta.UserAgent,
                IsSensitive = true,
                // Không ghi request_text: là nội dung công dân nhập, có thể chứa dữ liệu cá nhân (QT-E3).
                Details = new JsonObject
                {
                    ["request_type"] = EnumText.Of(type),
                    ["subject_scope"] = subjectScope,
                    ["due_at"] = VietnamTime.ToUtcRfc3339(request.DueAt),
                    ["due_basis"] = EnumText.Of(request.DueBasis),
                    ["deadline_hours"] = PrivacyDeadline.StatutoryHours,
                    ["related_case_id"] = relatedCaseId?.ToString("D"),
                },
            },
            principal.Actor,
            principal.Meta.RequestId,
            now);
        requests.AddAction(action);

        // request_code là UNIQUE; hai yêu cầu cùng lúc có thể lấy cùng số thì thử số kế tiếp.
        for (var attempt = 1; ; attempt++)
        {
            var sequence = await requests.MaxSequenceAsync(year, cancellationToken).ConfigureAwait(false) + attempt;
            request.RequestCode = FormatCode(year, sequence);
            try
            {
                await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                break;
            }
            catch (GdddException ex) when (ex.Code == ErrorCodes.ConflictDuplicate && attempt < CodeAttempts)
            {
                // thử lại với số kế tiếp
            }
        }

        return await ViewAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>YC-CTDL-&lt;năm&gt;-&lt;số 5 chữ số&gt;.</summary>
    public static string FormatCode(int year, int sequence) =>
        string.Create(CultureInfo.InvariantCulture, $"{CodePrefix}{year:D4}-{sequence:D5}");
}

/// <summary>
/// sha256 hex của dạng chuẩn RFC 8785 (Gddd.Signing.JsonCanonicalizer) cho ledger_record.record_hash.
/// </summary>
internal static class LedgerHash
{
    public static string Of(JsonObject record) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonCanonicalizer.Canonicalize(record)));

    /// <summary>sha256 hex của một chuỗi, để băm văn bản trả lời mà không đưa nguyên văn vào bản ghi ghi mốc.</summary>
    public static string OfText(string? text) =>
        text is null ? string.Empty : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
