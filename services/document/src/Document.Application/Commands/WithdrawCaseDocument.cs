using System.Text.Json.Nodes;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Outbox;

namespace Gddd.Document.Application.Commands;

/// <summary>Công dân rút giấy tờ đã tải (DELETE /api/v1/cases/{id}/documents/{doc_id}, T2.C2).</summary>
/// <param name="CaseId">Mã hồ sơ.</param>
/// <param name="DocumentId">Mã giấy tờ.</param>
public sealed record WithdrawCaseDocumentCommand(Guid CaseId, Guid DocumentId);

/// <summary>Kết quả rút giấy tờ.</summary>
/// <param name="DocumentId">Mã giấy tờ.</param>
/// <param name="WithdrawnAt">Thời điểm rút.</param>
public sealed record WithdrawnDocument(Guid DocumentId, DateTimeOffset WithdrawnAt);

/// <summary>
/// Xoá mềm: đặt withdrawn_at, withdrawn_by_citizen_id; không xoá dòng, không xoá đối tượng trong kho (tệp
/// giữ tới khi tiêu huỷ theo retention_due_item). Chỉ người tải, chỉ khi hồ sơ ở nháp hoặc chờ bổ sung (kiểm
/// qua transaction-service). Bản ghi kiểm toán ghi trong cùng giao dịch với thay đổi.
/// </summary>
public sealed class WithdrawCaseDocumentHandler(
    IDocumentStore store,
    ICaseAccessDirectory cases,
    ActorContext actor,
    TimeProvider time,
    IDelegationChecker? delegationChecker = null)
{
    /// <summary>Mã hành động trong nhật ký kiểm toán.</summary>
    public const string AuditAction = "case_document.withdraw";

    /// <summary>Chạy lệnh.</summary>
    public async Task<WithdrawnDocument> HandleAsync(WithdrawCaseDocumentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var citizenId = actor.RequireCitizenId();
        if (command.CaseId == Guid.Empty || command.DocumentId == Guid.Empty)
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        var caseAccess = await cases.FindAsync(command.CaseId, cancellationToken).ConfigureAwait(false);
        await UploadCaseDocumentHandler.EnsureCitizenMayUploadAsync(caseAccess, citizenId, delegationChecker, cancellationToken).ConfigureAwait(false);

        // Công dân chỉ thấy tệp chính mình tải (lớp 1 lọc theo uploaded_by_citizen_id, lớp 2 là
        // p_case_document_citizen): tệp của bên khác trả NOT_FOUND như tệp không có.
        var found = await store.FindDocumentsAsync([command.DocumentId], cancellationToken).ConfigureAwait(false);
        var document = found.Count == 1 && found[0].CaseId == command.CaseId
            ? found[0]
            : throw new GdddException(ErrorCodes.NotFound);
        if (document.IsDestroyed && !document.IsWithdrawn)
        {
            // QT-RT11: thao tác trên tệp đã tiêu huỷ trả 410 DOCUMENT_DESTROYED, trước kiểm trạng thái hồ sơ.
            throw new GdddException(ErrorCodes.DocumentDestroyed);
        }

        if (!DocumentRules.AcceptsUpload(caseAccess!.State))
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition);
        }

        var now = time.GetUtcNow();
        document.Withdraw(citizenId, now);
        store.RecordAudit(new AuditEntry
        {
            Category = AuditCategory.DataEdit,
            ActionCode = AuditAction,
            ActionLabel = "Rút giấy tờ đã tải khỏi hồ sơ",
            ActorRoleCode = actor.PrimaryRole,
            TargetType = "case_document",
            TargetId = document.Id,
            TargetLabel = caseAccess.CaseCode,
            AdminUnitCode = caseAccess.AdminUnitCode,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = AuditSource.ServiceName,
            Details = new JsonObject
            {
                ["case_id"] = document.CaseId.ToString("D"),
                ["document_type_code"] = document.DocumentTypeCode,
                ["version_no"] = document.VersionNo,
                ["sha256"] = Convert.ToHexStringLower(document.Sha256),
                ["case_state"] = caseAccess.State == CaseState.Draft ? "draft" : "awaiting_supplement",
            },
        }, actor.ToEventActor(), actor.RequestId, now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new WithdrawnDocument(document.Id, now);
    }
}
