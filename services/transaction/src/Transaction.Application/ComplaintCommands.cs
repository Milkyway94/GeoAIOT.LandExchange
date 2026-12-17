using System.Globalization;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Time;
using Microsoft.EntityFrameworkCore;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>Thân POST /complaints (ComplaintCreateRequest).</summary>
public sealed record ComplaintCreateInput(ComplaintType Type, Guid? CaseId, string? Title, string? Content, bool DeclarationConfirmed);

/// <summary>Thân POST /complaints/{id}/appeal (khiếu nại lần hai).</summary>
public sealed record ComplaintAppealInput(string? Title, string? Content, bool DeclarationConfirmed);

/// <summary>Thân POST /admin/complaints/{id}/assign.</summary>
public sealed record ComplaintAssignInput(string? AssignedUnit, Guid? AssignedOfficerId, string? Note);

/// <summary>Thân POST /admin/complaints/{id}/responses.</summary>
public sealed record ComplaintRespondInput(string? Content, string? LegalBasis, string? Conclusion, string? ResponseNo, string? DocumentKey, string? RespondedByUnit, bool IsFinal);

/// <summary>Bộ lọc GET /admin/complaints.</summary>
public sealed record ComplaintFilter(IReadOnlyList<ComplaintType> Types, IReadOnlyList<ComplaintStatus> Statuses, bool? Overdue);

