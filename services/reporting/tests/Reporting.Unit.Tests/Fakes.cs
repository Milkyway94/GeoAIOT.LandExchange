using System.Net;
using Gddd.DataScope;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Reporting.Application;
using Gddd.Reporting.Domain;
using Gddd.Signing;

namespace Gddd.Reporting.Unit.Tests;

/// <summary>Dữ liệu giả lập của kiểm thử đơn vị (không phải cán bộ, mã đơn vị thật).</summary>
internal static class Officers
{
    public static readonly Guid Statistics = Guid.Parse("0193b7c2-0000-7000-8000-0000000000c1");
    public static readonly Guid Leader = Guid.Parse("0193b7c2-0000-7000-8000-0000000000c2");
    public static readonly Guid Admin = Guid.Parse("0193b7c2-0000-7000-8000-0000000000c3");

    public static OfficerActor Actor(Guid id, string role, params string[] permissions) =>
        new(id, [role], permissions.ToHashSet(StringComparer.Ordinal), false, "req-gia-lap", IPAddress.Loopback, "kiem-thu", "phien-gia-lap", null);

    public static DataScopeContext CityWide(Guid id, string role = "statistics_officer") => DataScopeContext.ForOfficer(id, [role], true, [], true);
}

/// <summary>Kho nghiệp vụ trong bộ nhớ; ghi nhận bản ghi kiểm toán và số lần lưu.</summary>
internal sealed class FakeRepository : IReportingRepository
{
    public List<ExportRequest> Exports { get; } = [];

    public List<PeriodicReport> Reports { get; } = [];

    public List<PeriodicReportSchedule> Schedules { get; } = [];

    public List<DataQualityThreshold> Thresholds { get; } = [];

    public List<AuditEntry> Audits { get; } = [];

    public int Saves { get; private set; }

    public Task<ExportRequest?> FindExportAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Exports.FirstOrDefault(e => e.Id == id));

    public Task<IReadOnlyList<ExportRequest>> ListGeneratableExportsAsync(int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExportRequest>>([.. Exports.Where(e => e.Status == ExportRequestStatus.Approved).Take(limit)]);

    public void AddExport(ExportRequest request) => Exports.Add(request);

    public Task<PeriodicReport?> FindPeriodicReportAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Reports.FirstOrDefault(r => r.Id == id));

    public Task<PageResult<PeriodicReport>> ListPeriodicReportsAsync(PageRequest page, CancellationToken cancellationToken) =>
        Task.FromResult(new PageResult<PeriodicReport>([.. Reports], Reports.Count));

    public Task<IReadOnlyList<PeriodicReport>> ListPastDueOpenReportsAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PeriodicReport>>([.. Reports.Where(r => r.DueAt < now && !r.IsClosed && !r.IsAdjustment)]);

    public List<(string Name, System.Text.Json.Nodes.JsonObject Payload)> Events { get; } = [];

    public Task<PeriodicReport?> FindOpenAdjustmentAsync(Guid originalId, CancellationToken cancellationToken) =>
        Task.FromResult(Reports.FirstOrDefault(r => r.AdjustsReportId == originalId && !r.IsClosed));

    public void Enqueue(string eventName, string aggregateId, EventActor actor, string? requestId, DateTimeOffset occurredAt, System.Text.Json.Nodes.JsonObject payload) =>
        Events.Add((eventName, payload));

    public Task<bool> PeriodExistsAsync(string scheduleCode, string periodLabel, string? adminUnitCode, Guid? registryBranchId, CancellationToken cancellationToken) =>
        Task.FromResult(Reports.Any(r => r.ScheduleCode == scheduleCode && r.PeriodLabel == periodLabel && r.ScopeAdminUnitCode == adminUnitCode));

    public void AddPeriodicReport(PeriodicReport report) => Reports.Add(report);

    public Task<PeriodicReportSchedule?> FindScheduleAsync(string code, CancellationToken cancellationToken) => Task.FromResult(Schedules.FirstOrDefault(s => s.Code == code));

    public Task<PageResult<PeriodicReportSchedule>> ListSchedulesAsync(PageRequest page, CancellationToken cancellationToken) =>
        Task.FromResult(new PageResult<PeriodicReportSchedule>([.. Schedules], Schedules.Count));

    public Task<IReadOnlyList<PeriodicReportSchedule>> ListActiveSchedulesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PeriodicReportSchedule>>([.. Schedules.Where(s => s.IsActive)]);

    public Task<DataQualityThreshold?> FindThresholdAsync(string code, CancellationToken cancellationToken) => Task.FromResult(Thresholds.FirstOrDefault(t => t.Code == code));

    public Task<PageResult<DataQualityThreshold>> ListThresholdsAsync(PageRequest page, CancellationToken cancellationToken) =>
        Task.FromResult(new PageResult<DataQualityThreshold>([.. Thresholds], Thresholds.Count));

    public Task<IReadOnlyList<DataQualityThreshold>> ListAllThresholdsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DataQualityThreshold>>([.. Thresholds]);

    public Guid RecordAudit(AuditEntry entry, EventActor actor, string? requestId, DateTimeOffset occurredAt)
    {
        Audits.Add(entry);
        return Guid.NewGuid();
    }

    public Task SaveAsync(CancellationToken cancellationToken)
    {
        Saves++;
        return Task.CompletedTask;
    }

    public void ExpectVersion(object entity, int expectedVersion)
    {
        var version = entity switch
        {
            PeriodicReport r => r.Version,
            PeriodicReportSchedule s => s.Version,
            DataQualityThreshold t => t.Version,
            _ => throw new ArgumentException("Không hỗ trợ.", nameof(entity)),
        };
        if (version != expectedVersion)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion);
        }
    }
}

