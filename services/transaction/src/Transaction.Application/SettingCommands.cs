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
/// Khoá requires_leader_approval = true (QT-S3) chỉ ghi đề nghị (dòng lịch sử chờ phê duyệt), giá trị chưa đổi; lãnh đạo
/// đơn vị phê duyệt qua <see cref="ApprovePendingAsync"/>. Hợp đồng chưa có đường REST cho bước phê duyệt và lịch sử chưa
/// có cột trạng thái: xem "Cần sửa hợp đồng" của báo cáo T4.5.
/// </summary>
public sealed class SettingCommands(ITransactionDb db, ActorContext actor, TimeProvider time, ILedgerStatusSource ledger)
{
    /// <summary>Độ dài tối thiểu của change_note (contracts/openapi: minLength 10).</summary>
    public const int ChangeNoteMinLength = 10;

    /// <summary>Mã quyền đọc lịch sử cho lãnh đạo đơn vị (docs/04 mục 3.15: admin, leader).</summary>
    public const string AuditRead = "audit.read";

    /// <summary>
    /// Vai trò phê duyệt thay đổi cấu hình (QT-S3, docs/06 mục 2.5 "cơ chế phê duyệt cấu hình chung, không qua mã quyền
    /// riêng"). CẦN CHỐT: T4.5-SETTING-APPROVAL-ROLE — chưa có mã quyền phê duyệt cấu hình; dùng vai trò unit_leader.
    /// </summary>
    public const string ApproverRole = "unit_leader";

    /// <summary>
    /// Tập tối thiểu của anchor_immediate dạng chuỗi enum ledger_record_type: Gddd.Outbox.AuditRecorder.MandatoryImmediateTypes
    /// cộng privacy_request_decision mà trigger guard_system_setting giữ từ transaction V011 (task T4.C1). Thư viện chưa có
    /// loại này (V011 ghi "cập nhật ở task sau"): Cần sửa hợp đồng, báo cáo T4.5. Thêm vào đây chỉ để API báo
    /// VALIDATION_FAILED thay vì lỗi ràng buộc CSDL; không bớt được loại nào.
    /// </summary>
    public static readonly IReadOnlySet<string> MandatoryImmediate =
        AuditRecorder.MandatoryImmediateTypes.Select(t => EnumText.ToSnake(t.ToString()))
            .Append("privacy_request_decision").ToHashSet(StringComparer.Ordinal);

