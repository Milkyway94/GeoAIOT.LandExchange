using System.Globalization;
using Gddd.DataScope;
using Gddd.Errors;

namespace Gddd.Reporting.Domain;

/// <summary>Cấu hình kỳ báo cáo định kỳ (bảng <c>reporting.periodic_report_schedule</c>, docs/03 mục 10.21).</summary>
public sealed class PeriodicReportSchedule
{
    /// <summary>Hạn nộp tối đa sau khi hết kỳ (<c>chk_prs_offset</c>).</summary>
    public const int MaxDueOffsetDays = 180;

    /// <summary>Phạm vi lập kỳ (<c>chk_prs_scope</c>).</summary>
    public static IReadOnlySet<string> ScopeKinds { get; } = new HashSet<string>(StringComparer.Ordinal) { "city", "branch", "admin_unit" };

    private PeriodicReportSchedule()
    {
        Code = string.Empty;
        Name = string.Empty;
        RecipientLabel = string.Empty;
        ScopeKind = "city";
    }

    /// <summary>code (khoá chính).</summary>
    public string Code { get; private set; }

    /// <summary>name.</summary>
    public string Name { get; private set; }

    /// <summary>frequency.</summary>
    public ReportFrequency Frequency { get; private set; }

    /// <summary>due_offset_days: số ngày sau khi hết kỳ là hạn nộp.</summary>
    public int DueOffsetDays { get; private set; }

    /// <summary>reminder_before_days.</summary>
    public int ReminderBeforeDays { get; private set; }

    /// <summary>recipient_label.</summary>
    public string RecipientLabel { get; private set; }

    /// <summary>template_code (document.document_template.code, không khoá ngoại).</summary>
    public string? TemplateCode { get; private set; }

    /// <summary>scope_kind: city, branch, admin_unit.</summary>
    public string ScopeKind { get; private set; }

    /// <summary>requires_signature.</summary>
    public bool RequiresSignature { get; private set; }

    /// <summary>is_active.</summary>
    public bool IsActive { get; private set; }

    /// <summary>legal_basis.</summary>
    public string? LegalBasis { get; private set; }

    /// <summary>created_at.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>updated_at.</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>version.</summary>
    public int Version { get; private set; }

    /// <summary>
    /// Tạo một lịch. Danh sách kỳ phải nộp CẦN CHỐT (QT-PP8): service không nạp lịch nào; hàm này để kiểm thử và để
    /// bản triển khai nạp danh mục khi đã chốt.
    /// </summary>
    public static PeriodicReportSchedule Create(
        string code, string name, ReportFrequency frequency, int dueOffsetDays, string recipientLabel, string scopeKind, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        var schedule = new PeriodicReportSchedule
        {
            Code = code,
            CreatedAt = now,
            UpdatedAt = now,
            Version = 1,
            RequiresSignature = true,
            IsActive = true,
            ReminderBeforeDays = 3,
        };
        schedule.Apply(new ScheduleChange(name, frequency, dueOffsetDays, 3, recipientLabel, null, scopeKind, true, true, null));
        schedule.Version = 1;
        return schedule;
    }

    /// <summary>
    /// Sửa cấu hình kỳ và thời hạn nộp (PUT /admin/periodic-report-schedules/{code}). Không đổi kỳ đã lập: hạn nộp của
    /// kỳ đã có giữ nguyên (đề xuất của service, cùng tinh thần QT-DQ5).
    /// </summary>
    public void Apply(ScheduleChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var errors = new List<ErrorDetail>();
        if (string.IsNullOrWhiteSpace(change.Name))
        {
            errors.Add(new ErrorDetail("name", "required"));
        }

        if (string.IsNullOrWhiteSpace(change.RecipientLabel))
        {
            errors.Add(new ErrorDetail("recipient_label", "required"));
        }

        if (change.DueOffsetDays is < 0 or > MaxDueOffsetDays)
        {
            errors.Add(new ErrorDetail("due_offset_days", "out_of_range"));
        }

        if (change.ReminderBeforeDays < 0)
        {
            errors.Add(new ErrorDetail("reminder_before_days", "out_of_range"));
        }

        if (!ScopeKinds.Contains(change.ScopeKind))
        {
            errors.Add(new ErrorDetail("scope_kind", "invalid_value"));
        }

        // AC-031, QT-PP2: chốt kỳ bắt buộc ký số cá nhân; không có cấu hình nào tắt được bước ký.
        if (!change.RequiresSignature)
        {
            errors.Add(new ErrorDetail("requires_signature", "must_be_true"));
        }

        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        Name = change.Name.Trim();
        Frequency = change.Frequency;
        DueOffsetDays = change.DueOffsetDays;
        ReminderBeforeDays = change.ReminderBeforeDays;
        RecipientLabel = change.RecipientLabel.Trim();
        TemplateCode = string.IsNullOrWhiteSpace(change.TemplateCode) ? null : change.TemplateCode.Trim();
        ScopeKind = change.ScopeKind;
        RequiresSignature = true;
        IsActive = change.IsActive;
        LegalBasis = string.IsNullOrWhiteSpace(change.LegalBasis) ? null : change.LegalBasis.Trim();
        Version++;
    }
}

