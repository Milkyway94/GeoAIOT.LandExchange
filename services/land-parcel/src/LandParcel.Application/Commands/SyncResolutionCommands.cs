using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Time;
using LandParcel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LandParcel.Application.Commands;

/// <summary>Sự kiện sync.error_resolved v1 (contracts/events/schemas/sync.error_resolved.v1.schema.json) đã đọc.</summary>
/// <param name="EventId">event_id của vỏ.</param>
/// <param name="RequestId">request_id của vỏ.</param>
/// <param name="DecidedBy">actor.id của vỏ khi actor.kind = officer: cán bộ ra quyết định.</param>
/// <param name="SyncErrorId">payload.sync_error_id.</param>
/// <param name="ParcelId">payload.parcel_id.</param>
/// <param name="IlisParcelId">payload.ilis_parcel_id.</param>
/// <param name="ResolutionAction">payload.resolution_action.</param>
/// <param name="AdminUnitCode">payload.admin_unit_code.</param>
/// <param name="UnlockParcel">payload.unlock_parcel.</param>
public sealed record SyncErrorResolvedEvent(
    Guid EventId,
    string? RequestId,
    Guid? DecidedBy,
    Guid SyncErrorId,
    Guid? ParcelId,
    string? IlisParcelId,
    string ResolutionAction,
    string? AdminUnitCode,
    bool UnlockParcel);

/// <summary>Kết quả xử lý sync.error_resolved.</summary>
public enum SyncResolutionHandling
{
    /// <summary>Đã ghi hệ quả (thay đổi bản sao hoặc bản ghi cần rà) trong một giao dịch.</summary>
    Applied,

    /// <summary>Đã xử lý cùng event_id trước đó, không ghi lần hai.</summary>
    AlreadyApplied,

    /// <summary>Không có gì phải làm (hệ quả đã có trên bản sao, hoặc hành động không đổi bản sao).</summary>
    NoChange,

    /// <summary>Lỗi không gắn thửa trên sàn (parcel_id rỗng).</summary>
    NotApplicable,

    /// <summary>Không có thửa với parcel_id của sự kiện.</summary>
    ParcelNotFound,
}

