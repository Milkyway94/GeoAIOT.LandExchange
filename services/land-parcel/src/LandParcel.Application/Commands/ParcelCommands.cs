using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Time;
using LandParcel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LandParcel.Application.Commands;

/// <summary>Sự kiện sync.error_queued (contracts/events/schemas/sync.error_queued.v1.schema.json) đã đọc.</summary>
/// <param name="EventId">event_id của vỏ.</param>
/// <param name="RequestId">request_id của vỏ.</param>
/// <param name="SyncErrorId">payload.sync_error_id.</param>
/// <param name="ErrorCode">payload.error_code.</param>
/// <param name="ParcelId">payload.parcel_id.</param>
/// <param name="OccurrenceCount">payload.occurrence_count.</param>
public sealed record SyncErrorQueuedEvent(Guid EventId, string? RequestId, Guid SyncErrorId, string ErrorCode, Guid? ParcelId, int OccurrenceCount);

/// <summary>SetParcelCaseHoldRequest đã đọc (proto gddd.landparcel.v1; case_code, case_ended thêm ở task T4.C0).</summary>
/// <param name="ParcelId">parcel_id.</param>
/// <param name="HasOpenCase">has_open_case.</param>
/// <param name="CaseId">case_id; vắng khi bên gọi không gửi.</param>
/// <param name="CaseCode">case_code; vắng thì trade_status_reason không kèm mã (tương thích ngược).</param>
/// <param name="CaseEnded">case_ended; vắng thì không đổi bản chiếu parcel_open_case.</param>
public sealed record SetCaseHoldCommand(Guid ParcelId, bool HasOpenCase, Guid? CaseId = null, string? CaseCode = null, bool? CaseEnded = null);

/// <summary>Kết quả xử lý một sự kiện lệch đồng bộ.</summary>
public enum SyncErrorHandling
{
    /// <summary>Đã khoá thửa, ghi kiểm toán và phát parcel.locked qua outbox.</summary>
    Locked,

    /// <summary>Đã ghi nhận trước đó (giao lại cùng sự kiện), không ghi lần hai.</summary>
    AlreadyApplied,

    /// <summary>Mã lỗi không khoá thửa (CẦN CHỐT: T1.6-LOCK-ERROR-CODES) hoặc không gắn thửa.</summary>
    NotApplicable,

    /// <summary>Không có thửa với parcel_id của sự kiện.</summary>
    ParcelNotFound,
}

