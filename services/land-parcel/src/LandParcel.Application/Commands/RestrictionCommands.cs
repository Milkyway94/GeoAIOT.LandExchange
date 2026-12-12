using System.Data.Common;
using System.Globalization;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Time;
using LandParcel.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandParcel.Application.Commands;

/// <summary>Kết quả ghi nhận văn bản ngăn chặn.</summary>
/// <param name="Result">Văn bản và tác động.</param>
/// <param name="Replayed">Phát lại lần gọi trước cùng Idempotency-Key.</param>
public sealed record RestrictionCreateOutcome(RestrictionCreateResultDto Result, bool Replayed);

/// <summary>
/// Phía ghi của M-06 ngăn chặn và hạn chế quyền (docs/01 mục 9, docs/04 mục 3.8). Mỗi quyết định của cán
/// bộ (ghi nhận, sửa, xác nhận còn hiệu lực, gỡ chặn) ghi kiểm toán kèm bản ghi ghi mốc và phát sự kiện qua
/// outbox trong CÙNG giao dịch với thay đổi dữ liệu (ràng buộc 6; không có cờ nào bỏ qua). Quyền kiểm ở
/// đây theo mã quyền đọc từ identity-service; phạm vi phường, xã áp ở tầng truy vấn (thửa đọc qua
/// <see cref="ILandParcelDb.Parcels"/> có bộ lọc lớp 1, bảng văn bản chịu chính sách hàng lớp 2).
/// </summary>
public sealed class RestrictionCommands(
    ILandParcelDb db,
    ActorContext actor,
    ICatalogProvider catalogProvider,
    IRestrictionScanStore scanStore,
    TimeProvider timeProvider)
{
    /// <summary>
    /// QT-R5: ghi nhận văn bản ngăn chặn ghi mốc ngay (anchor_mode immediate). Chỉ thêm vào ba loại bắt buộc
    /// của thư viện, không bớt được.
    /// CẦN CHỐT: T2.7-RESTRICTION-ANCHOR-MODE — system_setting anchor_immediate mặc định chưa có
    /// restriction_add (db/transaction V001) và docs/04 không nói cách ghi mốc của gỡ chặn; gỡ chặn
    /// (restriction_remove) đi lô theo mặc định của thư viện.
    /// </summary>
    public static readonly IReadOnlySet<LedgerRecordType> ImmediateTypes = new HashSet<LedgerRecordType> { LedgerRecordType.RestrictionAdd };

    private const string UniqueViolation = "23505";

    private DateTimeOffset Now => timeProvider.GetUtcNow();

    private DateOnly Today => DateOnly.FromDateTime(VietnamTime.ToDisplay(Now).DateTime);

    /// <summary>Mã văn bản ứng với một Idempotency-Key của một cán bộ.</summary>
    public static Guid IdFor(Guid officerId, string idempotencyKey) =>
        DeterministicIds.From("restriction.create/" + officerId.ToString("D") + "/" + idempotencyKey);

    /// <summary>
    /// Ghi nhận văn bản nhập tay (POST /admin/restrictions). Văn bản chặn toàn bộ đang hiệu lực đặt thửa
    /// restricted (QT-R1) và phát restriction.created để transaction-service tự tạm dừng mọi hồ sơ mở của
    /// thửa (BR-030; affected_case_ids để rỗng theo hợp đồng). Gửi lại cùng Idempotency-Key, cùng nội dung
    /// thì trả lại văn bản đã ghi (docs/04 mục 1.6).
    /// </summary>
    public async Task<RestrictionCreateOutcome> CreateAsync(
        CreateRestrictionRequest request, string idempotencyKey, ScanUpload? scan, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        actor.Require(Permissions.RestrictionCreate);
        var officerId = actor.RequireOfficerId();
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            throw new GdddException(ErrorCodes.IdempotencyKeyRequired);
        }

        var input = RestrictionInput.ParseCreate(request);
        var parcelCode = request.ParcelCode!.Trim();
        var id = IdFor(officerId, idempotencyKey.Trim());
        if (await ReplayAsync(id, parcelCode, input, cancellationToken) is { } replay)
        {
            return replay;
        }

        // Thửa ngoài phạm vi không thấy được (bộ lọc lớp 1): báo như không có, không lộ sự tồn tại.
        var parcel = await db.Parcels.Include(p => p.Restrictions)
            .FirstOrDefaultAsync(p => p.ParcelCode == parcelCode, cancellationToken)
            ?? throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("parcel_code", "not_found")]);
        if (parcel.Restrictions.Any(r => string.Equals(r.DocumentNo, input.DocumentNo.Trim(), StringComparison.Ordinal)))
        {
            throw new GdddException(ErrorCodes.ConflictDuplicate, "Số văn bản đã được ghi nhận trên thửa đất này."); // QT-R4
        }

        string? scanKey = null;
        if (scan is { Content.Length: > 0 } && ParcelRestriction.ManualSources.Contains(input.Source))
        {
            scanKey = $"restriction-scans/{parcel.Id:D}/{id:D}/{scan.Sha256Hex()}";
        }

        var restriction = ParcelRestriction.CreateManual(id, parcel.Id, parcel.AreaM2, input, officerId, scanKey, Today);
        if (scanKey is not null)
        {
            // Lưu bản scan trước khi ghi CSDL: hỏng ở bước sau thì chỉ còn một tệp mồ côi, không có văn bản
            // thiếu bản scan (BR-036, chk_restriction_manual_entry).
            await scanStore.PutAsync(scanKey, scan!, cancellationToken);
        }

        db.Restrictions.Add(restriction);
        var change = restriction.IsBlockingInForce
            ? parcel.RefreshRestrictionStatus(parcel.Restrictions.Append(restriction))
            : TradeStatusChange.None(parcel.TradeStatus);
        RecordCreated(parcel, restriction, change, scan);
        await SaveAsync(duplicateIsConflict: true, cancellationToken);

        var catalog = await catalogProvider.GetAsync(cancellationToken);
        return new RestrictionCreateOutcome(
            new RestrictionCreateResultDto(ParcelMapper.ToDto(restriction, catalog), SideEffects(change)), Replayed: false);
    }

    /// <summary>
    /// Sửa thông tin văn bản (PATCH /admin/restrictions/{id}), hoặc xác nhận một mục pending_review (iLIS
    /// không còn ghi nhận) vẫn hiệu lực bằng <c>status: "active"</c>. Không tự gỡ: muốn gỡ thì dùng /release.
    /// CẦN CHỐT: T2.7-RESTRICTION-PATCH-PERMISSION — chương 06 không có mã quyền riêng cho sửa văn bản; dùng
    /// restriction.create (docs/04 mục 3.8: vai trò verif, đúng vai trò có restriction.create).
    /// </summary>
    public async Task<RestrictionDto> UpdateAsync(Guid id, JsonObject body, int expectedVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        actor.Require(Permissions.RestrictionCreate);
        actor.RequireOfficerId();
        var (edit, status) = RestrictionInput.ParsePatch(body);
        var (parcel, restriction) = await LoadAsync(id, expectedVersion, cancellationToken);

        var previousStatus = restriction.Status;
        var confirmed = false;
        if (status is { } wanted && wanted != restriction.Status)
        {
            if (wanted != RestrictionStatus.Active)
            {
                throw new GdddException(ErrorCodes.ValidationFailed, "PATCH chỉ xác nhận văn bản chờ rà vẫn còn hiệu lực; gỡ chặn dùng thao tác gỡ chặn.",
                    details: [new ErrorDetail("status", "only_active_from_pending_review")]);
            }

            restriction.ConfirmStillInForce(Today, Now);
            confirmed = true;
        }

        var changed = restriction.Edit(edit, parcel.AreaM2, Today);
        if (!confirmed && changed.Count == 0)
        {
            return ParcelMapper.ToDto(restriction, await catalogProvider.GetAsync(cancellationToken));
        }

        var trade = parcel.RefreshRestrictionStatus(parcel.Restrictions);
        if (confirmed)
        {
            RecordDecision(parcel, restriction, "restriction.confirm_in_force", "Xác nhận văn bản ngăn chặn chờ rà vẫn còn hiệu lực",
                LedgerRecordType.RestrictionAdd, trade, new JsonObject { ["previous_status"] = EnumText.Of(previousStatus) });
        }

        if (changed.Count > 0)
        {
            RecordDecision(parcel, restriction, "restriction.update", "Sửa thông tin văn bản ngăn chặn",
                LedgerRecordType.LegalDataChange, trade,
                new JsonObject { ["changed_fields"] = new JsonArray([.. changed.Select(f => (JsonNode)JsonValue.Create(f))]) });
        }

        if (restriction.IsBlockingInForce && trade is { Changed: true, Current: ParcelTradeStatus.Restricted })
        {
            EnqueueCreated(parcel, restriction); // văn bản trở lại chặn toàn bộ: hồ sơ mở phải tạm dừng (BR-030)
        }

        await SaveAsync(duplicateIsConflict: true, cancellationToken);
        return ParcelMapper.ToDto(restriction, await catalogProvider.GetAsync(cancellationToken));
    }

    /// <summary>
    /// Xác nhận gỡ chặn (POST /admin/restrictions/{id}/release, quyền restriction.release, bắt buộc chữ ký
    /// số). Nhận cả văn bản đã hết hiệu lực và mục pending_review từ đồng bộ iLIS: hết hiệu lực hay iLIS
    /// không còn ghi nhận đều không tự gỡ (BR-033). Thửa mở lại khi không còn văn bản chặn nào chưa gỡ.
    /// CẦN CHỐT: T2.7-SIGNATURE-VERIFY — hợp đồng chưa có đường kiểm chữ ký số qua CA (giả lập); service chỉ
    /// bắt buộc có signature_id, certificate_serial và ghi vào nhật ký kiểm toán.
    /// </summary>
    public async Task<RestrictionDto> ReleaseAsync(
        Guid id, string? releaseNote, SignatureInput? signature, int expectedVersion, CancellationToken cancellationToken)
    {
        actor.Require(Permissions.RestrictionRelease);
        var officerId = actor.RequireOfficerId();
        var sig = RestrictionInput.RequireSignature(signature);
        var (parcel, restriction) = await LoadAsync(id, expectedVersion, cancellationToken);

        var previousStatus = restriction.Release(officerId, releaseNote ?? string.Empty, Now);
        var trade = parcel.RefreshRestrictionStatus(parcel.Restrictions);
        OutboxWriter.Enqueue(db.Context, "restriction.released", OutboxWriter.FormatAggregateId(restriction.Id), actor.ToEventActor(), actor.RequestId, Now,
            new JsonObject
            {
                ["restriction_id"] = restriction.Id.ToString("D"),
                ["parcel_id"] = parcel.Id.ToString("D"),
                ["released_by"] = officerId.ToString("D"),
            });
        RecordDecision(parcel, restriction, "restriction.release", "Xác nhận gỡ chặn văn bản ngăn chặn", LedgerRecordType.RestrictionRemove, trade,
            new JsonObject
            {
                ["previous_status"] = EnumText.Of(previousStatus),
                ["release_note"] = restriction.ReleaseNote,
                ["signature_id"] = sig.SignatureId!.Trim(),
                ["certificate_serial"] = sig.CertificateSerial!.Trim(),
                ["signed_at"] = sig.SignedAt is { } at ? VietnamTime.ToUtcRfc3339(at) : null,
            });
        await SaveAsync(duplicateIsConflict: false, cancellationToken);
        return ParcelMapper.ToDto(restriction, await catalogProvider.GetAsync(cancellationToken));
    }

    /// <summary>
    /// Tác vụ nền theo ngày (BR-033, BR-034): văn bản sắp hết hiệu lực chuyển expiring và phát
    /// restriction.expiring; quá hạn chuyển expired và vào danh sách cần rà, KHÔNG gỡ chặn, không mở lại thửa.
    /// Đây là đánh dấu tự động, không phải quyết định của cán bộ: ghi kiểm toán, không ghi mốc.
    /// </summary>
    /// <returns>Số văn bản đã đổi trạng thái.</returns>
    public async Task<int> RefreshExpiryAsync(int warningDays, int batchSize, CancellationToken cancellationToken)
    {
        if (actor.Kind != ActorKind.System)
        {
            throw new InvalidOperationException("Rà hiệu lực văn bản chỉ chạy bằng tiến trình nền.");
        }

        var today = Today;
        var horizon = today.AddDays(warningDays);
        var due = await db.Restrictions.Include(r => r.Parcel)
            .Where(r => (r.Status == RestrictionStatus.Active || r.Status == RestrictionStatus.Expiring)
                && r.EffectiveTo != null && r.EffectiveTo <= horizon)
            .OrderBy(r => r.EffectiveTo).ThenBy(r => r.Id)
            .Take(batchSize)
            .ToListAsync(cancellationToken);
        var count = 0;
        foreach (var r in due)
        {
            var previous = r.Status;
            var transition = r.RefreshExpiry(today, warningDays);
            if (transition == RestrictionExpiryTransition.None)
            {
                continue;
            }

            count++;
            if (transition == RestrictionExpiryTransition.BecameExpiring)
            {
                OutboxWriter.Enqueue(db.Context, "restriction.expiring", OutboxWriter.FormatAggregateId(r.Id), actor.ToEventActor(), actor.RequestId, Now,
                    new JsonObject
                    {
                        ["restriction_id"] = r.Id.ToString("D"),
                        ["effective_to"] = r.EffectiveTo!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    });
            }

            AuditRecorder.Record(db.Context, new AuditEntry
            {
                Category = AuditCategory.DataEdit,
                ActionCode = transition == RestrictionExpiryTransition.BecameExpiring ? "restriction.mark_expiring" : "restriction.mark_expired",
                ActionLabel = transition == RestrictionExpiryTransition.BecameExpiring
                    ? "Đánh dấu văn bản ngăn chặn sắp hết hiệu lực"
                    : "Đánh dấu văn bản ngăn chặn hết hiệu lực, chờ cán bộ xác nhận gỡ",
                TargetType = "parcel_restriction",
                TargetId = r.Id,
                TargetLabel = r.DocumentNo,
                AdminUnitCode = r.Parcel?.AdminUnitCode,
                Result = transition == RestrictionExpiryTransition.BecameExpired ? AuditResult.NeedsReview : AuditResult.Success,
                Details = new JsonObject
                {
                    ["previous_status"] = EnumText.Of(previous),
                    ["status"] = EnumText.Of(r.Status),
                    ["effective_to"] = r.EffectiveTo!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                },
            }, actor.ToEventActor(), actor.RequestId, Now);
        }

        if (count > 0)
        {
            await SaveAsync(duplicateIsConflict: false, cancellationToken);
        }

        return count;
    }

    /// <summary>Bản ghi được băm để ghi mốc (ledger_record.record_hash).</summary>
    public static JsonObject LedgerRecord(ParcelRestriction r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new JsonObject
        {
            ["id"] = r.Id.ToString("D"),
            ["parcel_id"] = r.ParcelId.ToString("D"),
            ["document_no"] = r.DocumentNo,
            ["restriction_type"] = EnumText.Of(r.RestrictionType),
            ["issuing_authority"] = r.IssuingAuthority,
            ["issued_date"] = Date(r.IssuedDate),
            ["effective_from"] = Date(r.EffectiveFrom),
            ["effective_to"] = Date(r.EffectiveTo),
            ["status"] = EnumText.Of(r.Status),
            ["impact"] = EnumText.Of(r.Impact),
            ["affected_area_m2"] = r.AffectedAreaM2?.ToString("0.00", CultureInfo.InvariantCulture),
            ["affects_condition"] = new JsonArray([.. r.AffectsCondition.Select(c => (JsonNode)JsonValue.Create(EnumText.Of(c)))]),
            ["source"] = EnumText.Of(r.Source),
            ["entered_by"] = r.EnteredBy?.ToString("D"),
            ["scanned_document_key"] = r.ScannedDocumentKey,
            ["released_by"] = r.ReleasedBy?.ToString("D"),
            ["released_at"] = r.ReleasedAt is { } at ? VietnamTime.ToUtcRfc3339(at) : null,
            ["version"] = r.Version,
        };
    }

    private static string? Date(DateOnly? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static RestrictionSideEffectsDto SideEffects(TradeStatusChange change) =>
        new(change.Changed ? EnumText.Of(change.Current) : null);

    private async Task<RestrictionCreateOutcome?> ReplayAsync(Guid id, string parcelCode, ManualRestrictionInput input, CancellationToken cancellationToken)
    {
        var existing = await db.Restrictions.AsNoTracking().Include(r => r.Parcel)
            .Where(r => r.Id == id && db.Parcels.Any(p => p.Id == r.ParcelId))
            .FirstOrDefaultAsync(cancellationToken);
        if (existing is null)
        {
            return null;
        }

        var same = existing.Parcel is { } p && string.Equals(p.ParcelCode, parcelCode, StringComparison.Ordinal)
            && string.Equals(existing.DocumentNo, input.DocumentNo.Trim(), StringComparison.Ordinal)
            && existing.RestrictionType == input.RestrictionType && existing.Impact == input.Impact && existing.Source == input.Source
            && existing.EffectiveFrom == input.EffectiveFrom && existing.EffectiveTo == input.EffectiveTo
            && string.Equals(existing.IssuingAuthority, input.IssuingAuthority.Trim(), StringComparison.Ordinal);
        if (!same)
        {
            throw new GdddException(ErrorCodes.IdempotencyKeyReused);
        }

        var catalog = await catalogProvider.GetAsync(cancellationToken);
        return new RestrictionCreateOutcome(new RestrictionCreateResultDto(ParcelMapper.ToDto(existing, catalog), new RestrictionSideEffectsDto(null)), Replayed: true);
    }

    private async Task<(Parcel Parcel, ParcelRestriction Restriction)> LoadAsync(Guid id, int expectedVersion, CancellationToken cancellationToken)
    {
        // Văn bản thấy được khi thửa của nó trong phạm vi (lớp 1 qua db.Parcels; lớp 2 p_parcel_restriction_scope).
        var parcelId = await db.Restrictions.AsNoTracking()
            .Where(r => r.Id == id && db.Parcels.Any(p => p.Id == r.ParcelId))
            .Select(r => (Guid?)r.ParcelId)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var parcel = await db.Parcels.Include(p => p.Restrictions)
            .FirstOrDefaultAsync(p => p.Id == parcelId, cancellationToken)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var restriction = parcel.Restrictions.First(r => r.Id == id);
        if (restriction.Version != expectedVersion)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion);
        }

        return (parcel, restriction);
    }

    private void RecordCreated(Parcel parcel, ParcelRestriction restriction, TradeStatusChange change, ScanUpload? scan)
    {
        if (restriction.IsInForce)
        {
            EnqueueCreated(parcel, restriction);
        }

        RecordDecision(parcel, restriction, "restriction.create", "Ghi nhận văn bản ngăn chặn", LedgerRecordType.RestrictionAdd, change,
            new JsonObject
            {
                ["scan_sha256"] = scan?.Sha256Hex(),
                ["scan_content_type"] = scan?.ContentType,
            });
    }

    private void EnqueueCreated(Parcel parcel, ParcelRestriction restriction) =>
        OutboxWriter.Enqueue(db.Context, "restriction.created", OutboxWriter.FormatAggregateId(restriction.Id), actor.ToEventActor(), actor.RequestId, Now,
            new JsonObject
            {
                ["restriction_id"] = restriction.Id.ToString("D"),
                ["parcel_id"] = parcel.Id.ToString("D"),
                ["restriction_type"] = EnumText.Of(restriction.RestrictionType),
                ["impact"] = EnumText.Of(restriction.Impact),
                ["affected_case_ids"] = new JsonArray(), // hợp đồng v1 (T2.C1): transaction-service tự tìm hồ sơ mở theo parcel_id
            });

    private void RecordDecision(
        Parcel parcel,
        ParcelRestriction restriction,
        string actionCode,
        string actionLabel,
        LedgerRecordType ledgerType,
        TradeStatusChange trade,
        JsonObject details)
    {
        details["parcel_code"] = parcel.ParcelCode;
        details["status"] = EnumText.Of(restriction.Status);
        details["impact"] = EnumText.Of(restriction.Impact);
        details["source"] = EnumText.Of(restriction.Source);
        details["trade_status_before"] = EnumText.Of(trade.Previous);
        details["trade_status"] = EnumText.Of(trade.Current);
        AuditRecorder.Record(db.Context, new AuditEntry
        {
            Category = AuditCategory.DataEdit,
            ActionCode = actionCode,
            ActionLabel = actionLabel,
            ActorRoleCode = actor.PrimaryRole,
            TargetType = "parcel_restriction",
            TargetId = restriction.Id,
            TargetLabel = restriction.DocumentNo,
            AdminUnitCode = parcel.AdminUnitCode,
            Details = details,
            LedgerRecord = new LedgerRecord(ledgerType, restriction.Id, "parcel_restriction", RecordHash.Of(LedgerRecord(restriction))),
        }, actor.ToEventActor(), actor.RequestId, Now, ImmediateTypes);
    }

    private async Task SaveAsync(bool duplicateIsConflict, CancellationToken cancellationToken)
    {
        try
        {
            await db.Context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion, innerException: ex);
        }
        catch (DbUpdateException ex) when (duplicateIsConflict && IsUniqueViolation(ex))
        {
            // uq_restriction_doc_parcel (QT-R4) hoặc cùng Idempotency-Key đang xử lý song song.
            throw new GdddException(ErrorCodes.ConflictDuplicate, innerException: ex);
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
}
