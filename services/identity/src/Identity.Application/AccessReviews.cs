using System.Globalization;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Identity.Domain;

namespace Identity.Application;

/// <summary>Mở đợt rà soát quyền (POST /admin/access-reviews, AccessReviewCreate).</summary>
public sealed record OpenAccessReviewCommand(string? ScopeKind, Guid? RegistryBranchId, DateOnly? DueDate, string? Note);

/// <summary>
/// Đợt rà soát quyền định kỳ (AC-034, bảng access_review, task T2.C3 đề xuất). Người xem không toàn thành phố chỉ thấy
/// và chỉ mở được đợt của chi nhánh trong phạm vi (lọc ở tầng truy vấn, ràng buộc 10). Mở đợt ghi kiểm toán trong cùng
/// giao dịch (AC-053); không thuộc danh sách đóng bắt buộc ghi mốc (enum ledger_record_type).
/// </summary>
public sealed class AccessReviewService(IIdentityStore store, IDirectoryQueries queries, OfficerAccessService access, TimeProvider time)
{
    /// <summary>Mã thao tác: trùng mã quyền user.review.open (docs/09 mục 9.5).</summary>
    public const string OpenActionCode = "user.review.open";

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
}
