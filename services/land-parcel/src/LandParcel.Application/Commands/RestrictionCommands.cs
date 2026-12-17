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
    ISignatureVerifier signatureVerifier,
    TimeProvider timeProvider)
{
    /// <summary>
    /// QT-R5, QT-R6: ghi nhận (restriction_add) và gỡ chặn (restriction_remove) ghi mốc ngay (anchor_mode
    /// immediate), đúng giá trị mặc định của system_setting anchor_immediate từ db/transaction V004. Chỉ thêm vào
    /// ba loại bắt buộc của thư viện, không bớt được.
    /// CẦN CHỐT: CC-160 — giữ hay bớt restriction_remove khỏi tập ghi mốc ngay; mặc định giữ theo V004.
    /// </summary>
    public static readonly IReadOnlySet<LedgerRecordType> ImmediateTypes =
        new HashSet<LedgerRecordType> { LedgerRecordType.RestrictionAdd, LedgerRecordType.RestrictionRemove };

    private const string UniqueViolation = "23505";

    // Khoá tạm khi kiểm nội dung văn bản nhập tay; luôn thay bằng khoá của kho tệp trước khi ghi CSDL.
    private const string PendingScanKey = "pending-scan";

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

        var hasScan = scan is { Content.Length: > 0 } && ParcelRestriction.ManualSources.Contains(input.Source);

        // Kiểm nội dung trước (khoá tạm), rồi mới gửi bản scan cho kho tệp và gắn khoá thật.
        var restriction = ParcelRestriction.CreateManual(id, parcel.Id, parcel.AreaM2, input, officerId, hasScan ? PendingScanKey : null, Today);
        if (hasScan)
        {
            // Lưu bản scan trước khi ghi CSDL: hỏng ở bước sau thì chỉ còn một tệp mồ côi, không có văn bản
            // thiếu bản scan (BR-036, chk_restriction_manual_entry).
            restriction.AttachScannedDocument(await scanStore.StoreAsync(id, parcel.Id, scan!, officerId, cancellationToken));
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
    /// Thân theo RestrictionUpdateRequest. CẦN CHỐT: CC-161 — mã quyền riêng cho sửa văn bản; dùng
    /// restriction.create theo hợp đồng.
    /// </summary>
    public async Task<RestrictionDto> UpdateAsync(Guid id, JsonObject body, VersionPrecondition ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(ifMatch);
        actor.Require(Permissions.RestrictionCreate);
        actor.RequireOfficerId();
        var (edit, status) = RestrictionInput.ParsePatch(body);
        var (parcel, restriction) = await LoadAsync(id, ifMatch.Version, cancellationToken);

        var previousStatus = restriction.Status;
        var confirmed = false;

        // status "active": xác nhận mục pending_review; văn bản đang hiệu lực thì không đổi; expired, released
        // không chuyển về active được (422 RESTRICTION_INVALID_TRANSITION, gỡ chặn dùng /release).
        if (status is RestrictionStatus.Active && !restriction.IsInForce)
        {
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

    /// <summary>Mã thao tác trong đối tượng được ký khi gỡ chặn (docs/09 mục 9.4a, khoá action_code).</summary>
    public const string ReleaseActionCode = "restriction.release";

    /// <summary>Loại đối tượng trong đối tượng được ký (target_type).</summary>
    public const string RestrictionTargetType = "parcel_restriction";

    /// <summary>
    /// Xác nhận gỡ chặn (POST /admin/restrictions/{id}/release, quyền restriction.release, bắt buộc chữ ký
    /// số). Nhận cả văn bản đã hết hiệu lực và mục pending_review từ đồng bộ iLIS: hết hiệu lực hay iLIS
    /// không còn ghi nhận đều không tự gỡ (BR-033). Thửa mở lại khi không còn văn bản chặn nào chưa gỡ.
    /// Chữ ký số kiểm qua document-service VerifySignature trước khi ghi (QT-R7), gửi đối tượng được ký năm khoá
    /// và SHA-256 của dạng JCS (<see cref="ReleaseDigest"/>, thư viện <c>Gddd.Signing</c>): không kiểm được thì
    /// 502 INTEGRATION_UNAVAILABLE, chữ ký không hợp lệ (<c>valid = false</c>, kể cả <c>digest_mismatch</c>) thì
    /// 403 AUTH_SIGNATURE_INVALID; cả hai không gỡ, văn bản giữ nguyên. Không đọc iLIS: 502 chỉ vì không kiểm
    /// được chữ ký (QT-R7).
    /// </summary>
    /// <param name="id">Mã văn bản.</param>
    /// <param name="body">Thân yêu cầu như client gửi (cả khối signature).</param>
    /// <param name="ifMatch">Header If-Match đã đọc.</param>
    /// <param name="cancellationToken">Huỷ.</param>
    public async Task<RestrictionDto> ReleaseAsync(Guid id, JsonObject body, VersionPrecondition ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(ifMatch);
        actor.Require(Permissions.RestrictionRelease);
        var officerId = actor.RequireOfficerId();
        var (releaseNote, signature) = RestrictionInput.ParseRelease(body);
        var sig = RestrictionInput.RequireSignature(signature);
        var (parcel, restriction) = await LoadAsync(id, ifMatch.Version, cancellationToken);

        // Băm trước khi đổi trạng thái: target_version là version client đã đọc (If-Match, đã chuẩn hoá).
        var signed = ReleaseDigest(id, ifMatch.TargetVersion, body);
        var previousStatus = restriction.Release(officerId, releaseNote ?? string.Empty, Now);
        var verification = await VerifySignatureAsync(sig, officerId, signed, cancellationToken);
        var trade = parcel.RefreshRestrictionStatus(parcel.Restrictions);
        OutboxWriter.Enqueue(db.Context, "restriction.released", OutboxWriter.FormatAggregateId(restriction.Id), actor.ToEventActor(), actor.RequestId, Now,
            new JsonObject
            {
                ["restriction_id"] = restriction.Id.ToString("D"),
                ["parcel_id"] = parcel.Id.ToString("D"),
                ["released_by"] = officerId.ToString("D"),
            });
        RecordDecision(parcel, restriction, ReleaseActionCode, "Xác nhận gỡ chặn văn bản ngăn chặn", LedgerRecordType.RestrictionRemove, trade,
            new JsonObject
            {
                ["previous_status"] = EnumText.Of(previousStatus),
                ["release_note"] = restriction.ReleaseNote,
                ["signature_id"] = sig.SignatureId!.Trim(),
                ["certificate_serial"] = sig.CertificateSerial!.Trim(),
                ["signed_at"] = (verification.SignedAt ?? sig.SignedAt) is { } at ? VietnamTime.ToUtcRfc3339(at) : null,
                ["signature_verified"] = true,

                // docs/09 mục 9.4a dòng "Lưu": chuỗi JCS đã băm, kèm phiên bản cách tuần tự hoá.
                ["signed_payload"] = signed.Canonical,
                ["signed_payload_canonicalization"] = SignedActionDigest.Canonicalization,
                ["signed_digest_sha256"] = signed.DigestHex,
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
                SourceService = ServiceIdentity.Name,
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

    /// <summary>
    /// Đối tượng cán bộ ký khi gỡ chặn theo docs/09 mục 9.4a: action_code restriction.release, target_type
    /// parcel_restriction, target_id, target_version (If-Match nguyên văn hoặc đã chuẩn hoá; chuẩn hoá bằng
    /// <c>Gddd.Signing.SignedAction.NormalizeTargetVersion</c>) và body (thân yêu cầu bỏ khối signature), tuần tự
    /// hoá RFC 8785, băm SHA-256 bằng thư viện dùng chung. Giao diện ký (CA giả lập) phải băm đúng đối tượng này.
    /// </summary>
    public static SignedActionDigest ReleaseDigest(Guid restrictionId, string ifMatch, JsonObject body) =>
        SignedActionDigest.Create(ReleaseActionCode, RestrictionTargetType, restrictionId.ToString("D"), ifMatch, body);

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

    private async Task<SignatureVerification> VerifySignatureAsync(
        SignatureInput sig, Guid officerId, SignedActionDigest signed, CancellationToken cancellationToken)
    {
        var result = await signatureVerifier.VerifyAsync(
            sig.SignatureId!.Trim(), sig.CertificateSerial!.Trim(), officerId, signed, cancellationToken);
        return result.Valid ? result : throw SignatureErrors.Invalid(result.FailureReason);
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
            SourceService = ServiceIdentity.Name,
            ActionCode = actionCode,
            ActionLabel = actionLabel,
            ActorRoleCode = actor.PrimaryRole,
            TargetType = "parcel_restriction",
            TargetId = restriction.Id,
            TargetLabel = restriction.DocumentNo,
            AdminUnitCode = parcel.AdminUnitCode,
            Details = details,
            // record_id là id của bản ghi quyết định, không phải id văn bản: một văn bản nhận nhiều quyết định (docs/09 mục 9.6).
            LedgerRecord = new LedgerRecord(ledgerType, Guid.CreateVersion7(), "parcel_restriction", RecordHash.Of(LedgerRecord(restriction))),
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