/// <summary>Nội dung sửa một lịch báo cáo.</summary>
/// <param name="Name">name.</param>
/// <param name="Frequency">frequency.</param>
/// <param name="DueOffsetDays">due_offset_days.</param>
/// <param name="ReminderBeforeDays">reminder_before_days.</param>
/// <param name="RecipientLabel">recipient_label.</param>
/// <param name="TemplateCode">template_code.</param>
/// <param name="ScopeKind">scope_kind.</param>
/// <param name="RequiresSignature">requires_signature (luôn true).</param>
/// <param name="IsActive">is_active.</param>
/// <param name="LegalBasis">legal_basis.</param>
public sealed record ScheduleChange(
    string Name,
    ReportFrequency Frequency,
    int DueOffsetDays,
    int ReminderBeforeDays,
    string RecipientLabel,
    string? TemplateCode,
    string ScopeKind,
    bool RequiresSignature,
    bool IsActive,
    string? LegalBasis);

/// <summary>Một kỳ báo cáo: khoảng ngày và nhãn.</summary>
/// <param name="From">Ngày đầu kỳ.</param>
/// <param name="To">Ngày cuối kỳ (tính cả ngày này).</param>
/// <param name="Label">Nhãn hiển thị, ví dụ "Tháng 11/2026".</param>
public sealed record ReportPeriod(DateOnly From, DateOnly To, string Label)
{
    /// <summary>Kỳ đã kết thúc gần nhất trước ngày <paramref name="today"/> (ngày theo giờ Việt Nam).</summary>
    public static ReportPeriod LastCompleted(ReportFrequency frequency, DateOnly today)
    {
        var months = frequency switch
        {
            ReportFrequency.Monthly => 1,
            ReportFrequency.Quarterly => 3,
            ReportFrequency.Semiannual => 6,
            ReportFrequency.Annual => 12,
            _ => throw new ArgumentOutOfRangeException(nameof(frequency)),
        };

        // Kỳ hiện hành bắt đầu ở tháng là bội của độ dài kỳ (tháng 1, 4, 7, 10 với quý...).
        var currentStartMonth = ((today.Month - 1) / months * months) + 1;
        var currentStart = new DateOnly(today.Year, currentStartMonth, 1);
        var from = currentStart.AddMonths(-months);
        var to = currentStart.AddDays(-1);
        return new ReportPeriod(from, to, LabelOf(frequency, from));
    }

    /// <summary>Hạn nộp: hết ngày cuối kỳ cộng due_offset_days, 23:59:59 giờ Việt Nam (đề xuất của service).</summary>
    public DateTimeOffset DueAt(int dueOffsetDays, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = To.AddDays(dueOffsetDays).ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Unspecified);
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }

    private static string LabelOf(ReportFrequency frequency, DateOnly from) => frequency switch
    {
        ReportFrequency.Monthly => string.Create(CultureInfo.InvariantCulture, $"Tháng {from.Month}/{from.Year}"),
        ReportFrequency.Quarterly => string.Create(CultureInfo.InvariantCulture, $"Quý {((from.Month - 1) / 3) + 1}/{from.Year}"),
        ReportFrequency.Semiannual => string.Create(CultureInfo.InvariantCulture, $"{(from.Month == 1 ? "6 tháng đầu năm" : "6 tháng cuối năm")} {from.Year}"),
        _ => string.Create(CultureInfo.InvariantCulture, $"Năm {from.Year}"),
    };
}

