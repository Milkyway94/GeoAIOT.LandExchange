using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Đầu vào phụ của một lần chuyển trạng thái.</summary>
public sealed record TransitionInput
{
    /// <summary>Diễn giải của người quyết định.</summary>
    public string? ReasonText { get; init; }

    /// <summary>Lý do từ chối theo mẫu (bắt buộc khi action reject).</summary>
    public RejectReason? RejectReason { get; init; }

    /// <summary>Mã chữ ký số (bắt buộc khi approve, reject).</summary>
    public string? SignatureId { get; init; }

    /// <summary>Ghi chú nội bộ (không gửi công dân).</summary>
    public bool IsInternalNote { get; init; }

    /// <summary>Hiển thị trên nhật ký của công dân.</summary>
    public bool VisibleToCitizen { get; init; } = true;
}

/// <summary>
/// Lõi chuyển trạng thái hồ sơ: kiểm cạnh theo máy trạng thái, cập nhật mốc thời gian và thời hạn (SLA), ghi
/// case_state_history, phát case.state_changed qua outbox, ghi kiểm toán kèm ghi mốc. Mọi thứ nằm trong cùng
/// SaveChanges của lệnh gọi (cùng giao dịch cơ sở dữ liệu).
/// </summary>
public sealed class CaseWorkflow(ITransactionDb db, ActorContext actor, TimeProvider time, IOptions<CaseOptions> options)
{
    /// <summary>Thời điểm hiện tại cắt về micro giây (timestamptz).</summary>
    public DateTimeOffset Now() => VietnamTime.TruncateToMicroseconds(time.GetUtcNow());

    /// <summary>Hạn của bước theo lịch ngày làm việc.</summary>
    public DateTimeOffset DueAt(DateTimeOffset from, int workingDays, CaseSettings settings) =>
        settings.Calendar.DueAt(from, workingDays, options.Value.EndOfWorkingDay, VietnamTime.Zone);

    /// <summary>Chuyển trạng thái. Cạnh không hợp lệ thì CASE_INVALID_TRANSITION.</summary>
    public async Task<CaseStateHistory> TransitionAsync(
        TransactionCase c, CaseState to, string action, CaseSettings settings, TransitionInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(input);
        var from = c.State;
        if (!CaseStateMachine.CanTransition(c.CaseType, from, to))
        {
            throw Errors.InvalidTransition(from, to);
        }

        var now = await NextHistoryTimeAsync(c.Id, cancellationToken);
        if (CaseStateMachine.PausesSla(from) && !CaseStateMachine.PausesSla(to))
        {
            await ResumeSlaAsync(c, from, now, cancellationToken);
        }

        ApplyTimestamps(c, from, to, now, settings);
        c.State = to;
        c.StepNo = (short)CaseStateMachine.StepNo(to, c.StepNo);
        c.Version++;

        var history = new CaseStateHistory
        {
            Id = Guid.CreateVersion7(now),
            CaseId = c.Id,
            FromState = from,
            ToState = to,
            ActionCode = action,
            ActorKind = actor.HistoryKind,
            ActorOfficerId = actor.Kind == ActorKind.Officer ? actor.Id : null,
            ActorCitizenId = actor.Kind == ActorKind.Citizen ? actor.Id : null,
            ActorRoleCode = actor.ActorRoleCode,
            RejectReasonCode = input.RejectReason?.Code,
            ReasonText = input.ReasonText,
            LegalBasisSnapshot = input.RejectReason?.LegalBasis,
            SignatureId = input.SignatureId,
            IsInternalNote = input.IsInternalNote,
            VisibleToCitizen = input.VisibleToCitizen,
            ClientIp = actor.ClientIp,
            OccurredAt = now,
        };
        db.History.Add(history);
        Enqueue("case.state_changed", c.Id, now, new JsonObject
        {
            ["case_id"] = c.Id.ToString("D"),
            ["case_code"] = c.CaseCode,
            ["from_state"] = EnumText.Of(from),
            ["to_state"] = EnumText.Of(to),
            ["step_no"] = (int)c.StepNo,
            ["action_code"] = action,
            ["reject_reason_code"] = input.RejectReason?.Code,
            ["current_step_due_at"] = c.CurrentStepDueAt is { } due ? VietnamTime.ToUtcRfc3339(due) : null,
        });
        return history;
    }

