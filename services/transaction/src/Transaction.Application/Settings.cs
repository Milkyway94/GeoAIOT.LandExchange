using System.Globalization;
using System.Text.Json;
using Gddd.Errors;
using Microsoft.EntityFrameworkCore;
using Transaction.Domain;

namespace Transaction.Application;

/// <summary>
/// Tham số nghiệp vụ đọc từ transaction.system_setting ở mỗi lệnh (chương 03 mục 12.9). Không có khoá nào tắt được
/// việc ghi mốc: anchor_immediate chỉ thêm loại ghi mốc ngay, Gddd.Outbox không cho bớt ba loại bắt buộc.
/// </summary>
public sealed record CaseSettings
{
    /// <summary>sla_step2_receive_days.</summary>
    public int ReceiveDays { get; init; } = 1;

    /// <summary>sla_step3_verify_days.</summary>
    public int VerifyDays { get; init; } = 3;

    /// <summary>sla_step4_publish_days.</summary>
    public int PublishDays { get; init; } = 1;

    /// <summary>sla_step7_register_days.</summary>
    public int RegisterDays { get; init; } = 10;

    /// <summary>supplement_response_days (ngày lịch).</summary>
    public int SupplementResponseDays { get; init; } = 15;

    /// <summary>escrow_hold_days (ngày lịch, docs/01 mục 7.1).</summary>
    public int EscrowHoldDays { get; init; } = 30;

    /// <summary>appeal_window_days.</summary>
    public int AppealWindowDays { get; init; } = 30;

    /// <summary>working_calendar.</summary>
    public WorkingCalendar Calendar { get; init; } = WorkingCalendar.Default;

    /// <summary>Khoá system_setting của ngưỡng duyệt hai cấp (BR-060).</summary>
    public const string TwoLevelApprovalKey = "two_level_approval_vnd";

    /// <summary>
    /// two_level_approval_vnd (đồng, số nguyên dương). Không có mặc định trong mã (NB-04, docs/10 mục 10.8.5 nguyên tắc 1):
    /// giá trị là cấu hình của bản triển khai trong system_setting. Khoá thiếu hoặc sai dạng thì null; duyệt hồ sơ trả
    /// 503 INTEGRATION_NOT_CONNECTED (<see cref="RequireTwoLevelApprovalVnd"/>), cờ high_value không đánh giá, service cảnh
    /// báo lúc khởi động. CẦN CHỐT: T4.31-TWO-LEVEL-MISSING — hành vi khi thiếu khoá chưa có trong tài liệu.
    /// </summary>
    public long? TwoLevelApprovalVnd { get; init; }

    /// <summary>price_underreport_pct.</summary>
    public decimal PriceUnderreportPct { get; init; } = 10m;

    /// <summary>quick_resale_months.</summary>
    public int QuickResaleMonths { get; init; } = 6;

    /// <summary>land_accumulation_parcels_12m.</summary>
    public int LandAccumulationParcels { get; init; } = 5;

    /// <summary>officer_case_load_limit (null khi khoá thiếu).</summary>
    public int? OfficerCaseLoadLimit { get; init; }

    /// <summary>article55_enabled_conditions.</summary>
    public IReadOnlySet<VerificationConditionCode> EnabledConditions { get; init; } = new HashSet<VerificationConditionCode>(Article55.Codes);

    /// <summary>block_submit_when_article55_failed.</summary>
    public bool BlockSubmitWhenArticle55Failed { get; init; } = true;

    /// <summary>auto_suspend_on_restriction.</summary>
    public bool AutoSuspendOnRestriction { get; init; } = true;

    /// <summary>case_code_province_prefix.</summary>
    public string CaseCodePrefix { get; init; } = "CT";

    /// <summary>anchor_immediate (chỉ dùng để thêm loại ghi mốc ngay).</summary>
    public IReadOnlySet<Gddd.Outbox.LedgerRecordType> AnchorImmediate { get; init; } = new HashSet<Gddd.Outbox.LedgerRecordType>();

    /// <summary>escrow_release_due_working_days (transaction V008, BR-041; mặc định 2 ngày làm việc).</summary>
    public int EscrowReleaseDueWorkingDays { get; init; } = 2;

    /// <summary>
    /// fee_schedule_hdnd (transaction V008): mức phí của Hội đồng nhân dân thành phố. Mức null thì không sinh khoản tương ứng
    /// và báo thiếu cấu hình, không tự đặt số (CẦN CHỐT: CC-51).
    /// </summary>
    public FeeScheduleHdnd FeeSchedule { get; init; } = FeeScheduleHdnd.Empty;

