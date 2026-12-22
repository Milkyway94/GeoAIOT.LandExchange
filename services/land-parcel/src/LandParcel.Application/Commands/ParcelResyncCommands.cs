using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Time;
using LandParcel.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandParcel.Application.Commands;

/// <summary>Kết quả POST /admin/parcels/{id}/resync (trường <c>outcome</c>).</summary>
public static class ParcelResyncOutcome
{
    /// <summary>Ảnh dữ liệu không có dấu hiệu lệch: đã cập nhật bản sao, phát parcel.synced.</summary>
    public const string Applied = "applied";

    /// <summary>Có dấu hiệu lệch với bản sao: không áp, không đổi dữ liệu (chờ đối chiếu của integration-gateway).</summary>
    public const string ConflictDetected = "conflict_detected";

    /// <summary>iLIS không có thửa theo khoá tra: không đổi dữ liệu.</summary>
    public const string NotFoundOnIlis = "not_found_on_ilis";
}

/// <summary>Một dấu hiệu lệch (trường, vấn đề).</summary>
public sealed record ParcelResyncConflictDto(string Field, string Issue);

/// <summary>Thân <c>data</c> của POST /admin/parcels/{id}/resync.</summary>
/// <param name="ParcelId">land_parcel.id.</param>
/// <param name="Outcome">Một giá trị của <see cref="ParcelResyncOutcome"/>.</param>
/// <param name="ChangedFields">Trường đã đổi (tên cột db, như payload.changed_fields của parcel.synced); rỗng khi không áp.</param>
/// <param name="Conflicts">Dấu hiệu lệch khi <c>outcome = conflict_detected</c>.</param>
/// <param name="SyncStatus">land_parcel.sync_status sau thao tác.</param>
/// <param name="TradeStatus">land_parcel.trade_status sau thao tác.</param>
/// <param name="SyncedAt">land_parcel.synced_at sau thao tác.</param>
/// <param name="FetchedAt">Thời điểm integration-gateway nhận ảnh dữ liệu từ iLIS; null khi phát lại.</param>
public sealed record ParcelResyncResultDto(
    Guid ParcelId,
    string Outcome,
    IReadOnlyList<string> ChangedFields,
    IReadOnlyList<ParcelResyncConflictDto> Conflicts,
    string SyncStatus,
    string TradeStatus,
    DateTimeOffset? SyncedAt,
    DateTimeOffset? FetchedAt);

/// <summary>Kết quả kèm cờ phát lại theo Idempotency-Key.</summary>
public sealed record ParcelResyncResult(ParcelResyncResultDto Data, bool Replayed);