    /// <summary>Ghi dòng lịch sử không đổi trạng thái (ghi chú, phân công, sửa dữ liệu).</summary>
    public async Task<CaseStateHistory> AddHistoryAsync(
        TransactionCase c, string action, string? reasonText, bool internalNote, bool visibleToCitizen, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(c);
        var at = await NextHistoryTimeAsync(c.Id, cancellationToken);
        var history = new CaseStateHistory
        {
            Id = Guid.CreateVersion7(at),
            CaseId = c.Id,
            FromState = c.State,
            ToState = c.State,
            ActionCode = action,
            ActorKind = actor.HistoryKind,
            ActorOfficerId = actor.Kind == ActorKind.Officer ? actor.Id : null,
            ActorCitizenId = actor.Kind == ActorKind.Citizen ? actor.Id : null,
            ActorRoleCode = actor.ActorRoleCode,
            ReasonText = reasonText,
            IsInternalNote = internalNote,
            VisibleToCitizen = visibleToCitizen,
            ClientIp = actor.ClientIp,
            OccurredAt = at,
        };
        db.History.Add(history);
        return history;
    }

    /// <summary>
    /// occurred_at của dòng case_state_history kế tiếp của hồ sơ (task T4.24). completed_at, decision_issued_at (QT-RT8), dòng
    /// từ chối gần nhất (khiếu nại), lần chuyển gần nhất vào trạng thái hiện tại đều lấy "dòng mới nhất theo occurred_at", nên
    /// occurred_at phải tăng ngặt theo thứ tự ghi của hồ sơ dù đồng hồ treo tường lùi (<see cref="WriteOrderClock.Next"/>).
    /// Mốc so sánh là dòng mới nhất đã lưu (chính sách hàng theo hồ sơ vẫn áp) và các dòng mới thêm chưa lưu trong cùng lệnh.
    /// </summary>
    public async Task<DateTimeOffset> NextHistoryTimeAsync(Guid caseId, CancellationToken cancellationToken)
    {
        var stored = await db.History.IgnoreQueryFilters().Where(h => h.CaseId == caseId)
            .MaxAsync(h => (DateTimeOffset?)h.OccurredAt, cancellationToken);
        var pending = WriteOrderClock.Max(db.History.Local.Where(h => h.CaseId == caseId).Select(h => (DateTimeOffset?)h.OccurredAt));
        return WriteOrderClock.Next(time.GetUtcNow(), WriteOrderClock.Max(stored, pending));
    }

    /// <summary>Thêm một sự kiện nghiệp vụ vào outbox (cùng giao dịch).</summary>
    public void Enqueue(string eventName, Guid aggregateId, DateTimeOffset occurredAt, JsonObject payload) =>
        OutboxWriter.Enqueue(db.Context, eventName, OutboxWriter.FormatAggregateId(aggregateId), actor.ToEventActor(), actor.RequestId, occurredAt, payload);