/// <summary>
/// Phía ghi của thửa đất. Mọi thao tác hành chính ghi kiểm toán qua outbox trong cùng giao dịch
/// (AuditRecorder) và phát sự kiện qua outbox (ràng buộc 6). Không ghi về iLIS (ràng buộc 3).
/// </summary>
public sealed partial class ParcelCommands(
    ILandParcelDb db,
    ActorContext actor,
    ICatalogProvider catalogProvider,
    TimeProvider timeProvider,
    ILogger<ParcelCommands> logger)
{
    /// <summary>
    /// Tiêu thụ sync.error_queued của integration-gateway: lệch dữ liệu iLIS thì tạm khoá giao dịch thửa
    /// (trade_status, sync_status theo db), ghi kiểm toán, phát parcel.locked. Không tự hoà giải, không đổi
    /// dữ liệu nguồn iLIS. Mục hàng đợi cán bộ (sync_error_queue) do integration-gateway tạo trong cùng giao
    /// dịch với sự kiện; service này chỉ đọc để đối chiếu. Giao lại cùng sự kiện không ghi lần hai.
    /// </summary>
    public async Task<SyncErrorHandling> HandleSyncErrorQueuedAsync(SyncErrorQueuedEvent evt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (actor.Kind != ActorKind.System)
        {
            throw new InvalidOperationException("Sự kiện lệch đồng bộ chỉ xử lý bằng tiến trình nền.");
        }

        if (evt.ParcelId is not { } parcelId || !ParcelLockPolicy.TryParseErrorCode(evt.ErrorCode, out var code)
            || !ParcelLockPolicy.TryGetSyncStatus(code, out _))
        {
            return SyncErrorHandling.NotApplicable;
        }

        var parcel = await db.Parcels.FirstOrDefaultAsync(p => p.Id == parcelId, cancellationToken);
        if (parcel is null)
        {
            LogParcelNotFound(logger, evt.EventId, parcelId);
            return SyncErrorHandling.ParcelNotFound;
        }

        var outcome = parcel.ApplySyncError(code);
        if (!outcome.Changed)
        {
            return SyncErrorHandling.AlreadyApplied;
        }

        var queueEntryFound = await db.SyncErrors.AsNoTracking()
            .AnyAsync(e => e.Id == evt.SyncErrorId && e.ParcelId == parcelId, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var eventActor = actor.ToEventActor();

        OutboxWriter.Enqueue(db.Context, "parcel.locked", OutboxWriter.FormatAggregateId(parcel.Id), eventActor, evt.RequestId, now,
            new JsonObject
            {
                ["parcel_id"] = parcel.Id.ToString("D"),
                ["sync_status"] = EnumText.Of(outcome.SyncStatus),
                ["sync_error_id"] = evt.SyncErrorId.ToString("D"),
            });

        AuditRecorder.Record(db.Context, new AuditEntry
        {
            Category = AuditCategory.Integration,
            SourceService = ServiceIdentity.Name,
            ActionCode = "parcel.lock_sync_mismatch",
            ActionLabel = "Tạm khoá giao dịch thửa đất do lệch dữ liệu với VNPT iLIS",
            TargetType = "land_parcel",
            TargetId = parcel.Id,
            TargetLabel = parcel.ParcelCode,
            AdminUnitCode = parcel.AdminUnitCode,
            Result = AuditResult.NeedsReview,
            Details = new JsonObject
            {
                ["sync_error_id"] = evt.SyncErrorId.ToString("D"),
                ["error_code"] = EnumText.Of(code),
                ["occurrence_count"] = evt.OccurrenceCount,
                ["previous_trade_status"] = EnumText.Of(outcome.PreviousTradeStatus),
                ["trade_status"] = EnumText.Of(outcome.TradeStatus),
                ["sync_status"] = EnumText.Of(outcome.SyncStatus),
                ["queue_entry_found"] = queueEntryFound,
                ["source_event_id"] = evt.EventId.ToString("D"),
            },
        }, eventActor, evt.RequestId, now);

        await db.Context.SaveChangesAsync(cancellationToken);
        return SyncErrorHandling.Locked;
    }

    /// <summary>
    /// Cán bộ xác nhận phường, xã hiện hành cho thửa có địa chỉ cũ (POST /admin/parcels/{id}/confirm-admin-unit).
    /// Sửa dữ liệu pháp lý: ghi kiểm toán kèm bản ghi ghi mốc legal_data_change (ghi mốc ngay).
    /// </summary>
    public async Task ConfirmAdminUnitAsync(Guid parcelId, string adminUnitCode, string note, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.ParcelAdminUnitResolve);
        var officerId = actor.RequireOfficerId();
        if (string.IsNullOrWhiteSpace(adminUnitCode))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("admin_unit_code", "required")]);
        }

        if (string.IsNullOrWhiteSpace(note))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("note", "required")]);
        }

        var parcel = await db.Parcels.FirstOrDefaultAsync(p => p.Id == parcelId, cancellationToken)
            ?? throw new GdddException(ErrorCodes.NotFound);
        if (parcel.LegacyAdminUnitCode is null)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, "Thửa đất không có địa chỉ theo đơn vị hành chính cũ.",
                details: [new ErrorDetail("admin_unit_code", "parcel_has_no_legacy_address")]);
        }

        var catalog = await catalogProvider.GetAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        var today = DateOnly.FromDateTime(VietnamTime.ToDisplay(now).DateTime);
        var candidates = LegacyAddressResolver.Resolve(parcel.LegacyAdminUnitCode, today, catalog.Units, catalog.Mappings)
            .Candidates.Select(c => c.Unit.Code).ToList();
        var previousCode = parcel.AdminUnitCode;
        parcel.ConfirmAdminUnit(adminUnitCode.Trim(), candidates, officerId, now);

        var record = new JsonObject
        {
            ["id"] = parcel.Id.ToString("D"),
            ["parcel_code"] = parcel.ParcelCode,
            ["admin_unit_code"] = parcel.AdminUnitCode,
            ["legacy_admin_unit_code"] = parcel.LegacyAdminUnitCode,
            ["address_resolution_status"] = parcel.AddressResolutionStatus,
            ["address_confirmed_by"] = officerId.ToString("D"),
            ["address_confirmed_at"] = VietnamTime.ToUtcRfc3339(now),
            ["version"] = parcel.Version,
        };
        AuditRecorder.Record(db.Context, new AuditEntry
        {
            Category = AuditCategory.DataEdit,
            SourceService = ServiceIdentity.Name,
            ActionCode = "parcel.confirm_admin_unit",
            ActionLabel = "Xác nhận đơn vị hành chính hiện hành cho địa chỉ cũ của thửa đất",
            ActorRoleCode = actor.PrimaryRole,
            TargetType = "land_parcel",
            TargetId = parcel.Id,
            TargetLabel = parcel.ParcelCode,
            AdminUnitCode = parcel.AdminUnitCode,
            Details = new JsonObject
            {
                ["previous_admin_unit_code"] = previousCode,
                ["admin_unit_code"] = parcel.AdminUnitCode,
                ["candidate_codes"] = new JsonArray([.. candidates.Select(c => (JsonNode)JsonValue.Create(c))]),
                ["note"] = note.Trim(),
            },
            // record_id là id của bản ghi quyết định, không phải id thửa: một thửa nhận nhiều quyết định (docs/09 mục 9.6).
            LedgerRecord = new LedgerRecord(LedgerRecordType.LegalDataChange, Guid.CreateVersion7(), "land_parcel", RecordHash.Of(record)),
        }, actor.ToEventActor(), actor.RequestId, now);

        try
        {
            await db.Context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion, innerException: ex);
        }
    }

    /// <summary>
    /// SetParcelCaseHold (gRPC, docs/04 QT-R8, QT-P7): transaction-service báo thửa có hay không còn hồ sơ mở; đặt lại
    /// trade_status theo thứ tự ưu tiên (chỉ giữa tradable và in_case) và giữ bản chiếu land_parcel.parcel_open_case
    /// (task T4.C0): <see cref="SetCaseHoldCommand.CaseEnded"/> = false thêm dòng (trùng thì bỏ qua), true xoá dòng,
    /// has_open_case = false xoá mọi dòng của thửa, vắng thì không đổi bản chiếu (lời gọi sau restriction.released).
    /// parcel.trade_status_changed do bộ chặn SaveChanges phát khi đổi. Đổi trade_status thì ghi kiểm toán (không ghi
    /// mốc: trạng thái do sàn tính, không phải dữ liệu pháp lý hay quyết định). Idempotent; một giao dịch.
    /// </summary>
    public async Task<TradeStatusChange> SetCaseHoldAsync(SetCaseHoldCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (actor.Kind != ActorKind.System)
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }

        if (command.CaseEnded == false && (command.CaseId is null || string.IsNullOrWhiteSpace(command.CaseCode)))
        {
            // case_ended = false cần case_id, case_code để thêm dòng bản chiếu (proto SetParcelCaseHoldRequest).
            throw new GdddException(ErrorCodes.ValidationFailed, details:
                [new ErrorDetail(command.CaseId is null ? "case_id" : "case_code", "required")]);
        }

        if (command.CaseEnded == true && command.CaseId is null)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("case_id", "required")]);
        }

        var parcel = await db.Parcels.FirstOrDefaultAsync(p => p.Id == command.ParcelId, cancellationToken)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var now = timeProvider.GetUtcNow();
        var projectionChanged = await ProjectOpenCaseAsync(parcel.Id, command, now, cancellationToken);
        var change = parcel.SetCaseHold(command.HasOpenCase, command.CaseCode);
        if (change.Changed)
        {
            AuditRecorder.Record(db.Context, new AuditEntry
            {
                Category = AuditCategory.DataEdit,
                SourceService = ServiceIdentity.Name,
                ActionCode = "parcel.case_hold",
                ActionLabel = command.HasOpenCase ? "Đặt thửa đất ở trạng thái đang có hồ sơ" : "Bỏ trạng thái đang có hồ sơ của thửa đất",
                TargetType = "land_parcel",
                TargetId = parcel.Id,
                TargetLabel = parcel.ParcelCode,
                AdminUnitCode = parcel.AdminUnitCode,
                Details = new JsonObject
                {
                    ["has_open_case"] = command.HasOpenCase,
                    ["case_id"] = command.CaseId?.ToString("D"),
                    ["case_code"] = string.IsNullOrWhiteSpace(command.CaseCode) ? null : command.CaseCode.Trim(),
                    ["case_ended"] = command.CaseEnded,
                    ["previous_trade_status"] = EnumText.Of(change.Previous),
                    ["trade_status"] = EnumText.Of(change.Current),
                },
            }, actor.ToEventActor(), actor.RequestId, now);
        }

        if (!change.Changed && !projectionChanged)
        {
            return change;
        }

        try
        {
            await db.Context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion, innerException: ex);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // Hai lời gọi mở cùng hồ sơ chạy song song: dòng đã có, lời gọi sau lặp lại không đổi gì.
            throw new GdddException(ErrorCodes.ConflictStaleVersion, innerException: ex);
        }

        return change;
    }

    /// <summary>Cập nhật bản chiếu parcel_open_case theo lời gọi; trả true khi có thêm hoặc xoá dòng.</summary>
    private async Task<bool> ProjectOpenCaseAsync(Guid parcelId, SetCaseHoldCommand command, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!command.HasOpenCase)
        {
            var all = await db.OpenCases.Where(o => o.ParcelId == parcelId).ToListAsync(cancellationToken);
            db.OpenCases.RemoveRange(all);
            return all.Count > 0;
        }

        if (command.CaseEnded is not { } ended || command.CaseId is not { } caseId)
        {
            return false;
        }

        var existing = await db.OpenCases.FirstOrDefaultAsync(o => o.ParcelId == parcelId && o.CaseId == caseId, cancellationToken);
        if (ended)
        {
            if (existing is null)
            {
                return false;
            }

            db.OpenCases.Remove(existing);
            return true;
        }

        if (existing is not null)
        {
            return false;
        }

        db.OpenCases.Add(ParcelOpenCase.Open(parcelId, caseId, command.CaseCode!, now));
        return true;
    }

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is System.Data.Common.DbException { SqlState: "23505" };

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sự kiện {EventId}: không có thửa {ParcelId}, bỏ qua")]
    private static partial void LogParcelNotFound(ILogger logger, Guid eventId, Guid parcelId);
}
