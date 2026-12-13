using System.Globalization;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Identity.Domain;

namespace Identity.Application;

/// <summary>Mở đợt rà soát quyền (POST /admin/access-reviews, AccessReviewCreate).</summary>
public sealed record OpenAccessReviewCommand(string? ScopeKind, Guid? RegistryBranchId, DateOnly? DueDate, string? Note);

/// <summary>Đánh dấu một tài khoản đã rà soát (POST /admin/users/{id}/access-review, task T2.C5).</summary>
public sealed record MarkAccessReviewCommand(Guid? AccessReviewId, string? Outcome, string? Note);

/// <summary>Kết quả đánh dấu.</summary>
public sealed record AccessReviewMarked(Guid OfficerId, DateOnly LastAccessReviewAt, Guid AccessReviewId);

/// <summary>
/// Đợt rà soát quyền định kỳ (AC-034, bảng access_review, task T2.C3 đề xuất). Người xem không toàn thành phố chỉ thấy
/// và chỉ mở được đợt của chi nhánh trong phạm vi (lọc ở tầng truy vấn, ràng buộc 10). Mở đợt ghi kiểm toán trong cùng
/// giao dịch (AC-053); không thuộc danh sách đóng bắt buộc ghi mốc (enum ledger_record_type).
/// </summary>
public sealed class AccessReviewService(IIdentityStore store, IDirectoryQueries queries, OfficerAccessService access, TimeProvider time)
{
    /// <summary>Mã thao tác: trùng mã quyền user.review.open (docs/09 mục 9.5).</summary>
    public const string OpenActionCode = "user.review.open";

    /// <summary>Mã thao tác đánh dấu một tài khoản đã rà soát (docs/09 mục 9.5, task T2.C5).</summary>
    public const string MarkActionCode = "user.review.mark";

    /// <summary>Mã thao tác đóng đợt (docs/09 mục 9.5, task T2.C5).</summary>
    public const string CloseActionCode = "user.review.close";

    /// <summary>outcome: quyền hiện có đúng với nhân sự thực tế.</summary>
    public const string OutcomeConfirmed = "confirmed";

    /// <summary>outcome: đã điều chỉnh vai trò, phạm vi hoặc khoá tài khoản trong đợt.</summary>
    public const string OutcomeAdjusted = "adjusted";

    /// <summary>maxLength của note (contracts/openapi).</summary>
    public const int NoteMaxLength = 2000;