/// <summary>
/// Kỳ báo cáo định kỳ (bảng <c>reporting.periodic_report</c>, docs/03 mục 10.22, docs/04 mục 3.25).
/// Người lập không tự chốt (QT-PP1); chốt bắt buộc ký số (QT-PP2); kỳ đã chốt không sửa (QT-PP3); số liệu đóng băng lúc
/// chốt (QT-PP4); hệ thống không tự chốt kỳ hộ (QT-PP7).
/// <para>
/// Phạm vi dữ liệu theo <see cref="AdminUnitCode"/> (lớp 1 của Gddd.DataScope): kỳ cấp thành phố hoặc cấp chi nhánh có
/// <see cref="AdminUnitCode"/> null, chỉ cán bộ phạm vi toàn thành phố thấy. CẦN CHỐT: T4.1-BRANCH-SCOPE — cán bộ của
/// một chi nhánh có thấy kỳ cấp chi nhánh của mình không (lớp phạm vi chưa có địa bàn theo chi nhánh cho bảng này).
/// </para>
/// </summary>
public sealed class PeriodicReport : IAdminUnitScoped
{
    private PeriodicReport()
    {
        ScheduleCode = string.Empty;
        PeriodLabel = string.Empty;
        Figures = "{}";
        AdminUnitCode = null!;
    }

    /// <summary>id.</summary>
    public Guid Id { get; private set; }

    /// <summary>schedule_code.</summary>
    public string ScheduleCode { get; private set; }

    /// <summary>period_label.</summary>
    public string PeriodLabel { get; private set; }

    /// <summary>period_from.</summary>
    public DateOnly PeriodFrom { get; private set; }

    /// <summary>period_to.</summary>
    public DateOnly PeriodTo { get; private set; }

    /// <summary>due_at.</summary>
    public DateTimeOffset DueAt { get; private set; }

    /// <summary>status.</summary>
    public PeriodicReportStatus Status { get; private set; }

    /// <summary>
    /// admin_unit_code. Kiểu không null để khớp <c>Gddd.DataScope.IAdminUnitScoped</c>, nhưng giá trị là null với kỳ cấp
    /// thành phố, cấp chi nhánh (cột cho phép null); đọc qua <see cref="ScopeAdminUnitCode"/>.
    /// </summary>
    public string AdminUnitCode { get; private set; }

    /// <summary>admin_unit_code có thể null.</summary>
    public string? ScopeAdminUnitCode => AdminUnitCode;

    /// <summary>registry_branch_id.</summary>
    public Guid? RegistryBranchId { get; private set; }

    /// <summary>figures (jsonb, chuỗi JSON).</summary>
    public string Figures { get; private set; }

    /// <summary>figures_frozen_at.</summary>
    public DateTimeOffset? FiguresFrozenAt { get; private set; }

    /// <summary>prepared_by_officer_id.</summary>
    public Guid? PreparedByOfficerId { get; private set; }

    /// <summary>prepared_at.</summary>
    public DateTimeOffset? PreparedAt { get; private set; }

    /// <summary>finalized_by_officer_id.</summary>
    public Guid? FinalizedByOfficerId { get; private set; }

    /// <summary>finalized_at.</summary>
    public DateTimeOffset? FinalizedAt { get; private set; }

    /// <summary>signature_info (jsonb).</summary>
    public string? SignatureInfo { get; private set; }

    /// <summary>signed_document_key.</summary>
    public string? SignedDocumentKey { get; private set; }

    /// <summary>adjusts_report_id.</summary>
    public Guid? AdjustsReportId { get; private set; }

    /// <summary>adjust_reason.</summary>
    public string? AdjustReason { get; private set; }

    /// <summary>anchor_id (lô ghi mốc; blockchain-service điền qua sự kiện, service này không tự đặt).</summary>
    public Guid? AnchorId { get; private set; }

    /// <summary>created_at.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>updated_at.</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>version.</summary>
    public int Version { get; private set; }

    /// <summary>Bản điều chỉnh của một kỳ đã chốt (adjusts_report_id có giá trị, QT-PP9).</summary>
    public bool IsAdjustment => AdjustsReportId is not null;

    /// <summary>Đã chốt (finalized hoặc adjusted): không sửa được nữa (QT-PP3).</summary>
    public bool IsClosed => Status is PeriodicReportStatus.Finalized or PeriodicReportStatus.Adjusted;

    /// <summary>Mở một kỳ mới (not_started) theo lịch.</summary>
    public static PeriodicReport Open(PeriodicReportSchedule schedule, ReportPeriod period, string? adminUnitCode, Guid? registryBranchId, TimeZoneInfo zone, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(period);
        return new PeriodicReport
        {
            Id = Guid.CreateVersion7(),
            ScheduleCode = schedule.Code,
            PeriodLabel = period.Label,
            PeriodFrom = period.From,
            PeriodTo = period.To,
            DueAt = period.DueAt(schedule.DueOffsetDays, zone),
            Status = now > period.DueAt(schedule.DueOffsetDays, zone) ? PeriodicReportStatus.Overdue : PeriodicReportStatus.NotStarted,
            AdminUnitCode = adminUnitCode!,
            RegistryBranchId = registryBranchId,
            CreatedAt = now,
            UpdatedAt = now,
            Version = 1,
        };
    }