/// <summary>
/// Tiêu thụ sync.error_resolved (docs/04 QT-I6): integration-gateway đã ghi quyết định của cán bộ trên một lỗi
/// đồng bộ; service này thực hiện hệ quả trên bản sao thửa đất. Không ghi về iLIS và không sửa bảng của
/// integration-gateway (chỉ đọc sync_error_queue dưới phiên system, chính sách p_sync_error_system).
/// <list type="bullet">
/// <item>QT-I2 <c>confirm_external</c>: cập nhật bản sao theo iLIS (chủ sử dụng đọc lại qua IlisService; diện
/// tích theo external_value); <c>confirm_platform</c> giữ dữ liệu sàn, bản sao không đổi.</item>
/// <item>QT-I3 <c>select_admin_unit</c>: gán phường, xã cán bộ đã chọn trong danh sách ứng viên.</item>
/// <item>QT-I4 <c>unlock_parcel</c>: mở lại giao dịch khi không còn lỗi mở và không còn văn bản ngăn chặn.</item>
/// </list>
/// Mỗi hệ quả đổi bản sao ghi kiểm toán kèm bản ghi ghi mốc legal_data_change (ghi mốc ngay, ràng buộc 6) qua
/// outbox cùng giao dịch. Khử trùng theo event_id: parcel.synced phát kèm mang mã suy ra từ event_id.
/// </summary>
public sealed partial class SyncResolutionCommands(
    ILandParcelDb db,
    ActorContext actor,
    ICatalogProvider catalogProvider,
    IIlisLandUserSource landUserSource,
    CitizenOwnerLinker citizenLinks,
    TimeProvider timeProvider,
    ILogger<SyncResolutionCommands> logger)
{
    /// <summary>Năm giá trị của chk_seq_action.</summary>
    public static IReadOnlySet<string> Actions { get; } =
        new HashSet<string>(StringComparer.Ordinal) { "confirm_external", "confirm_platform", "select_admin_unit", "manual_assign", "no_action" };

    private const string UniqueViolation = "23505";

    /// <summary>Mã sự kiện parcel.synced ứng với một event_id nguồn (dấu đã xử lý).</summary>
    public static Guid MarkerEventId(Guid sourceEventId) =>
        DeterministicIds.From("sync.error_resolved/parcel.synced/" + sourceEventId.ToString("D"));

    /// <summary>Thực hiện hệ quả của một quyết định xử lý lỗi đồng bộ.</summary>
    public async Task<SyncResolutionHandling> HandleAsync(SyncErrorResolvedEvent evt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (actor.Kind != ActorKind.System)
        {
            throw new InvalidOperationException("Quyết định xử lý lỗi đồng bộ chỉ áp bằng tiến trình nền.");
        }

        var marker = MarkerEventId(evt.EventId);
        if (await MarkerExistsAsync(marker, cancellationToken))
        {
            return SyncResolutionHandling.AlreadyApplied;
        }

        if (evt.ParcelId is not { } parcelId)
        {
            // CẦN CHỐT: CC-141 — thửa chưa có trên sàn: không tạo thửa từ quyết định xử lý lỗi.
            LogNoParcel(logger, evt.EventId, evt.SyncErrorId);
            return SyncResolutionHandling.NotApplicable;
        }

        var parcel = await db.Parcels.Include(p => p.Owners).Include(p => p.Restrictions).AsSingleQuery()
            .FirstOrDefaultAsync(p => p.Id == parcelId, cancellationToken);
        if (parcel is null)
        {
            LogParcelNotFound(logger, evt.EventId, parcelId);
            return SyncResolutionHandling.ParcelNotFound;
        }

        // Phiên system (app.actor_kind = system): p_sync_error_system cho đọc mọi dòng; lọc theo thửa ở đây.
        var queue = await db.SyncErrors.AsNoTracking()
            .Where(e => e.ParcelId == parcelId || e.Id == evt.SyncErrorId)
            .ToListAsync(cancellationToken);
        var entry = queue.FirstOrDefault(e => e.Id == evt.SyncErrorId);
        var run = new Run(evt, parcel, entry, timeProvider.GetUtcNow());

        switch (evt.ResolutionAction)
        {
            case "confirm_external":
                await ApplyExternalAsync(run, cancellationToken);
                break;
            case "select_admin_unit":
                await SelectAdminUnitAsync(run, cancellationToken);
                break;
            default:
                // confirm_platform: giữ dữ liệu sàn, văn bản đề nghị sửa ở nguồn do integration-gateway lập (QT-I2);
                // manual_assign, no_action: không có hệ quả trên bản sao ngoài mở khoá.
                break;
        }

        if (evt.UnlockParcel)
        {
            Unlock(run, queue);
        }

        if (run.Recorded == 0)
        {
            return SyncResolutionHandling.NoChange;
        }

        OutboxWriter.Enqueue(db.Context, "parcel.synced", OutboxWriter.FormatAggregateId(parcel.Id), actor.ToEventActor(), evt.RequestId, run.Now,
            new JsonObject
            {
                ["parcel_id"] = parcel.Id.ToString("D"),
                ["sync_status"] = EnumText.Of(parcel.SyncStatus),
                ["changed_fields"] = new JsonArray([.. run.Fields.Distinct(StringComparer.Ordinal).Select(f => (JsonNode)JsonValue.Create(f))]),
            },
            marker);
        return await SaveAsync(marker, cancellationToken);
    }

    private async Task ApplyExternalAsync(Run run, CancellationToken cancellationToken)
    {
        const string action = "parcel.sync_resolution_apply_external";
        const string label = "Cập nhật bản sao thửa đất theo VNPT iLIS sau quyết định xử lý lỗi đồng bộ";
        if (run.Entry is null)
        {
            RecordReview(run, action, label, "queue_entry_not_found");
            return;
        }

        if (!ParcelLockPolicy.TryParseErrorCode(run.Entry.ErrorCode, out var code))
        {
            RecordReview(run, action, label, "unknown_error_code");
            return;
        }

        switch (code)
        {
            case SyncErrorCode.MismatchOwner:
                await ApplyExternalOwnersAsync(run, action, label, cancellationToken);
                break;
            case SyncErrorCode.AreaDiff:
                if (ExternalArea(run.Entry.ExternalValue) is not { } area)
                {
                    RecordReview(run, action, label, "external_area_missing");
                    return;
                }

                if (run.Parcel.ApplyResolvedCadastralArea(area))
                {
                    run.Fields.Add("area_m2_cadastral");
                    RecordChange(run, action, label, new JsonObject { ["changed_fields"] = new JsonArray("area_m2_cadastral") });
                }

                break;
            default:
                // CẦN CHỐT: T2.7b-CONFIRM-EXTERNAL-SCOPE — với e_addr_unresolved, e_cert_not_found, e_other chưa có
                // tài liệu nói trường nào của bản sao lấy theo iLIS; không đổi bản sao, ghi bản ghi cần rà.
                RecordReview(run, action, label, "no_replica_field_for_error_code");
                break;
        }
    }

    private async Task ApplyExternalOwnersAsync(Run run, string action, string label, CancellationToken cancellationToken)
    {
        var ilisParcelId = run.Event.IlisParcelId ?? run.Parcel.IlisParcelId;
        if (string.IsNullOrWhiteSpace(ilisParcelId))
        {
            RecordReview(run, action, label, "ilis_parcel_id_missing");
            return;
        }

        // Sự kiện và hàng đợi không mang họ tên đầy đủ đủ tin cậy để ghi: đọc lại chủ sử dụng qua IlisService.
        var details = await landUserSource.GetLandUsersAsync(ilisParcelId, cancellationToken);
        if (details.Count == 0)
        {
            RecordReview(run, action, label, "ilis_returned_no_land_users");
            return;
        }

        var today = DateOnly.FromDateTime(VietnamTime.ToDisplay(run.Now).DateTime);
        var changes = OwnerReplica.Apply(db, run.Parcel, details, _ => null, today, run.Now);
        if (!changes.Changed)
        {
            return;
        }

        // docs/04 QT-P1a (b): chủ sử dụng mới có băm số định danh thì gắn tài khoản công dân nếu đã có.
        await citizenLinks.LinkNewOwnersAsync(changes.AddedOwners, cancellationToken);

        run.Fields.Add(Parcel.Fields.Owners);
        RecordChange(run, action, label, new JsonObject
        {
            ["changed_fields"] = new JsonArray(Parcel.Fields.Owners),
            ["owners_added"] = changes.Added,
            ["owners_closed"] = changes.Closed,
        });
    }

    private async Task SelectAdminUnitAsync(Run run, CancellationToken cancellationToken)
    {
        const string action = "parcel.sync_resolution_select_admin_unit";
        const string label = "Gán phường, xã hiện hành cho thửa đất theo quyết định xử lý lỗi đồng bộ";
        var code = run.Event.AdminUnitCode?.Trim();
        if (string.IsNullOrEmpty(code))
        {
            RecordReview(run, action, label, "admin_unit_code_missing");
            return;
        }

        var catalog = await catalogProvider.GetAsync(cancellationToken);
        var today = DateOnly.FromDateTime(VietnamTime.ToDisplay(run.Now).DateTime);
        var candidates = new HashSet<string>(run.Entry?.AdminUnitCandidateCodes ?? [], StringComparer.Ordinal);
        if (run.Parcel.LegacyAdminUnitCode is { } legacy)
        {
            candidates.UnionWith(LegacyAddressResolver.Resolve(legacy, today, catalog.Units, catalog.Mappings).Candidates.Select(c => c.Unit.Code));
        }

        // Chỉ nhận đơn vị đang hiệu lực trong danh mục (không có cấp huyện; bản ghi cũ không được chọn).
        candidates.RemoveWhere(c => !catalog.Units.TryGetValue(c, out var unit) || unit.ValidTo is not null);
        var previous = run.Parcel.AdminUnitCode;
        bool changed;
        try
        {
            changed = run.Parcel.SelectAdminUnitFromSyncResolution(code, candidates, run.Event.DecidedBy, run.Now);
        }
        catch (GdddException ex) when (ex.Code == ErrorCodes.ValidationFailed)
        {
            RecordReview(run, action, label, "not_a_candidate", AuditResult.Failure);
            return;
        }

        if (!changed)
        {
            return;
        }

        run.Fields.Add("admin_unit_code");
        run.Fields.Add("address_resolution_status");
        RecordChange(run, action, label, new JsonObject
        {
            ["previous_admin_unit_code"] = previous,
            ["admin_unit_code"] = run.Parcel.AdminUnitCode,
            ["candidate_codes"] = new JsonArray([.. candidates.Order(StringComparer.Ordinal).Select(c => (JsonNode)JsonValue.Create(c))]),
        });
    }

    private void Unlock(Run run, IReadOnlyList<SyncErrorQueueEntry> queue)
    {
        const string action = "parcel.sync_resolution_unlock";
        const string label = "Mở lại giao dịch thửa đất sau quyết định xử lý lỗi đồng bộ";
        var remaining = queue.Where(e => e.Id != run.Event.SyncErrorId && e.ParcelId == run.Parcel.Id && e.IsOpen).ToList();
        if (remaining.Count > 0)
        {
            // QT-I4: còn lỗi mở thì giữ khoá.
            RecordReview(run, action, label, "open_sync_errors_remain", details: new JsonObject
            {
                ["remaining_error_codes"] = new JsonArray([.. remaining.Select(e => (JsonNode)JsonValue.Create(e.ErrorCode))]),
            });
            return;
        }

        var outcome = run.Parcel.UnlockAfterSyncResolution(run.Parcel.Restrictions);
        if (!outcome.Changed)
        {
            return;
        }

        run.Fields.Add(Parcel.Fields.SyncStatus);
        if (outcome.PreviousTradeStatus != outcome.TradeStatus)
        {
            run.Fields.Add(Parcel.Fields.TradeStatus);
        }

        RecordChange(run, action, label, new JsonObject
        {
            ["previous_trade_status"] = EnumText.Of(outcome.PreviousTradeStatus),
            ["trade_status"] = EnumText.Of(outcome.TradeStatus),
            ["previous_sync_status"] = EnumText.Of(outcome.PreviousSyncStatus),
            ["sync_status"] = EnumText.Of(outcome.SyncStatus),
            ["restriction_holds"] = outcome.TradeStatus == ParcelTradeStatus.Restricted,
        });

        // parcel.unlocked đối xứng với parcel.locked: khoá do lệch dữ liệu được gỡ (sync_status hết báo lệch), kể cả
        // khi thửa vẫn restricted vì văn bản ngăn chặn (trade_status báo qua parcel.trade_status_changed).
        if (outcome.MismatchLockReleased && run.Event.DecidedBy is { } officerId)
        {
            OutboxWriter.Enqueue(db.Context, "parcel.unlocked", OutboxWriter.FormatAggregateId(run.Parcel.Id), actor.ToEventActor(), run.Event.RequestId, run.Now,
                new JsonObject
                {
                    ["parcel_id"] = run.Parcel.Id.ToString("D"),
                    ["resolved_by"] = officerId.ToString("D"),
                });
        }
    }

    private void RecordChange(Run run, string actionCode, string actionLabel, JsonObject details)
    {
        var p = run.Parcel;
        var record = new JsonObject
        {
            ["id"] = p.Id.ToString("D"),
            ["parcel_code"] = p.ParcelCode,
            ["ilis_parcel_id"] = p.IlisParcelId,
            ["admin_unit_code"] = p.AdminUnitCode,
            ["address_resolution_status"] = p.AddressResolutionStatus,
            ["area_m2_cadastral"] = p.AreaM2Cadastral?.ToString("0.00", CultureInfo.InvariantCulture),
            ["current_owner_count"] = p.Owners.Count(o => o.IsCurrent),
            ["trade_status"] = EnumText.Of(p.TradeStatus),
            ["sync_status"] = EnumText.Of(p.SyncStatus),
            ["sync_error_id"] = run.Event.SyncErrorId.ToString("D"),
            ["source_event_id"] = run.Event.EventId.ToString("D"),
            ["action_code"] = actionCode,
            ["version"] = p.Version,
        };
        Record(run, actionCode, actionLabel, AuditResult.Success, details,
            // record_id là id của bản ghi quyết định, không phải id thửa (docs/09 mục 9.6).
            new LedgerRecord(LedgerRecordType.LegalDataChange, Guid.CreateVersion7(), "land_parcel", RecordHash.Of(record)));
    }

    // Không đổi bản sao: ghi bản ghi cần rà (không ghi mốc vì không có dữ liệu pháp lý nào đổi).
    private void RecordReview(Run run, string actionCode, string actionLabel, string reason, AuditResult result = AuditResult.NeedsReview, JsonObject? details = null)
    {
        details ??= new JsonObject();
        details["reason"] = reason;
        Record(run, actionCode, actionLabel, result, details, ledger: null);
    }

    private void Record(Run run, string actionCode, string actionLabel, AuditResult result, JsonObject details, LedgerRecord? ledger)
    {
        details["sync_error_id"] = run.Event.SyncErrorId.ToString("D");
        details["resolution_action"] = run.Event.ResolutionAction;
        details["unlock_parcel"] = run.Event.UnlockParcel;
        details["decided_by"] = run.Event.DecidedBy?.ToString("D");
        details["source_event_id"] = run.Event.EventId.ToString("D");
        AuditRecorder.Record(db.Context, new AuditEntry
        {
            Category = AuditCategory.Integration,
            SourceService = ServiceIdentity.Name,
            ActionCode = actionCode,
            ActionLabel = actionLabel,
            TargetType = "land_parcel",
            TargetId = run.Parcel.Id,
            TargetLabel = run.Parcel.ParcelCode,
            AdminUnitCode = run.Parcel.AdminUnitCode,
            Result = result,
            Details = details,
            LedgerRecord = ledger,
        }, actor.ToEventActor(), run.Event.RequestId, run.Now);
        run.Recorded++;
    }

    private static decimal? ExternalArea(string? externalValue)
    {
        if (string.IsNullOrWhiteSpace(externalValue))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(externalValue);
            if (!doc.RootElement.TryGetProperty("area_m2", out var v))
            {
                return null;
            }

            return v.ValueKind switch
            {
                JsonValueKind.Number => v.GetDecimal(),
                JsonValueKind.String when decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) => d,
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private Task<bool> MarkerExistsAsync(Guid marker, CancellationToken cancellationToken) =>
        db.Context.Set<OutboxMessage>().AsNoTracking().AnyAsync(m => m.Id == marker, cancellationToken);

    private async Task<SyncResolutionHandling> SaveAsync(Guid marker, CancellationToken cancellationToken)
    {
        try
        {
            await db.Context.SaveChangesAsync(cancellationToken);
            return SyncResolutionHandling.Applied;
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            db.Context.ChangeTracker.Clear();
            if (await MarkerExistsAsync(marker, cancellationToken))
            {
                return SyncResolutionHandling.AlreadyApplied; // bản khác vừa xử lý cùng sự kiện
            }

            throw;
        }
    }

    private static bool IsUniqueViolation(Exception ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (current is DbException { SqlState: UniqueViolation })
            {
                return true;
            }
        }

        return false;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "sync.error_resolved {EventId}: lỗi {SyncErrorId} không gắn thửa trên sàn, không có hệ quả")]
    private static partial void LogNoParcel(ILogger logger, Guid eventId, Guid syncErrorId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "sync.error_resolved {EventId}: không có thửa {ParcelId}, bỏ qua")]
    private static partial void LogParcelNotFound(ILogger logger, Guid eventId, Guid parcelId);

    private sealed class Run(SyncErrorResolvedEvent evt, Parcel parcel, SyncErrorQueueEntry? entry, DateTimeOffset now)
    {
        public SyncErrorResolvedEvent Event { get; } = evt;

        public Parcel Parcel { get; } = parcel;

        public SyncErrorQueueEntry? Entry { get; } = entry;

        public DateTimeOffset Now { get; } = now;

        public List<string> Fields { get; } = [];

        public int Recorded { get; set; }
    }
}
