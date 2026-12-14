using Identity.Application;
using Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure;

/// <summary>
/// Hiện thực <see cref="IPrivacyRequestStore"/> trên cùng <see cref="IdentityDbContext"/> với <see cref="IdentityStore"/>
/// (một lần SaveChanges là một giao dịch). Phạm vi dữ liệu áp bằng điều kiện tường minh trong truy vấn (ràng buộc 10).
/// </summary>
public sealed class PrivacyRequestStore(IdentityDbContext db) : IPrivacyRequestStore
{
    private static readonly DataSubjectRequestStatus[] Closed = [DataSubjectRequestStatus.Answered, DataSubjectRequestStatus.Refused];

    /// <inheritdoc />
    public Task<DataSubjectRequest?> FindAsync(Guid requestId, CancellationToken cancellationToken) =>
        db.DataSubjectRequests.FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);

    /// <inheritdoc />
    public Task<DataSubjectRequest?> FindOwnAsync(Guid citizenId, Guid requestId, CancellationToken cancellationToken) =>
        db.DataSubjectRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == requestId && r.CitizenId == citizenId, cancellationToken);

    /// <inheritdoc />
    public Task<DataSubjectRequest?> FindOpenOwnAsync(Guid citizenId, DataSubjectRequestType type, CancellationToken cancellationToken) =>
        db.DataSubjectRequests.AsNoTracking()
            .Where(r => r.CitizenId == citizenId && r.RequestType == type && !Closed.Contains(r.Status))
            .OrderByDescending(r => r.ReceivedAt)
            .FirstOrDefaultAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<(IReadOnlyList<DataSubjectRequest> Items, int Total)> ListOwnAsync(Guid citizenId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.DataSubjectRequests.AsNoTracking().Where(r => r.CitizenId == citizenId);
        var total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query.OrderByDescending(r => r.ReceivedAt).ThenBy(r => r.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken).ConfigureAwait(false);
        return (items, total);
    }

    /// <inheritdoc />
    public async Task<(IReadOnlyList<DataSubjectRequest> Items, int Total)> ListAsync(
        PrivacyRequestScope scope, PrivacyRequestFilter filter, DateTimeOffset now, int page, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(filter);
        var query = db.DataSubjectRequests.AsNoTracking();
        var self = scope.AssignedOfficerId;
        if (scope.AssignedOnly)
        {
            query = query.Where(r => r.AssignedOfficerId == self);
        }
        else if (!scope.CityWide)
        {
            var units = scope.AdminUnitCodes.ToList();
            query = query.Where(r => (r.AdminUnitCode != null && units.Contains(r.AdminUnitCode)) || r.AssignedOfficerId == self);
        }

        if (filter.Types is { Count: > 0 } types)
        {
            var t = types.ToList();
            query = query.Where(r => t.Contains(r.RequestType));
        }

        if (filter.Statuses is { Count: > 0 } statuses)
        {
            var s = statuses.ToList();
            query = query.Where(r => s.Contains(r.Status));
        }

        if (filter.Overdue is { } overdue)
        {
            // Tham số is_overdue (identity-service.openapi.yaml, T4.C0): true chỉ lấy yêu cầu đã quá due_at mà chưa trả
            // lời (status overdue, hoặc còn mở và đã qua due_at nhưng tác vụ nhắc hạn chưa kịp đánh dấu); false lấy phần
            // còn lại. Yêu cầu đã trả lời, từ chối (kể cả trả lời trễ) thuộc false.
            query = overdue
                ? query.Where(r => !Closed.Contains(r.Status) && (r.Status == DataSubjectRequestStatus.Overdue || r.DueAt < now))
                : query.Where(r => Closed.Contains(r.Status) || (r.Status != DataSubjectRequestStatus.Overdue && r.DueAt >= now));
        }

        var total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        // Còn mở trước, hạn gần nhất trước.
        var items = await query
            .OrderBy(r => Closed.Contains(r.Status))
            .ThenBy(r => r.DueAt)
            .ThenBy(r => r.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken).ConfigureAwait(false);
        return (items, total);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DataSubjectRequest>> OpenDueBeforeAsync(DateTimeOffset horizon, int limit, CancellationToken cancellationToken) =>
        await db.DataSubjectRequests.AsNoTracking()
            .Where(r => !Closed.Contains(r.Status) && r.Status != DataSubjectRequestStatus.Overdue && r.DueAt <= horizon)
            .OrderBy(r => r.DueAt)
            .Take(limit)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<int> MaxSequenceAsync(int year, CancellationToken cancellationToken)
    {
        var prefix = PrivacyRequestIntakeService.FormatCode(year, 0)[..^5];
        // Số thứ tự không đệm quá 5 chữ số vẫn đúng thứ tự: dài hơn là lớn hơn, cùng độ dài thì so chuỗi.
        var last = await db.DataSubjectRequests.AsNoTracking()
            .Where(r => r.RequestCode.StartsWith(prefix))
            .OrderByDescending(r => r.RequestCode.Length)
            .ThenByDescending(r => r.RequestCode)
            .Select(r => r.RequestCode)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return last is not null
            && int.TryParse(last.AsSpan(prefix.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)
            ? n
            : 0;
    }

    /// <inheritdoc />
    public void Add(DataSubjectRequest request) => db.DataSubjectRequests.Add(request);

    /// <inheritdoc />
    public void AddAction(DataSubjectRequestAction action) => db.DataSubjectRequestActions.Add(action);
}