/// <summary>
/// Đồng bộ lại một thửa từ VNPT iLIS theo yêu cầu cán bộ (POST /admin/parcels/{id}/resync, docs/04 mục 3.2; nút
/// "đồng bộ lại thửa" của A-06). Đi đúng đường của đồng bộ có sẵn: đọc trực tiếp iLIS qua gRPC
/// <c>IlisService.GetIlisParcelSnapshot</c> của integration-gateway (tra cứu theo yêu cầu, không sinh sync_job, docs/05
/// mục 5.2) rồi áp bằng cùng logic với sự kiện ilis.parcel_snapshot_synced (<see cref="IlisSnapshotCommands"/>).
/// <list type="bullet">
/// <item>Mã quyền parcel.sync.trigger (docs/06 mục 2.2), kiểm trong service.</item>
/// <item>Phạm vi dữ liệu ở tầng truy vấn (<see cref="ILandParcelDb.Parcels"/>): thửa ngoài phạm vi là 404.</item>
/// <item>Thửa đang báo lệch (sync_status mismatched_*) hoặc còn lỗi đồng bộ mở: 422 PARCEL_DATA_LOCKED, xử lý ở hàng đợi
/// lỗi đồng bộ, không ghi đè quyết định của cán bộ.</item>
/// <item>Ảnh dữ liệu có dấu hiệu lệch (<see cref="ParcelResyncGate"/>): không áp (không tự hoà giải, ràng buộc 3).</item>
/// <item>Mọi lần đọc được iLIS ghi kiểm toán qua outbox trong cùng giao dịch; đổi dữ liệu pháp lý thì kèm bản ghi ghi mốc
/// legal_data_change (ràng buộc 6, CC-142).</item>
/// </list>
/// Không ghi về iLIS, không ghi sync_error_queue.
/// CẦN CHỐT: LP-RESYNC-RECONCILE — integration-gateway chưa có RPC đối chiếu một thửa và đưa lệch vào hàng đợi lỗi đồng
/// bộ (sync_error_queue, sync.error_queued); dấu hiệu lệch hiện chỉ trả về cho cán bộ, hàng đợi nhận ở phiên đồng bộ
/// kế tiếp của gateway.
/// </summary>
public sealed class ParcelResyncCommands(
    ILandParcelDb db,
    ActorContext actor,
    ICatalogProvider catalogProvider,
    IIlisSnapshotSource snapshots,
    IlisSnapshotCommands snapshotCommands,
    TimeProvider timeProvider)
{
    /// <summary>Độ dài tối đa của Idempotency-Key (docs/04 mục 1.6).</summary>
    public const int MaxIdempotencyKeyLength = 64;

    /// <summary>
    /// Mã của một lần đồng bộ lại theo Idempotency-Key của cán bộ. parcel.synced phát kèm có mã
    /// <see cref="IlisSnapshotCommands.DedupEventId"/> của mã này, nên gửi lại cùng khoá không áp lần hai.
    /// </summary>
    public static Guid IdFor(Guid officerId, string idempotencyKey) =>
        DeterministicIds.From("parcel.resync/" + officerId.ToString("D") + "/" + idempotencyKey);

    /// <summary>Đồng bộ lại thửa <paramref name="parcelId"/>.</summary>
    /// <param name="parcelId">land_parcel.id.</param>
    /// <param name="body">Thân yêu cầu (đối tượng rỗng).</param>
    /// <param name="idempotencyKey">Idempotency-Key, tuỳ chọn.</param>
    /// <param name="cancellationToken">Huỷ.</param>
    public async Task<ParcelResyncResult> ResyncAsync(Guid parcelId, JsonObject body, string? idempotencyKey, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.ParcelSyncTrigger);
        var officerId = actor.RequireOfficerId();
        ValidateBody(body);
        var key = ValidateKey(idempotencyKey);

        // Lớp 1 phạm vi dữ liệu: thửa ngoài phạm vi không thấy, trả 404 (không lộ là có tồn tại).
        var parcel = await db.Parcels.Include(p => p.Certificates).Include(p => p.Owners).Include(p => p.Restrictions).AsSingleQuery()
            .FirstOrDefaultAsync(p => p.Id == parcelId, cancellationToken)
            ?? throw new GdddException(ErrorCodes.NotFound);

        var resyncId = key is null ? Guid.CreateVersion7() : IdFor(officerId, key);
        if (key is not null && await ReplayAsync(parcel, resyncId, cancellationToken) is { } replay)
        {
            return replay;
        }

        await EnsureNotLockedAsync(parcel, cancellationToken);

        var snapshot = await snapshots.GetAsync(
            new IlisParcelLookup(parcel.IlisParcelId, parcel.MapSheetNo, parcel.ParcelNo, parcel.AdminUnitCode), cancellationToken);
        if (snapshot is null)
        {
            return await RecordWithoutApplyAsync(parcel, ParcelResyncOutcome.NotFoundOnIlis, [], null, cancellationToken);
        }

        var catalog = await catalogProvider.GetAsync(cancellationToken);
        var conflicts = ParcelResyncGate.Check(parcel, snapshot, catalog.LandTypes.ContainsKey);
        if (conflicts.Count > 0)
        {
            return await RecordWithoutApplyAsync(parcel, ParcelResyncOutcome.ConflictDetected, conflicts, snapshot, cancellationToken);
        }

        return await ApplyAsync(parcel, snapshot, resyncId, cancellationToken);
    }

    private async Task<ParcelResyncResult> ApplyAsync(Parcel parcel, IlisOnDemandSnapshot snapshot, Guid resyncId, CancellationToken cancellationToken)
    {
        // CẦN CHỐT: LP-RESYNC-SOURCE-TIME — GetIlisParcelSnapshotResponse không có source_updated_at; giữ giá trị đang lưu
        // (không ghi null, không suy đoán thứ tự, docs/05 mục 5.11 nguyên tắc 4).
        var evt = IlisSnapshotCommands.NormalizeTimestamps(new IlisParcelSnapshotEvent(
            resyncId,
            actor.RequestId,
            snapshot.IlisParcelId,
            parcel.Id,
            SyncJobId: null,
            parcel.SourceUpdatedAt,
            snapshot.FetchedAt,
            snapshot.Parcel,
            snapshot.Certificates,
            [.. snapshot.LandUsers.Select(u => new IlisSnapshotLandUser(
                u.OwnerKind, u.NationalIdHash is { Length: > 0 } h ? Convert.ToHexStringLower(h) : null, null, string.Empty, u.ShareRatio))],
            snapshot.Restrictions));

        IlisSnapshotCommands.SnapshotChanges changes;
        try
        {
            changes = await snapshotCommands.ApplyAsync(parcel, evt, new FetchedLandUsers(snapshot.LandUsers), cancellationToken);
        }
        catch (GdddException ex) when (ex.Code == ErrorCodes.ValidationFailed)
        {
            // Ảnh không áp được (ràng buộc của bản sao): bỏ mọi thay đổi đang theo dõi rồi chỉ ghi kiểm toán.
            db.Context.ChangeTracker.Clear();
            IReadOnlyList<ErrorDetail> issues = ex.Details is { Count: > 0 } details ? [.. details] : [new ErrorDetail("snapshot", "not_applicable")];
            return await RecordWithoutApplyAsync(parcel, ParcelResyncOutcome.ConflictDetected, issues, snapshot, cancellationToken);
        }

        var syncedEventId = IlisSnapshotCommands.DedupEventId(resyncId);
        var eventActor = actor.ToEventActor();
        snapshotCommands.RecordReplicaEvents(parcel, evt, changes, syncedEventId, eventActor);
        var legal = IlisSnapshotCommands.LegalFields(changes);
        var fields = changes.Fields.Distinct(StringComparer.Ordinal).ToList();
        AuditRecorder.Record(db.Context, new AuditEntry
        {
            Category = AuditCategory.Integration,
            SourceService = ServiceIdentity.Name,
            ActionCode = "parcel.ilis_resync",
            ActionLabel = "Đồng bộ lại thửa đất từ VNPT iLIS theo yêu cầu của cán bộ",
            ActorRoleCode = actor.PrimaryRole,
            TargetType = "land_parcel",
            TargetId = parcel.Id,
            TargetLabel = parcel.ParcelCode,
            AdminUnitCode = parcel.AdminUnitCode,
            Details = new JsonObject
            {
                ["outcome"] = ParcelResyncOutcome.Applied,
                ["resync_id"] = resyncId.ToString("D"),
                ["changed_fields"] = new JsonArray([.. legal.Select(f => (JsonNode)JsonValue.Create(f))]),
                ["ilis_parcel_id"] = evt.IlisParcelId,
                ["fetched_at"] = VietnamTime.ToUtcRfc3339(evt.FetchedAt),
                ["owners_added"] = changes.Owners.Added,
                ["owners_closed"] = changes.Owners.Closed,
            },

            // Đổi dữ liệu pháp lý thì ghi mốc legal_data_change như đường sự kiện (CC-142); chỉ đổi synced_at thì không.
            LedgerRecord = legal.Count > 0 ? IlisSnapshotCommands.LegalChangeLedger(parcel, evt) : null,
        }, eventActor, actor.RequestId, evt.FetchedAt);

        try
        {
            await db.Context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion, innerException: ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is System.Data.Common.DbException { SqlState: "23505" })
        {
            // Hai lần gửi cùng Idempotency-Key chạy song song: lần kia đã ghi parcel.synced cùng mã.
            throw new GdddException(ErrorCodes.ConflictDuplicate, innerException: ex);
        }

        return new ParcelResyncResult(Result(parcel, ParcelResyncOutcome.Applied, fields, [], evt.FetchedAt), Replayed: false);
    }

    /// <summary>Không áp ảnh dữ liệu: chỉ ghi kiểm toán (cần xem xét) rồi trả trạng thái hiện tại của bản sao.</summary>
    private async Task<ParcelResyncResult> RecordWithoutApplyAsync(
        Parcel parcel, string outcome, IReadOnlyList<ErrorDetail> issues, IlisOnDemandSnapshot? snapshot, CancellationToken cancellationToken)
    {
        var conflicts = issues.Select(i => new ParcelResyncConflictDto(i.Field, i.Issue)).ToList();
        var now = snapshot?.FetchedAt is { } fetched ? VietnamTime.ToStorage(fetched) : timeProvider.GetUtcNow();
        AuditRecorder.Record(db.Context, new AuditEntry
        {
            Category = AuditCategory.Integration,
            SourceService = ServiceIdentity.Name,
            ActionCode = "parcel.ilis_resync",
            ActionLabel = "Đồng bộ lại thửa đất từ VNPT iLIS theo yêu cầu của cán bộ",
            ActorRoleCode = actor.PrimaryRole,
            TargetType = "land_parcel",
            TargetId = parcel.Id,
            TargetLabel = parcel.ParcelCode,
            AdminUnitCode = parcel.AdminUnitCode,
            Result = AuditResult.NeedsReview,
            Details = new JsonObject
            {
                ["outcome"] = outcome,
                ["ilis_parcel_id"] = snapshot?.IlisParcelId ?? parcel.IlisParcelId,
                ["fetched_at"] = snapshot is null ? null : VietnamTime.ToUtcRfc3339(snapshot.FetchedAt),
                ["conflicts"] = new JsonArray([.. conflicts.Select(c => (JsonNode)new JsonObject { ["field"] = c.Field, ["issue"] = c.Issue })]),
            },
        }, actor.ToEventActor(), actor.RequestId, now);
        await db.Context.SaveChangesAsync(cancellationToken);
        return new ParcelResyncResult(Result(parcel, outcome, [], conflicts, snapshot?.FetchedAt), Replayed: false);
    }

    /// <summary>Đã áp với cùng Idempotency-Key: trả lại kết quả theo parcel.synced đã ghi; khoá dùng cho thửa khác thì 409.</summary>
    private async Task<ParcelResyncResult?> ReplayAsync(Parcel parcel, Guid resyncId, CancellationToken cancellationToken)
    {
        var syncedEventId = IlisSnapshotCommands.DedupEventId(resyncId);
        var previous = await db.Context.Set<OutboxMessage>().AsNoTracking().FirstOrDefaultAsync(m => m.Id == syncedEventId, cancellationToken);
        if (previous is null)
        {
            return null;
        }

        if (!string.Equals(previous.AggregateId, OutboxWriter.FormatAggregateId(parcel.Id), StringComparison.Ordinal))
        {
            throw new GdddException(ErrorCodes.IdempotencyKeyReused);
        }

        var fields = new List<string>();
        using (var payload = JsonDocument.Parse(previous.Payload))
        {
            if (payload.RootElement.TryGetProperty("changed_fields", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                fields.AddRange(list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!));
            }
        }

        return new ParcelResyncResult(Result(parcel, ParcelResyncOutcome.Applied, fields, [], null), Replayed: true);
    }

    /// <summary>
    /// Thửa đang báo lệch hoặc còn lỗi đồng bộ mở thì không đồng bộ lại: áp ảnh mới lúc này là tự hoà giải, và ghi đè
    /// được quyết định "giữ theo sàn" của cán bộ (QT-I2). Xử lý qua hàng đợi lỗi đồng bộ (/admin/sync-errors).
    /// </summary>
    private async Task EnsureNotLockedAsync(Parcel parcel, CancellationToken cancellationToken)
    {
        var mismatched = parcel.SyncStatus is ParcelSyncStatus.MismatchedOwner or ParcelSyncStatus.MismatchedArea or ParcelSyncStatus.MismatchedAddress;
        var openErrors = await db.SyncErrors.AsNoTracking()
            .AnyAsync(e => e.ParcelId == parcel.Id && (e.Status == "open" || e.Status == "investigating"), cancellationToken);
        if (mismatched || openErrors)
        {
            throw new GdddException(ErrorCodes.ParcelDataLocked, details:
                [new ErrorDetail(mismatched ? "sync_status" : "sync_error", mismatched ? EnumText.Of(parcel.SyncStatus) : "open")]);
        }
    }

    private static ParcelResyncResultDto Result(
        Parcel parcel, string outcome, IReadOnlyList<string> fields, IReadOnlyList<ParcelResyncConflictDto> conflicts, DateTimeOffset? fetchedAt) =>
        new(parcel.Id, outcome, fields, conflicts, EnumText.Of(parcel.SyncStatus), EnumText.Of(parcel.TradeStatus),
            parcel.SyncedAt is { } synced ? VietnamTime.ToStorage(synced) : null, fetchedAt is { } f ? VietnamTime.ToStorage(f) : null);

    /// <summary>
    /// CẦN CHỐT: LP-RESYNC-BODY — hợp đồng chưa có lược đồ thân (docs/04 mục 3.2 không có bảng trường). Chỉ nhận đối
    /// tượng rỗng; trường lạ trả 400, không tự đặt trường mới.
    /// </summary>
    private static void ValidateBody(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var unknown = body.Select(kv => new ErrorDetail(kv.Key, "unknown_field")).ToList();
        if (unknown.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: unknown);
        }
    }

    /// <summary>
    /// CẦN CHỐT: LP-RESYNC-IDEMPOTENCY — docs/04 mục 1.6 không liệt kê đường này; nhận Idempotency-Key tuỳ chọn như
    /// POST /admin/cases/{id}/receive. Thiếu khoá thì mỗi lần gọi là một lần đồng bộ lại (áp lại cùng ảnh không đổi dữ liệu).
    /// </summary>
    private static string? ValidateKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        var trimmed = key.Trim();
        return trimmed.Length > MaxIdempotencyKeyLength
            ? throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("Idempotency-Key", "max_length_64")])
            : trimmed;
    }

    /// <summary>Chủ sử dụng đã đọc trong cùng lần gọi iLIS: không gọi integration-gateway lần hai.</summary>
    private sealed class FetchedLandUsers(IReadOnlyList<IlisLandUserDetail> users) : IIlisLandUserSource
    {
        public Task<IReadOnlyList<IlisLandUserDetail>> GetLandUsersAsync(string ilisParcelId, CancellationToken cancellationToken) =>
            Task.FromResult(users);
    }
}