    /// <summary>Danh sách đợt, mới nhất trước.</summary>
    public Task<(IReadOnlyList<AccessReviewView> Items, int Total)> ListAsync(
        OfficerPrincipal principal, string? status, int page, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (status is not null && status != AccessReview.StatusOpen && status != AccessReview.StatusClosed)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("status", "invalid")]);
        }

        return queries.ListAccessReviewsAsync(OfficerListScope.From(principal.Access), status, access.Today, page, pageSize, cancellationToken);
    }

    /// <summary>Mở một đợt. Mỗi phạm vi chỉ một đợt đang mở: trùng trả CONFLICT_DUPLICATE (uq_access_review_open).</summary>
    public async Task<AccessReviewView> OpenAsync(OfficerPrincipal principal, OpenAccessReviewCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(command);
        var today = access.Today;
        var errors = new List<ErrorDetail>();
        var kind = command.ScopeKind;
        if (kind != AccessReview.ScopeCity && kind != AccessReview.ScopeBranch)
        {
            errors.Add(new ErrorDetail("scope_kind", "invalid"));
        }
        else if (kind == AccessReview.ScopeBranch && command.RegistryBranchId is null)
        {
            errors.Add(new ErrorDetail("registry_branch_id", "required"));
        }
        else if (kind == AccessReview.ScopeCity && command.RegistryBranchId is not null)
        {
            errors.Add(new ErrorDetail("registry_branch_id", "must_be_null_for_city"));
        }

        if (command.DueDate is null)
        {
            errors.Add(new ErrorDetail("due_date", "required"));
        }
        else if (command.DueDate.Value < today)
        {
            errors.Add(new ErrorDetail("due_date", "before_today"));
        }

        if (command.RegistryBranchId is { } b && kind == AccessReview.ScopeBranch && !await store.BranchExistsAsync(b, cancellationToken).ConfigureAwait(false))
        {
            errors.Add(new ErrorDetail("registry_branch_id", "unknown_branch"));
        }

        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        var scope = OfficerListScope.From(principal.Access);
        if (!scope.CityWide && (kind == AccessReview.ScopeCity || !scope.BranchIds.Contains(command.RegistryBranchId!.Value)))
        {
            throw new GdddException(ErrorCodes.DataScopeDenied);
        }

        // Kiểm trước để trả 409 rõ ràng; chỉ mục duy nhất uq_access_review_open vẫn chặn khi hai yêu cầu chạy song song.
        if (await queries.HasOpenAccessReviewAsync(kind!, command.RegistryBranchId, cancellationToken).ConfigureAwait(false))
        {
            throw new GdddException(ErrorCodes.ConflictDuplicate);
        }

        var now = time.GetUtcNow();
        var review = new AccessReview
        {
            Id = Guid.CreateVersion7(),
            ScopeKind = kind!,
            RegistryBranchId = command.RegistryBranchId,
            OpenedBy = principal.Officer.Id,
            OpenedAt = now,
            DueDate = command.DueDate!.Value,
            Note = string.IsNullOrWhiteSpace(command.Note) ? null : command.Note.Trim(),
        };
        store.AddAccessReview(review);
        store.RecordAudit(
            new AuditEntry
            {
                Category = AuditCategory.PermissionChange,
                ActionCode = OpenActionCode,
                ActionLabel = "Mở đợt rà soát quyền định kỳ",
                ActorRoleCode = principal.Access.PrimaryRole,
                TargetType = "access_review",
                TargetId = review.Id,
                TargetLabel = kind,
                ClientIp = principal.Meta.ClientIp,
                UserAgent = principal.Meta.UserAgent,
                SessionId = principal.Meta.SessionId,
                IsSensitive = false,
                Details = new JsonObject
                {
                    ["scope_kind"] = kind,
                    ["registry_branch_id"] = review.RegistryBranchId?.ToString("D"),
                    ["due_date"] = review.DueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                },
            },
            principal.Actor,
            principal.Meta.RequestId,
            now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return await queries.DescribeAccessReviewAsync(review, today, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Đánh dấu tài khoản <paramref name="officerId"/> đã rà soát trong một đợt đang mở (task T2.C5, đề xuất): ghi
    /// officer.last_access_review_at = ngày hiện tại theo Asia/Ho_Chi_Minh; outcome và mã đợt ở details của audit_log
    /// user.review.mark, cùng giao dịch (AC-053). Không tự đánh dấu chính mình (403 PERMISSION_DENIED). Đợt phải đang
    /// mở, người gọi xem được và bao tài khoản; sai thì 400 trường access_review_id. Đánh dấu lại cùng ngày không lỗi.
    /// </summary>
    public async Task<AccessReviewMarked> MarkAsync(
        OfficerPrincipal principal, Guid officerId, MarkAccessReviewCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(command);
        var errors = new List<ErrorDetail>();
        if (command.AccessReviewId is null)
        {
            errors.Add(new ErrorDetail("access_review_id", "required"));
        }

        if (command.Outcome != OutcomeConfirmed && command.Outcome != OutcomeAdjusted)
        {
            errors.Add(new ErrorDetail("outcome", command.Outcome is null ? "required" : "invalid"));
        }

        CheckNoteLength(errors, command.Note);
        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        // AC-034: người rà soát khác người được rà soát.
        if (officerId == principal.Officer.Id)
        {
            throw new GdddException(ErrorCodes.PermissionDenied, "Không tự đánh dấu rà soát quyền cho chính mình.");
        }

        var officer = await store.FindOfficerAsync(officerId, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var scope = OfficerListScope.From(principal.Access);
        if (!await store.IsOfficerInScopeAsync(officer.Id, scope, cancellationToken).ConfigureAwait(false))
        {
            throw new GdddException(ErrorCodes.DataScopeDenied);
        }

        var today = access.Today;
        var review = await store.FindAccessReviewAsync(command.AccessReviewId!.Value, cancellationToken).ConfigureAwait(false);
        var reviewProblem = review is null || !CanSee(scope, review) ? "not_found"
            : review.Status != AccessReview.StatusOpen ? "not_open"
            : !await queries.IsOfficerInAccessReviewAsync(review, officer.Id, today, cancellationToken).ConfigureAwait(false) ? "officer_not_in_review"
            : null;
        if (reviewProblem is not null)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("access_review_id", reviewProblem)]);
        }

        if (officer.LastAccessReviewAt != today)
        {
            officer.LastAccessReviewAt = today;
            officer.Version++;
        }

        var now = time.GetUtcNow();
        store.RecordAudit(
            AuditFactory.ForOfficerTarget(principal, MarkActionCode, "Đánh dấu tài khoản cán bộ đã rà soát quyền", AuditCategory.PermissionChange, officer, false,
                new JsonObject
                {
                    ["access_review_id"] = review!.Id.ToString("D"),
                    ["outcome"] = command.Outcome,
                    ["note"] = Trimmed(command.Note),
                    ["last_access_review_at"] = Day(today),
                }),
            principal.Actor,
            principal.Meta.RequestId,
            now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new AccessReviewMarked(officer.Id, today, review.Id);
    }

    /// <summary>
    /// Đóng đợt (task T2.C5, đề xuất): status closed, closed_by, closed_at, tăng version. Còn tài khoản chưa rà soát thì
    /// ghi chú bắt buộc; ghi chú và số đếm lúc đóng ở details của audit_log user.review.close (cùng giao dịch). Đợt
    /// người gọi không xem được: 404. Gửi lại với version hiện hành của đợt đã đóng trả dữ liệu hiện có, không ghi lại.
    /// </summary>
    public async Task<AccessReviewView> CloseAsync(
        OfficerPrincipal principal, Guid reviewId, int expectedVersion, string? note, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var errors = new List<ErrorDetail>();
        CheckNoteLength(errors, note);
        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        var scope = OfficerListScope.From(principal.Access);
        var review = await store.FindAccessReviewAsync(reviewId, cancellationToken).ConfigureAwait(false);
        if (review is null || !CanSee(scope, review))
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        if (review.Version != expectedVersion)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion);
        }

        var today = access.Today;
        var current = await queries.DescribeAccessReviewAsync(review, today, cancellationToken).ConfigureAwait(false);
        if (review.Status == AccessReview.StatusClosed)
        {
            return current;
        }

        var why = Trimmed(note);
        if (current.ReviewedCount < current.AccountCount && why is null)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("note", "required_when_unreviewed_accounts")]);
        }

        var now = time.GetUtcNow();
        review.Status = AccessReview.StatusClosed;
        review.ClosedBy = principal.Officer.Id;
        review.ClosedAt = now;
        review.Version++;
        store.RecordAudit(
            new AuditEntry
            {
                Category = AuditCategory.PermissionChange,
                ActionCode = CloseActionCode,
                ActionLabel = "Đóng đợt rà soát quyền định kỳ",
                ActorRoleCode = principal.Access.PrimaryRole,
                TargetType = "access_review",
                TargetId = review.Id,
                TargetLabel = review.ScopeKind,
                ClientIp = principal.Meta.ClientIp,
                UserAgent = principal.Meta.UserAgent,
                SessionId = principal.Meta.SessionId,
                IsSensitive = false,
                Details = new JsonObject
                {
                    ["note"] = why,
                    ["account_count"] = current.AccountCount,
                    ["reviewed_count"] = current.ReviewedCount,
                    ["unreviewed_count"] = current.AccountCount - current.ReviewedCount,
                },
            },
            principal.Actor,
            principal.Meta.RequestId,
            now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return current with { ClosedBy = principal.Officer };
    }

    /// <summary>Người xem toàn thành phố thấy mọi đợt; người xem khác chỉ thấy đợt của chi nhánh trong phạm vi (như danh sách).</summary>
    internal static bool CanSee(OfficerListScope scope, AccessReview review) =>
        scope.CityWide
        || (review.ScopeKind == AccessReview.ScopeBranch && review.RegistryBranchId is { } branch && scope.BranchIds.Contains(branch));

    private static void CheckNoteLength(List<ErrorDetail> errors, string? note)
    {
        if (note is not null && note.Length > NoteMaxLength)
        {
            errors.Add(new ErrorDetail("note", "max_length"));
        }
    }

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
