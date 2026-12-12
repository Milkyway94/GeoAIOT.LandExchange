using System.Text.Json.Nodes;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Outbox;

namespace Gddd.Document.Application.Commands;

/// <summary>Gắn giấy tờ đã tải vào một yêu cầu bổ sung (gRPC LinkSupplementDocuments).</summary>
/// <param name="CaseId">Mã hồ sơ.</param>
/// <param name="SupplementRequestId">transaction.supplement_request.id.</param>
/// <param name="DocumentIds">Giấy tờ, mọi phần tử phải thuộc hồ sơ.</param>
public sealed record LinkSupplementDocumentsCommand(Guid CaseId, Guid SupplementRequestId, IReadOnlyList<Guid> DocumentIds);

/// <summary>
/// Gắn supplement_request_id. Không đổi review_status, không tạo phiên bản mới. Idempotent: gắn lại đúng
/// cặp đã gắn không lỗi và không ghi kiểm toán lần hai. Giấy tờ không thuộc hồ sơ hoặc đã gắn yêu cầu khác
/// thì CASE_INVALID_TRANSITION (gRPC FAILED_PRECONDITION).
/// </summary>
public sealed class LinkSupplementDocumentsHandler(IDocumentStore store, ActorContext actor, TimeProvider time)
{
    /// <summary>Mã hành động trong nhật ký kiểm toán.</summary>
    public const string AuditAction = "case_document.link_supplement";

    /// <summary>Chạy lệnh.</summary>
    public async Task<IReadOnlyList<CaseDocument>> HandleAsync(LinkSupplementDocumentsCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.CaseId == Guid.Empty || command.SupplementRequestId == Guid.Empty || command.DocumentIds.Count == 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed);
        }

        var ids = command.DocumentIds.Distinct().ToList();
        var documents = await store.FindDocumentsAsync(ids, cancellationToken).ConfigureAwait(false);
        if (documents.Count != ids.Count)
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        if (documents.Any(d => d.CaseId != command.CaseId))
        {
            throw new GdddException(ErrorCodes.CaseInvalidTransition, "Giấy tờ không thuộc hồ sơ đã cho.");
        }

        var changed = documents.Where(d => d.LinkSupplement(command.SupplementRequestId)).ToList();
        if (changed.Count == 0)
        {
            return documents;
        }

        var now = time.GetUtcNow();
        foreach (var document in changed)
        {
            store.RecordAudit(new AuditEntry
            {
                Category = AuditCategory.DataEdit,
                ActionCode = AuditAction,
                ActionLabel = "Gắn giấy tờ vào yêu cầu bổ sung",
                TargetType = "case_document",
                TargetId = document.Id,
                SourceService = AuditSource.ServiceName,
                Details = new JsonObject
                {
                    ["case_id"] = document.CaseId.ToString("D"),
                    ["supplement_request_id"] = command.SupplementRequestId.ToString("D"),
                    ["document_type_code"] = document.DocumentTypeCode,
                    ["version_no"] = document.VersionNo,
                },
            }, actor.ToEventActor(), actor.RequestId, now);
        }

        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return documents;
    }
}
