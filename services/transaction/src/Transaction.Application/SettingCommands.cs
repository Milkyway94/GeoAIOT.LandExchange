using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Time;
using Microsoft.EntityFrameworkCore;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>
/// Cấu hình hệ thống (docs/04 mục 3.15, QT-S1–QT-S5; task T4.5). transaction-service sở hữu system_setting và
/// system_setting_history (docs/02 mục 5.x, docs/04 mục 1.9; CẦN CHỐT: EV-07 — service phát setting.changed).
/// Mọi thay đổi ghi system_setting_history và nhật ký kiểm toán category = config_change trong cùng giao dịch, phát
/// setting.changed qua outbox khi giá trị được áp dụng. Không có khoá nào bật tắt việc ghi mốc (ràng buộc 6): ghi mốc
/// thao tác duyệt, từ chối, sửa dữ liệu pháp lý là hành vi cố định của mã; anchor_immediate chỉ thêm được loại.
/// Khoá requires_leader_approval = true (QT-S3) chỉ ghi đề nghị (change_kind = proposed), giá trị chưa đổi; lãnh đạo đơn
/// vị phê duyệt (<see cref="ApprovePendingAsync"/>) hoặc từ chối (<see cref="RejectPendingAsync"/>) qua
/// POST /admin/settings/{key}/approve|reject (QT-S6–QT-S8, transaction V012). Mỗi dòng applied, approved, rejected do cán
/// bộ ghi là một quyết định về cấu hình nên ghi mốc loại setting_change theo lô, cùng giao dịch với dòng kiểm toán
/// config_change (QT-S9); dòng proposed chỉ vào nhật ký kiểm toán.
/// </summary>
public sealed class SettingCommands(ITransactionDb db, ActorContext actor, TimeProvider time, ILedgerStatusSource ledger)
{
    /// <summary>Độ dài tối thiểu của change_note (contracts/openapi: minLength 10).</summary>
    public const int ChangeNoteMinLength = 10;

    /// <summary>Độ dài tối thiểu của decision_note (SettingDecisionRequest: minLength 10).</summary>
    public const int DecisionNoteMinLength = 10;

    /// <summary>Bảng nguồn của bản ghi ghi mốc setting_change (QT-S9).</summary>
    public const string LedgerSourceTable = "system_setting_history";

    /// <summary>Loại bản ghi ghi mốc của quyết định về cấu hình (ledger_record_type setting_change, blockchain V008, CC-233).</summary>
    public const LedgerRecordType SettingLedgerType = LedgerRecordType.SettingChange;

    /// <summary>Mã quyền đọc lịch sử cho lãnh đạo đơn vị (docs/04 mục 3.15: admin, leader).</summary>
    public const string AuditRead = "audit.read";

    /// <summary>
    /// Vai trò phê duyệt, từ chối thay đổi cấu hình (QT-S8; docs/06 mục 2.5 "cơ chế phê duyệt cấu hình chung, không có mã
    /// quyền riêng").
    /// </summary>
    public const string ApproverRole = "unit_leader";

    /// <summary>
    /// Tập tối thiểu của anchor_immediate dạng chuỗi enum ledger_record_type: Gddd.Outbox.AuditRecorder.MandatoryImmediateTypes
    /// (gồm privacy_request_decision mà trigger guard_system_setting giữ từ transaction V011). Kiểm ở đây để API báo
    /// VALIDATION_FAILED thay vì lỗi ràng buộc CSDL; không bớt được loại nào.
    /// </summary>
    public static readonly IReadOnlySet<string> MandatoryImmediate =
        AuditRecorder.MandatoryImmediateTypes.Select(t => EnumText.ToSnake(t.ToString())).ToHashSet(StringComparer.Ordinal);

    /// <summary>GET /admin/settings: mọi khoá, nhóm theo group_code (đối tượng: group_code → mảng SystemSetting).</summary>
    public async Task<JsonObject> ListGroupedAsync(CancellationToken cancellationToken)
    {
        RequireAny(SettingRules.ConfigPermissions);
        var settings = await db.Settings.AsNoTracking().OrderBy(s => s.GroupCode).ThenBy(s => s.Key).ToListAsync(cancellationToken);
        var history = await HistoryStateAsync(null, cancellationToken);
        var grouped = new JsonObject();
        foreach (var group in settings.GroupBy(s => s.GroupCode, StringComparer.Ordinal))
        {
            grouped[group.Key] = new JsonArray([.. group.Select(s => (JsonNode)View(s, history.GetValueOrDefault(s.Key)))]);
        }

        return grouped;
    }

