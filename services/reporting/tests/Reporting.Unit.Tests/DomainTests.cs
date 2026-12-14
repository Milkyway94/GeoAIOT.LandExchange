using Gddd.Errors;
using Gddd.Reporting.Domain;

namespace Gddd.Reporting.Unit.Tests;

public sealed class ExportRequestTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 3, 0, 0, TimeSpan.Zero);

    private static ExportRequest New(int estimated, int threshold = 500) =>
        ExportRequest.Create(Guid.NewGuid(), "KX-GIA-LAP", Officers.Statistics, ReportCodes.CaseVolume, "{}", ExportFormats.Csv, estimated, threshold, Now);

    [Fact]
    public void Approval_is_needed_only_above_threshold()
    {
        Assert.False(ExportRequest.NeedsApproval(500, 500));
        Assert.True(ExportRequest.NeedsApproval(501, 500));
    }

    [Fact]
    public void Requester_cannot_approve_own_request()
    {
        var request = New(900);
        var ex = Assert.Throws<GdddException>(() => request.Approve(Officers.Statistics, Now));
        Assert.Equal(ErrorCodes.PublishSelfApprovalForbidden, ex.Definition.Code);
    }

    [Fact]
    public void Reject_requires_note_and_closes_request()
    {
        var request = New(900);
        Assert.Throws<GdddException>(() => request.Reject(Officers.Leader, " ", Now));
        request.Reject(Officers.Leader, "Phạm vi quá rộng", Now);
        Assert.Equal(ExportRequestStatus.Rejected, request.Status);
        Assert.False(request.CanGenerate(10_000));
        Assert.Throws<GdddException>(() => request.Approve(Officers.Leader, Now));
    }

    [Fact]
    public void Download_requires_completed_unexpired_file()
    {
        var request = New(10);
        Assert.Throws<GdddException>(() => request.RegisterDownload(Now));
        request.Complete("exports/x.csv", 10, Now, TimeSpan.FromDays(1));
        request.RegisterDownload(Now.AddHours(1));
        Assert.Equal(1, request.DownloadCount);
        var expired = Assert.Throws<GdddException>(() => request.RegisterDownload(Now.AddDays(2)));
        Assert.Equal(ErrorCodes.NotFound, expired.Definition.Code);
    }

    [Fact]
    public void Export_codes_differ_for_uuid_v7_ids_created_in_the_same_minute()
    {
        // UUID v7 mang 48 bit mốc thời gian (ms) ở đầu: hai id sinh cách nhau dưới ~65 giây có chung 8 ký tự hex đầu.
        // Mã kết xuất là cột UNIQUE nên không được lấy từ phần mốc thời gian của id.
        var first = Guid.CreateVersion7(Now);
        var second = Guid.CreateVersion7(Now.AddSeconds(1));

        Assert.NotEqual(ExportRequest.NewExportCode(first, Now), ExportRequest.NewExportCode(second, Now));
    }

    [Fact]
    public void Export_code_keeps_display_format()
    {
        var code = ExportRequest.NewExportCode(Guid.CreateVersion7(Now), new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.FromHours(7)));

        Assert.Matches("^KX-20261201-[0-9A-F]{12}$", code);
    }

    [Fact]
    public void Unknown_report_code_is_rejected()
    {
        Assert.Throws<GdddException>(() =>
            ExportRequest.Create(Guid.NewGuid(), "KX", Officers.Statistics, "khong_co", "{}", ExportFormats.Csv, 1, 500, Now));
    }
}

public sealed class PeriodicReportTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 3, 0, 0, TimeSpan.Zero);

    private static PeriodicReport Open(DateTimeOffset now)
    {
        var schedule = PeriodicReportSchedule.Create("bc-quy-gia-lap", "Báo cáo quý (giả lập)", ReportFrequency.Quarterly, 15, "Sở (giả lập)", "city", now);
        var period = ReportPeriod.LastCompleted(ReportFrequency.Quarterly, new DateOnly(2026, 12, 1));
        return PeriodicReport.Open(schedule, period, null, null, TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh"), now);
    }

    [Fact]
    public void Last_completed_quarter_and_due_date_follow_vietnam_time()
    {
        var period = ReportPeriod.LastCompleted(ReportFrequency.Quarterly, new DateOnly(2026, 12, 1));
        Assert.Equal(new DateOnly(2026, 7, 1), period.From);
        Assert.Equal(new DateOnly(2026, 9, 30), period.To);
        Assert.Equal("Quý 3/2026", period.Label);
        var due = period.DueAt(15, TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh"));
        Assert.Equal(new DateTimeOffset(2026, 10, 15, 16, 59, 59, TimeSpan.Zero), due);
    }

    [Fact]
    public void Preparer_cannot_finalize_and_finalized_report_is_frozen()
    {
        var report = Open(Now);
        Assert.Throws<GdddException>(() => report.EnsureCanFinalize(Officers.Leader));
        report.Prepare(Officers.Statistics, "{\"a\":1}", Now);
        var self = Assert.Throws<GdddException>(() => report.EnsureCanFinalize(Officers.Statistics));
        Assert.Equal(ErrorCodes.PublishSelfApprovalForbidden, self.Definition.Code);
        report.Finalize(Officers.Leader, "{}", Now);
        Assert.Equal(PeriodicReportStatus.Finalized, report.Status);
        var frozen = Assert.Throws<GdddException>(() => report.Prepare(Officers.Statistics, "{\"a\":2}", Now));
        Assert.Equal(ErrorCodes.CaseInvalidTransition, frozen.Definition.Code);
        Assert.False(report.MarkOverdueIfPastDue(Now.AddYears(1)));
    }

    [Fact]
    public void Past_due_open_report_becomes_overdue_but_is_never_auto_finalized()
    {
        var report = Open(Now);
        Assert.Equal(PeriodicReportStatus.Overdue, report.Status);
        report.Prepare(Officers.Statistics, "{}", Now);
        Assert.Equal(PeriodicReportStatus.Overdue, report.Status);
        Assert.Null(report.FinalizedAt);
    }

    [Fact]
    public void Enum_text_matches_postgres_values()
    {
        Assert.Equal("pending_approval", EnumText.Of(ExportRequestStatus.PendingApproval));
        Assert.Equal("not_started", EnumText.Of(PeriodicReportStatus.NotStarted));
        Assert.Equal(PeriodicReportStatus.Overdue, EnumText.Parse<PeriodicReportStatus>("overdue"));
    }
}