/// <summary>Kho báo cáo giả: trả số cố định, ghi lại phạm vi đã nhận.</summary>
internal sealed class FakeReportStore : IReportStore
{
    public DateTimeOffset? AggregatedAt { get; set; } = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    public int MonthRows { get; set; } = 3;

    public List<DataScopeContext> Scopes { get; } = [];

    public Task<DateTimeOffset?> AggregatedAtAsync(CancellationToken cancellationToken) => Task.FromResult(AggregatedAt);

    public Task<CaseTotals> CaseTotalsAsync(DataScopeContext scope, CaseFilter filter, CaseDefinitions definitions, CancellationToken cancellationToken)
    {
        Scopes.Add(scope);
        return Task.FromResult(new CaseTotals(4, 1_000_000_000));
    }

    public Task<long> AwaitingVerificationAsync(DataScopeContext scope, CaseDefinitions definitions, CancellationToken cancellationToken) => Task.FromResult(1L);

    public Task<long> OverdueOpenCasesAsync(DataScopeContext scope, CaseDefinitions definitions, CancellationToken cancellationToken) => Task.FromResult(1L);

    public Task<IReadOnlyList<AreaRow>> CasesByAreaAsync(DataScopeContext scope, AreaGrouping grouping, CaseFilter current, TimeRange previous, CaseDefinitions definitions, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AreaRow>>([]);

    public Task<IReadOnlyList<MonthTotals>> CasesByMonthAsync(DataScopeContext scope, CaseFilter filter, CaseDefinitions definitions, CancellationToken cancellationToken)
    {
        Scopes.Add(scope);
        return Task.FromResult<IReadOnlyList<MonthTotals>>([.. Enumerable.Range(1, MonthRows).Select(m => new MonthTotals($"2026-{m:00}", new CaseTotals(m, m * 1000L)))]);
    }

    public Task<IReadOnlyList<CaseTypeTotals>> CasesByTypeAsync(DataScopeContext scope, CaseFilter filter, CaseDefinitions definitions, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CaseTypeTotals>>([new CaseTypeTotals("transfer", new CaseTotals(2, 100), 1, 0, 1)]);

    public Task<IReadOnlyList<ConditionTotals>> Article55Async(DataScopeContext scope, CaseFilter filter, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ConditionTotals>>([new ConditionTotals("has_certificate", 1, 0, 0, 0, 0)]);

    public Task<IReadOnlyList<StepTotals>> StepsAsync(DataScopeContext scope, CaseFilter filter, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StepTotals>>([new StepTotals(3, 2, 1)]);

    public Task<IReadOnlyList<RevenueRow>> RevenueAsync(DataScopeContext scope, TimeRange range, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RevenueRow>>([new RevenueRow("registration_fee", "2026-11", 5_000_000, 1)]);

    public Task<IReadOnlyList<EscrowRow>> EscrowAsync(DataScopeContext scope, TimeRange range, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<EscrowRow>>([]);

    public Task<long> DigitizedParcelsAsync(DataScopeContext scope, CancellationToken cancellationToken) => Task.FromResult(2L);

    public Task<IReadOnlyList<DigitizationUnit>> DigitizationByUnitAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<DigitizationUnit>>([]);

    public Task<IReadOnlyList<DimensionRef>> AdminUnitsAsync(IReadOnlyCollection<string> codes, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DimensionRef>>([]);

    public Task<DimensionRef?> LandTypeAsync(string code, CancellationToken cancellationToken) => Task.FromResult<DimensionRef?>(null);

    public Task<PriceStats> PublishedPriceStatsAsync(string? adminUnitCode, string? landTypeCode, TimeRange range, CancellationToken cancellationToken) =>
        Task.FromResult(new PriceStats(2, 10, 15, 20));

    public Task<IReadOnlyList<(string Month, long? Median)>> PublishedPriceMonthlyAsync(string? adminUnitCode, string? landTypeCode, TimeRange range, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<(string Month, long? Median)>>([("2026-11", 15)]);

    public Task<IReadOnlyList<PublishedPrice>> PublishedPricesAsync(string? adminUnitCode, string? landTypeCode, TimeRange range, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PublishedPrice>>([new PublishedPrice("2026-11", "GL001", "ODT", null, 100m, 10)]);

    public DataQualityIssueRow? Issue { get; set; }

    public Task<PageResult<DataQualityIssueRow>> ListDataQualityIssuesAsync(DataScopeContext scope, DataQualityIssueFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        Scopes.Add(scope);
        return Task.FromResult(new PageResult<DataQualityIssueRow>(Issue is null ? [] : [Issue], Issue is null ? 0 : 1));
    }

    public Task<DataQualityIssueRow?> FindDataQualityIssueAsync(DataScopeContext scope, Guid id, CancellationToken cancellationToken)
    {
        Scopes.Add(scope);
        return Task.FromResult(Issue is not null && Issue.Id == id ? Issue : null);
    }

    public Task<DataQualitySummaryTotals> DataQualitySummaryAsync(DataScopeContext scope, CancellationToken cancellationToken)
    {
        Scopes.Add(scope);
        return Task.FromResult(new DataQualitySummaryTotals(1, 1, [new DataQualityCodeCount("e_area_diff", 1, 1)], [("2026-11", 1)]));
    }
}

internal sealed class FakeCaseListExports : ICaseListExportSource
{
    public int RowCount { get; set; } = 2;

    public byte[] Content { get; set; } = [1, 2, 3];

    public GdddException? Failure { get; set; }

    public List<(Guid OfficerId, Guid ExportRequestId, string Format, string FiltersJson)> CountCalls { get; } = [];

    public List<(Guid OfficerId, Guid ExportRequestId, string Format, string FiltersJson)> ExportCalls { get; } = [];

    public Task<int> CountAsync(Guid officerId, Guid exportRequestId, string format, string filtersJson, CancellationToken cancellationToken)
    {
        CountCalls.Add((officerId, exportRequestId, format, filtersJson));
        if (Failure is not null)
        {
            throw Failure;
        }

        return Task.FromResult(RowCount);
    }

    public Task<CaseListExportFile> ExportAsync(Guid officerId, Guid exportRequestId, string format, string filtersJson, CancellationToken cancellationToken)
    {
        ExportCalls.Add((officerId, exportRequestId, format, filtersJson));
        if (Failure is not null)
        {
            throw Failure;
        }

        return Task.FromResult(new CaseListExportFile(
            Content, "danh-sach-ho-so.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", RowCount));
    }
}

internal sealed class FakeStorage : IExportFileStorage
{
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

    public Task PutAsync(string key, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        Files.TryAdd(key, content);
        return Task.CompletedTask;
    }

    public Uri PresignGet(string key, TimeSpan lifetime, DateTimeOffset now, string downloadFileName) => new("http://kho-gia-lap/" + key);
}

internal sealed class FakeSettings(int? threshold = null) : ISystemSettings
{
    public Task<IReadOnlyDictionary<string, int>> GetIntsAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, int>>(threshold is { } t
            ? new Dictionary<string, int> { [ExportOptions.ApprovalSettingKey] = t, ["sla_step3_verify_days"] = 3 }
            : new Dictionary<string, int>());
}

internal sealed class FakeSignatures(bool valid = true) : ISignatureVerifier
{
    public List<SignedAction> Calls { get; } = [];

    public Task<SignatureCheck> VerifyAsync(SignatureBlock signature, Guid officerId, SignedAction action, CancellationToken cancellationToken)
    {
        Calls.Add(action);
        return Task.FromResult(new SignatureCheck(valid, valid ? null : "certificate_revoked", DateTimeOffset.UnixEpoch));
    }
}

internal sealed class FakeScopes : IOfficerScopeDirectory
{
    public Task<DataScopeContext> GetScopeAsync(Guid officerId, CancellationToken cancellationToken) =>
        Task.FromResult(Officers.CityWide(officerId));
}

internal sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}
