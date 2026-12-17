using System.Globalization;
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
/// Lệnh và truy vấn của nhóm thời hạn lưu trữ (docs/04 mục 3.22). Kiểm quyền ở đây theo mã quyền đọc từ
/// identity-service mỗi yêu cầu, không trông vào gateway; phạm vi địa bàn áp ở tầng truy vấn (<see cref="IRetentionStore"/>).
/// </summary>
public sealed class RetentionCommands(
    IRetentionStore store,
    ICaseAccessDirectory cases,
    ActorContext actor,
    IDataScopeAccessor scope,
    TimeProvider time)
{
    /// <summary>Mã hành động: sửa danh mục.</summary>
    public const string PolicyUpdateAction = "retention_policy.update";

    /// <summary>Mã hành động: thêm dòng danh mục (QT-RT6a).</summary>
    public const string PolicyCreateAction = "retention_policy.create";

    /// <summary>Mã hành động: xác nhận tiêu huỷ (ghi mốc retention_destruction, QT-RT4).</summary>
    public const string DestroyConfirmAction = "retention.destroy_confirm";

    /// <summary>Trạng thái hồ sơ đã kết thúc: chỉ khi đó giấy tờ của hồ sơ mới hết nghĩa vụ giữ để xử lý.</summary>
    public static IReadOnlySet<CaseState> ClosedCaseStates { get; } = new HashSet<CaseState>
    {
        CaseState.Completed, CaseState.Rejected, CaseState.Returned, CaseState.Cancelled,
    };

    /// <summary>Danh mục thời hạn lưu trữ.</summary>
    public Task<PageResult<RetentionPolicy>> ListPoliciesAsync(PageRequest page, CancellationToken cancellationToken)
    {
        Require(RetentionPermissions.Read);
        return store.ListPoliciesAsync(page, cancellationToken);
    }

    /// <summary>Một dòng danh mục; không có thì NOT_FOUND.</summary>
    public async Task<RetentionPolicy> GetPolicyAsync(string code, CancellationToken cancellationToken)
    {
        Require(RetentionPermissions.Read);
        return await store.FindPolicyAsync(code, cancellationToken).ConfigureAwait(false) ?? throw new GdddException(ErrorCodes.NotFound);
    }

    /// <summary>Lịch sử phiên bản của một dòng (QT-RT5a); dòng không có thì NOT_FOUND.</summary>
    public async Task<PageResult<RetentionPolicyVersion>> ListPolicyHistoryAsync(string code, PageRequest page, CancellationToken cancellationToken)
    {
        Require(RetentionPermissions.Read);
        _ = await store.FindPolicyAsync(code, cancellationToken).ConfigureAwait(false) ?? throw new GdddException(ErrorCodes.NotFound);
        return await store.ListPolicyHistoryAsync(code, page, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Thêm một dòng danh mục (QT-RT6a): nhập qua API để lại nhật ký kiểm toán với người nhập. Trùng mã:
    /// CONFLICT_DUPLICATE. Phiên bản 1 ghi ở retention_policy_history bằng trigger.
    /// </summary>
    public async Task<RetentionPolicy> CreatePolicyAsync(string? code, RetentionPolicyWrite write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);
        Require(RetentionPermissions.PolicyUpdate);
        var officerId = actor.RequireOfficerId();
        var policy = RetentionPolicy.Create(code, write, officerId);
        if (await store.FindPolicyAsync(policy.Code, cancellationToken).ConfigureAwait(false) is not null)
        {
            throw new GdddException(ErrorCodes.ConflictDuplicate, details: [new ErrorDetail("code", "duplicate")]);
        }

        store.Add(policy);
        var now = time.GetUtcNow();
        RecordPolicyAudit(PolicyCreateAction, "Thêm dòng danh mục thời hạn lưu trữ", policy,
            new JsonObject { ["code"] = policy.Code, ["after"] = Snapshot(policy) }, now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return policy;
    }

    /// <summary>
    /// Sửa danh mục (QT-RT5, QT-RT5a): thay toàn bộ dòng, tăng version. Ghi nhật ký kiểm toán kèm giá trị trước và
    /// sau, đánh dấu nhạy cảm (docs/09 mục 9.11: rút ngắn thời hạn là cách gián tiếp xoá sớm tài liệu lưu trữ nhà nước).
    /// </summary>
    public async Task<RetentionPolicy> RevisePolicyAsync(string code, RetentionPolicyWrite write, int expectedVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);
        Require(RetentionPermissions.PolicyUpdate);
        var officerId = actor.RequireOfficerId();
        var policy = await store.FindPolicyAsync(code, cancellationToken).ConfigureAwait(false) ?? throw new GdddException(ErrorCodes.NotFound);
        var before = Snapshot(policy);
        var now = time.GetUtcNow();
        policy.Revise(write, officerId, Today(now), expectedVersion);
        RecordPolicyAudit(PolicyUpdateAction, "Sửa danh mục thời hạn lưu trữ", policy,
            new JsonObject { ["code"] = policy.Code, ["before"] = before, ["after"] = Snapshot(policy) }, now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return policy;
    }

    private void RecordPolicyAudit(string action, string label, RetentionPolicy policy, JsonObject details, DateTimeOffset now) =>
        store.RecordAudit(new AuditEntry
        {
            Category = AuditCategory.ConfigChange,
            ActionCode = action,
            ActionLabel = label,
            ActorRoleCode = actor.PrimaryRole,
            TargetType = "retention_policy",
            TargetLabel = policy.Code,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = AuditSource.ServiceName,
            IsSensitive = true,
            Details = details,
        }, actor.ToEventActor(), actor.RequestId, now);

    /// <summary>
    /// Danh sách đã đến hạn trong phạm vi người gọi. Quản trị hệ thống có retention.read nhưng nhận danh sách rỗng
    /// (ràng buộc 9, QT-RT12; CẦN CHỐT: CC-227 gỡ quyền hay tách mã quyền).
    /// </summary>
    public Task<PageResult<RetentionDueItem>> ListDueItemsAsync(PageRequest page, CancellationToken cancellationToken)
    {
        Require(RetentionPermissions.Read);
        return store.ListDueItemsAsync(scope.Current, Today(time.GetUtcNow()), page, cancellationToken);
    }

    /// <summary>
    /// Lãnh đạo đơn vị xác nhận tiêu huỷ một mục (QT-RT1–QT-RT4). Mục do tiến trình nền đề nghị, người xác nhận là cán
    /// bộ có <c>retention.destroy.confirm</c> trong phạm vi địa bàn của mục. Không tiêu huỷ tài liệu đang có nghĩa vụ
    /// giữ: legal_hold, chưa đến hạn, dòng danh mục lưu vĩnh viễn hay chuyển lưu trữ, hồ sơ còn đang xử lý. Quyết định
    /// ghi nhật ký kiểm toán kèm ghi mốc <c>retention_destruction</c> qua outbox trong cùng giao dịch; tệp xoá sau khi
    /// giao dịch cam kết (<see cref="ExecuteConfirmedAsync"/>). audit_log, case_state_history không bị đụng tới (QT-RT3).
    /// </summary>
    public async Task<RetentionDueItem> ConfirmDestructionAsync(
        Guid id, string? decisionDocumentNo, string? reason, CancellationToken cancellationToken)
    {
        Require(RetentionPermissions.DestroyConfirm);
        var officerId = actor.RequireOfficerId();
        var item = await store.FindDueItemAsync(scope.Current, id, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var policy = await store.FindPolicyAsync(item.PolicyCode, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Mục đến hạn trỏ tới dòng danh mục không có.");
        var now = time.GetUtcNow();
        if (item.Status == RetentionDueStatus.Due && !item.LegalHold)
        {
            await EnsureNoRetentionObligationAsync(item, cancellationToken).ConfigureAwait(false);
        }

        item.ConfirmDestruction(policy, officerId, decisionDocumentNo, reason, Today(now), now);
        store.RecordAudit(new AuditEntry
        {
            Category = AuditCategory.DataEdit,
            ActionCode = DestroyConfirmAction,
            ActionLabel = "Xác nhận tiêu huỷ tài liệu đã hết thời hạn lưu trữ",
            ActorRoleCode = actor.PrimaryRole,
            TargetType = "retention_due_item",
            TargetId = item.Id,
            TargetLabel = item.TargetLabel,
            AdminUnitCode = item.AdminUnitCode,
            ClientIp = actor.ClientIp,
            UserAgent = actor.UserAgent,
            SessionId = actor.SessionId,
            SourceService = AuditSource.ServiceName,
            IsSensitive = true,
            Details = new JsonObject
            {
                ["decision_document_no"] = item.DecisionDocumentNo,
                ["reason"] = item.DestructionReason,
                ["policy_code"] = item.PolicyCode,
                ["target_type"] = item.TargetType,
                ["target_id"] = item.TargetId.ToString("D"),
                ["retention_expired_at"] = item.RetentionExpiredAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                // Người đề nghị là tiến trình nền lập danh sách (docs/07 A-18), người duyệt là cán bộ này.
                ["proposed_by"] = "system:" + RetentionWorkerNames.Registrar,
            },
            LedgerRecord = new LedgerRecord(LedgerRecordType.RetentionDestruction, item.Id, "retention_due_item", DecisionHash(item)),
        }, actor.ToEventActor(), actor.RequestId, now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return item;
    }

    /// <summary>
    /// Xoá tệp của các mục đã xác nhận rồi đánh dấu destroyed (tiến trình nền, cũng gọi ngay sau khi xác nhận). Kho đối
    /// tượng lỗi thì mục giữ confirmed, lượt sau làm lại. Trả số mục đã tiêu huỷ.
    /// </summary>
    public async Task<int> ExecuteConfirmedAsync(IObjectStorage storage, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(storage);
        var done = 0;
        foreach (var item in await store.ListConfirmedAsync(limit, cancellationToken).ConfigureAwait(false))
        {
            if (!await TryDestroyAsync(storage, item, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            done++;
        }

        return done;
    }

    /// <summary>Xoá tệp của một mục đã xác nhận; false khi đối tượng không thuộc loại service tự quản.</summary>
    public async Task<bool> TryDestroyAsync(IObjectStorage storage, RetentionDueItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(item);
        if (item.Status != RetentionDueStatus.Confirmed || item.LegalHold
            || !string.Equals(item.TargetType, RetentionDueItem.CaseDocumentTarget, StringComparison.Ordinal))
        {
            return false;
        }

        var document = await store.FindCaseDocumentAsync(item.TargetId, cancellationToken).ConfigureAwait(false);
        if (document is not null)
        {
            await storage.DeleteAsync(document.StorageKey, cancellationToken).ConfigureAwait(false);
        }

        var now = time.GetUtcNow();
        item.MarkDestroyed(now);
        // QT-RT11: dấu "đã tiêu huỷ" trên giấy tờ, cùng giao dịch chuyển mục sang destroyed.
        document?.MarkDestroyed(item.Id, now);
        store.RecordAudit(new AuditEntry
        {
            Category = AuditCategory.DataEdit,
            ActionCode = "retention.destroy_execute",
            ActionLabel = "Đã xoá tệp theo quyết định tiêu huỷ",
            TargetType = "retention_due_item",
            TargetId = item.Id,
            TargetLabel = item.TargetLabel,
            AdminUnitCode = item.AdminUnitCode,
            SourceService = AuditSource.ServiceName,
            IsSensitive = true,
            Details = new JsonObject
            {
                ["decision_document_no"] = item.DecisionDocumentNo,
                ["target_type"] = item.TargetType,
                ["target_id"] = item.TargetId.ToString("D"),
                ["object_found"] = document is not null,
            },
        }, actor.ToEventActor(), actor.RequestId, now);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Lập mục (đề nghị) cho giấy tờ có loại đã gắn dòng danh mục (document_type.retention_policy_code, QT-RT5a;
    /// tiến trình nền). Thời hạn tính một lần khi lập, ghi policy_version, giữ nguyên dù danh mục sửa sau (QT-RT5).
    /// Dòng lưu vĩnh viễn không lập mục; dòng không áp cho ngày bắt đầu bỏ qua; mốc chưa xảy ra thì chưa lập
    /// (QT-RT8). Hồ sơ đang có cờ giữ lại thì mục vào thẳng on_hold (QT-RT9). Không xoá gì (QT-RT1).
    /// </summary>
    public async Task<int> RegisterCaseDocumentsAsync(RetentionOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        var candidates = await store.ListUnregisteredCaseDocumentsAsync(options.BatchSize, cancellationToken).ConfigureAwait(false);
        if (candidates.Count == 0)
        {
            return 0;
        }

        var policies = new Dictionary<string, RetentionPolicy?>(StringComparer.Ordinal);
        var caseCache = new Dictionary<Guid, (CaseAccess? Access, RetentionLegalHold? Hold)>();
        var added = 0;
        foreach (var doc in candidates)
        {
            if (!policies.TryGetValue(doc.PolicyCode, out var policy))
            {
                policy = await store.FindPolicyAsync(doc.PolicyCode, cancellationToken).ConfigureAwait(false);
                policies[doc.PolicyCode] = policy;
            }

            if (policy is null or { IsPermanent: true })
            {
                continue;
            }

            if (!caseCache.TryGetValue(doc.CaseId, out var context))
            {
                var access = await cases.FindAsync(doc.CaseId, cancellationToken).ConfigureAwait(false);
                var hold = access is null ? null : await store.FindActiveHoldAsync(doc.CaseId, cancellationToken).ConfigureAwait(false);
                context = (access, hold);
                caseCache[doc.CaseId] = context;
            }

            if (context.Access is not { } caseAccess || StartDate(policy, doc, caseAccess) is not { } start || !policy.AppliesTo(start))
            {
                continue;
            }

            var label = $"{caseAccess.CaseCode} / {doc.DocumentTypeCode} v{doc.VersionNo.ToString(CultureInfo.InvariantCulture)}";
            store.Add(RetentionDueItem.Propose(
                policy, RetentionDueItem.CaseDocumentTarget, doc.Id, label, caseAccess.AdminUnitCode, start, context.Hold));
            added++;
        }

        if (added > 0)
        {
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return added;
    }

    /// <summary>document_group theo mã dòng danh mục, để hiển thị mục đến hạn (không kiểm quyền: bên gọi đã kiểm).</summary>
    public async Task<IReadOnlyDictionary<string, string>> PolicyGroupsAsync(IEnumerable<string> codes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(codes);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var code in codes.Distinct(StringComparer.Ordinal))
        {
            if (await store.FindPolicyAsync(code, cancellationToken).ConfigureAwait(false) is { } p)
            {
                result[code] = p.DocumentGroup;
            }
        }

        return result;
    }

    /// <summary>Ngày theo giờ Việt Nam.</summary>
    public static DateOnly Today(DateTimeOffset now) => DateInVietnam(now);

    /// <summary>
    /// Ngày bắt đầu tính thời hạn của một giấy tờ theo dữ liệu thật của hồ sơ (QT-RT8); null khi mốc chưa xảy ra.
    /// case_completed là completed_at, decision_issued là decision_issued_at (CaseAccessService, T4.C1);
    /// record_created là ngày tải; fiscal_year_end là 31 tháng 12 của năm tải. Ngày tính theo giờ Việt Nam.
    /// </summary>
    internal static DateOnly? StartDate(RetentionPolicy policy, RetentionCandidate doc, CaseAccess access)
    {
        var created = DateInVietnam(doc.UploadedAt);
        return policy.StartEvent switch
        {
            RetentionStartEvent.RecordCreated => created,
            RetentionStartEvent.FiscalYearEnd => new DateOnly(created.Year, 12, 31),
            RetentionStartEvent.CaseCompleted => access.CompletedAt is { } completed ? DateInVietnam(completed) : null,
            RetentionStartEvent.DecisionIssued => access.DecisionIssuedAt is { } issued ? DateInVietnam(issued) : null,
            _ => null,
        };
    }

    private static DateOnly DateInVietnam(DateTimeOffset at) => DateOnly.FromDateTime(VietnamTime.ToDisplay(at).DateTime);

    // Nghĩa vụ giữ của đối tượng: chỉ giấy tờ của hồ sơ đã kết thúc. Loại đối tượng của service khác (tin rao, khiếu nại,
    // tệp kết xuất...) document-service không giữ tệp nên không tiêu huỷ được ở đây.
    private async Task EnsureNoRetentionObligationAsync(RetentionDueItem item, CancellationToken cancellationToken)
    {
        if (!string.Equals(item.TargetType, RetentionDueItem.CaseDocumentTarget, StringComparison.Ordinal))
        {
            throw Refused("target_type_not_supported");
        }

        var document = await store.FindCaseDocumentAsync(item.TargetId, cancellationToken).ConfigureAwait(false)
            ?? throw Refused("target_not_found");
        if (await store.FindActiveHoldAsync(document.CaseId, cancellationToken).ConfigureAwait(false) is not null)
        {
            // Cờ mức hồ sơ thắng mọi chính sách (QT-RT9); CSDL chặn thêm bằng trg_rdi_hold_blocks_destroy.
            throw Refused("legal_hold");
        }

        var access = await cases.FindAsync(document.CaseId, cancellationToken).ConfigureAwait(false)
            ?? throw Refused("case_not_found");
        if (!ClosedCaseStates.Contains(access.State))
        {
            throw Refused("retention_obligation_active");
        }
    }

    private void Require(string permission) => RequireOfficerPermission(actor, permission);

    /// <summary>Kiểm trong service (không trông vào gateway): phiên cán bộ có mã quyền.</summary>
    internal static void RequireOfficerPermission(ActorContext actor, string permission)
    {
        if (actor.Kind != ActorKind.Officer)
        {
            throw new GdddException(ErrorCodes.AuthRequired);
        }

        if (!actor.HasPermission(permission))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }
    }

    private static GdddException Refused(string issue) =>
        new(ErrorCodes.CaseInvalidTransition, details: [new ErrorDetail("target", issue)]);

    private static JsonObject Snapshot(RetentionPolicy p) => new()
    {
        ["name"] = p.Name,
        ["document_group"] = p.DocumentGroup,
        ["retention_months"] = p.RetentionMonths,
        ["is_permanent"] = p.IsPermanent,
        ["start_event"] = RetentionText.ToText(p.StartEvent),
        ["action_on_expiry"] = RetentionText.ToText(p.ActionOnExpiry),
        ["legal_basis"] = p.LegalBasis,
        ["effective_from"] = p.EffectiveFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ["effective_to"] = p.EffectiveTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ["version"] = p.Version,
    };

    /// <summary>sha256 của bản JCS (RFC 8785) quyết định tiêu huỷ, là record_hash của bản ghi ghi mốc.</summary>
    internal static string DecisionHash(RetentionDueItem item)
    {
        var record = new JsonObject
        {
            ["id"] = item.Id.ToString("D"),
            ["policy_code"] = item.PolicyCode,
            ["target_type"] = item.TargetType,
            ["target_id"] = item.TargetId.ToString("D"),
            ["retention_started_at"] = item.RetentionStartedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["retention_expired_at"] = item.RetentionExpiredAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["status"] = RetentionText.ToText(item.Status),
            ["confirmed_by_officer_id"] = item.ConfirmedByOfficerId?.ToString("D"),
            ["confirmed_at"] = item.ConfirmedAt is { } at ? VietnamTime.ToUtcRfc3339(at) : null,
            ["decision_document_no"] = item.DecisionDocumentNo,
            ["destruction_reason"] = item.DestructionReason,
        };
        return Convert.ToHexStringLower(SHA256.HashData(JsonCanonicalizer.Canonicalize(record)));
    }
}

/// <summary>Tên tiến trình nền của nhóm thời hạn lưu trữ.</summary>
public static class RetentionWorkerNames
{
    /// <summary>Tiến trình lập mục đến hạn và thực hiện tiêu huỷ đã xác nhận.</summary>
    public const string Registrar = "retention-registrar";
}
