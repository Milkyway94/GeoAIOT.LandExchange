using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Gddd.DataScope;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Outbox;
using Gddd.Signing;
using Gddd.Time;

namespace Gddd.Document.Application.Retention;

/// <summary>
/// Cờ giữ lại vì lý do pháp lý ở mức hồ sơ (docs/04 QT-RT9, docs/09 mục 9.11, docs/07 A-18). Đặt và gỡ là quyết định
/// của lãnh đạo đơn vị (<see cref="RetentionPermissions.DestroyConfirm"/>; mã riêng: CẦN CHỐT CC-226) trong phạm vi
/// địa bàn của hồ sơ lấy qua CaseAccessService. Mỗi lần ghi nhật ký kiểm toán nhạy cảm và ghi mốc loại
/// <c>retention_legal_hold</c> qua outbox trong cùng giao dịch; không có cờ nào bỏ qua (ràng buộc 6).
/// </summary>
public sealed class LegalHoldCommands(
    IRetentionStore store,
    ICaseAccessDirectory cases,
    ActorContext actor,
    IDataScopeAccessor scope,
    TimeProvider time)
{
    /// <summary>Mã hành động: đặt cờ.</summary>
    public const string SetAction = "retention.legal_hold.set";

    /// <summary>Mã hành động: gỡ cờ.</summary>
    public const string ReleaseAction = "retention.legal_hold.release";

    /// <summary>Danh sách cờ trong phạm vi (mặc định đang hiệu lực); quản trị hệ thống nhận danh sách rỗng (QT-RT12).</summary>
    public Task<PageResult<LegalHoldView>> ListAsync(Guid? caseId, bool active, PageRequest page, CancellationToken cancellationToken)
    {
        RetentionCommands.RequireOfficerPermission(actor, RetentionPermissions.Read);
        return store.ListHoldsAsync(scope.Current, caseId, active, page, cancellationToken);
    }

    /// <summary>
    /// Đặt cờ cho hồ sơ. Hồ sơ không có hoặc ngoài phạm vi: NOT_FOUND. Đã có cờ đang hiệu lực: CONFLICT_DUPLICATE kèm
    /// hold_id. Mọi mục <c>due</c> của giấy tờ thuộc hồ sơ chuyển on_hold.
    /// </summary>
    public async Task<LegalHoldView> PlaceAsync(Guid caseId, string? reason, string? basisDocumentNo, CancellationToken cancellationToken)
    {
        RetentionCommands.RequireOfficerPermission(actor, RetentionPermissions.DestroyConfirm);
        var officerId = actor.RequireOfficerId();
        var access = await cases.FindAsync(caseId, cancellationToken).ConfigureAwait(false);
        if (access is null || !scope.Current.Covers(access.AdminUnitCode))
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        if (await store.FindActiveHoldAsync(caseId, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            throw new GdddException(ErrorCodes.ConflictDuplicate, details: [new ErrorDetail("hold_id", existing.Id.ToString("D"))]);
        }

        var now = time.GetUtcNow();
        var hold = RetentionLegalHold.Place(caseId, access.CaseCode, access.AdminUnitCode, reason, basisDocumentNo, officerId, now);
        store.Add(hold);
        var held = 0;
        foreach (var item in await store.ListCaseItemsAsync(caseId, cancellationToken).ConfigureAwait(false))
        {
            held += item.PlaceOnHold(hold) ? 1 : 0;
        }

        Record(SetAction, "Đặt cờ giữ lại vì lý do pháp lý", hold, held, now, new JsonObject
        {
            ["reason"] = hold.Reason,
            ["basis_document_no"] = hold.BasisDocumentNo,
        });
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new LegalHoldView(hold, held);
    }

    /// <summary>
    /// Gỡ cờ, lý do bắt buộc. Ngoài phạm vi: NOT_FOUND; đã gỡ: CASE_INVALID_TRANSITION already_released. Các mục
    /// on_hold vì cờ này trở lại <c>due</c>, không tự tiêu huỷ (QT-RT1).
    /// </summary>
    public async Task<LegalHoldView> ReleaseAsync(Guid id, string? reason, CancellationToken cancellationToken)
    {
        RetentionCommands.RequireOfficerPermission(actor, RetentionPermissions.DestroyConfirm);
        var officerId = actor.RequireOfficerId();
        var hold = await store.FindHoldAsync(scope.Current, id, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var now = time.GetUtcNow();
        hold.Release(officerId, reason, now);
        var released = 0;
        foreach (var item in await store.ListHeldItemsAsync(hold.Id, cancellationToken).ConfigureAwait(false))
        {
            released += item.ReleaseHold(hold) ? 1 : 0;
        }

        Record(ReleaseAction, "Gỡ cờ giữ lại vì lý do pháp lý", hold, released, now, new JsonObject
        {
            ["reason"] = hold.ReleaseReason,
            ["set_reason"] = hold.Reason,
            ["set_by"] = hold.SetByOfficerId.ToString("D"),
        });
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new LegalHoldView(hold, 0);
    }

    private void Record(string action, string label, RetentionLegalHold hold, int itemCount, DateTimeOffset now, JsonObject details)
    {
        details["case_id"] = hold.CaseId.ToString("D");
        details["item_count"] = itemCount;
        // docs/09 mục 9.6 (T4.C6): record_id là id bản ghi quyết định, không phải id đối tượng bị quyết định; đặt và gỡ
        // là hai quyết định khác nội dung trên cùng dòng retention_legal_hold nên mỗi lần cấp một UUID riêng.
        var decisionId = Guid.CreateVersion7();
        store.RecordAudit(new AuditEntry
        {
            Category = AuditCategory.DataEdit,
            ActionCode = action,
            ActionLabel = label,
            ActorRoleCode = actor.PrimaryRole,
            TargetType = "retention_legal_hold",
            TargetId = hold.Id,
            TargetLabel = hold.CaseCode,
            AdminUnitCode = hold.AdminUnitCode,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = AuditSource.ServiceName,
            IsSensitive = true,
            Details = details,
            // QT-RT9: ghi mốc loại retention_legal_hold (blockchain V007), ghi theo lô; không có nhánh bỏ qua (ràng buộc 6).
            LedgerRecord = new LedgerRecord(LedgerRecordType.RetentionLegalHold, decisionId, "retention_legal_hold", Hash(hold)),
        }, actor.ToEventActor(), actor.RequestId, now);
    }

    /// <summary>sha256 của bản JCS (RFC 8785) trạng thái cờ sau quyết định, là record_hash của bản ghi ghi mốc.</summary>
    internal static string Hash(RetentionLegalHold hold)
    {
        var record = new JsonObject
        {
            ["id"] = hold.Id.ToString("D"),
            ["case_id"] = hold.CaseId.ToString("D"),
            ["case_code"] = hold.CaseCode,
            ["admin_unit_code"] = hold.AdminUnitCode,
            ["reason"] = hold.Reason,
            ["basis_document_no"] = hold.BasisDocumentNo,
            ["set_by_officer_id"] = hold.SetByOfficerId.ToString("D"),
            ["set_at"] = VietnamTime.ToUtcRfc3339(hold.SetAt),
            ["released_by_officer_id"] = hold.ReleasedByOfficerId?.ToString("D"),
            ["released_at"] = hold.ReleasedAt is { } at ? VietnamTime.ToUtcRfc3339(at) : null,
            ["release_reason"] = hold.ReleaseReason,
        };
        return Convert.ToHexStringLower(SHA256.HashData(JsonCanonicalizer.Canonicalize(record)));
    }
}