/// <summary>
/// Phản ánh, kiến nghị, khiếu nại, tố cáo (docs/01 mục 11, BR-070–BR-076; docs/04 mục 3.11, QT-K1–QT-K5; task T4.5).
/// Sàn tiếp nhận, chuyển đơn vị giải trình và lưu văn bản trả lời của cơ quan có thẩm quyền; sàn không phán quyết tranh
/// chấp hợp đồng giữa các bên (ràng buộc 5): văn bản trả lời là của đơn vị, kết luận chỉ là một trong năm giá trị
/// chk_response_conclusion, không có chức năng nào giải quyết tranh chấp giữa người mua và người bán.
/// Phạm vi dữ liệu ở tầng truy vấn (ràng buộc 10): cán bộ chỉ thấy khiếu nại của hồ sơ trong phạm vi (lọc qua db.Cases
/// mang bộ lọc địa bàn), khiếu nại không gắn hồ sơ chỉ phạm vi toàn thành phố; lớp 2 là p_complaint_officer. Quản trị hệ
/// thống không đọc được (ràng buộc 9): Complaint là ICaseContent và hệ thống không cấp complaint.handle cho system_admin.
/// Danh tính người tố cáo (QT-K3, BR-072): reporter_citizen_id chỉ ra khỏi CSDL qua phép chiếu có điều kiện theo quyền
/// complaint.view_protected; mỗi lần trả danh tính được bảo vệ ghi một dòng nhật ký kiểm toán data_access.
/// </summary>
public sealed class ComplaintCommands(
    ITransactionDb db,
    ActorContext actor,
    CaseStore store,
    TimeProvider time,
    IOfficerDirectory officers)
{
    /// <summary>Quyền xử lý (docs/06: tiếp nhận, thẩm định, lãnh đạo đơn vị).</summary>
    public const string Handle = "complaint.handle";

    /// <summary>Quyền xem danh tính được bảo vệ (docs/06: lãnh đạo đơn vị).</summary>
    public const string ViewProtected = "complaint.view_protected";

    /// <summary>Vai trò được chuyển đơn vị giải trình (docs/04 mục 3.11: leader).</summary>
    public const string LeaderRole = "unit_leader";

    /// <summary>Vai trò được trả lời (docs/04 mục 3.11: verif, leader).</summary>
    public static readonly IReadOnlyList<string> ResponderRoles = ["verification_officer", LeaderRole];

    /// <summary>Loại bản ghi ghi mốc của văn bản trả lời cuối cùng (ledger_record_type complaint_response, blockchain V008).</summary>
    public const LedgerRecordType ResponseLedgerType = LedgerRecordType.ComplaintResponse;

    /// <summary>Độ dài tối đa của tiêu đề và đơn vị (giới hạn phòng thủ, không thuộc hợp đồng).</summary>
    private const int MaxShortText = 500;

    /// <summary>Độ dài tối đa của nội dung (giới hạn phòng thủ, không thuộc hợp đồng).</summary>
    private const int MaxLongText = 20_000;

    // ---------------------------------------------------------------- Công dân

    /// <summary>
    /// POST /complaints (QT-K1–QT-K5). Hạn trả lời do server tính theo ngày lịch (BR-073) từ khoá cấu hình theo loại.
    /// Khiếu nại về một hồ sơ bị từ chối: quyết định bị khiếu nại là dòng case_state_history chuyển sang rejected gần nhất,
    /// hạn khiếu nại là appeal_window_days kể từ quyết định. Gửi quá hạn vẫn nhận (BR-074 thắng QT-K2, task T4.C2): phản hồi
    /// có filed_after_deadline = true và văn bản chuyển bộ phận xem xét như mọi văn bản; không trả 422. CẦN CHỐT: CC-232
    /// (thời hiệu khiếu nại).
    /// </summary>
    public async Task<Complaint> CitizenCreateAsync(ComplaintCreateInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var citizenId = actor.RequireCitizenId();
        var (title, content) = ValidateText(input.Title, input.Content, input.DeclarationConfirmed);
        TransactionCase? c = null;
        CaseStateHistory? decision = null;
        if (input.CaseId is { } caseId)
        {
            c = await store.CitizenVisible(citizenId).AsNoTracking().FirstOrDefaultAsync(x => x.Id == caseId, cancellationToken)
                ?? throw new GdddException(ErrorCodes.ValidationFailed, details: [Errors.Detail("case_id", "not_found")]);
            if (input.Type == ComplaintType.Appeal)
            {
                decision = await LatestRejectionAsync(c.Id, cancellationToken);
            }
        }

        var now = time.GetUtcNow();
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        DateTimeOffset? appealDeadline = null;
        if (decision is not null)
        {
            appealDeadline = ComplaintRules.EndOfDayAfter(decision.OccurredAt, settings.AppealWindowDays, VietnamTime.Zone);
        }

        var complaint = new Complaint
        {
            Id = Guid.CreateVersion7(),
            ComplaintType = input.Type,
            CaseId = c?.Id,
            ReporterCitizenId = citizenId,
            IsIdentityProtected = input.Type == ComplaintType.Denunciation,
            Title = title,
            Content = content,
            DeclarationConfirmed = true,
            AppealRound = 1,
            RelatedDecisionStateHistoryId = decision?.Id,
            AppealDeadlineAt = appealDeadline,
        };
        await SubmitAsync(complaint, c, now, cancellationToken);
        return complaint;
    }

    /// <summary>
    /// POST /complaints/{id}/appeal: khiếu nại lần hai (docs/01 mục 11: không đồng ý kết quả thì khiếu nại lần hai hoặc
    /// khởi kiện hành chính). Chỉ trên khiếu nại lần một đã có văn bản trả lời cuối cùng; tạo văn bản mới appeal_round = 2
    /// cùng hồ sơ và quyết định, văn bản lần một chuyển closed. Hạn là appeal_window_days kể từ ngày trả lời; gửi quá hạn vẫn
    /// nhận, filed_after_deadline = true (BR-074). CẦN CHỐT: T4.5-APPEAL-ROUND2-WINDOW, CC-232.
    /// </summary>
    public async Task<Complaint> CitizenAppealAsync(Guid id, ComplaintAppealInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var citizenId = actor.RequireCitizenId();
        var first = await db.Context.Set<Complaint>().IgnoreQueryFilters()
            .FirstOrDefaultAsync(k => k.Id == id && k.ReporterCitizenId == citizenId, cancellationToken) ?? throw Errors.NotFound();
        if (first.ComplaintType != ComplaintType.Appeal || first.AppealRound != 1 || first.Status != ComplaintStatus.Answered || first.AnsweredAt is null)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [Errors.Detail("status", "not_appealable", EnumText.Of(first.Status))]);
        }

        var (title, content) = ValidateText(input.Title ?? "Khiếu nại lần hai: " + first.Title, input.Content, input.DeclarationConfirmed);
        var now = time.GetUtcNow();
        var settings = await CaseSettings.LoadAsync(db, cancellationToken);
        var deadline = ComplaintRules.EndOfDayAfter(first.AnsweredAt.Value, settings.AppealWindowDays, VietnamTime.Zone);

        TransactionCase? c = first.CaseId is { } caseId
            ? await store.CitizenVisible(citizenId).AsNoTracking().FirstOrDefaultAsync(x => x.Id == caseId, cancellationToken)
            : null;
        first.Status = ComplaintStatus.Closed;
        first.ClosedAt = now;
        first.UpdatedAt = now;
        first.Version++;
        var second = new Complaint
        {
            Id = Guid.CreateVersion7(),
            ComplaintType = ComplaintType.Appeal,
            CaseId = first.CaseId,
            ReporterCitizenId = citizenId,
            IsIdentityProtected = first.IsIdentityProtected,
            Title = title,
            Content = content,
            DeclarationConfirmed = true,
            AppealRound = 2,
            RelatedDecisionStateHistoryId = first.RelatedDecisionStateHistoryId,
            AppealDeadlineAt = deadline,
        };
        await SubmitAsync(second, c, now, cancellationToken);
        return second;
    }

    /// <summary>GET /complaints: văn bản công dân đã gửi, mới nhất trước.</summary>
    public async Task<PageResult> CitizenListAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var citizenId = actor.RequireCitizenId();
        var query = db.Context.Set<Complaint>().IgnoreQueryFilters().AsNoTracking().Where(k => k.ReporterCitizenId == citizenId);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(k => k.CreatedAt).ThenByDescending(k => k.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new PageResult([.. await ViewsAsync(rows, officerView: false, cancellationToken)], total);
    }

    /// <summary>GET /complaints/{id}: chi tiết kèm văn bản trả lời; văn bản của người khác là NOT_FOUND.</summary>
    public async Task<JsonObject> CitizenGetAsync(Guid id, CancellationToken cancellationToken)
    {
        var citizenId = actor.RequireCitizenId();
        var row = await db.Context.Set<Complaint>().IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(k => k.Id == id && k.ReporterCitizenId == citizenId, cancellationToken) ?? throw Errors.NotFound();
        return (await ViewsAsync([row], officerView: false, cancellationToken))[0];
    }

    /// <summary>Dạng trả về của một văn bản vừa gửi (201).</summary>
    public async Task<JsonObject> ViewAsync(Complaint complaint, CancellationToken cancellationToken) =>
        (await ViewsAsync([complaint], officerView: actor.Kind == ActorKind.Officer, cancellationToken))[0];

    // ---------------------------------------------------------------- Cán bộ

    /// <summary>
    /// GET /admin/complaints: danh sách trong phạm vi, lọc theo loại, trạng thái và quá hạn, hạn gần nhất trước.
    /// CẦN CHỐT: T4.5-COMPLAINT-LIST-ASSIGNEE — cán bộ không phải lãnh đạo có chỉ thấy văn bản giao cho mình hay không;
    /// hiện thực: mọi người có complaint.handle thấy mọi văn bản trong phạm vi địa bàn.
    /// </summary>
    public async Task<PageResult> OfficerListAsync(ComplaintFilter filter, int page, int pageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        actor.Require(Handle);
        var now = time.GetUtcNow();
        var query = OfficerScoped();
        if (filter.Types.Count > 0)
        {
            query = query.Where(k => filter.Types.Contains(k.ComplaintType));
        }

        if (filter.Statuses.Count > 0)
        {
            query = query.Where(k => filter.Statuses.Contains(k.Status));
        }

        if (filter.Overdue is { } overdue)
        {
            var waiting = new[] { ComplaintStatus.Submitted, ComplaintStatus.Processing };
            query = overdue
                ? query.Where(k => waiting.Contains(k.Status) && k.DueAt != null && k.DueAt < now)
                : query.Where(k => !(waiting.Contains(k.Status) && k.DueAt != null && k.DueAt < now));
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await Project(query.OrderBy(k => k.DueAt == null).ThenBy(k => k.DueAt).ThenBy(k => k.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)).ToListAsync(cancellationToken);
        var views = await ViewsAsync(rows, officerView: true, cancellationToken);
        RecordIdentityAccess(rows, now);
        await db.SaveAsync(cancellationToken);
        return new PageResult([.. views], total, ScopeFiltered: !db.DataScope.IsCityWide);
    }

    /// <summary>
    /// POST /admin/complaints/{id}/assign: lãnh đạo đơn vị chuyển đơn vị giải trình và (tuỳ chọn) cán bộ giải quyết.
    /// BR-071: người giải quyết khiếu nại không được là người đã ra quyết định bị khiếu nại.
    /// </summary>
    public async Task<JsonObject> AssignAsync(Guid id, ComplaintAssignInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        actor.Require(Handle);
        RequireRole([LeaderRole]);
        var unit = input.AssignedUnit?.Trim();
        if (string.IsNullOrEmpty(unit) || unit.Length > MaxShortText)
        {
            throw Errors.Validation("assigned_unit", string.IsNullOrEmpty(unit) ? "required" : "max_length");
        }

        var complaint = await OfficerScoped().FirstOrDefaultAsync(k => k.Id == id, cancellationToken) ?? throw Errors.NotFound();
        if (!ComplaintRules.IsAwaitingAnswer(complaint.Status))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [Errors.Detail("status", "not_awaiting_answer", EnumText.Of(complaint.Status))]);
        }

        if (input.AssignedOfficerId is { } assignee)
        {
            await EnsureNotDecisionMakerAsync(complaint, assignee, "assigned_officer_id", cancellationToken);
        }

        var now = time.GetUtcNow();
        var before = new JsonObject { ["assigned_unit"] = complaint.AssignedUnit, ["assigned_officer_id"] = Json.Id(complaint.AssignedOfficerId), ["status"] = EnumText.Of(complaint.Status) };
        complaint.AssignedUnit = unit;
        complaint.AssignedOfficerId = input.AssignedOfficerId;
        complaint.Status = ComplaintStatus.Processing;
        complaint.UpdatedAt = now;
        complaint.Version++;
        Audit(AuditCategory.DataEdit, "complaint.assign", "Chuyển đơn vị giải trình", complaint, now, new JsonObject
        {
            ["before"] = before,
            ["after"] = new JsonObject { ["assigned_unit"] = unit, ["assigned_officer_id"] = Json.Id(input.AssignedOfficerId), ["status"] = EnumText.Of(complaint.Status) },
            ["note"] = input.Note,
        });
        await db.SaveAsync(cancellationToken);
        return (await ViewsAsync([await ReloadAsync(complaint.Id, cancellationToken)], officerView: true, cancellationToken))[0];
    }

    /// <summary>
    /// POST /admin/complaints/{id}/responses: văn bản trả lời của đơn vị, bắt buộc căn cứ pháp lý và kết luận theo danh sách
    /// đóng. Văn bản cuối cùng chuyển answered (không thụ lý: rejected) và phát complaint.answered. BR-071 áp cho người trả lời.
    /// </summary>
    public async Task<JsonObject> RespondAsync(Guid id, ComplaintRespondInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var officerId = actor.RequireOfficerId();
        actor.Require(Handle);
        RequireRole(ResponderRoles);
        var content = Required(input.Content, "content", MaxLongText);
        var legalBasis = Required(input.LegalBasis, "legal_basis", MaxLongText);
        var conclusion = input.Conclusion?.Trim();
        if (conclusion is null || !ComplaintRules.Conclusions.Contains(conclusion))
        {
            throw Errors.Validation("conclusion", conclusion is null ? "required" : "not_in_domain");
        }

        // docs/03 mục 2.8: khoá dòng complaint trước khi đọc văn bản trả lời gần nhất và ghi văn bản mới (thứ tự seq theo khiếu nại).
        await using var transaction = await Tx.BeginAsync(db, cancellationToken);
        await db.LockComplaintAsync(id, cancellationToken);
        var complaint = await OfficerScoped().FirstOrDefaultAsync(k => k.Id == id, cancellationToken) ?? throw Errors.NotFound();
        if (!ComplaintRules.IsAwaitingAnswer(complaint.Status))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [Errors.Detail("status", "not_awaiting_answer", EnumText.Of(complaint.Status))]);
        }

        await EnsureNotDecisionMakerAsync(complaint, officerId, "responded_by_officer_id", cancellationToken);
        var unit = input.RespondedByUnit?.Trim() is { Length: > 0 } given ? given : complaint.AssignedUnit;
        if (string.IsNullOrEmpty(unit) || unit.Length > MaxShortText)
        {
            throw Errors.Validation("responded_by_unit", string.IsNullOrEmpty(unit) ? "required" : "max_length");
        }

        // Task T4.24, T4.31: thứ tự văn bản trả lời theo seq (V014); responded_at chỉ để hiển thị, vẫn không lùi so với văn bản trước.
        var lastResponse = await db.Context.Set<ComplaintResponse>().IgnoreQueryFilters().Where(r => r.ComplaintId == complaint.Id)
            .MaxAsync(r => (DateTimeOffset?)r.RespondedAt, cancellationToken);
        var now = WriteOrderClock.Next(time.GetUtcNow(), lastResponse);
        var response = new ComplaintResponse
        {
            Id = Guid.CreateVersion7(now),
            ComplaintId = complaint.Id,
            ResponseNo = input.ResponseNo?.Trim() is { Length: > 0 } no ? no : null,
            Content = content,
            LegalBasis = legalBasis,
            Conclusion = conclusion,
            DocumentKey = input.DocumentKey?.Trim() is { Length: > 0 } doc ? doc : null,
            RespondedByOfficerId = officerId,
            RespondedByUnit = unit,
            RespondedAt = now,
            IsFinal = input.IsFinal,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Context.Add(response);
        if (input.IsFinal)
        {
            complaint.Status = conclusion == "not_eligible" ? ComplaintStatus.Rejected : ComplaintStatus.Answered;
            complaint.AnsweredAt = now;
            OutboxWriter.Enqueue(db.Context, "complaint.answered", OutboxWriter.FormatAggregateId(complaint.Id), actor.ToEventActor(), actor.RequestId, now,
                new JsonObject { ["complaint_id"] = complaint.Id.ToString("D"), ["conclusion"] = conclusion });
        }

        complaint.UpdatedAt = now;
        complaint.Version++;
        // QT-K8 (CC-233): văn bản trả lời cuối cùng là quyết định của cơ quan có thẩm quyền nên ghi mốc complaint_response
        // theo lô, cùng giao dịch; văn bản chưa cuối cùng chỉ vào nhật ký kiểm toán. Bản ghi băm không có danh tính người gửi.
        var ledger = input.IsFinal
            ? new LedgerRecord(ResponseLedgerType, response.Id, "complaint_response", RecordHash.Of(ResponseCanonical(response)))
            : null;
        var anchorImmediate = input.IsFinal ? (await CaseSettings.LoadAsync(db, cancellationToken)).AnchorImmediate : null;
        Audit(AuditCategory.DataEdit, "complaint.respond", input.IsFinal ? "Trả lời bằng văn bản" : "Ghi văn bản trả lời chưa cuối cùng", complaint, now, new JsonObject
        {
            ["complaint_response_id"] = response.Id.ToString("D"),
            ["conclusion"] = conclusion,
            ["is_final"] = input.IsFinal,
            ["status"] = EnumText.Of(complaint.Status),
        }, ledger: ledger, anchorImmediate: anchorImmediate);
        await db.SaveAsync(cancellationToken);
        await Tx.CommitAsync(transaction, cancellationToken);
        return (await ViewsAsync([await ReloadAsync(complaint.Id, cancellationToken)], officerView: true, cancellationToken))[0];
    }

    /// <summary>
    /// Nhắc hạn (complaint.due_soon, catalog: "Còn 3 ngày tới hạn trả lời"): văn bản đang chờ trả lời có hạn trong
    /// <see cref="ComplaintRules.DueSoonDays"/> ngày tới, mỗi văn bản một lần (đã có sự kiện trong outbox thì bỏ qua).
    /// Chạy trong phạm vi tiến trình nền.
    /// </summary>
    public async Task<int> EmitDueSoonAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var horizon = now.AddDays(ComplaintRules.DueSoonDays);
        var waiting = new[] { ComplaintStatus.Submitted, ComplaintStatus.Processing };
        var outbox = db.Context.Set<OutboxMessage>();
        var due = await db.Context.Set<Complaint>().AsNoTracking()
            .Where(k => waiting.Contains(k.Status) && k.DueAt != null && k.DueAt > now && k.DueAt <= horizon)
            .Where(k => !outbox.Any(o => o.EventName == "complaint.due_soon" && o.AggregateId == k.Id.ToString()))
            .OrderBy(k => k.DueAt).Take(200).Select(k => new { k.Id, k.DueAt }).ToListAsync(cancellationToken);
        foreach (var k in due)
        {
            OutboxWriter.Enqueue(db.Context, "complaint.due_soon", OutboxWriter.FormatAggregateId(k.Id), actor.ToEventActor(), actor.RequestId, now,
                new JsonObject { ["complaint_id"] = k.Id.ToString("D"), ["due_at"] = VietnamTime.ToUtcRfc3339(k.DueAt!.Value) });
        }

        if (due.Count > 0)
        {
            await db.SaveAsync(cancellationToken);
        }

        return due.Count;
    }

    // ---------------------------------------------------------------- Nội bộ

    // Cấp mã, giấy biên nhận, hạn trả lời; ghi văn bản, kiểm toán, complaint.submitted trong một giao dịch. Số thứ tự lấy từ
    // business_code_sequence (code_kind = complaint, transaction V012, QT-K9) trong cùng giao dịch: rollback thì không nhảy số.
    private async Task SubmitAsync(Complaint complaint, TransactionCase? c, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var settings = await db.Settings.AsNoTracking().Where(s => s.Key == ComplaintRules.DueDaysKey(complaint.ComplaintType))
            .Select(s => s.Value).FirstOrDefaultAsync(cancellationToken);
        var days = int.TryParse(settings, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) && d > 0
            ? d : ComplaintRules.DefaultDueDays(complaint.ComplaintType);
        complaint.AssignedUnit = c is null ? null : await BranchNameAsync(c.AdminUnitCode, cancellationToken);
        complaint.Status = ComplaintStatus.Submitted;
        complaint.SubmittedAt = now;
        complaint.DueAt = ComplaintRules.EndOfDayAfter(now, days, VietnamTime.Zone);
        complaint.CreatedAt = now;
        complaint.UpdatedAt = now;
        var year = VietnamTime.ToDisplay(now).Year;

        await using var tx = await db.Context.Database.BeginTransactionAsync(cancellationToken);
        var next = await db.NextBusinessCodeAsync(ComplaintRules.CodeKind, year, cancellationToken);
        var sequence = next is > 0 and <= ComplaintRules.MaxSequence
            ? (int)next
            : throw new InvalidOperationException("Bộ đếm mã văn bản khiếu nại của năm vượt " + ComplaintRules.MaxSequence.ToString(CultureInfo.InvariantCulture) + ".");
        complaint.ComplaintCode = ComplaintRules.Code(complaint.ComplaintType, year, sequence);
        complaint.ReceiptNo = ComplaintRules.ReceiptNo(year, sequence);
        db.Context.Add(complaint);
        OutboxWriter.Enqueue(db.Context, "complaint.submitted", OutboxWriter.FormatAggregateId(complaint.Id), actor.ToEventActor(), actor.RequestId, now,
            new JsonObject
            {
                ["complaint_id"] = complaint.Id.ToString("D"),
                ["complaint_code"] = complaint.ComplaintCode,
                ["complaint_type"] = EnumText.Of(complaint.ComplaintType),
                ["due_at"] = VietnamTime.ToUtcRfc3339(complaint.DueAt.Value),
            });
        Audit(AuditCategory.DataEdit, complaint.AppealRound == 2 ? "complaint.appeal" : "complaint.submit",
            complaint.AppealRound == 2 ? "Gửi khiếu nại lần hai" : "Gửi phản ánh, kiến nghị, khiếu nại, tố cáo", complaint, now, new JsonObject
            {
                ["complaint_code"] = complaint.ComplaintCode,
                ["complaint_type"] = EnumText.Of(complaint.ComplaintType),
                ["receipt_no"] = complaint.ReceiptNo,
                ["appeal_round"] = (int)complaint.AppealRound,
            }, c?.AdminUnitCode);
        await db.SaveAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }

    // Truy vấn cán bộ: bộ lọc lớp 1 (ICaseContent) cộng phạm vi địa bàn tường minh qua db.Cases (mang bộ lọc địa bàn).
    private IQueryable<Complaint> OfficerScoped()
    {
        var cityWide = db.DataScope.IsCityWide;
        var set = db.Context.Set<Complaint>();
        return set.Where(k => k.CaseId == null ? cityWide : db.Cases.Any(c => c.Id == k.CaseId));
    }

    // Phép chiếu che danh tính ở tầng truy vấn: không có complaint.view_protected thì reporter_citizen_id của văn bản được
    // bảo vệ không ra khỏi CSDL (Guid.Empty là dấu "đã che", không phải một công dân).
    private IQueryable<Complaint> Project(IQueryable<Complaint> query)
    {
        var reveal = actor.Has(ViewProtected);
        return query.AsNoTracking().Select(k => new Complaint
        {
            Id = k.Id,
            ComplaintCode = k.ComplaintCode,
            ComplaintType = k.ComplaintType,
            CaseId = k.CaseId,
            ReporterCitizenId = !k.IsIdentityProtected || reveal ? k.ReporterCitizenId : Guid.Empty,
            IsIdentityProtected = k.IsIdentityProtected,
            Title = k.Title,
            Content = k.Content,
            DeclarationConfirmed = k.DeclarationConfirmed,
            Status = k.Status,
            SubmittedAt = k.SubmittedAt,
            DueAt = k.DueAt,
            AssignedUnit = k.AssignedUnit,
            AssignedOfficerId = k.AssignedOfficerId,
            ReceiptNo = k.ReceiptNo,
            AppealRound = k.AppealRound,
            RelatedDecisionStateHistoryId = k.RelatedDecisionStateHistoryId,
            AppealDeadlineAt = k.AppealDeadlineAt,
            AnsweredAt = k.AnsweredAt,
            ClosedAt = k.ClosedAt,
            CreatedAt = k.CreatedAt,
            UpdatedAt = k.UpdatedAt,
            Version = k.Version,
        });
    }

    private async Task<Complaint> ReloadAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await Project(OfficerScoped().Where(k => k.Id == id)).FirstAsync(cancellationToken);
        RecordIdentityAccess([row], time.GetUtcNow());
        await db.SaveAsync(cancellationToken);
        return row;
    }

    // BR-072: mọi lần trả danh tính được bảo vệ đều ghi nhật ký kiểm toán (data_access, nhạy cảm).
    private void RecordIdentityAccess(IEnumerable<Complaint> rows, DateTimeOffset now)
    {
        foreach (var k in rows.Where(k => k.IsIdentityProtected && k.ReporterCitizenId != Guid.Empty))
        {
            Audit(AuditCategory.DataAccess, "complaint.identity_view", "Xem danh tính người tố cáo được bảo vệ", k, now, new JsonObject
            {
                ["complaint_code"] = k.ComplaintCode,
                ["permission"] = ViewProtected,
            }, sensitive: true);
        }
    }

    private async Task<List<JsonObject>> ViewsAsync(IReadOnlyList<Complaint> rows, bool officerView, CancellationToken cancellationToken)
    {
        var ids = rows.Select(r => r.Id).ToList();
        var caseIds = rows.Where(r => r.CaseId != null).Select(r => r.CaseId!.Value).Distinct().ToList();
        var responses = await db.Context.Set<ComplaintResponse>().IgnoreQueryFilters().AsNoTracking()
            .Where(r => ids.Contains(r.ComplaintId))
            .OrderBy(r => r.Seq).ToListAsync(cancellationToken);
        // Mã hồ sơ: hồ sơ đã được phép thấy (văn bản trong phạm vi hoặc của chính công dân).
        var codes = await db.Cases.IgnoreQueryFilters().AsNoTracking().Where(c => caseIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.CaseCode, cancellationToken);
        return [.. rows.Select(k => View(k, codes, responses.Where(r => r.ComplaintId == k.Id && (officerView || r.IsFinal)), officerView))];
    }

    private JsonObject View(Complaint k, Dictionary<Guid, string> codes, IEnumerable<ComplaintResponse> responses, bool officerView)
    {
        var node = new JsonObject
        {
            ["id"] = k.Id.ToString("D"),
            ["complaint_code"] = k.ComplaintCode,
            ["complaint_type"] = EnumText.Of(k.ComplaintType),
            ["case_code"] = k.CaseId is { } cid && codes.TryGetValue(cid, out var code) ? code : null,
            ["title"] = k.Title,
            ["status"] = EnumText.Of(k.Status),
            ["receipt_no"] = k.ReceiptNo,
            ["submitted_at"] = Json.Time(k.SubmittedAt),
            ["due_at"] = Json.Time(k.DueAt),
            ["assigned_unit"] = k.AssignedUnit,
            ["appeal_round"] = (int)k.AppealRound,
            ["answered_at"] = Json.Time(k.AnsweredAt),
            ["responses"] = new JsonArray([.. responses.Select(r => (JsonNode)new JsonObject
            {
                ["response_no"] = r.ResponseNo,
                ["content"] = r.Content,
                ["legal_basis"] = r.LegalBasis,
                ["conclusion"] = r.Conclusion,
                ["responded_by_unit"] = r.RespondedByUnit,
                ["responded_at"] = Json.Time(r.RespondedAt),
                // CẦN CHỐT: T4.5-COMPLAINT-DOCUMENT-URL — đường tải văn bản qua document-service chưa có; không sinh URL giả.
                ["document_url"] = null,
            })]),
            ["version"] = k.Version,
        };
        // Trường thêm ở task T4.C2 (QT-K7): mọi phản hồi; phần sau chỉ phía cán bộ.
        node["content"] = k.Content;
        node["case_id"] = Json.Id(k.CaseId);
        node["appeal_deadline_at"] = Json.Time(k.AppealDeadlineAt);
        node["closed_at"] = Json.Time(k.ClosedAt);
        node["filed_after_deadline"] = ComplaintRules.FiledAfterDeadline(k.SubmittedAt, k.AppealDeadlineAt);
        if (officerView)
        {
            var hidden = k.IsIdentityProtected && k.ReporterCitizenId == Guid.Empty;
            node["is_identity_protected"] = k.IsIdentityProtected;
            node["identity_hidden"] = hidden;
            node["reporter_citizen_id"] = hidden ? null : k.ReporterCitizenId.ToString("D");
            node["assigned_officer_id"] = Json.Id(k.AssignedOfficerId);
            node["overdue"] = ComplaintRules.IsAwaitingAnswer(k.Status) && k.DueAt is { } due && due < time.GetUtcNow();
        }

        return node;
    }

    private async Task<CaseStateHistory?> LatestRejectionAsync(Guid caseId, CancellationToken cancellationToken) =>
        await store.Children(db.History).AsNoTracking()
            .Where(h => h.CaseId == caseId && h.ToState == CaseState.Rejected)
            .OrderByDescending(h => h.Seq).FirstOrDefaultAsync(cancellationToken);

    // BR-071: so với người ra quyết định bị khiếu nại (actor_officer_id của dòng case_state_history liên quan).
    private async Task EnsureNotDecisionMakerAsync(Complaint complaint, Guid officerId, string field, CancellationToken cancellationToken)
    {
        if (complaint.ComplaintType != ComplaintType.Appeal || complaint.RelatedDecisionStateHistoryId is not { } historyId)
        {
            return;
        }

        var maker = await db.History.AsNoTracking().Where(h => h.Id == historyId).Select(h => h.ActorOfficerId).FirstOrDefaultAsync(cancellationToken);
        if (maker == officerId)
        {
            throw new GdddException(ErrorCodes.PermissionDenied, details: [Errors.Detail(field, "decision_maker_cannot_handle")]);
        }
    }

    private async Task<string?> BranchNameAsync(string adminUnitCode, CancellationToken cancellationToken)
    {
        try
        {
            return (await officers.ResolveRegistryBranchAsync(adminUnitCode, cancellationToken))?.Name;
        }
        catch (GdddException)
        {
            // Không tra được chi nhánh thì để trống, lãnh đạo đơn vị chuyển đơn vị giải trình sau (assign).
            return null;
        }
    }

    private void RequireRole(IReadOnlyList<string> roles)
    {
        if (!roles.Any(actor.HasRole))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }
    }

    private void Audit(
        AuditCategory category, string actionCode, string actionLabel, Complaint k, DateTimeOffset now, JsonObject details, string? adminUnitCode = null, bool sensitive = false,
        LedgerRecord? ledger = null, IReadOnlySet<LedgerRecordType>? anchorImmediate = null) =>
        AuditRecorder.Record(db.Context, new AuditEntry
        {
            Category = category,
            ActionCode = actionCode,
            ActionLabel = actionLabel,
            ActorRoleCode = actor.ActorRoleCode,
            TargetType = "complaint",
            TargetId = k.Id,
            TargetLabel = k.ComplaintCode,
            AdminUnitCode = adminUnitCode,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = AuditSource.ServiceName,
            // Tố cáo: nhật ký cũng là nơi lộ danh tính, nên đánh dấu nhạy cảm.
            IsSensitive = sensitive || k.IsIdentityProtected,
            Details = details,
            LedgerRecord = ledger,
        }, actor.ToEventActor(), actor.RequestId, now, anchorImmediate);

    /// <summary>
    /// Bản ghi đưa vào record_hash của complaint_response (QT-K8): các cột của văn bản trả lời, không có danh tính người gửi
    /// (reporter_citizen_id thuộc complaint, không thuộc văn bản trả lời).
    /// </summary>
    public static JsonObject ResponseCanonical(ComplaintResponse r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new JsonObject
        {
            ["id"] = r.Id.ToString("D"),
            ["complaint_id"] = r.ComplaintId.ToString("D"),
            ["response_no"] = r.ResponseNo,
            ["content"] = r.Content,
            ["legal_basis"] = r.LegalBasis,
            ["conclusion"] = r.Conclusion,
            ["document_key"] = r.DocumentKey,
            ["responded_by_officer_id"] = r.RespondedByOfficerId.ToString("D"),
            ["responded_by_unit"] = r.RespondedByUnit,
            ["responded_at"] = VietnamTime.ToUtcRfc3339(r.RespondedAt),
            ["is_final"] = r.IsFinal,
        };
    }

    private static (string Title, string Content) ValidateText(string? title, string? content, bool declarationConfirmed)
    {
        var t = title?.Trim() ?? string.Empty;
        var c = content?.Trim() ?? string.Empty;
        var issues = new List<ErrorDetail>();
        if (t.Length < ComplaintRules.TitleMinLength || t.Length > MaxShortText)
        {
            issues.Add(Errors.Detail("title", t.Length == 0 ? "required" : t.Length > MaxShortText ? "max_length" : "min_length"));
        }

        if (c.Length < ComplaintRules.ContentMinLength || c.Length > MaxLongText)
        {
            issues.Add(Errors.Detail("content", c.Length == 0 ? "required" : c.Length > MaxLongText ? "max_length" : "min_length"));
        }

        if (!declarationConfirmed)
        {
            // QT-K4.
            issues.Add(Errors.Detail("declaration_confirmed", "must_be_true"));
        }

        return issues.Count > 0 ? throw new GdddException(ErrorCodes.ValidationFailed, details: issues) : (t, c);
    }

    private static string Required(string? value, string field, int max)
    {
        var v = value?.Trim();
        return string.IsNullOrEmpty(v) ? throw Errors.Validation(field, "required")
            : v.Length > max ? throw Errors.Validation(field, "max_length") : v;
    }
}
