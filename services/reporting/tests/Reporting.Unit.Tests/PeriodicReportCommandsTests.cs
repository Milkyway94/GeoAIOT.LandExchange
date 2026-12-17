using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Reporting.Application;
using Gddd.Reporting.Domain;

namespace Gddd.Reporting.Unit.Tests;

public sealed class PeriodicReportCommandsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 3, 0, 0, TimeSpan.Zero);
    private readonly FakeRepository _repository = new();
    private readonly FakeReportStore _store = new();

    private PeriodicReportCommands Commands(FakeSignatures signatures) =>
        new(_repository, _store, signatures, new ReportDefinitionsOptions(), new LegacyProvinceNameOptions(), new FixedTime(Now));

    private PeriodicReport Seed()
    {
        var schedule = PeriodicReportSchedule.Create("bc-quy-gia-lap", "Báo cáo quý (giả lập)", ReportFrequency.Quarterly, 15, "Sở (giả lập)", "city", Now);
        _repository.Schedules.Add(schedule);
        var report = PeriodicReport.Open(schedule, ReportPeriod.LastCompleted(ReportFrequency.Quarterly, new DateOnly(2026, 12, 1)), null, null, TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh"), Now);
        _repository.Reports.Add(report);
        return report;
    }

    private static JsonObject Signed() => new()
    {
        ["signature"] = new JsonObject { ["signature_id"] = "chu-ky-gia-lap", ["certificate_serial"] = "SERIAL-GIA-LAP" },
    };

    [Fact]
    public async Task Finalize_requires_signature_and_rejects_invalid_signature()
    {
        var report = Seed();
        var preparer = Officers.Actor(Officers.Statistics, "statistics_officer", ReportingPermissions.PeriodicPrepare);
        await Commands(new FakeSignatures()).PrepareAsync(preparer, report.Id, "\"1\"", null, CancellationToken.None);
        var leader = Officers.Actor(Officers.Leader, "unit_leader", ReportingPermissions.PeriodicFinalize);

        var missing = await Assert.ThrowsAsync<GdddException>(() => Commands(new FakeSignatures()).FinalizeAsync(leader, report.Id, "\"2\"", [], CancellationToken.None));
        Assert.Equal(ErrorCodes.AuthSignatureRequired, missing.Definition.Code);

        var invalid = await Assert.ThrowsAsync<GdddException>(() => Commands(new FakeSignatures(valid: false)).FinalizeAsync(leader, report.Id, "\"2\"", Signed(), CancellationToken.None));
        Assert.Equal(ErrorCodes.AuthSignatureInvalid, invalid.Definition.Code);
        Assert.NotEqual(PeriodicReportStatus.Finalized, report.Status);
    }

    [Fact]
    public async Task Finalize_records_audit_with_mandatory_ledger_record()
    {
        var report = Seed();
        var preparer = Officers.Actor(Officers.Statistics, "statistics_officer", ReportingPermissions.PeriodicPrepare);
        await Commands(new FakeSignatures()).PrepareAsync(preparer, report.Id, "\"1\"", "Ghi chú giả lập", CancellationToken.None);
        Assert.Equal(PeriodicReportCommands.PrepareAction, _repository.Audits[^1].ActionCode);

        var signatures = new FakeSignatures();
        var leader = Officers.Actor(Officers.Leader, "unit_leader", ReportingPermissions.PeriodicFinalize);
        var body = await Commands(signatures).FinalizeAsync(leader, report.Id, "\"2\"", Signed(), CancellationToken.None);

        Assert.Equal(PeriodicReportStatus.Finalized, report.Status);
        var audit = _repository.Audits[^1];
        Assert.Equal(PeriodicReportCommands.FinalizeAction, audit.ActionCode);
        Assert.NotNull(audit.LedgerRecord);
        Assert.Equal(LedgerRecordType.PeriodicReportFinalize, audit.LedgerRecord!.RecordType);
        var signed = Assert.Single(signatures.Calls);
        Assert.Equal(PeriodicReportCommands.FinalizeAction, signed.ActionCode);
        // Không bao giờ hiển thị mã giả: mốc sổ cái chỉ ở trạng thái chờ.
        Assert.Equal("pending", body["data"]!["anchor"]!["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Preparer_cannot_finalize_own_report()
    {
        var report = Seed();
        var both = Officers.Actor(Officers.Statistics, "statistics_officer", ReportingPermissions.PeriodicPrepare, ReportingPermissions.PeriodicFinalize);
        await Commands(new FakeSignatures()).PrepareAsync(both, report.Id, "\"1\"", null, CancellationToken.None);
        var ex = await Assert.ThrowsAsync<GdddException>(() => Commands(new FakeSignatures()).FinalizeAsync(both, report.Id, "\"2\"", Signed(), CancellationToken.None));
        Assert.Equal(ErrorCodes.PublishSelfApprovalForbidden, ex.Definition.Code);
    }

    [Fact]
    public async Task Stale_if_match_is_a_conflict()
    {
        var report = Seed();
        var preparer = Officers.Actor(Officers.Statistics, "statistics_officer", ReportingPermissions.PeriodicPrepare);
        var ex = await Assert.ThrowsAsync<GdddException>(() => Commands(new FakeSignatures()).PrepareAsync(preparer, report.Id, "\"7\"", null, CancellationToken.None));
        Assert.Equal(ErrorCodes.ConflictStaleVersion, ex.Definition.Code);
    }

    [Fact]
    public async Task Overdue_transition_emits_one_event_without_figures()
    {
        // Kỳ quý 3/2026 hạn 15/10/2026, đã quá hạn tại Now; Seed() mở kỳ ở overdue sẵn nên dùng lịch riêng.
        var schedule = PeriodicReportSchedule.Create("bc-thang-gia-lap", "Báo cáo tháng (giả lập)", ReportFrequency.Monthly, 0, "Sở (giả lập)", "city", Now);
        _repository.Schedules.Add(schedule);
        var (opened, _) = await Commands(new FakeSignatures()).RunScheduleAsync(CancellationToken.None);
        Assert.Equal(1, opened);
        var report = Assert.Single(_repository.Reports);
        var events = _repository.Events.Where(e => e.Name == PeriodicReportCommands.OverdueEvent).ToList();
        Assert.Equal(PeriodicReportStatus.Overdue, report.Status);
        Assert.Single(events);

        // Lần chạy sau không phát lại.
        await Commands(new FakeSignatures()).RunScheduleAsync(CancellationToken.None);
        Assert.Equal(events.Count, _repository.Events.Count(e => e.Name == PeriodicReportCommands.OverdueEvent));
        foreach (var (_, payload) in events)
        {
            Assert.False(payload.ContainsKey("figures"));
            Assert.Equal(report.Id.ToString("D"), payload["periodic_report_id"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task Adjustment_only_for_finalized_and_marks_original_adjusted_when_finalized()
    {
        var report = Seed();
        var preparer = Officers.Actor(Officers.Statistics, "statistics_officer", ReportingPermissions.PeriodicPrepare);
        var leader = Officers.Actor(Officers.Leader, "unit_leader", ReportingPermissions.PeriodicFinalize);
        var notYet = await Assert.ThrowsAsync<GdddException>(() => Commands(new FakeSignatures()).AdjustAsync(preparer, report.Id, "Điều chỉnh số liệu (giả lập)", CancellationToken.None));
        Assert.Equal(ErrorCodes.CaseInvalidTransition, notYet.Definition.Code);

        await Commands(new FakeSignatures()).PrepareAsync(preparer, report.Id, "\"1\"", null, CancellationToken.None);
        await Commands(new FakeSignatures()).FinalizeAsync(leader, report.Id, "\"2\"", Signed(), CancellationToken.None);
        var shortReason = await Assert.ThrowsAsync<GdddException>(() => Commands(new FakeSignatures()).AdjustAsync(preparer, report.Id, "ngắn", CancellationToken.None));
        Assert.Equal(ErrorCodes.ValidationFailed, shortReason.Definition.Code);

        var created = await Commands(new FakeSignatures()).AdjustAsync(preparer, report.Id, "Điều chỉnh số liệu (giả lập)", CancellationToken.None);
        var adjustment = _repository.Reports.Single(r => r.IsAdjustment);
        Assert.Equal(report.Id.ToString("D"), created["data"]!["adjusts_report_id"]!.GetValue<string>());
        Assert.Equal(PeriodicReportStatus.Preparing, adjustment.Status);
        Assert.Equal(report.DueAt, adjustment.DueAt);
        Assert.Equal(PeriodicReportCommands.AdjustAction, _repository.Audits[^1].ActionCode);
        Assert.False(adjustment.MarkOverdueIfPastDue(Now.AddYears(1)));

        var again = await Assert.ThrowsAsync<GdddException>(() => Commands(new FakeSignatures()).AdjustAsync(preparer, report.Id, "Một bản điều chỉnh khác (giả lập)", CancellationToken.None));
        Assert.Equal(ErrorCodes.CaseInvalidTransition, again.Definition.Code);

        await Commands(new FakeSignatures()).PrepareAsync(preparer, adjustment.Id, "\"1\"", null, CancellationToken.None);
        await Commands(new FakeSignatures()).FinalizeAsync(leader, adjustment.Id, "\"2\"", Signed(), CancellationToken.None);
        Assert.Equal(PeriodicReportStatus.Finalized, adjustment.Status);
        Assert.Equal(PeriodicReportStatus.Adjusted, report.Status);
        Assert.NotNull(report.SignatureInfo);
    }
}