    /// <summary>Đọc các khoá cần dùng; khoá thiếu hoặc sai dạng giữ mặc định của db/transaction.</summary>
    public static async Task<CaseSettings> LoadAsync(ITransactionDb db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        string[] keys =
        [
            "sla_step2_receive_days", "sla_step3_verify_days", "sla_step4_publish_days", "sla_step7_register_days",
            "supplement_response_days", "escrow_hold_days", "appeal_window_days", "working_calendar", "two_level_approval_vnd",
            "price_underreport_pct", "quick_resale_months", "land_accumulation_parcels_12m", "article55_enabled_conditions", "block_submit_when_article55_failed",
            "auto_suspend_on_restriction", "case_code_province_prefix", "anchor_immediate", "officer_case_load_limit",
            "escrow_release_due_working_days", "fee_schedule_hdnd",
        ];
        var rows = await db.Settings.AsNoTracking().Where(s => keys.Contains(s.Key)).ToDictionaryAsync(s => s.Key, s => s.Value, cancellationToken);
        var d = new CaseSettings();
        return d with
        {
            ReceiveDays = Int(rows, "sla_step2_receive_days", d.ReceiveDays),
            VerifyDays = Int(rows, "sla_step3_verify_days", d.VerifyDays),
            PublishDays = Int(rows, "sla_step4_publish_days", d.PublishDays),
            RegisterDays = Int(rows, "sla_step7_register_days", d.RegisterDays),
            SupplementResponseDays = Int(rows, "supplement_response_days", d.SupplementResponseDays),
            EscrowHoldDays = Int(rows, "escrow_hold_days", d.EscrowHoldDays),
            AppealWindowDays = Int(rows, "appeal_window_days", d.AppealWindowDays),
            Calendar = WorkingCalendar.Parse(rows.GetValueOrDefault("working_calendar")),
            TwoLevelApprovalVnd = PositiveLong(rows, TwoLevelApprovalKey),
            PriceUnderreportPct = Dec(rows, "price_underreport_pct", d.PriceUnderreportPct),
            QuickResaleMonths = Int(rows, "quick_resale_months", d.QuickResaleMonths),
            LandAccumulationParcels = Int(rows, "land_accumulation_parcels_12m", d.LandAccumulationParcels),
            OfficerCaseLoadLimit = Parse(rows, "officer_case_load_limit") is { ValueKind: JsonValueKind.Number } limit && limit.TryGetInt32(out var l) ? l : null,
            EnabledConditions = Strings(rows, "article55_enabled_conditions") is { } enabled
                ? enabled.Select(s => EnumText.TryParse<VerificationConditionCode>(s, out var c) ? (VerificationConditionCode?)c : null)
                    .OfType<VerificationConditionCode>().ToHashSet()
                : d.EnabledConditions,
            BlockSubmitWhenArticle55Failed = Bool(rows, "block_submit_when_article55_failed", d.BlockSubmitWhenArticle55Failed),
            AutoSuspendOnRestriction = Bool(rows, "auto_suspend_on_restriction", d.AutoSuspendOnRestriction),
            CaseCodePrefix = Str(rows, "case_code_province_prefix") ?? d.CaseCodePrefix,
            EscrowReleaseDueWorkingDays = Int(rows, "escrow_release_due_working_days", d.EscrowReleaseDueWorkingDays),
            FeeSchedule = FeeScheduleHdnd.Parse(Parse(rows, "fee_schedule_hdnd")),
            AnchorImmediate = (Strings(rows, "anchor_immediate") ?? [])
                .Select(s => EnumText.TryParse<Gddd.Outbox.LedgerRecordType>(s, out var t) ? (Gddd.Outbox.LedgerRecordType?)t : null)
                .OfType<Gddd.Outbox.LedgerRecordType>().ToHashSet(),
        };
    }

    /// <summary>Ngưỡng duyệt hai cấp; thiếu cấu hình thì 503 INTEGRATION_NOT_CONNECTED (two_level_approval_vnd, not_configured).</summary>
    public long RequireTwoLevelApprovalVnd() =>
        TwoLevelApprovalVnd ?? throw new GdddException(ErrorCodes.IntegrationNotConnected, details: [Errors.Detail(TwoLevelApprovalKey, "not_configured")]);

    /// <summary>Đọc giá trị dạng văn bản JSON của khoá two_level_approval_vnd: số nguyên dương, ngược lại null.</summary>
    public static long? ParseTwoLevelApprovalVnd(string? raw) =>
        raw is null ? null : PositiveLong(new Dictionary<string, string> { [TwoLevelApprovalKey] = raw }, TwoLevelApprovalKey);

    private static long? PositiveLong(Dictionary<string, string> rows, string key) =>
        Parse(rows, key) is { ValueKind: JsonValueKind.Number } e && e.TryGetInt64(out var v) && v > 0 ? v : null;