    /// <summary>GET /admin/settings/{key}: một khoá kèm giới hạn giá trị; trả version cho ETag (If-Match của PUT).</summary>
    public async Task<(JsonObject Data, int Version)> GetAsync(string key, CancellationToken cancellationToken)
    {
        RequireAny(SettingRules.ConfigPermissions);
        var setting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == key, cancellationToken) ?? throw Errors.NotFound();
        var history = await HistoryStateAsync(key, cancellationToken);
        return (View(setting, history.GetValueOrDefault(key)), setting.Version);
    }

    /// <summary>GET /admin/settings/history: lịch sử thay đổi, mới nhất trước; lọc theo khoá nếu có.</summary>
    public async Task<PageResult> HistoryAsync(string? key, int page, int pageSize, CancellationToken cancellationToken)
    {
        RequireAny([.. SettingRules.ConfigPermissions, AuditRead]);
        var query = db.Context.Set<SystemSettingHistory>().AsNoTracking();
        if (key is not null)
        {
            query = query.Where(h => h.SettingKey == key);
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(h => h.Seq)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var keys = rows.Select(r => r.SettingKey).Distinct().ToList();
        var latest = await LatestRowsAsync(db.Context.Set<SystemSettingHistory>().AsNoTracking().Where(h => keys.Contains(h.SettingKey)), cancellationToken);
        return new PageResult([.. rows.Select(r => (JsonNode)HistoryView(r, IsPending(r, latest.GetValueOrDefault(r.SettingKey))))], total);
    }

    /// <summary>
    /// PUT /admin/settings/{key} (QT-S1–QT-S4). Kiểm quyền theo nhóm, is_editable, If-Match, kiểu và giới hạn giá trị, điều
    /// kiện lớp sổ cái; khoá cần lãnh đạo duyệt thì chỉ ghi đề nghị. Giá trị giống hiện hành và không có đề nghị chờ thì
    /// không ghi gì (không sinh dòng lịch sử rỗng).
    /// </summary>
    public async Task<(JsonObject Data, int Version)> UpdateAsync(string key, int ifMatch, JsonNode? value, string? changeNote, CancellationToken cancellationToken)
    {
        actor.RequireOfficerId();
        // docs/03 mục 2.8: khoá dòng system_setting trước khi đọc trạng thái lịch sử và ghi dòng mới, để đề nghị đang chờ và
        // thứ tự seq của khoá không bị hai lệnh đồng thời làm lệch.
        await using var transaction = await Tx.BeginAsync(db, cancellationToken);
        await db.LockSettingAsync(key, cancellationToken);
        var setting = await db.Settings.FirstOrDefaultAsync(s => s.Key == key, cancellationToken) ?? throw Errors.NotFound();
        actor.Require(SettingRules.PermissionFor(setting.GroupCode) ?? throw new GdddException(ErrorCodes.PermissionDenied));
        if (!setting.IsEditable)
        {
            // QT-S2: khoá không sửa qua API (ví dụ case_code_province_prefix).
            throw new GdddException(ErrorCodes.PermissionDenied, details: [Errors.Detail("key", "not_editable", key)]);
        }

        if (setting.Version != ifMatch)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion);
        }

        var note = changeNote?.Trim();
        if (note is null || note.Length < ChangeNoteMinLength)
        {
            throw Errors.Validation("change_note", note is null ? "required" : "min_length");
        }

        Validate(setting, value);
        var state = (await HistoryStateAsync(key, cancellationToken)).GetValueOrDefault(key);
        if (SettingRules.SameValue(setting.Value, value) && state?.Pending is null)
        {
            return (View(setting, state), setting.Version);
        }

        await EnsureLedgerReadyAsync(setting, value!, cancellationToken);
        var now = SettingRules.NextHistoryTime(time.GetUtcNow(), state?.Latest?.CreatedAt);
        var officerId = actor.RequireOfficerId();
        var proposal = setting.RequiresLeaderApproval;
        var history = new SystemSettingHistory
        {
            Id = Guid.CreateVersion7(now),
            SettingKey = setting.Key,
            OldValue = setting.Value,
            NewValue = value!.ToJsonString(),
            ChangeNote = note,
            ChangedByOfficerId = officerId,
            ChangedByLabel = actor.DisplayLabel,
            ChangeKind = proposal ? SettingChangeKinds.Proposed : SettingChangeKinds.Applied,
            EffectiveFrom = now,
            CreatedAt = now,
        };
        history.AuditLogId = await RecordAuditAsync(setting, history, proposal ? "setting.propose" : "setting.update",
            proposal ? "Đề nghị thay đổi cấu hình, chờ lãnh đạo đơn vị phê duyệt" : "Thay đổi cấu hình hệ thống", cancellationToken);
        db.Context.Add(history);
        if (!proposal)
        {
            Apply(setting, history, now);
        }

        await db.SaveAsync(cancellationToken);
        await Tx.CommitAsync(transaction, cancellationToken);
        return (View(setting, NextState(state, history)), setting.Version);
    }

    /// <summary>
    /// POST /admin/settings/{key}/approve (QT-S6–QT-S9): lãnh đạo đơn vị phê duyệt đề nghị đang chờ <paramref name="proposalId"/>.
    /// Người đề nghị không tự phê duyệt (403 PUBLISH_SELF_APPROVAL_FORBIDDEN; CSDL chặn thêm bằng trg_ssh_decision_ins). Kiểm
    /// lại giá trị và điều kiện lớp sổ cái tại thời điểm phê duyệt, ghi dòng approved, áp dụng giá trị, ghi kiểm toán kèm ghi
    /// mốc setting_change, phát setting.changed; đổi lớp primary thì phát thêm audit.ledger_primary_changed (QT-S2a).
    /// </summary>
    public async Task<(JsonObject Data, int Version)> ApprovePendingAsync(string key, Guid proposalId, string? decisionNote, CancellationToken cancellationToken)
    {
        var (approverId, note) = RequireDecider(decisionNote, required: false);
        // docs/03 mục 2.8: khoá dòng system_setting trước khi đọc trạng thái lịch sử và ghi dòng mới, để đề nghị đang chờ và
        // thứ tự seq của khoá không bị hai lệnh đồng thời làm lệch.
        await using var transaction = await Tx.BeginAsync(db, cancellationToken);
        await db.LockSettingAsync(key, cancellationToken);
        var setting = await db.Settings.FirstOrDefaultAsync(s => s.Key == key, cancellationToken) ?? throw Errors.NotFound();
        var (state, proposal) = await RequirePendingAsync(setting, proposalId, approverId, cancellationToken);
        var value = JsonNode.Parse(proposal.NewValue);
        Validate(setting, value);
        await EnsureLedgerReadyAsync(setting, value!, cancellationToken);
        var now = SettingRules.NextHistoryTime(time.GetUtcNow(), state.Latest?.CreatedAt);
        var history = new SystemSettingHistory
        {
            Id = Guid.CreateVersion7(now),
            SettingKey = setting.Key,
            OldValue = setting.Value,
            NewValue = proposal.NewValue,
            ChangeNote = proposal.ChangeNote,
            ChangedByOfficerId = proposal.ChangedByOfficerId,
            ChangedByLabel = proposal.ChangedByLabel,
            ApprovedByOfficerId = approverId,
            ChangeKind = SettingChangeKinds.Approved,
            ProposalId = proposal.Id,
            DecisionNote = note,
            EffectiveFrom = now,
            CreatedAt = now,
        };
        history.AuditLogId = await RecordAuditAsync(setting, history, "setting.approve", "Lãnh đạo đơn vị phê duyệt thay đổi cấu hình", cancellationToken);
        db.Context.Add(history);
        var fromNetwork = Text(setting.Value);
        Apply(setting, history, now);
        if (setting.Key == SettingRules.LedgerPrimaryKey)
        {
            OutboxWriter.Enqueue(db.Context, "audit.ledger_primary_changed", OutboxWriter.FormatAggregateId(history.Id), actor.ToEventActor(), actor.RequestId, now,
                new JsonObject
                {
                    ["from_network"] = fromNetwork,
                    ["to_network"] = Text(proposal.NewValue),
                    ["changed_by"] = (proposal.ChangedByOfficerId ?? approverId).ToString("D"),
                    ["effective_at"] = VietnamTime.ToUtcRfc3339(now),
                });
        }

        await db.SaveAsync(cancellationToken);
        await Tx.CommitAsync(transaction, cancellationToken);
        return (View(setting, NextState(state, history)), setting.Version);
    }

    /// <summary>
    /// POST /admin/settings/{key}/reject (QT-S6–QT-S9): lãnh đạo đơn vị từ chối đề nghị đang chờ, bắt buộc decision_note. Ghi
    /// dòng rejected, giá trị và version không đổi, ghi kiểm toán kèm ghi mốc setting_change. Không phát setting.changed.
    /// </summary>
    public async Task<(JsonObject Data, int Version)> RejectPendingAsync(string key, Guid proposalId, string? decisionNote, CancellationToken cancellationToken)
    {
        var (deciderId, note) = RequireDecider(decisionNote, required: true);
        // docs/03 mục 2.8: khoá dòng system_setting trước khi đọc trạng thái lịch sử và ghi dòng mới, để đề nghị đang chờ và
        // thứ tự seq của khoá không bị hai lệnh đồng thời làm lệch.
        await using var transaction = await Tx.BeginAsync(db, cancellationToken);
        await db.LockSettingAsync(key, cancellationToken);
        var setting = await db.Settings.FirstOrDefaultAsync(s => s.Key == key, cancellationToken) ?? throw Errors.NotFound();
        var (state, proposal) = await RequirePendingAsync(setting, proposalId, deciderId, cancellationToken);
        var now = SettingRules.NextHistoryTime(time.GetUtcNow(), state.Latest?.CreatedAt);
        var history = new SystemSettingHistory
        {
            Id = Guid.CreateVersion7(now),
            SettingKey = setting.Key,
            OldValue = setting.Value,
            NewValue = proposal.NewValue,
            ChangeNote = proposal.ChangeNote,
            ChangedByOfficerId = proposal.ChangedByOfficerId,
            ChangedByLabel = proposal.ChangedByLabel,
            RejectedByOfficerId = deciderId,
            ChangeKind = SettingChangeKinds.Rejected,
            ProposalId = proposal.Id,
            DecisionNote = note,
            EffectiveFrom = now,
            CreatedAt = now,
        };
        history.AuditLogId = await RecordAuditAsync(setting, history, "setting.reject", "Lãnh đạo đơn vị từ chối đề nghị thay đổi cấu hình", cancellationToken);
        db.Context.Add(history);
        await db.SaveAsync(cancellationToken);
        await Tx.CommitAsync(transaction, cancellationToken);
        return (View(setting, NextState(state, history)), setting.Version);
    }

    // Người quyết định: cán bộ có vai trò unit_leader (QT-S8); decision_note tối thiểu 10 ký tự khi có, bắt buộc khi từ chối.
    private (Guid OfficerId, string? Note) RequireDecider(string? decisionNote, bool required)
    {
        var officerId = actor.RequireOfficerId();
        if (!actor.HasRole(ApproverRole))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }

        var note = decisionNote?.Trim();
        if (string.IsNullOrEmpty(note))
        {
            return required ? throw Errors.Validation("decision_note", "required") : (officerId, null);
        }

        return note.Length < DecisionNoteMinLength ? throw Errors.Validation("decision_note", "min_length") : (officerId, note);
    }

    // proposal_id phải là đề nghị đang chờ của khoá (QT-S7: 409 not_pending); người đề nghị không tự quyết (QT-S8: 403).
    private async Task<(SettingHistoryState State, SystemSettingHistory Proposal)> RequirePendingAsync(
        SystemSetting setting, Guid proposalId, Guid deciderId, CancellationToken cancellationToken)
    {
        var state = (await HistoryStateAsync(setting.Key, cancellationToken)).GetValueOrDefault(setting.Key);
        if (state?.Pending is not { } pending || pending.Id != proposalId)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion, details: [Errors.Detail("proposal_id", "not_pending")]);
        }

        if (pending.ChangedByOfficerId == deciderId)
        {
            throw new GdddException(ErrorCodes.PublishSelfApprovalForbidden);
        }

        return (state, pending);
    }

    // Áp giá trị đã kiểm: đổi system_setting, phát setting.changed (catalog: aggregate system_setting_history).
    private void Apply(SystemSetting setting, SystemSettingHistory history, DateTimeOffset now)
    {
        setting.Value = history.NewValue;
        setting.Version++;
        setting.UpdatedAt = now;
        OutboxWriter.Enqueue(db.Context, "setting.changed", OutboxWriter.FormatAggregateId(history.Id), actor.ToEventActor(), actor.RequestId, now,
            new JsonObject
            {
                ["setting_key"] = setting.Key,
                ["old_value"] = history.OldValue is null ? null : JsonNode.Parse(history.OldValue),
                ["new_value"] = JsonNode.Parse(history.NewValue),
                ["changed_by_officer_id"] = history.ChangedByOfficerId?.ToString("D"),
            });
    }

    // QT-S4, QT-S9: nhật ký kiểm toán category = config_change, cùng giao dịch. Dòng applied, approved, rejected do cán bộ ghi
    // mang bản ghi ghi mốc setting_change (theo lô, hoặc tức thời nếu anchor_immediate có loại này); dòng proposed thì không.
    // Không có dữ liệu cá nhân trong details.
    private async Task<Guid> RecordAuditAsync(SystemSetting setting, SystemSettingHistory history, string actionCode, string actionLabel, CancellationToken cancellationToken)
    {
        var decision = history.ChangeKind != SettingChangeKinds.Proposed;
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        return AuditRecorder.Record(db.Context, new AuditEntry
        {
            Category = AuditCategory.ConfigChange,
            ActionCode = actionCode,
            ActionLabel = actionLabel,
            ActorRoleCode = actor.ActorRoleCode,
            TargetType = LedgerSourceTable,
            TargetId = history.Id,
            TargetLabel = setting.Key,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = AuditSource.ServiceName,
            IsSensitive = setting.GroupCode is "automation" or "security",
            Details = new JsonObject
            {
                ["setting_key"] = setting.Key,
                ["group_code"] = setting.GroupCode,
                ["change_kind"] = history.ChangeKind,
                ["proposal_id"] = history.ProposalId?.ToString("D"),
                ["old_value"] = history.OldValue is null ? null : Parse(history.OldValue),
                ["new_value"] = Parse(history.NewValue),
                ["change_note"] = history.ChangeNote,
                ["decision_note"] = history.DecisionNote,
                ["pending_leader_approval"] = !decision,
            },
            LedgerRecord = decision ? new LedgerRecord(SettingLedgerType, history.Id, LedgerSourceTable, RecordHash.Of(LedgerCanonical(history))) : null,
        }, actor.ToEventActor(), actor.RequestId, history.CreatedAt, settings.AnchorImmediate);
    }

    /// <summary>
    /// Bản ghi đưa vào record_hash của setting_change (QT-S9): đúng các cột của dòng system_setting_history, không có dữ liệu
    /// cá nhân ngoài mã cán bộ.
    /// </summary>
    public static JsonObject LedgerCanonical(SystemSettingHistory h)
    {
        ArgumentNullException.ThrowIfNull(h);
        return new JsonObject
        {
            ["id"] = h.Id.ToString("D"),
            ["setting_key"] = h.SettingKey,
            ["change_kind"] = h.ChangeKind,
            ["proposal_id"] = h.ProposalId?.ToString("D"),
            ["old_value"] = h.OldValue is null ? null : Parse(h.OldValue),
            ["new_value"] = Parse(h.NewValue),
            ["change_note"] = h.ChangeNote,
            ["decision_note"] = h.DecisionNote,
            ["changed_by_officer_id"] = h.ChangedByOfficerId?.ToString("D"),
            ["approved_by_officer_id"] = h.ApprovedByOfficerId?.ToString("D"),
            ["rejected_by_officer_id"] = h.RejectedByOfficerId?.ToString("D"),
            ["effective_from"] = VietnamTime.ToUtcRfc3339(h.EffectiveFrom),
        };
    }

    private static void Validate(SystemSetting setting, JsonNode? value)
    {
        var issues = SettingRules.Validate(setting, value, MandatoryImmediate);
        if (issues.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [.. issues.Select(i => Errors.Detail(i.Field, i.Issue))]);
        }
    }

    /// <summary>
    /// Điều kiện lớp sổ cái (QT-S2a–QT-S2c). Lớp primary và lớp ghi kép không trùng nhau (so với giá trị đang áp dụng của
    /// khoá kia). Đổi lớp primary: lớp đích phải healthy và pending_count = 0; NDAChain chưa kết nối thì không nhận. Không đọc
    /// được trạng thái lớp đích thì không xác nhận được điều kiện nên từ chối. Lớp cũ chuyển archive và vẫn ghi do
    /// blockchain-service thực hiện khi áp cấu hình (QT-S2a); không có giá trị nào nghĩa là ngừng ghi.
    /// </summary>
    private async Task EnsureLedgerReadyAsync(SystemSetting setting, JsonNode value, CancellationToken cancellationToken)
    {
        if (setting.Key is not (SettingRules.LedgerPrimaryKey or SettingRules.LedgerSecondaryKey))
        {
            return;
        }

        var target = value.GetValue<string>();
        var other = setting.Key == SettingRules.LedgerPrimaryKey ? SettingRules.LedgerSecondaryKey : SettingRules.LedgerPrimaryKey;
        var otherValue = await db.Settings.AsNoTracking().Where(s => s.Key == other).Select(s => s.Value).FirstOrDefaultAsync(cancellationToken);
        if (otherValue is not null && Text(otherValue) == target && target != SettingRules.NoSecondary)
        {
            throw NotReady(setting.Key == SettingRules.LedgerPrimaryKey ? "same_as_secondary" : "same_as_primary");
        }

        if (setting.Key != SettingRules.LedgerPrimaryKey)
        {
            return;
        }

        var status = await ledger.GetAsync(target, cancellationToken);
        if (target == SettingRules.NdaChain && (status is null || status.Status == "not_connected"))
        {
            throw NotReady("target_not_connected");
        }

        if (status is null)
        {
            throw NotReady("ledger_status_unavailable");
        }

        if (status.Status != "healthy")
        {
            throw NotReady("target_not_healthy");
        }

        if (status.PendingCount > 0)
        {
            throw NotReady("target_has_pending_records");
        }

        static GdddException NotReady(string issue) => new(ErrorCodes.LedgerCutoverNotReady, details: [Errors.Detail("value", issue)]);
    }

    private void RequireAny(IReadOnlyList<string> permissions)
    {
        actor.RequireOfficerId();
        actor.Require(permissions.FirstOrDefault(actor.Has) ?? throw new GdddException(ErrorCodes.PermissionDenied));
    }

    // Trạng thái lịch sử của mỗi khoá (hoặc một khoá): dòng mới nhất và dòng áp dụng (applied, approved) mới nhất.
    private async Task<Dictionary<string, SettingHistoryState>> HistoryStateAsync(string? key, CancellationToken cancellationToken)
    {
        var query = db.Context.Set<SystemSettingHistory>().AsNoTracking();
        if (key is not null)
        {
            query = query.Where(h => h.SettingKey == key);
        }

        var latest = await LatestRowsAsync(query, cancellationToken);
        var effective = await LatestRowsAsync(
            query.Where(h => h.ChangeKind == SettingChangeKinds.Applied || h.ChangeKind == SettingChangeKinds.Approved), cancellationToken);
        return latest.ToDictionary(
            p => p.Key,
            p => new SettingHistoryState(p.Value.ChangeKind == SettingChangeKinds.Proposed ? p.Value : null, effective.GetValueOrDefault(p.Key), p.Value),
            StringComparer.Ordinal);
    }

    private static async Task<Dictionary<string, SystemSettingHistory>> LatestRowsAsync(IQueryable<SystemSettingHistory> query, CancellationToken cancellationToken)
    {
        var rows = await query.GroupBy(h => h.SettingKey)
            .Select(g => g.OrderByDescending(h => h.Seq).First())
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.SettingKey, StringComparer.Ordinal);
    }

    // Trạng thái sau khi ghi thêm một dòng (không đọc lại CSDL).
    private static SettingHistoryState NextState(SettingHistoryState? before, SystemSettingHistory added) => added.ChangeKind switch
    {
        SettingChangeKinds.Proposed => new SettingHistoryState(added, before?.Effective, added),
        SettingChangeKinds.Rejected => new SettingHistoryState(null, before?.Effective, added),
        _ => new SettingHistoryState(null, added, added),
    };

    /// <summary>
    /// Đề nghị còn chờ (QT-S7, transaction V012): dòng proposed là dòng mới nhất của khoá. Đề nghị mới thay đề nghị cũ; dòng
    /// approved, rejected, applied ghi sau đề nghị làm nó hết chờ.
    /// </summary>
    private static bool IsPending(SystemSettingHistory row, SystemSettingHistory? latestOfKey) =>
        row.ChangeKind == SettingChangeKinds.Proposed && latestOfKey?.Id == row.Id;

    private static JsonObject View(SystemSetting s, SettingHistoryState? state)
    {
        var pending = state?.Pending;
        return new JsonObject
        {
            ["key"] = s.Key,
            ["value"] = Parse(s.Value),
            ["value_type"] = s.ValueType,
            ["group_code"] = s.GroupCode,
            ["name"] = s.Name,
            ["description"] = s.Description,
            ["unit"] = s.Unit,
            ["min_value"] = Json.Number(s.MinValue),
            ["max_value"] = Json.Number(s.MaxValue),
            ["requires_leader_approval"] = s.RequiresLeaderApproval,
            ["is_editable"] = s.IsEditable,
            ["effective_from"] = state?.Effective is { } effective ? Json.Time(effective.EffectiveFrom) : null,
            ["version"] = s.Version,
            // QT-S6: đề nghị đang chờ lãnh đạo duyệt; giao diện không hiển thị như đã áp dụng.
            ["pending_change"] = pending is null ? null : new JsonObject
            {
                ["proposal_id"] = pending.Id.ToString("D"),
                ["new_value"] = Parse(pending.NewValue),
                ["change_note"] = pending.ChangeNote,
                ["proposed_by_officer_id"] = pending.ChangedByOfficerId?.ToString("D"),
                ["proposed_by_label"] = pending.ChangedByLabel,
                ["proposed_at"] = Json.Time(pending.CreatedAt),
            },
        };
    }

    private static JsonObject HistoryView(SystemSettingHistory h, bool pending) => new()
    {
        ["id"] = h.Id.ToString("D"),
        ["setting_key"] = h.SettingKey,
        ["change_kind"] = h.ChangeKind,
        ["proposal_id"] = h.ProposalId?.ToString("D"),
        ["old_value"] = h.OldValue is null ? null : Parse(h.OldValue),
        ["new_value"] = Parse(h.NewValue),
        ["change_note"] = h.ChangeNote,
        ["decision_note"] = h.DecisionNote,
        ["changed_by_officer_id"] = h.ChangedByOfficerId?.ToString("D"),
        ["changed_by_label"] = h.ChangedByLabel,
        ["approved_by_officer_id"] = h.ApprovedByOfficerId?.ToString("D"),
        ["rejected_by_officer_id"] = h.RejectedByOfficerId?.ToString("D"),
        // null với proposed và rejected: không có giá trị nào được áp dụng.
        ["effective_from"] = h.ChangeKind is SettingChangeKinds.Applied or SettingChangeKinds.Approved ? Json.Time(h.EffectiveFrom) : null,
        ["pending"] = pending,
        ["audit_log_id"] = h.AuditLogId?.ToString("D"),
        ["created_at"] = Json.Time(h.CreatedAt),
    };

    private static JsonNode? Parse(string json)
    {
        try
        {
            return JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(string json) => Parse(json) is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}

/// <summary>
/// Đề nghị đang chờ (nếu có), dòng áp dụng mới nhất và dòng mới nhất (mọi change_kind) của một khoá; dòng mới nhất cho mốc
/// created_at tối thiểu của dòng ghi kế tiếp (<see cref="SettingRules.NextHistoryTime"/>).
/// </summary>
internal sealed record SettingHistoryState(SystemSettingHistory? Pending, SystemSettingHistory? Effective, SystemSettingHistory? Latest);
