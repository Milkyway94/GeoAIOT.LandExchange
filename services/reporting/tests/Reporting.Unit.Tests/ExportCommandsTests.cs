using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Reporting.Application;
using Gddd.Reporting.Domain;
using Microsoft.Extensions.Logging.Abstractions;

namespace Gddd.Reporting.Unit.Tests;

public sealed class ExportCommandsTests
{
    private readonly FakeRepository _repository = new();
    private readonly FakeReportStore _store = new();
    private readonly FakeStorage _storage = new();
    private readonly FixedTime _time = new(new DateTimeOffset(2026, 12, 1, 3, 0, 0, TimeSpan.Zero));

    private ExportCommands Commands(int? threshold) => new(
        _repository,
        new ExportBuilder(_store, new ReportDefinitionsOptions()),
        _storage,
        new FakeSettings(threshold),
        new FakeScopes(),
        new ExportOptions(),
        _time,
        NullLogger<ExportCommands>.Instance);

    private static CreateExportCommand Volume(string format = ExportFormats.Csv) =>
        new(ReportCodes.CaseVolume, format, new JsonObject { ["period_from"] = "2026-01-01", ["period_to"] = "2026-03-31" }, "Báo cáo quý (giả lập)");

    private static OfficerActor Requester(params string[] permissions) =>
        Officers.Actor(Officers.Statistics, "statistics_officer", [ReportingPermissions.ReportRead, .. permissions]);

    [Fact]
    public async Task Small_export_is_completed_immediately_with_file_and_audit()
    {
        var result = await Commands(threshold: 10).CreateAsync(Officers.CityWide(Officers.Statistics), Requester(ReportingPermissions.ExportSmall), Volume(), CancellationToken.None);

        Assert.False(result.ApprovalRequired);
        var request = Assert.Single(_repository.Exports);
        Assert.Equal(ExportRequestStatus.Completed, request.Status);
        Assert.Equal(3, request.ActualRecordCount);
        Assert.Single(_storage.Files);
        Assert.Equal("export.request", Assert.Single(_repository.Audits).ActionCode);
        Assert.Equal(1, _repository.Saves);
        Assert.Equal("completed", result.Body["data"]!["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Large_export_waits_for_approval_and_stores_no_file()
    {
        var result = await Commands(threshold: 2).CreateAsync(Officers.CityWide(Officers.Statistics), Requester(ReportingPermissions.ExportLarge), Volume(), CancellationToken.None);

        Assert.True(result.ApprovalRequired);
        Assert.Empty(_storage.Files);
        Assert.Equal(ErrorCodes.ExportApprovalRequired, result.Body["meta"]!["code"]!.GetValue<string>());
        Assert.Equal(ExportRequestStatus.PendingApproval, _repository.Exports[0].Status);
    }

    [Fact]
    public async Task Large_export_without_export_large_permission_is_denied()
    {
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            Commands(threshold: 2).CreateAsync(Officers.CityWide(Officers.Statistics), Requester(ReportingPermissions.ExportSmall), Volume(), CancellationToken.None));
        Assert.Equal(ErrorCodes.PermissionDenied, ex.Definition.Code);
        Assert.Empty(_repository.Exports);
    }

    [Fact]
    public async Task Approval_by_other_officer_generates_file_and_records_both_steps()
    {
        var commands = Commands(threshold: 2);
        await commands.CreateAsync(Officers.CityWide(Officers.Statistics), Requester(ReportingPermissions.ExportLarge), Volume(ExportFormats.Xlsx), CancellationToken.None);
        var id = _repository.Exports[0].Id;

        var self = await Assert.ThrowsAsync<GdddException>(() => commands.DecideAsync(Requester(ReportingPermissions.ExportApprove), id, "approve", null, CancellationToken.None));
        Assert.Equal(ErrorCodes.PublishSelfApprovalForbidden, self.Definition.Code);

        var leader = Officers.Actor(Officers.Leader, "unit_leader", ReportingPermissions.ExportApprove);
        await commands.DecideAsync(leader, id, "approve", "Đồng ý (giả lập)", CancellationToken.None);

        Assert.Equal(ExportRequestStatus.Completed, _repository.Exports[0].Status);
        Assert.Equal(["export.request", "export.approve", "export.generate"], _repository.Audits.Select(a => a.ActionCode));
        Assert.Single(_storage.Files);
    }

    [Fact]
    public async Task Only_requester_can_download_and_each_download_is_audited()
    {
        var commands = Commands(threshold: 10);
        await commands.CreateAsync(Officers.CityWide(Officers.Statistics), Requester(ReportingPermissions.ExportSmall), Volume(), CancellationToken.None);
        var id = _repository.Exports[0].Id;

        var other = Officers.Actor(Officers.Leader, "unit_leader", ReportingPermissions.ExportApprove, ReportingPermissions.ExportSmall);
        await Assert.ThrowsAsync<GdddException>(() => commands.DownloadAsync(other, id, CancellationToken.None));

        var body = await commands.DownloadAsync(Requester(ReportingPermissions.ExportSmall), id, CancellationToken.None);
        Assert.StartsWith("http://kho-gia-lap/exports/", body["data"]!["url"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("report.download", _repository.Audits[^1].ActionCode);
        Assert.Equal(1, _repository.Exports[0].DownloadCount);
    }

    [Theory]
    [InlineData(ReportCodes.AuditTrail, ErrorCodes.PermissionDenied)]
    [InlineData(ReportCodes.CaseVolume, ErrorCodes.ValidationFailed)]
    public async Task Unsupported_exports_are_refused_without_writing(string code, string expected)
    {
        var command = new CreateExportCommand(code, code == ReportCodes.CaseVolume ? ExportFormats.Pdf : ExportFormats.Csv, Volume().Filters, null);
        var ex = await Assert.ThrowsAsync<GdddException>(() =>
            Commands(10).CreateAsync(Officers.CityWide(Officers.Statistics), Requester(ReportingPermissions.ExportSmall), command, CancellationToken.None));
        Assert.Equal(expected, ex.Definition.Code);
        Assert.Empty(_repository.Exports);
        Assert.Empty(_repository.Audits);
    }

    [Fact]
    public async Task Background_generation_never_generates_pending_requests()
    {
        var commands = Commands(threshold: 2);
        await commands.CreateAsync(Officers.CityWide(Officers.Statistics), Requester(ReportingPermissions.ExportLarge), Volume(), CancellationToken.None);
        Assert.Equal(0, await commands.GeneratePendingAsync(10, CancellationToken.None));
        Assert.Equal(ExportRequestStatus.PendingApproval, _repository.Exports[0].Status);
    }
}
