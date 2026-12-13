using System.Text.Json.Nodes;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Signing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gddd.Document.Application.Signing;

/// <summary>Yêu cầu tạo lời mời ký (SigningRequestCreate đã qua kiểm dạng ở tầng API).</summary>
/// <param name="Target">Bốn khoá đầu của đối tượng được ký.</param>
/// <param name="Body">Thân yêu cầu nghiệp vụ đã bỏ khối signature (không được còn khoá signature, QT-SR1).</param>
/// <param name="DisplayText">Câu hiện trên thiết bị người ký; null thì dùng nhãn của action_code.</param>
/// <param name="BindingId">Chỉ cán bộ: chọn dòng gắn chứng thư.</param>
public sealed record SigningRequestInput(SignedObjectKeys Target, JsonObject Body, string? DisplayText, Guid? BindingId);

/// <summary>Kết quả tạo: yêu cầu và cờ đã tạo mới (201) hay trả yêu cầu pending đã có (200, QT-SR4).</summary>
/// <param name="Request">Yêu cầu.</param>
/// <param name="Created">true khi vừa gửi lời mời mới.</param>
public sealed record SigningRequestResult(SigningRequest Request, bool Created);

/// <summary>
/// Tạo và thăm dò yêu cầu ký từ xa (docs/04 mục 3.6a, QT-SR1–QT-SR8). Đề xuất của tài liệu; CẦN CHỐT: CC-169
/// (hình thức ký), CC-176 (gắn chứng thư cán bộ), CC-189 (chữ ký công dân), CC-194 (thời hạn). Không có cờ, cấu
/// hình hay nhánh nào tự đặt <c>signed</c> hoặc tự sinh <c>signature_id</c> (QT-SR8). Yêu cầu ký không phải quyết
/// định hành chính nên không ghi audit_log (QT-SR7); nhật ký kỹ thuật không chứa canonical_json, số định danh.
/// </summary>
public sealed partial class SigningRequestCommands(
    ISigningStore store,
    IRemoteSigningProvider provider,
    ISignatureInspector inspector,
    ICitizenSignerDirectory citizens,
    ActorContext actor,
    IOptions<SigningRequestOptions> options,
    TimeProvider time,
    ILogger<SigningRequestCommands> logger)
{
    /// <summary>details[].issue của QT-SR3 khi công dân không có số định danh (task T2.C12).</summary>
    public const string NoSignerIdentity = "no_signer_identity";

    /// <summary>Chỉ mục một yêu cầu pending cho cùng người ký và mã băm.</summary>
    public const string PendingDigestIndex = "uq_sr_pending_digest";

    /// <summary>Tạo yêu cầu ký cho người gọi hiện hành (cán bộ hoặc công dân theo token).</summary>
    public async Task<SigningRequestResult> CreateAsync(SigningRequestInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var signer = CurrentSigner();
        if (signer.IsCitizen && input.BindingId is not null)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("binding_id", "not_allowed")]);
        }

        var canonical = Canonicalize(input);
        var now = time.GetUtcNow();
        var existing = await store.FindPendingAsync(signer, System.Security.Cryptography.SHA256.HashData(canonical), cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            if (!existing.IsOverdueAt(now))
            {
                return new SigningRequestResult(existing, Created: false);
            }

            // Yêu cầu cũ quá hạn mà tiến trình nền chưa kịp đánh dấu: kết thúc nó trước khi gửi lời mời mới.
            await RefreshAsync(existing, now, cancellationToken).ConfigureAwait(false);
        }

        var (signerRef, bindingId) = await ResolveSignerAsync(signer, input.BindingId, now, cancellationToken).ConfigureAwait(false);
        var displayText = input.DisplayText ?? SigningActionLabels.For(input.Target.ActionCode);
        var ttl = options.Value.SigningRequestTtl;
        var invitation = await provider.CreateAsync(signerRef, System.Security.Cryptography.SHA256.HashData(canonical), displayText, ttl, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.SignerCertificateNotRegistered, details: [new ErrorDetail("signer", "provider_account_not_found")]);

        var expiresAt = now + ttl < invitation.ExpiresAt ? now + ttl : invitation.ExpiresAt;
        if (expiresAt <= now)
        {
            await CancelQuietlyAsync(invitation.RequestRef).ConfigureAwait(false);
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Nhà cung cấp ký số trả hạn yêu cầu không hợp lệ.");
        }

        var request = SigningRequest.Create(
            signer, bindingId, provider.ProviderCode, invitation.RequestRef, input.Target, canonical, JsonCanonicalizer.Version, displayText, now, expiresAt);
        store.AddRequest(request);
        try
        {
            await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (UniqueConstraintException ex) when (ex.ConstraintName == PendingDigestIndex)
        {
            // Hai lần bấm đồng thời: lần kia thắng; huỷ lời mời vừa gửi, trả yêu cầu đang chờ (QT-SR4).
            store.DiscardChanges();
            await CancelQuietlyAsync(invitation.RequestRef).ConfigureAwait(false);
            var winner = await store.FindPendingAsync(signer, request.SignedDigest, cancellationToken).ConfigureAwait(false)
                ?? throw new GdddException(ErrorCodes.ConflictDuplicate, innerException: ex);
            return new SigningRequestResult(winner, Created: false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            store.DiscardChanges();
            await CancelQuietlyAsync(invitation.RequestRef).ConfigureAwait(false);
            if (ex is UniqueConstraintException unique)
            {
                throw new GdddException(ErrorCodes.ConflictDuplicate, innerException: unique);
            }

            throw;
        }

        LogCreated(logger, request.Id, request.ProviderCode, request.ActionCode);
        return new SigningRequestResult(request, Created: true);
    }

    /// <summary>
    /// Đọc một yêu cầu của chính người gọi; khác người: NOT_FOUND. Còn pending thì hỏi nhà cung cấp rồi cập nhật
    /// trước khi trả (QT-SR6). Nhà cung cấp không phản hồi khi chưa quá hạn: INTEGRATION_UNAVAILABLE, giữ pending.
    /// </summary>
    public async Task<SigningRequest> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var signer = CurrentSigner();
        var request = await store.FindRequestAsync(id, signer, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
        if (!request.IsPending)
        {
            return request;
        }

        try
        {
            await RefreshAsync(request, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
            return request;
        }
        catch (GdddException ex) when (ex.Code == ErrorCodes.ConflictStaleVersion)
        {
            // Lần thăm dò khác (hoặc tiến trình nền) vừa kết thúc yêu cầu: đọc lại kết quả đó.
            store.DiscardChanges();
            return await store.FindRequestAsync(id, signer, cancellationToken).ConfigureAwait(false)
                ?? throw new GdddException(ErrorCodes.NotFound);
        }
    }

    /// <summary>
    /// Tiến trình nền (phiên system): kết thúc các yêu cầu pending đã quá hạn mà client không hỏi lại (QT-SR5).
    /// Trả số yêu cầu đã xử lý.
    /// </summary>
    public async Task<int> SweepOverdueAsync(int limit, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var overdue = await store.ListOverdueAsync(now, limit, cancellationToken).ConfigureAwait(false);
        var done = 0;
        foreach (var request in overdue)
        {
            try
            {
                await RefreshAsync(request, now, cancellationToken).ConfigureAwait(false);
                done++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                store.DiscardChanges();
                LogSweepFailed(logger, ex, request.Id);
            }
        }

        return done;
    }

    /// <summary>
    /// Cập nhật một yêu cầu pending theo nhà cung cấp. Quá hạn: nhà cung cấp chưa xác nhận hoặc không phản hồi thì
    /// <c>expired</c> và báo huỷ; nhà cung cấp đã ký trước hạn thì vẫn nhận chữ ký.
    /// </summary>
    private async Task RefreshAsync(SigningRequest request, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var overdue = request.IsOverdueAt(now);
        ProviderSignStatus status;
        try
        {
            status = await provider.GetAsync(request.ProviderRequestRef, cancellationToken).ConfigureAwait(false);
        }
        catch (GdddException ex) when (overdue && ex.Code == ErrorCodes.IntegrationUnavailable)
        {
            status = new ProviderSignStatus(SigningRequestStatus.PendingStatus, null, null);
        }

        var cancelAtProvider = false;
        switch (status.Status)
        {
            case SigningRequestStatus.SignedStatus:
                await ApplySignedAsync(request, status.SignatureId, now, cancellationToken).ConfigureAwait(false);
                break;
            case SigningRequestStatus.RejectedStatus:
                request.Reject(MapRejection(status.Reason), now);
                break;
            case SigningRequestStatus.ExpiredStatus:
                request.Expire(now, MapExpiry(status.Reason));
                break;
            case SigningRequestStatus.PendingStatus when overdue:
                request.Expire(now);
                cancelAtProvider = true;
                break;
            case SigningRequestStatus.PendingStatus:
                return;
            default:
                throw new GdddException(ErrorCodes.IntegrationUnavailable, "Nhà cung cấp ký số trả trạng thái không xác định.");
        }

        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        LogCompleted(logger, request.Id, request.Status, request.StatusReason);
        if (cancelAtProvider)
        {
            await CancelQuietlyAsync(request.ProviderRequestRef).ConfigureAwait(false);
        }
    }

    // QT-SR6: không bao giờ đưa cho client một signature_id mà bước kiểm sẽ từ chối.
    private async Task ApplySignedAsync(SigningRequest request, string? signatureId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(signatureId))
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Nhà cung cấp ký số báo đã ký nhưng không trả mã chữ ký.");
        }

        var inspection = await inspector.InspectAsync(signatureId, request.Signer, request.SignedDigest, cancellationToken).ConfigureAwait(false);
        if (!inspection.Matches || inspection.CertificateSerial is null)
        {
            LogMismatch(logger, request.Id, inspection.Reason ?? "unknown");
            request.Reject(MapMismatch(inspection.Reason), now);
            return;
        }

        if (request.IsOverdueAt(now) && inspection.SignedAt is { } signedAt && signedAt > request.ExpiresAt)
        {
            // Người ký xác nhận sau hạn phía sàn: không nhận.
            request.Expire(now);
            return;
        }

        request.MarkSigned(signatureId, inspection.CertificateSerial, inspection.SignedAt, now);
    }

    /// <summary>
    /// Mã lý do khi bản ghi chữ ký không qua bước kiểm (docs/04 QT-SR6, QT-SR10, task T2.C13): lý do
    /// <c>signer_identity_unverifiable</c> của QT-SIG6 bước c giữ nguyên, mọi lý do khác là <c>provider_mismatch</c>.
    /// </summary>
    public static string MapMismatch(string? inspectionReason) =>
        inspectionReason == SigningRequestReasons.SignerIdentityUnverifiable
            ? SigningRequestReasons.SignerIdentityUnverifiable
            : SigningRequestReasons.ProviderMismatch;

    /// <summary>
    /// Mã lý do khi nhà cung cấp trả rejected (docs/05 mục 5.16, QT-SR10, task T2.C12): <c>declined_by_signer</c> hoặc
    /// <c>declined</c> là người ký từ chối, mọi giá trị khác là nhà cung cấp từ chối. CẦN CHỐT: CC-169 — tên thật của
    /// nhà cung cấp, bộ chuyển đổi ánh xạ về các mã này.
    /// </summary>
    public static string MapRejection(string? providerReason) =>
        providerReason is SigningRequestReasons.DeclinedBySigner or "declined"
            ? SigningRequestReasons.DeclinedBySigner
            : SigningRequestReasons.ProviderRejected;

    /// <summary>
    /// Mã lý do khi nhà cung cấp trả expired (docs/05 mục 5.16, QT-SR10, task T2.C12): <c>cancelled_by_relying_party</c>
    /// giữ nguyên, mọi giá trị khác là <c>expired_unconfirmed</c>.
    /// </summary>
    public static string MapExpiry(string? providerReason) =>
        providerReason == SigningRequestReasons.CancelledByRelyingParty
            ? SigningRequestReasons.CancelledByRelyingParty
            : SigningRequestReasons.ExpiredUnconfirmed;

    private SignatureSigner CurrentSigner() => actor.Kind switch
    {
        ActorKind.Officer when actor.Id is { } officer => SignatureSigner.Officer(officer),
        ActorKind.Citizen when actor.Id is { } citizen => SignatureSigner.Citizen(citizen),
        _ => throw new GdddException(ErrorCodes.AuthRequired),
    };

    private async Task<(string SignerRef, Guid? BindingId)> ResolveSignerAsync(
        SignatureSigner signer, Guid? bindingId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (signer.CitizenId is { } citizenId)
        {
            // QT-SR3: số định danh từ VNeID qua identity-service; không lưu, không ghi nhật ký.
            var identity = await citizens.GetAsync(citizenId, cancellationToken).ConfigureAwait(false);
            if (identity is null || !identity.IsActive)
            {
                throw new GdddException(ErrorCodes.PermissionDenied);
            }

            // QT-SR3 bổ sung T2.C12: tài khoản ACTIVE mà không có số định danh thì không có danh tính ký; không gửi gì cho
            // nhà cung cấp.
            if (!identity.HasNationalId)
            {
                throw new GdddException(ErrorCodes.PermissionDenied, details: [new ErrorDetail("signer", NoSignerIdentity)]);
            }

            return (identity.NationalId!, null);
        }

        // QT-SR2: dòng active của chính cán bộ, chứng thư còn hạn; nhiều dòng thì lấy hạn muộn nhất.
        var bindings = await store.ListActiveBindingsAsync(signer.OfficerId!.Value, cancellationToken).ConfigureAwait(false);
        var usable = bindings.Where(b => b.IsUsableAt(now) && b.ProviderCode == provider.ProviderCode).ToList();
        var chosen = bindingId is { } wanted
            ? usable.FirstOrDefault(b => b.Id == wanted)
                ?? throw new GdddException(ErrorCodes.SignerCertificateNotRegistered, details: [new ErrorDetail("binding_id", "not_usable")])
            : usable.OrderByDescending(b => b.CertificateValidTo).FirstOrDefault()
                ?? throw new GdddException(ErrorCodes.SignerCertificateNotRegistered, details: [new ErrorDetail("signer", "no_active_binding")]);
        return (chosen.ProviderSignerRef, chosen.Id);
    }

    private static byte[] Canonicalize(SigningRequestInput input)
    {
        if (input.Body.ContainsKey(SignedAction.SignatureProperty))
        {
            // QT-SR1: body là thân đã bỏ khối signature; client gửi kèm là sai dạng, không tự bỏ hộ.
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("signed_object.body", "signature_not_allowed")]);
        }

        try
        {
            var t = input.Target;
            return new SignedAction(t.ActionCode, t.TargetType, t.TargetId, t.TargetVersion, input.Body).ToCanonicalJson();
        }
        catch (ArgumentException)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("signed_object.body", "invalid_json")]);
        }
    }

    private async Task CancelQuietlyAsync(string requestRef)
    {
        try
        {
            await provider.CancelAsync(requestRef, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogCancelFailed(logger, ex, requestRef);
        }
    }

    [LoggerMessage(EventId = 5401, Level = LogLevel.Information, Message = "Đã gửi yêu cầu ký {RequestId} tới nhà cung cấp {ProviderCode} cho thao tác {ActionCode}.")]
    private static partial void LogCreated(ILogger logger, Guid requestId, string providerCode, string actionCode);

    [LoggerMessage(EventId = 5402, Level = LogLevel.Information, Message = "Yêu cầu ký {RequestId} kết thúc: {Status} ({Reason}).")]
    private static partial void LogCompleted(ILogger logger, Guid requestId, string status, string? reason);

    [LoggerMessage(EventId = 5403, Level = LogLevel.Warning, Message = "Bản ghi chữ ký của nhà cung cấp cho yêu cầu {RequestId} không khớp: {Reason}.")]
    private static partial void LogMismatch(ILogger logger, Guid requestId, string reason);

    [LoggerMessage(EventId = 5404, Level = LogLevel.Warning, Message = "Không báo huỷ được lời mời {ProviderRequestRef} ở nhà cung cấp.")]
    private static partial void LogCancelFailed(ILogger logger, Exception exception, string providerRequestRef);

    [LoggerMessage(EventId = 5405, Level = LogLevel.Warning, Message = "Tiến trình nền không kết thúc được yêu cầu ký quá hạn {RequestId}.")]
    private static partial void LogSweepFailed(ILogger logger, Exception exception, Guid requestId);
}

/// <summary>
/// Nhãn của mã thao tác hiện trên thiết bị người ký khi client không gửi display_text (SigningRequestCreate).
/// Không chứa dữ liệu cá nhân.
/// </summary>
public static class SigningActionLabels
{
    private static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal)
    {
        ["case.submit"] = "Nộp hồ sơ",
        ["case.receive"] = "Tiếp nhận hồ sơ",
        ["case.approve"] = "Duyệt hồ sơ",
        ["case.reject"] = "Từ chối hồ sơ",
        ["case.leader_approve"] = "Lãnh đạo duyệt hồ sơ",
        ["case.leader_reject"] = "Lãnh đạo từ chối hồ sơ",
        ["restriction.release"] = "Gỡ ngăn chặn",
    };

    /// <summary>Nhãn của <paramref name="actionCode"/>; mã chưa có nhãn thì câu chung.</summary>
    public static string For(string actionCode) => Labels.GetValueOrDefault(actionCode, "Xác nhận ký số thao tác trên Sàn giao dịch đất đai");
}
