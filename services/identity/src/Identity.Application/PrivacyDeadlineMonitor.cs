using System.Text.Json.Nodes;
using Gddd.Outbox;
using Gddd.Time;
using Identity.Domain;

namespace Identity.Application;

/// <summary>Kết quả xét một yêu cầu.</summary>
public enum PrivacyDeadlineOutcome
{
    /// <summary>Không có việc.</summary>
    None,

    /// <summary>Đã ghi nhắc trước hạn.</summary>
    Reminded,

    /// <summary>Đã đánh dấu quá hạn.</summary>
    FlaggedOverdue,
}

/// <summary>
/// Tác vụ nhắc hạn của yêu cầu của chủ thể dữ liệu (QT-PR5, QT-PR6). Chỉ ĐỌC due_at, không bao giờ đổi due_at, không
/// gia hạn, không tự đóng. Mốc nhắc là tham số duy nhất (privacy_request_reminder_hours). Mỗi lần nhắc hoặc đánh dấu
/// quá hạn ghi một dòng data_subject_request_action (officer_id rỗng: hành vi hệ thống), một bản ghi kiểm toán và một
/// security.alert_raised gắn phường, xã của yêu cầu để lãnh đạo đơn vị trong phạm vi thấy, cùng một giao dịch.
/// CẦN CHỐT: T4.2-DSR-NOTIFY — catalog sự kiện chưa có sự kiện nhắc hạn, quá hạn của nhóm này cho notification-service;
/// tạm phát security.alert_raised (alert_code privacy_request_due_soon, privacy_request_overdue).
/// </summary>
public sealed class PrivacyDeadlineMonitor(
    IIdentityStore store,
    IPrivacyRequestStore requests,
    SecurityEventWriter events,
    ISystemSettings settings,
    TimeProvider time)
{
    /// <summary>Tên tiến trình ghi vào actor của sự kiện.</summary>
    public const string ProcessName = "identity-service.privacy-deadline";

    /// <summary>Số yêu cầu tối đa xét trong một lượt.</summary>
    public const int BatchSize = 200;

    /// <summary>Id các yêu cầu còn mở có due_at trước mốc nhắc xa nhất tính từ bây giờ.</summary>
    public async Task<IReadOnlyList<Guid>> CandidatesAsync(CancellationToken cancellationToken)
    {
        var reminder = await settings.PrivacyRequestReminderHoursAsync(cancellationToken).ConfigureAwait(false);
        var horizon = time.GetUtcNow().AddHours(reminder);
        var items = await requests.OpenDueBeforeAsync(horizon, BatchSize, cancellationToken).ConfigureAwait(false);
        return items.Select(r => r.Id).ToList();
    }

    /// <summary>Xét một yêu cầu; gọi trong một phạm vi DbContext riêng để xung đột phiên bản không lan sang yêu cầu khác.</summary>
    public async Task<PrivacyDeadlineOutcome> ProcessAsync(Guid requestId, CancellationToken cancellationToken)
    {
        var request = await requests.FindAsync(requestId, cancellationToken).ConfigureAwait(false);
        if (request is null)
        {
            return PrivacyDeadlineOutcome.None;
        }

        var now = time.GetUtcNow();
        var reminder = await settings.PrivacyRequestReminderHoursAsync(cancellationToken).ConfigureAwait(false);
        PrivacyDeadlineOutcome outcome;
        if (request.FlagOverdue(now))
        {
            outcome = PrivacyDeadlineOutcome.FlaggedOverdue;
            Record(request, DataSubjectRequestActionCode.OverdueFlagged, "privacy.request.overdue",
                "Yêu cầu của chủ thể dữ liệu quá hạn trả lời 72 giờ", "privacy_request_overdue", reminder, now);
        }
        else if (request.NeedsReminder(now, reminder))
        {
            request.MarkReminded(now);
            outcome = PrivacyDeadlineOutcome.Reminded;
            Record(request, DataSubjectRequestActionCode.ReminderSent, "privacy.request.reminder",
                "Nhắc hạn trả lời yêu cầu của chủ thể dữ liệu", "privacy_request_due_soon", reminder, now);
        }
        else
        {
            return PrivacyDeadlineOutcome.None;
        }

        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return outcome;
    }

    private void Record(
        DataSubjectRequest request, DataSubjectRequestActionCode code, string actionCode, string label, string alertCode, int reminder, DateTimeOffset now)
    {
        var actor = EventActor.System(ProcessName);
        var details = new JsonObject
        {
            ["request_id"] = request.Id.ToString("D"),
            ["request_code"] = request.RequestCode,
            ["request_type"] = EnumText.Of(request.RequestType),
            ["due_at"] = VietnamTime.ToUtcRfc3339(request.DueAt),
            ["deadline_hours"] = PrivacyDeadline.StatutoryHours,
            ["reminder_before_hours"] = reminder,
            ["assigned_officer_id"] = request.AssignedOfficerId?.ToString("D"),
        };
        var auditId = store.RecordAudit(
            new AuditEntry
            {
                Category = AuditCategory.DataEdit,
                ActionCode = actionCode,
                ActionLabel = label,
                TargetType = "data_subject_request",
                TargetId = request.Id,
                TargetLabel = request.RequestCode,
                AdminUnitCode = request.AdminUnitCode,
                Result = code == DataSubjectRequestActionCode.OverdueFlagged ? AuditResult.NeedsReview : AuditResult.Success,
                Details = details,
            },
            actor,
            null,
            now);
        requests.AddAction(new DataSubjectRequestAction
        {
            Id = Guid.CreateVersion7(),
            RequestId = request.Id,
            ActionCode = code,
            OccurredAt = now,
            AuditLogId = auditId,
        });
        events.AlertRaised(auditId, alertCode, ProcessName, null, details.DeepClone().AsObject(), request.AdminUnitCode, actor, null, now);
    }
}