    /// <summary>
    /// Bản điều chỉnh của kỳ gốc đã chốt (QT-PP3, QT-PP9): cùng lịch, kỳ, phạm vi, due_at của kỳ gốc, status = preparing;
    /// kỳ gốc giữ nguyên số liệu và chữ ký. Kỳ gốc chưa finalized: 422 CASE_INVALID_TRANSITION.
    /// </summary>
    public static PeriodicReport CreateAdjustment(PeriodicReport original, string adjustReason, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentException.ThrowIfNullOrWhiteSpace(adjustReason);
        if (original.Status != PeriodicReportStatus.Finalized)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, "Chỉ lập bản điều chỉnh cho kỳ đã chốt.");
        }

        return new PeriodicReport
        {
            Id = Guid.CreateVersion7(),
            ScheduleCode = original.ScheduleCode,
            PeriodLabel = original.PeriodLabel,
            PeriodFrom = original.PeriodFrom,
            PeriodTo = original.PeriodTo,
            DueAt = original.DueAt,
            Status = PeriodicReportStatus.Preparing,
            AdminUnitCode = original.AdminUnitCode,
            RegistryBranchId = original.RegistryBranchId,
            AdjustsReportId = original.Id,
            AdjustReason = adjustReason,
            CreatedAt = now,
            UpdatedAt = now,
            Version = 1,
        };
    }

    /// <summary>Bản điều chỉnh của kỳ này vừa được chốt: kỳ gốc chuyển adjusted, số liệu và chữ ký giữ nguyên (QT-PP9).</summary>
    public void MarkAdjusted(DateTimeOffset now)
    {
        if (Status != PeriodicReportStatus.Finalized)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, "Kỳ gốc không ở trạng thái đã chốt.");
        }

        Status = PeriodicReportStatus.Adjusted;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>
    /// Lập hoặc chỉnh số liệu (POST .../prepare). Kỳ đã chốt trả 422 CASE_INVALID_TRANSITION (QT-PP3). Kỳ quá hạn vẫn
    /// lập được và giữ trạng thái overdue để không che việc trễ hạn (QT-PP7); kỳ khác chuyển preparing.
    /// </summary>
    public void Prepare(Guid officerId, string figuresJson, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(figuresJson);
        if (IsClosed)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, "Kỳ báo cáo đã chốt, không sửa được; lập bản điều chỉnh kỳ đó.");
        }

        Figures = figuresJson;
        PreparedByOfficerId = officerId;
        PreparedAt = now;
        if (Status != PeriodicReportStatus.Overdue)
        {
            Status = PeriodicReportStatus.Preparing;
        }

        Version++;
    }

    /// <summary>
    /// Kiểm điều kiện chốt trước khi kiểm chữ ký (QT-SIG4: quyền trước, chữ ký sau, rồi mới ghi): kỳ chưa chốt, đã lập số
    /// liệu, người chốt khác người lập (QT-PP1).
    /// </summary>
    public void EnsureCanFinalize(Guid officerId)
    {
        if (IsClosed)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, "Kỳ báo cáo đã chốt.");
        }

        if (PreparedByOfficerId is null || PreparedAt is null)
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, "Kỳ báo cáo chưa có số liệu đã lập.");
        }

        if (PreparedByOfficerId == officerId)
        {
            throw new GdddException(ErrorCodes.PublishSelfApprovalForbidden, "Người lập số liệu không được tự chốt kỳ báo cáo.");
        }
    }

    /// <summary>Chốt kỳ: đóng băng số liệu đã lập, ghi chữ ký (QT-PP2, QT-PP4).</summary>
    public void Finalize(Guid officerId, string signatureInfoJson, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signatureInfoJson);
        EnsureCanFinalize(officerId);
        FinalizedByOfficerId = officerId;
        FinalizedAt = now;
        FiguresFrozenAt = now;
        SignatureInfo = signatureInfoJson;
        Status = PeriodicReportStatus.Finalized;
        Version++;
    }

    /// <summary>Quá hạn nộp mà chưa chốt: overdue (QT-PP7). Không tự chốt. Trả true khi có đổi.</summary>
    public bool MarkOverdueIfPastDue(DateTimeOffset now)
    {
        // Bản điều chỉnh không chuyển overdue (QT-PP9).
        if (IsClosed || IsAdjustment || Status == PeriodicReportStatus.Overdue || now <= DueAt)
        {
            return false;
        }

        Status = PeriodicReportStatus.Overdue;
        Version++;
        return true;
    }
}
