using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Time;
using LandParcel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LandParcel.Application.Commands;

/// <summary>
/// Tiêu thụ ilis.parcel_snapshot_synced (integration-gateway): cập nhật bản sao đọc của thửa (thuộc tính
/// thửa, Giấy chứng nhận, chủ sử dụng, hạn chế quyền) theo đúng cột của db/. iLIS là nguồn gốc: chỉ cập
/// nhật bản sao, không ghi ngược, không tự hoà giải (ràng buộc 3). Khử trùng theo event_id: sự kiện
/// parcel.synced phát kèm có mã suy ra từ event_id nguồn, nên giao lại cùng sự kiện không ghi lần hai
/// (khoá chính outbox_event chặn cả hai bản chạy đồng thời). Thay đổi dữ liệu pháp lý ghi kiểm toán kèm
/// bản ghi ghi mốc trong cùng giao dịch (ràng buộc 6).
/// </summary>
public sealed partial class IlisSnapshotCommands(
    ILandParcelDb db,
    ActorContext actor,
    ICatalogProvider catalogProvider,
    IIlisLandUserSource landUserSource,
    CitizenOwnerLinker citizenLinks,
    ILogger<IlisSnapshotCommands> logger)
{
    private const string UniqueViolation = "23505";

    /// <summary>Mã sự kiện parcel.synced ứng với một event_id nguồn (UUID dạng 8, băm sha256).</summary>
    public static Guid DedupEventId(Guid sourceEventId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("ilis.parcel_snapshot_synced/parcel.synced/" + sourceEventId.ToString("D")));
        var bytes = hash.AsSpan(0, 16).ToArray();
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80); // phiên bản 8 (RFC 9562)
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // biến thể RFC
        return new Guid(bytes, bigEndian: true);
    }

    /// <summary>
    /// Mốc thời gian nhận từ iLIS (source_updated_at, fetched_at) có thể mang độ lệch +07:00. Npgsql chỉ ghi
    /// timestamptz với độ lệch 0 nên mọi mốc từ dữ liệu ngoài chuẩn hoá về UTC trước khi ghi (T3.16).
    /// </summary>
    public static IlisParcelSnapshotEvent NormalizeTimestamps(IlisParcelSnapshotEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return evt with
        {
            SourceUpdatedAt = evt.SourceUpdatedAt is { } su ? VietnamTime.ToStorage(su) : null,
            FetchedAt = VietnamTime.ToStorage(evt.FetchedAt),
        };
    }

    /// <summary>Áp một ảnh dữ liệu iLIS vào bản sao.</summary>
    public async Task<IlisSnapshotHandling> HandleAsync(IlisParcelSnapshotEvent evt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (actor.Kind != ActorKind.System)
        {
            throw new InvalidOperationException("Ảnh dữ liệu iLIS chỉ xử lý bằng tiến trình nền.");
        }

        evt = NormalizeTimestamps(evt);

        var syncedEventId = DedupEventId(evt.EventId);
        if (await db.Context.Set<OutboxMessage>().AsNoTracking().AnyAsync(m => m.Id == syncedEventId, cancellationToken))
        {
            return IlisSnapshotHandling.AlreadyApplied;
        }

        var parcel = await FindParcelAsync(evt, cancellationToken);
        if (parcel is null)
        {
            // CẦN CHỐT: CC-141 (mã cũ T1.6b-SNAPSHOT-NEW-PARCEL) — tạo thửa mới từ iLIS cần quy tắc sinh
            // parcel_code và xác định phường, xã qua admin_unit_mapping; chưa có tài liệu, nên chưa tạo.
            LogParcelNotFound(logger, evt.EventId, evt.IlisParcelId);
            return IlisSnapshotHandling.ParcelNotFound;
        }

        if (parcel.IsOlderThanReplica(evt.SourceUpdatedAt))
        {
            // docs/05 mục 5.11 nguyên tắc 4: ảnh cũ hơn bản sao không áp, không phát sự kiện, không ghi mốc.
            LogStale(logger, evt.EventId, evt.IlisParcelId);
            return IlisSnapshotHandling.Stale;
        }

        var catalog = await catalogProvider.GetAsync(cancellationToken);
        if (!catalog.LandTypes.ContainsKey(evt.Parcel.LandTypeCode))
        {
            LogRejected(logger, evt.EventId, "land_type_code");
            return IlisSnapshotHandling.Rejected;
        }

        SnapshotChanges changes;
        try
        {
            changes = await ApplyAsync(parcel, evt, landUserSource, cancellationToken);
        }
        catch (GdddException ex) when (ex.Code == ErrorCodes.ValidationFailed)
        {
            LogRejected(logger, evt.EventId, string.Join(",", ex.Details?.Select(d => d.Field) ?? []));
            return IlisSnapshotHandling.Rejected;
        }

        Record(parcel, evt, changes, syncedEventId);
        try
        {
            await db.Context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            db.Context.ChangeTracker.Clear();
            if (await db.Context.Set<OutboxMessage>().AsNoTracking().AnyAsync(m => m.Id == syncedEventId, cancellationToken))
            {
                return IlisSnapshotHandling.AlreadyApplied; // bản khác vừa xử lý cùng sự kiện
            }

            throw;
        }

        return IlisSnapshotHandling.Applied;
    }

    private async Task<Parcel?> FindParcelAsync(IlisParcelSnapshotEvent evt, CancellationToken cancellationToken)
    {
        var query = db.Parcels.Include(p => p.Certificates).Include(p => p.Owners).Include(p => p.Restrictions).AsSingleQuery();
        if (evt.ParcelId is { } id)
        {
            var byId = await query.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
            if (byId is not null)
            {
                return byId;
            }
        }

        return await query.FirstOrDefaultAsync(p => p.IlisParcelId == evt.IlisParcelId, cancellationToken);
    }

    /// <summary>
    /// Áp ảnh dữ liệu vào bản sao đã nạp (Certificates, Owners, Restrictions), chưa lưu. Dùng chung cho sự kiện
    /// ilis.parcel_snapshot_synced và cho đồng bộ lại một thửa theo yêu cầu cán bộ (<see cref="ParcelResyncCommands"/>).
    /// </summary>
    /// <param name="parcel">Thửa đang theo dõi thay đổi.</param>
    /// <param name="evt">Ảnh dữ liệu (đã chuẩn hoá mốc thời gian).</param>
    /// <param name="users">Nguồn họ tên đầy đủ khi tập chủ sử dụng đổi.</param>
    /// <param name="cancellationToken">Huỷ.</param>
    internal async Task<SnapshotChanges> ApplyAsync(Parcel parcel, IlisParcelSnapshotEvent evt, IIlisLandUserSource users, CancellationToken cancellationToken)
    {
        var s = evt.Parcel;
        var fields = new List<string>(parcel.ApplyIlisData(
            evt.IlisParcelId, s.MapSheetNo, s.ParcelNo, s.AddressText, s.AreaM2, s.LandTypeCode, s.TermType, s.TermEndDate,
            evt.SourceUpdatedAt, evt.FetchedAt));
        var today = DateOnly.FromDateTime(VietnamTime.ToDisplay(evt.FetchedAt).DateTime);

        if (ApplyCertificates(parcel, evt))
        {
            fields.Add(Parcel.Fields.Certificates);
        }

        var (restrictionsChanged, created) = ApplyRestrictions(parcel, evt, today);
        if (restrictionsChanged)
        {
            fields.Add(Parcel.Fields.Restrictions);
        }

        var owners = await ApplyOwnersAsync(parcel, evt, users, today, cancellationToken);
        if (owners.Changed)
        {
            fields.Add(Parcel.Fields.Owners);
        }

        var inForce = parcel.Restrictions.Concat(created).Where(r => r.IsInForce).OrderBy(r => r.EffectiveFrom).FirstOrDefault();
        if (parcel.ApplyRestrictedStatus(inForce))
        {
            fields.Add(Parcel.Fields.TradeStatus);
        }

        return new SnapshotChanges(fields, created, owners);
    }

    private bool ApplyCertificates(Parcel parcel, IlisParcelSnapshotEvent evt)
    {
        var changed = false;
        var applied = new List<(IlisSnapshotCertificate Source, Certificate Row)>(evt.Certificates.Count);
        foreach (var c in evt.Certificates)
        {
            var existing = parcel.Certificates.FirstOrDefault(x =>
                    c.IlisCertificateId is not null && string.Equals(x.IlisCertificateId, c.IlisCertificateId, StringComparison.Ordinal))
                ?? parcel.Certificates.FirstOrDefault(x => string.Equals(x.CertificateNo, c.CertificateNo, StringComparison.Ordinal));
            if (existing is null)
            {
                existing = Certificate.FromIlis(parcel.Id, c.CertificateNo, c.IssuedDate, null, c.Status, c.IlisCertificateId, evt.FetchedAt);
                db.Certificates.Add(existing);
                changed = true;
            }
            else
            {
                changed |= existing.ApplyIlis(c.IssuedDate, c.Status, c.IlisCertificateId, evt.FetchedAt);
            }

            applied.Add((c, existing));
        }

        // Giấy chứng nhận vắng trong ảnh dữ liệu không bị xoá hay đổi: bản sao giữ lịch sử, trạng thái
        // thu hồi hoặc cấp đổi do iLIS báo qua cột status của chính giấy đó (ràng buộc 3, không tự suy ra đã bị thay).
        return LinkReplacements(parcel, applied) | changed;
    }

    /// <summary>
    /// docs/05 mục 5.2 "Giấy chứng nhận bị thay" (T4.C1, G-21): giấy <c>replaced</c> có replaced_by_certificate_no trùng
    /// một giấy của cùng thửa (đã có hoặc vừa đến trong ảnh) thì ghi replaced_by_id. Không trùng giấy nào thì chỉ giữ
    /// status theo iLIS, không đoán, không xoá liên kết cũ. Là cập nhật từ nguồn gốc, không vào sync_error_queue.
    /// </summary>
    private static bool LinkReplacements(Parcel parcel, List<(IlisSnapshotCertificate Source, Certificate Row)> applied)
    {
        var changed = false;
        foreach (var (source, row) in applied)
        {
            if (source.Status != CertificateStatus.Replaced || string.IsNullOrEmpty(source.ReplacedByCertificateNo))
            {
                continue;
            }

            var replacement = applied.Select(a => a.Row).FirstOrDefault(r => string.Equals(r.CertificateNo, source.ReplacedByCertificateNo, StringComparison.Ordinal))
                ?? parcel.Certificates.FirstOrDefault(r => string.Equals(r.CertificateNo, source.ReplacedByCertificateNo, StringComparison.Ordinal));
            if (replacement is not null)
            {
                changed |= row.LinkReplacement(replacement);
            }
        }

        return changed;
    }

    private (bool Changed, List<ParcelRestriction> Created) ApplyRestrictions(Parcel parcel, IlisParcelSnapshotEvent evt, DateOnly today)
    {
        var changed = false;
        var created = new List<ParcelRestriction>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in evt.Restrictions)
        {
            seen.Add(r.DocumentNo);
            var existing = parcel.Restrictions.FirstOrDefault(x => string.Equals(x.DocumentNo, r.DocumentNo, StringComparison.Ordinal));
            if (existing is null)
            {
                var restriction = ParcelRestriction.FromIlis(parcel.Id, r.DocumentNo, r.RestrictionType, r.IssuingAuthority, r.EffectiveFrom, r.EffectiveTo, today, evt.FetchedAt);
                db.Restrictions.Add(restriction);
                created.Add(restriction);
                changed = true;
            }
            else
            {
                changed |= existing.ApplyIlis(r.RestrictionType, r.IssuingAuthority, r.EffectiveFrom, r.EffectiveTo, evt.FetchedAt);
            }
        }

        foreach (var missing in parcel.Restrictions.Where(x => !seen.Contains(x.DocumentNo)))
        {
            changed |= missing.MarkMissingFromIlis(evt.FetchedAt);
        }

        return (changed, created);
    }

    private async Task<OwnerChanges> ApplyOwnersAsync(
        Parcel parcel, IlisParcelSnapshotEvent evt, IIlisLandUserSource users, DateOnly today, CancellationToken cancellationToken)
    {
        var current = parcel.Owners.Where(o => o.IsCurrent).ToList();
        var maskedByHash = evt.LandUsers.Where(u => u.OwnerRefHash is not null)
            .GroupBy(u => u.OwnerRefHash!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().OwnerRefMasked, StringComparer.Ordinal);
        if (SameOwnerSet(current, evt.LandUsers))
        {
            foreach (var o in current)
            {
                var masked = o.NationalIdHash is { } h ? maskedByHash.GetValueOrDefault(Convert.ToHexStringLower(h)) : null;
                o.ApplyIlis(o.OwnerKind, o.ShareRatio, masked, evt.FetchedAt);
            }

            return OwnerChanges.None;
        }

        // Sự kiện không mang họ tên đầy đủ (QT-E3): đọc chủ sử dụng qua gRPC IlisService của integration-gateway.
        var details = await users.GetLandUsersAsync(evt.IlisParcelId, cancellationToken);
        var changes = OwnerReplica.Apply(db, parcel, details,
            h => h is null ? null : maskedByHash.GetValueOrDefault(Convert.ToHexStringLower(h)), today, evt.FetchedAt);

        // docs/04 QT-P1a (b): chủ sử dụng mới có băm số định danh thì gắn tài khoản công dân nếu đã có.
        await citizenLinks.LinkNewOwnersAsync(changes.AddedOwners, cancellationToken);
        return changes;
    }

    private static bool SameOwnerSet(IReadOnlyCollection<ParcelOwner> current, IReadOnlyList<IlisSnapshotLandUser> users)
    {
        static string Share(decimal? v) => v?.ToString("0.0000", CultureInfo.InvariantCulture) ?? "-";
        var left = current.Select(o => $"{o.OwnerKind}|{(o.NationalIdHash is { } h ? Convert.ToHexStringLower(h) : "-")}|{Share(o.ShareRatio)}")
            .Order(StringComparer.Ordinal);
        var right = users.Select(u => $"{u.OwnerKind}|{u.OwnerRefHash ?? "-"}|{Share(u.ShareRatio)}").Order(StringComparer.Ordinal);
        return left.SequenceEqual(right, StringComparer.Ordinal);
    }

    private void Record(Parcel parcel, IlisParcelSnapshotEvent evt, SnapshotChanges changes, Guid syncedEventId)
    {
        var eventActor = actor.ToEventActor();
        RecordReplicaEvents(parcel, evt, changes, syncedEventId, eventActor);
        var legal = LegalFields(changes);
        if (legal.Count == 0)
        {
            return;
        }

        AuditRecorder.Record(db.Context, new AuditEntry
        {
            Category = AuditCategory.Integration,
            SourceService = ServiceIdentity.Name,
            ActionCode = "parcel.ilis_snapshot_apply",
            ActionLabel = "Cập nhật bản sao thửa đất theo dữ liệu VNPT iLIS",
            TargetType = "land_parcel",
            TargetId = parcel.Id,
            TargetLabel = parcel.ParcelCode,
            AdminUnitCode = parcel.AdminUnitCode,
            Details = new JsonObject
            {
                ["changed_fields"] = new JsonArray([.. legal.Select(f => (JsonNode)JsonValue.Create(f))]),
                ["source_event_id"] = evt.EventId.ToString("D"),
                ["ilis_parcel_id"] = evt.IlisParcelId,
                ["sync_job_id"] = evt.SyncJobId?.ToString("D"),
                ["source_updated_at"] = evt.SourceUpdatedAt is { } su ? VietnamTime.ToUtcRfc3339(su) : null,
                ["fetched_at"] = VietnamTime.ToUtcRfc3339(evt.FetchedAt),
                ["owners_added"] = changes.Owners.Added,
                ["owners_closed"] = changes.Owners.Closed,
                ["admin_unit_code_differs"] = evt.Parcel.AdminUnitCode is { } code && !string.Equals(code, parcel.AdminUnitCode, StringComparison.Ordinal),
            },
            LedgerRecord = LegalChangeLedger(parcel, evt),
        }, eventActor, evt.RequestId, evt.FetchedAt);
    }

    /// <summary>
    /// Sự kiện của một lần áp ảnh dữ liệu: parcel.synced (mã <paramref name="syncedEventId"/>, khoá khử trùng) và
    /// restriction.created kèm kiểm toán ghi mốc tức thời cho mỗi văn bản ngăn chặn mới đang hiệu lực.
    /// </summary>
    internal void RecordReplicaEvents(Parcel parcel, IlisParcelSnapshotEvent evt, SnapshotChanges changes, Guid syncedEventId, EventActor eventActor)
    {
        OutboxWriter.Enqueue(db.Context, "parcel.synced", OutboxWriter.FormatAggregateId(parcel.Id), eventActor, evt.RequestId, evt.FetchedAt,
            new JsonObject
            {
                ["parcel_id"] = parcel.Id.ToString("D"),
                ["sync_status"] = EnumText.Of(parcel.SyncStatus),
                ["changed_fields"] = new JsonArray([.. changes.Fields.Distinct(StringComparer.Ordinal).Select(f => (JsonNode)JsonValue.Create(f))]),
            },
            syncedEventId);

        foreach (var r in changes.Created.Where(r => r.IsInForce))
        {
            RecordRestrictionCreated(parcel, r, evt, eventActor);
        }
    }

    /// <summary>Trường dữ liệu pháp lý đã đổi (bỏ synced_at, sync_status, source_updated_at).</summary>
    internal static List<string> LegalFields(SnapshotChanges changes) =>
        [.. changes.Fields.Where(f => f is not (Parcel.Fields.SyncedAt or Parcel.Fields.SyncStatus or Parcel.Fields.SourceUpdatedAt))
            .Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// Bản ghi ghi mốc legal_data_change của một lần cập nhật bản sao theo iLIS.
    /// CẦN CHỐT: CC-142 (mã cũ T1.6b-SNAPSHOT-LEDGER) — cập nhật bản sao theo iLIS có phải "sửa dữ liệu pháp lý" theo
    /// ràng buộc 6 không. Mặc định ghi mốc legal_data_change (ghi thừa không vi phạm, ghi thiếu thì có thể).
    /// record_id là id của bản ghi quyết định, không phải id thửa: đồng bộ lại cùng thửa là quyết định khác (docs/09 mục 9.6).
    /// </summary>
    internal static LedgerRecord LegalChangeLedger(Parcel parcel, IlisParcelSnapshotEvent evt)
    {
        var record = new JsonObject
        {
            ["id"] = parcel.Id.ToString("D"),
            ["parcel_code"] = parcel.ParcelCode,
            ["ilis_parcel_id"] = parcel.IlisParcelId,
            ["map_sheet_no"] = parcel.MapSheetNo,
            ["parcel_no"] = parcel.ParcelNo,
            ["land_type_code"] = parcel.LandTypeCode,
            ["area_m2_cadastral"] = parcel.AreaM2Cadastral,
            ["term_type"] = EnumText.Of(parcel.TermType),
            ["term_end_date"] = parcel.TermEndDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["trade_status"] = EnumText.Of(parcel.TradeStatus),
            ["source_event_id"] = evt.EventId.ToString("D"),
            ["version"] = parcel.Version,
        };
        return new LedgerRecord(LedgerRecordType.LegalDataChange, Guid.CreateVersion7(), "land_parcel", RecordHash.Of(record));
    }

    private void RecordRestrictionCreated(Parcel parcel, ParcelRestriction r, IlisParcelSnapshotEvent evt, EventActor eventActor)
    {
        // affected_case_ids để rỗng theo hợp đồng (restriction.created v1, task T2.C1): svc_land_parcel không
        // đọc shared.transaction_case; transaction-service tự tìm hồ sơ mở theo parcel_id.
        OutboxWriter.Enqueue(db.Context, "restriction.created", OutboxWriter.FormatAggregateId(r.Id), eventActor, evt.RequestId, evt.FetchedAt,
            new JsonObject
            {
                ["restriction_id"] = r.Id.ToString("D"),
                ["parcel_id"] = parcel.Id.ToString("D"),
                ["restriction_type"] = EnumText.Of(r.RestrictionType),
                ["impact"] = EnumText.Of(r.Impact),
                ["affected_case_ids"] = new JsonArray(),
            });
        var record = new JsonObject
        {
            ["id"] = r.Id.ToString("D"),
            ["parcel_id"] = parcel.Id.ToString("D"),
            ["document_no"] = r.DocumentNo,
            ["restriction_type"] = EnumText.Of(r.RestrictionType),
            ["issuing_authority"] = r.IssuingAuthority,
            ["effective_from"] = r.EffectiveFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["effective_to"] = r.EffectiveTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["source"] = EnumText.Of(r.Source),
        };
        AuditRecorder.Record(db.Context, new AuditEntry
        {
            Category = AuditCategory.Integration,
            SourceService = ServiceIdentity.Name,
            ActionCode = "restriction.ilis_sync_add",
            ActionLabel = "Ghi nhận văn bản ngăn chặn theo dữ liệu VNPT iLIS",
            TargetType = "parcel_restriction",
            TargetId = r.Id,
            TargetLabel = r.DocumentNo,
            AdminUnitCode = parcel.AdminUnitCode,
            Details = new JsonObject { ["parcel_code"] = parcel.ParcelCode, ["source_event_id"] = evt.EventId.ToString("D") },
            LedgerRecord = new LedgerRecord(LedgerRecordType.RestrictionAdd, r.Id, "parcel_restriction", RecordHash.Of(record)),

            // QT-R5 áp cho mọi nguồn (task T2.C10, docs/09 mục 9.6 "Tập bắt buộc ghi mốc tức thời"): văn bản
            // ngăn chặn nhận qua đồng bộ iLIS cũng ghi mốc immediate, cùng tập loại với đường ghi nhận của cán bộ.
        }, eventActor, evt.RequestId, evt.FetchedAt, RestrictionCommands.ImmediateTypes);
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Ảnh dữ liệu iLIS {EventId} của thửa {IlisParcelId} cũ hơn bản sao (source_updated_at), không áp")]
    private static partial void LogStale(ILogger logger, Guid eventId, string ilisParcelId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ảnh dữ liệu iLIS {EventId}: không có thửa {IlisParcelId} trên sàn, bỏ qua")]
    private static partial void LogParcelNotFound(ILogger logger, Guid eventId, string ilisParcelId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Ảnh dữ liệu iLIS {EventId} không áp được vào bản sao (trường {Fields}); bỏ qua, không thử lại")]
    private static partial void LogRejected(ILogger logger, Guid eventId, string fields);

    /// <summary>Thay đổi của một lần áp ảnh dữ liệu.</summary>
    internal sealed record SnapshotChanges(IReadOnlyList<string> Fields, IReadOnlyList<ParcelRestriction> Created, OwnerChanges Owners);
}