    /// <summary>
    /// Ghi kiểm toán một quyết định trên hồ sơ, kèm bản ghi ghi mốc lên sổ cái (ràng buộc 6). Duyệt và từ chối ghi mốc
    /// tức thời (Gddd.Outbox.AuditRecorder.MandatoryImmediateTypes); không có cờ nào bỏ qua bước này.
    /// </summary>
    public Guid RecordDecision(TransactionCase c, CaseStateHistory history, string actionCode, string actionLabel, LedgerRecordType ledgerType, CaseSettings settings, JsonObject? details = null, AuditCategory category = AuditCategory.CaseDecision)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(history);
        var canonical = HistoryRecord(c, history);
        details ??= new JsonObject { ["from_state"] = canonical["from_state"]?.DeepClone(), ["to_state"] = canonical["to_state"]?.DeepClone() };
        return RecordLedger(c, actionCode, actionLabel, new LedgerRecord(ledgerType, history.Id, "case_state_history", RecordHash.Of(canonical)), settings, details, category, history.OccurredAt);
    }

    /// <summary>Ghi kiểm toán kèm bản ghi ghi mốc tuỳ ý (ví dụ kết luận một điều kiện trong verification_check).</summary>
    public Guid RecordLedger(TransactionCase c, string actionCode, string actionLabel, LedgerRecord ledger, CaseSettings settings, JsonObject details, AuditCategory category, DateTimeOffset occurredAt)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(settings);
        var entry = new AuditEntry
        {
            Category = category,
            ActionCode = actionCode,
            ActionLabel = actionLabel,
            ActorRoleCode = actor.ActorRoleCode,
            TargetType = "transaction_case",
            TargetId = c.Id,
            TargetLabel = c.CaseCode,
            AdminUnitCode = c.AdminUnitCode,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = AuditSource.ServiceName,
            Details = details,
            LedgerRecord = ledger,
        };
        return AuditRecorder.Record(db.Context, entry, actor.ToEventActor(), actor.RequestId, occurredAt, settings.AnchorImmediate);
    }

    /// <summary>Ghi kiểm toán một thao tác không phải quyết định hành chính (phân công, rà soát cờ rủi ro).</summary>
    public Guid RecordEdit(TransactionCase c, string actionCode, string actionLabel, JsonObject details)
    {
        ArgumentNullException.ThrowIfNull(c);
        var entry = new AuditEntry
        {
            Category = AuditCategory.DataEdit,
            ActionCode = actionCode,
            ActionLabel = actionLabel,
            ActorRoleCode = actor.ActorRoleCode,
            TargetType = "transaction_case",
            TargetId = c.Id,
            TargetLabel = c.CaseCode,
            AdminUnitCode = c.AdminUnitCode,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = AuditSource.ServiceName,
            Details = details,
        };
        return AuditRecorder.Record(db.Context, entry, actor.ToEventActor(), actor.RequestId, Now());
    }

    /// <summary>
    /// Bản tuần tự hoá chuẩn của dòng case_state_history được ghi mốc (canonicalization_version 1). Sau này băm lại
    /// từ chính dòng lịch sử (bất biến) để đối chiếu với record_hash trên sổ cái (docs/09 mục 9.6).
    /// </summary>
    public static JsonObject HistoryRecord(TransactionCase c, CaseStateHistory h)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(h);
        return new JsonObject
        {
            ["id"] = h.Id.ToString("D"),
            ["case_id"] = c.Id.ToString("D"),
            ["case_code"] = c.CaseCode,
            ["from_state"] = h.FromState is { } f ? EnumText.Of(f) : null,
            ["to_state"] = EnumText.Of(h.ToState),
            ["action_code"] = h.ActionCode,
            ["actor_kind"] = h.ActorKind,
            ["actor_officer_id"] = h.ActorOfficerId?.ToString("D"),
            ["actor_citizen_id"] = h.ActorCitizenId?.ToString("D"),
            ["actor_role_code"] = h.ActorRoleCode,
            ["reject_reason_code"] = h.RejectReasonCode,
            ["legal_basis_snapshot"] = h.LegalBasisSnapshot,
            ["signature_id"] = h.SignatureId,
            ["occurred_at"] = VietnamTime.ToUtcRfc3339(h.OccurredAt),
            ["canonicalization_version"] = RecordHash.CanonicalizationVersion,
        };
    }

    private void ApplyTimestamps(TransactionCase c, CaseState from, CaseState to, DateTimeOffset now, CaseSettings settings)
    {
        switch (to)
        {
            case CaseState.Submitted when from == CaseState.Draft:
                c.SubmittedAt = now;
                c.CurrentStepDueAt = DueAt(now, settings.ReceiveDays, settings);
                break;
            case CaseState.Received:
                c.ReceivedAt = now;
                c.CurrentStepDueAt = DueAt(now, settings.VerifyDays, settings);
                break;
            case CaseState.Published:
                c.VerifiedAt ??= now;
                c.PublishedAt = now;
                c.CurrentStepDueAt = DueAt(now, settings.PublishDays, settings);
                break;
            case CaseState.Registering:
                c.CurrentStepDueAt = DueAt(now, settings.RegisterDays, settings);
                break;
            case CaseState.Completed:
                c.CompletedAt = now;
                c.CurrentStepDueAt = null;
                break;
            case CaseState.Rejected:
                c.RejectedAt = now;
                c.CurrentStepDueAt = null;
                break;
            case CaseState.Returned or CaseState.Cancelled:
                c.CurrentStepDueAt = null;
                break;
            default:
                break;
        }

        if (CaseStateMachine.IsTerminal(to) && c.SubmittedAt is { } submitted)
        {
            c.TotalElapsedDays = (int)Math.Floor((now - submitted).TotalDays);
        }
    }

    // BR-052, BR-053: đồng hồ chạy lại từ đúng chỗ đã dừng — cộng dồn thời gian dừng và lùi hạn của bước tương ứng.
    private async Task ResumeSlaAsync(TransactionCase c, CaseState pausedState, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var pausedSince = await db.History.AsNoTracking()
            .Where(h => h.CaseId == c.Id && h.ToState == pausedState && h.FromState != pausedState)
            .OrderByDescending(h => h.OccurredAt)
            .Select(h => (DateTimeOffset?)h.OccurredAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (pausedSince is not { } since || now <= since)
        {
            return;
        }

        var paused = now - since;
        c.SlaPausedSeconds += (long)paused.TotalSeconds;
        if (c.CurrentStepDueAt is { } due)
        {
            c.CurrentStepDueAt = due + paused;
        }
    }

    /// <summary>If-Match khác version hiện tại thì CONFLICT_STALE_VERSION.</summary>
    public static void CheckVersion(TransactionCase c, int? expectedVersion)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (expectedVersion is { } v && v != c.Version)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion);
        }
    }
}
