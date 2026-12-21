using System.Text.Json.Nodes;
using Gddd.DataScope;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Reporting.Application.Queries;
using Gddd.Reporting.Domain;

namespace Gddd.Reporting.Application.Commands;

/// <summary>Thân PUT /admin/data-quality/thresholds/{code} đã đọc.</summary>
/// <param name="Value">value.</param>
/// <param name="Severity">severity.</param>
/// <param name="BlocksTransaction">blocks_transaction.</param>
/// <param name="IsActive">is_active.</param>
/// <param name="BasisNote">basis_note.</param>
public sealed record ThresholdChange(decimal Value, DataQualitySeverity? Severity, bool? BlocksTransaction, bool? IsActive, string? BasisNote);

/// <summary>
/// Chất lượng dữ liệu (docs/04 mục 3.23). Ngưỡng (QT-DQ4) đọc, sửa trên reporting.data_quality_threshold; ba đường
/// đọc (danh sách, chi tiết, tổng hợp) đọc fact_sync_error từ kho báo cáo qua đường CDC/dbt (QT-DQ7), lọc phạm vi ở
/// tầng truy vấn. Đường resolve vẫn trả 503 INTEGRATION_NOT_CONNECTED tới khi CC-234 chốt.
/// </summary>
public sealed partial class DataQualityCommands(IReportingRepository repository, IReportStore store, LegacyProvinceNameOptions legacyNames, TimeProvider time)
{
    /// <summary>GET /admin/data-quality/thresholds.</summary>
    public async Task<JsonObject> ListThresholdsAsync(PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        var result = await repository.ListThresholdsAsync(page, cancellationToken);
        var items = new JsonArray();
        foreach (var t in result.Items)
        {
            items.Add((JsonNode)View(t));
        }

        return Json.Envelope(items, Json.PageMeta(page, result.TotalItems));
    }

    /// <summary>PUT /admin/data-quality/thresholds/{code}: If-Match bắt buộc; ghi audit config_change với giá trị cũ, mới.</summary>
    public async Task<JsonObject> UpdateThresholdAsync(OfficerActor actor, string code, string? ifMatch, ThresholdChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(change);
        PeriodicReportCommands.RequireIfMatch(ifMatch);
        var threshold = await repository.FindThresholdAsync(code, cancellationToken) ?? throw new GdddException(ErrorCodes.NotFound);
        var version = ParseVersion(ifMatch!);
        repository.ExpectVersion(threshold, version);
        var before = View(threshold);
        var now = time.GetUtcNow();
        threshold.Update(change.Value, change.Severity, change.BlocksTransaction, change.IsActive, change.BasisNote, actor.OfficerId, now);
        repository.RecordAudit(new AuditEntry
        {
            Category = AuditCategory.ConfigChange,
            ActionCode = "data_quality.threshold_update",
            ActionLabel = "Sửa ngưỡng chất lượng dữ liệu",
            ActorRoleCode = actor.AuthorityRole,
            TargetType = "data_quality_threshold",
            TargetLabel = threshold.Code,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = AdminReportQueries.SourceService,
            Details = new JsonObject { ["old_value"] = before, ["new_value"] = View(threshold) },
        }, actor.ToEventActor(), actor.RequestId, now);
        await repository.SaveAsync(cancellationToken);
        return Json.Envelope(View(threshold));
    }

    /// <summary>Các đường cần sync_error_queue: luôn 503 sau khi đã kiểm quyền ở tầng gọi.</summary>
    public static GdddException IssuesNotConnected() =>
        new(ErrorCodes.IntegrationNotConnected, "Danh sách bản ghi lệch nằm ở land-parcel-service; kênh đọc chưa có.");

    private static int ParseVersion(string ifMatch)
    {
        string? normalized;
        try
        {
            normalized = Gddd.Signing.SignedAction.NormalizeTargetVersion(ifMatch);
        }
        catch (ArgumentException ex)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("If-Match", "invalid_value")], innerException: ex);
        }

        return int.TryParse(normalized, System.Globalization.CultureInfo.InvariantCulture, out var v)
            ? v
            : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("If-Match", "invalid_value")]);
    }

    /// <summary>DataQualityThreshold của hợp đồng.</summary>
    public static JsonObject View(DataQualityThreshold t) => new()
    {
        ["code"] = t.Code,
        ["name"] = t.Name,
        ["value_type"] = EnumText.Of(t.ValueType),
        ["value"] = t.Value,
        ["min_value"] = t.MinValue,
        ["max_value"] = t.MaxValue,
        ["severity"] = EnumText.Of(t.Severity),
        ["flag_error_code"] = EnumText.Of(t.FlagErrorCode),
        ["blocks_transaction"] = t.BlocksTransaction,
        ["is_active"] = t.IsActive,
        ["basis_note"] = t.BasisNote,
        ["effective_from"] = Json.Time(t.EffectiveFrom),
        ["updated_by"] = t.UpdatedBy is { } u ? new JsonObject { ["id"] = u.ToString("D") } : null,
        ["updated_at"] = Json.Time(t.UpdatedAt),
        ["version"] = t.Version,
    };
}
