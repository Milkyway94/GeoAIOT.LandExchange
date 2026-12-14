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
}