    private static JsonElement? Parse(Dictionary<string, string> rows, string key)
    {
        if (!rows.TryGetValue(key, out var raw))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(raw);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int Int(Dictionary<string, string> rows, string key, int fallback) =>
        Parse(rows, key) is { ValueKind: JsonValueKind.Number } e && e.TryGetInt32(out var v) ? v : fallback;

    private static decimal Dec(Dictionary<string, string> rows, string key, decimal fallback) =>
        Parse(rows, key) is { } e
            ? e.ValueKind == JsonValueKind.Number && e.TryGetDecimal(out var v) ? v
                : e.ValueKind == JsonValueKind.String && decimal.TryParse(e.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var s) ? s : fallback
            : fallback;

    private static bool Bool(Dictionary<string, string> rows, string key, bool fallback) =>
        Parse(rows, key) is { } e && e.ValueKind is JsonValueKind.True or JsonValueKind.False ? e.GetBoolean() : fallback;

    private static string? Str(Dictionary<string, string> rows, string key) =>
        Parse(rows, key) is { ValueKind: JsonValueKind.String } e ? e.GetString() : null;

    private static List<string>? Strings(Dictionary<string, string> rows, string key) =>
        Parse(rows, key) is { ValueKind: JsonValueKind.Array } e
            ? [.. e.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!)]
            : null;
}

/// <summary>Giá trị khoá fee_schedule_hdnd (transaction V008). Mức null là chưa có nghị quyết (CC-51).</summary>
/// <param name="ResolutionNo">Số hiệu nghị quyết.</param>
/// <param name="ChangeRegistrationFeeVnd">Phí đăng ký biến động đất đai, đồng.</param>
/// <param name="AppraisalFeeVnd">Phí thẩm định hồ sơ, đồng.</param>
/// <param name="MortgageRegistrationFeeVnd">Phí đăng ký thế chấp, đồng (khoá thêm ở transaction V009).</param>
public sealed record FeeScheduleHdnd(string? ResolutionNo, long? ChangeRegistrationFeeVnd, long? AppraisalFeeVnd, long? MortgageRegistrationFeeVnd = null)
{
    /// <summary>Chưa có mức nào.</summary>
    public static FeeScheduleHdnd Empty { get; } = new(null, null, null, null);

    /// <summary>Đọc đối tượng JSON; trường thiếu, null hoặc âm giữ null.</summary>
    public static FeeScheduleHdnd Parse(JsonElement? value)
    {
        if (value is not { ValueKind: JsonValueKind.Object } o)
        {
            return Empty;
        }

        return new FeeScheduleHdnd(
            o.TryGetProperty("resolution_no", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null,
            Money(o, "change_registration_fee_vnd"),
            Money(o, "appraisal_fee_vnd"),
            Money(o, "mortgage_registration_fee_vnd"));
    }

    private static long? Money(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n >= 0 ? n : null;
}

/// <summary>Tham số của bản triển khai (appsettings, mục Transaction).</summary>
public sealed class CaseOptions
{
    /// <summary>Tên mục cấu hình.</summary>
    public const string SectionName = "Transaction";

    /// <summary>
    /// Trạng thái công dân được rút hồ sơ. CẦN CHỐT: CC-119 — đề xuất của tài liệu: chỉ draft và published.
    /// </summary>
    public string[] WithdrawableStates { get; set; } = ["draft", "published"];

    /// <summary>
    /// Giờ kết thúc ngày làm việc dùng tính hạn bước. CẦN CHỐT: BR-051 — khung giờ làm việc chính thức.
    /// </summary>
    public TimeOnly EndOfWorkingDay { get; set; } = new(17, 0);

    /// <summary>
    /// Toà án nhân dân đã liên thông chưa. CẦN CHỐT: EC-02 — mặc định chưa, nên EC-02 và phần Toà án của EC-03 là manual_check.
    /// </summary>
    public bool CourtConnected { get; set; }

    /// <summary>
    /// Kiểm bổ sung thứ năm (EC-05) fail có chặn gửi hồ sơ không. CẦN CHỐT: EC-05 (chương 01 mục 6.1) — mặc định không chặn;
    /// riêng BR-085 (thế chấp chặn transfer, gift) luôn chặn.
    /// </summary>
    public bool BlockSubmitWhenSupplementaryFailed { get; set; }

    /// <summary>
    /// Kiểm bổ sung thứ năm "không bị hạn chế quyền" không đạt có chặn duyệt hồ sơ không. CẦN CHỐT: CC-167 — tài liệu chưa
    /// có quy tắc chặn (docs/04 mục 3.7, chưa có khoá system_setting); mặc định chỉ cảnh báo (ghi supplementary_warning
    /// vào nhật ký kiểm toán), không chặn. BR-085 (thế chấp chặn transfer, gift) vẫn luôn chặn qua văn bản ngăn chặn.
    /// </summary>
    public bool BlockApproveWhenSupplementaryFailed { get; set; }

    /// <summary>Cơ quan xác thực ghi trên tin rao bán (listing.verified_by_agency).</summary>
    public string VerifiedByAgency { get; set; } = "Văn phòng Đăng ký đất đai";

    /// <summary>Chu kỳ job hẹn giờ (hết hạn bổ sung, quá hạn SLA).</summary>
    public TimeSpan TimerInterval { get; set; } = TimeSpan.FromMinutes(5);
}