    /// <summary>GET /admin/settings: mọi khoá, nhóm theo group_code (đối tượng: group_code → mảng SystemSetting).</summary>
    public async Task<JsonObject> ListGroupedAsync(CancellationToken cancellationToken)
    {
        RequireAny(SettingRules.ConfigPermissions);
        var settings = await db.Settings.AsNoTracking().OrderBy(s => s.GroupCode).ThenBy(s => s.Key).ToListAsync(cancellationToken);
        var history = await LatestHistoryAsync(null, cancellationToken);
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
        var history = await LatestHistoryAsync(key, cancellationToken);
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
        var rows = await query.OrderByDescending(h => h.CreatedAt).ThenByDescending(h => h.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var keys = rows.Select(r => r.SettingKey).Distinct().ToList();
        var approval = await db.Settings.AsNoTracking().Where(s => keys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, s => s.RequiresLeaderApproval, cancellationToken);
        var latest = await LatestHistoryAsync(null, cancellationToken);
        return new PageResult([.. rows.Select(r =>
        {
            var proposal = IsProposal(r, approval.GetValueOrDefault(r.SettingKey));
            return (JsonNode)HistoryView(r, proposal, proposal && latest.GetValueOrDefault(r.SettingKey)?.Id == r.Id);
        })], total);
    }

    /// <summary>
    /// PUT /admin/settings/{key} (QT-S1–QT-S4). Kiểm quyền theo nhóm, is_editable, If-Match, kiểu và giới hạn giá trị, điều
    /// kiện lớp sổ cái; khoá cần lãnh đạo duyệt thì chỉ ghi đề nghị. Giá trị giống hiện hành và không có đề nghị chờ thì
    /// không ghi gì (không sinh dòng lịch sử rỗng).
    /// </summary>
    public async Task<(JsonObject Data, int Version)> UpdateAsync(string key, int ifMatch, JsonNode? value, string? changeNote, CancellationToken cancellationToken)
    {
        actor.RequireOfficerId();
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
        var latest = (await LatestHistoryAsync(key, cancellationToken)).GetValueOrDefault(key);
        var pending = latest is not null && IsProposal(latest, setting.RequiresLeaderApproval);
        if (SettingRules.SameValue(setting.Value, value) && !pending)
        {
            return (View(setting, latest), setting.Version);
        }

        await EnsureLedgerReadyAsync(setting, value!, cancellationToken);
        var now = time.GetUtcNow();
        var officerId = actor.RequireOfficerId();
        var historyId = Guid.CreateVersion7();
        var newValue = value!.ToJsonString();
        var proposal = setting.RequiresLeaderApproval;
        var auditId = RecordAudit(setting, historyId, proposal ? "setting.propose" : "setting.update",
            proposal ? "Đề nghị thay đổi cấu hình, chờ lãnh đạo đơn vị phê duyệt" : "Thay đổi cấu hình hệ thống",
            setting.Value, newValue, note, proposal, now);
        var history = new SystemSettingHistory
        {
            Id = historyId,
            SettingKey = setting.Key,
            OldValue = setting.Value,
            NewValue = newValue,
            ChangeNote = note,
            ChangedByOfficerId = officerId,
            ChangedByLabel = actor.DisplayLabel,
            ApprovedByOfficerId = null,
            EffectiveFrom = now,
            AuditLogId = auditId,
            CreatedAt = now,
        };
        db.Context.Add(history);
        if (!proposal)
        {
            Apply(setting, history, now);
        }

        await db.SaveAsync(cancellationToken);
        return (View(setting, history), setting.Version);
    }

    /// <summary>
    /// Lãnh đạo đơn vị phê duyệt đề nghị đang chờ của <paramref name="key"/> (QT-S3; docs/06 mục 2.5: người đề nghị và người
    /// phê duyệt là hai người). Kiểm lại giá trị và điều kiện lớp sổ cái tại thời điểm phê duyệt, áp dụng giá trị, ghi một
    /// dòng lịch sử mới (bảng chỉ INSERT) mang approved_by_officer_id, ghi kiểm toán, phát setting.changed; đổi lớp primary
    /// thì phát thêm audit.ledger_primary_changed (QT-S2a). Chưa có đường REST: Cần sửa hợp đồng (báo cáo T4.5).
    /// </summary>
    public async Task<JsonObject> ApprovePendingAsync(string key, Guid proposalId, CancellationToken cancellationToken)
    {
        var approverId = actor.RequireOfficerId();
        if (!actor.HasRole(ApproverRole))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }

        var setting = await db.Settings.FirstOrDefaultAsync(s => s.Key == key, cancellationToken) ?? throw Errors.NotFound();
        var latest = (await LatestHistoryAsync(key, cancellationToken)).GetValueOrDefault(key);
        if (latest is null || latest.Id != proposalId || !IsProposal(latest, setting.RequiresLeaderApproval))
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion, details: [Errors.Detail("proposal_id", "not_pending")]);
        }

        if (latest.ChangedByOfficerId == approverId)
        {
            throw new GdddException(ErrorCodes.PublishSelfApprovalForbidden);
        }

        var value = JsonNode.Parse(latest.NewValue);
        Validate(setting, value);
        await EnsureLedgerReadyAsync(setting, value!, cancellationToken);
        var now = time.GetUtcNow();
        var historyId = Guid.CreateVersion7();
        var auditId = RecordAudit(setting, historyId, "setting.approve", "Lãnh đạo đơn vị phê duyệt thay đổi cấu hình",
            setting.Value, latest.NewValue, latest.ChangeNote, false, now);
        var history = new SystemSettingHistory
        {
            Id = historyId,
            SettingKey = setting.Key,
            OldValue = setting.Value,
            NewValue = latest.NewValue,
            ChangeNote = latest.ChangeNote,
            ChangedByOfficerId = latest.ChangedByOfficerId,
            ChangedByLabel = latest.ChangedByLabel,
            ApprovedByOfficerId = approverId,
            EffectiveFrom = now,
            AuditLogId = auditId,
            CreatedAt = now,
        };
        db.Context.Add(history);
        var fromNetwork = Text(setting.Value);
        Apply(setting, history, now);
        if (setting.Key == SettingRules.LedgerPrimaryKey)
        {
            OutboxWriter.Enqueue(db.Context, "audit.ledger_primary_changed", OutboxWriter.FormatAggregateId(historyId), actor.ToEventActor(), actor.RequestId, now,
                new JsonObject
                {
                    ["from_network"] = fromNetwork,
                    ["to_network"] = Text(latest.NewValue),
                    ["changed_by"] = (latest.ChangedByOfficerId ?? approverId).ToString("D"),
                    ["effective_at"] = VietnamTime.ToUtcRfc3339(now),
                });
        }

        await db.SaveAsync(cancellationToken);
        return View(setting, history);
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

    // QT-S4: nhật ký kiểm toán category = config_change, cùng giao dịch. Không có dữ liệu cá nhân trong details.
    // CẦN CHỐT: T4.5-CONFIG-LEDGER-RECORD — enum ledger_record_type (danh sách đóng, docs/09 mục 9.6) không có loại cho
    // thay đổi cấu hình, nên dòng này vào nhật ký kiểm toán (chuỗi băm của audit_log) nhưng không mang ledger_record.
    private Guid RecordAudit(SystemSetting setting, Guid historyId, string actionCode, string actionLabel, string? oldValue, string newValue, string? note, bool pending, DateTimeOffset now) =>
        AuditRecorder.Record(db.Context, new AuditEntry
        {
            Category = AuditCategory.ConfigChange,
            ActionCode = actionCode,
            ActionLabel = actionLabel,
            ActorRoleCode = actor.ActorRoleCode,
            TargetType = "system_setting_history",
            TargetId = historyId,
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
                ["old_value"] = oldValue is null ? null : JsonNode.Parse(oldValue),
                ["new_value"] = JsonNode.Parse(newValue),
                ["change_note"] = note,
                ["pending_leader_approval"] = pending,
            },
        }, actor.ToEventActor(), actor.RequestId, now);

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

    // Dòng lịch sử mới nhất của mỗi khoá (hoặc một khoá).
    private async Task<Dictionary<string, SystemSettingHistory>> LatestHistoryAsync(string? key, CancellationToken cancellationToken)
    {
        var query = db.Context.Set<SystemSettingHistory>().AsNoTracking();
        if (key is not null)
        {
            query = query.Where(h => h.SettingKey == key);
        }

        var rows = await query.GroupBy(h => h.SettingKey)
            .Select(g => g.OrderByDescending(h => h.CreatedAt).ThenByDescending(h => h.Id).First())
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.SettingKey, StringComparer.Ordinal);
    }

    /// <summary>
    /// Dòng đề nghị chờ phê duyệt: khoá cần lãnh đạo duyệt, do cán bộ đề nghị, chưa có người duyệt. Bảng lịch sử chỉ INSERT
    /// và chưa có cột trạng thái: đề nghị còn chờ khi nó là dòng mới nhất của khoá (phê duyệt ghi dòng mới).
    /// </summary>
    private static bool IsProposal(SystemSettingHistory row, bool requiresApproval) =>
        requiresApproval && row.ChangedByOfficerId is not null && row.ApprovedByOfficerId is null;

    private static JsonObject View(SystemSetting s, SystemSettingHistory? latest)
    {
        var pending = latest is not null && IsProposal(latest, s.RequiresLeaderApproval);
        var node = new JsonObject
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
            ["effective_from"] = latest is not null && !pending ? Json.Time(latest.EffectiveFrom) : null,
            ["version"] = s.Version,
        };
        if (pending)
        {
            // Ngoài hợp đồng (Cần sửa hợp đồng, báo cáo T4.5): đề nghị chờ phê duyệt, giao diện không hiển thị như đã áp dụng.
            node["pending_change"] = new JsonObject
            {
                ["proposal_id"] = latest!.Id.ToString("D"),
                ["new_value"] = Parse(latest.NewValue),
                ["change_note"] = latest.ChangeNote,
                ["proposed_by_officer_id"] = latest.ChangedByOfficerId?.ToString("D"),
                ["proposed_by_label"] = latest.ChangedByLabel,
                ["proposed_at"] = Json.Time(latest.CreatedAt),
            };
        }

        return node;
    }

    private static JsonObject HistoryView(SystemSettingHistory h, bool proposal, bool pending) => new()
    {
        ["id"] = h.Id.ToString("D"),
        ["setting_key"] = h.SettingKey,
        ["old_value"] = h.OldValue is null ? null : Parse(h.OldValue),
        ["new_value"] = Parse(h.NewValue),
        ["change_note"] = h.ChangeNote,
        ["changed_by_officer_id"] = h.ChangedByOfficerId?.ToString("D"),
        ["changed_by_label"] = h.ChangedByLabel,
        ["approved_by_officer_id"] = h.ApprovedByOfficerId?.ToString("D"),
        ["effective_from"] = proposal ? null : Json.Time(h.EffectiveFrom),
        ["created_at"] = Json.Time(h.CreatedAt),
        ["audit_log_id"] = h.AuditLogId?.ToString("D"),
        ["kind"] = proposal ? "proposal" : "applied",
        ["pending"] = pending,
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
