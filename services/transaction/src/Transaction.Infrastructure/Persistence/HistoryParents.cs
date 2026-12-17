using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Transaction.Domain;

namespace Transaction.Infrastructure.Persistence;

/// <summary>
/// Dòng cha của các dòng lịch sử mới thêm chưa lưu (transaction V014, docs/03 mục 2.8): hồ sơ của case_state_history và
/// case_assignment, khiếu nại của complaint_response, khoá cấu hình của system_setting_history. Đây là các dòng phải khoá
/// trước khi INSERT để thứ tự seq trong một khoá nhóm trùng thứ tự commit.
/// </summary>
internal sealed record HistoryParents(IReadOnlyList<Guid> CaseIds, IReadOnlyList<Guid> ComplaintIds, IReadOnlyList<string> SettingKeys)
{
    /// <summary>Không có dòng lịch sử mới nào.</summary>
    public bool IsEmpty => CaseIds.Count == 0 && ComplaintIds.Count == 0 && SettingKeys.Count == 0;

    /// <summary>Gom dòng cha từ các thực thể ở trạng thái Added.</summary>
    public static HistoryParents From(ChangeTracker tracker)
    {
        var cases = new HashSet<Guid>();
        var complaints = new HashSet<Guid>();
        var settings = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in tracker.Entries())
        {
            if (entry.State != EntityState.Added)
            {
                continue;
            }

            switch (entry.Entity)
            {
                case CaseStateHistory h:
                    cases.Add(h.CaseId);
                    break;
                case CaseAssignment a:
                    cases.Add(a.CaseId);
                    break;
                case ComplaintResponse r:
                    complaints.Add(r.ComplaintId);
                    break;
                case SystemSettingHistory s:
                    settings.Add(s.SettingKey);
                    break;
            }
        }

        return new HistoryParents([.. cases], [.. complaints], [.. settings]);
    }
}
