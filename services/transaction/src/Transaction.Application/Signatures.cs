using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Signing;

namespace Transaction.Application;

/// <summary>
/// Khối <c>signature</c> của một thao tác cùng phần yêu cầu đã ký (docs/09 mục 9.4a): thân yêu cầu như client gửi (khối
/// <c>signature</c> cấp đầu bị bỏ khi băm) và header If-Match nguyên văn (null khi thao tác không dùng khoá lạc quan).
/// </summary>
/// <param name="SignatureId">Signature.signature_id.</param>
/// <param name="CertificateSerial">Signature.certificate_serial.</param>
/// <param name="Body">Thân yêu cầu.</param>
/// <param name="IfMatch">If-Match nguyên văn; null với bước gửi hồ sơ (QT-C18a: target_version = null).</param>
public sealed record SignedRequest(string SignatureId, string CertificateSerial, JsonObject Body, string? IfMatch);

/// <summary>Người ký gửi cho DocumentService.VerifySignature: đúng một trong hai mã có giá trị (proto document, task T2.C10).</summary>
/// <param name="OfficerId">identity.officer.id theo token cán bộ.</param>
/// <param name="CitizenId">identity.citizen.id của công dân nộp hồ sơ.</param>
public sealed record Signer(Guid? OfficerId, Guid? CitizenId);

/// <summary>Kết luận của document-service.</summary>
/// <param name="Valid">Chữ ký hợp lệ.</param>
/// <param name="FailureReason">Lý do khi không hợp lệ (ví dụ certificate_revoked, digest_mismatch, signer_mismatch).</param>
public sealed record SignatureCheck(bool Valid, string? FailureReason);

/// <summary>
/// Kiểm chữ ký số qua <c>gddd.document.v1.DocumentService/VerifySignature</c> (docs/04 QT-SIG1). Không đi tới kết luận
/// (UNAVAILABLE, DEADLINE_EXCEEDED, không gọi được) thì ném INTEGRATION_UNAVAILABLE (QT-SIG3); INVALID_ARGUMENT thì
/// VALIDATION_FAILED.
/// </summary>
public interface ISignatureVerifier
{
    /// <summary>Gửi signed_digest kèm signed_object (bắt buộc, QT-SIG1).</summary>
    Task<SignatureCheck> VerifyAsync(SignedRequest signature, Signer signer, SignedAction action, CancellationToken cancellationToken);
}

/// <summary>
/// Bước kiểm chữ ký số của transaction-service (docs/04 QT-SIG1–QT-SIG5, QT-C18a, docs/06 AC-051; task T2.C10, báo cáo V2 G2).
/// Gọi sau bốn chặng phân quyền (QT-SIG4) và trước khi mở giao dịch ghi. Không có cờ,
/// cấu hình hay nhánh nào nhận signature_id mà không kiểm.
/// </summary>
public sealed class SignatureGate(ISignatureVerifier verifier, ActorContext actor)
{
    /// <summary>Loại đối tượng được ký của thao tác trên hồ sơ (docs/09 mục 9.4a).</summary>
    public const string TargetType = "transaction_case";

    /// <summary>Loại đối tượng được ký của thao tác trên khoản cọc: escrow.dispute_close, escrow.movement_record (QT-F17, QT-F18).</summary>
    public const string EscrowTargetType = "escrow_deposit";

    /// <summary>
    /// Thiếu khối chữ ký: AUTH_SIGNATURE_REQUIRED (QT-SIG4). Có: dựng đối tượng được ký năm khoá, gọi kiểm; không hợp lệ:
    /// AUTH_SIGNATURE_INVALID kèm details signature/failure_reason (QT-SIG2). Trả signature_id đã kiểm hợp lệ (QT-SIG5).
    /// </summary>
    public Task<string> VerifyAsync(SignedRequest? signature, string actionCode, Guid caseId, CancellationToken cancellationToken) =>
        VerifyAsync(signature, actionCode, TargetType, caseId, cancellationToken);

    /// <summary>Như trên với loại đối tượng được ký <paramref name="targetType"/> và mã đối tượng <paramref name="targetId"/>.</summary>
    public async Task<string> VerifyAsync(SignedRequest? signature, string actionCode, string targetType, Guid targetId, CancellationToken cancellationToken)
    {
        if (signature is null || string.IsNullOrWhiteSpace(signature.SignatureId) || string.IsNullOrWhiteSpace(signature.CertificateSerial))
        {
            throw new GdddException(ErrorCodes.AuthSignatureRequired);
        }

        var action = BuildAction(signature, actionCode, targetType, targetId);
        var result = await verifier.VerifyAsync(signature, CurrentSigner(), action, cancellationToken);
        if (!result.Valid)
        {
            // Không đưa failure_reason vào message, chỉ vào details (QT-SIG2).
            throw new GdddException(ErrorCodes.AuthSignatureInvalid,
                details: [new ErrorDetail("signature", string.IsNullOrWhiteSpace(result.FailureReason) ? "invalid" : result.FailureReason)]);
        }

        return signature.SignatureId;
    }

    /// <summary>
    /// Đối tượng được ký (docs/09 mục 9.4a): target_version là If-Match chuẩn hoá bằng Gddd.Signing; sai dạng (ví dụ số 0
    /// đứng đầu) trả VALIDATION_FAILED If-Match invalid_format; thân ngoài I-JSON trả VALIDATION_FAILED body.
    /// </summary>
    public static SignedAction BuildAction(SignedRequest signature, string actionCode, Guid caseId) =>
        BuildAction(signature, actionCode, TargetType, caseId);

    /// <summary>Đối tượng được ký với loại đối tượng tuỳ thao tác (docs/09 mục 9.4a, task T3.C2).</summary>
    public static SignedAction BuildAction(SignedRequest signature, string actionCode, string targetType, Guid targetId)
    {
        ArgumentNullException.ThrowIfNull(signature);
        string? version;
        try
        {
            version = SignedAction.NormalizeTargetVersion(signature.IfMatch);
        }
        catch (ArgumentException ex)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("If-Match", "invalid_format")], innerException: ex);
        }

        var action = new SignedAction(actionCode, targetType, targetId.ToString("D"), version, signature.Body);
        try
        {
            _ = action.ToCanonicalJson();
        }
        catch (ArgumentException ex)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("body", "not_canonicalizable")], innerException: ex);
        }

        return action;
    }

    private Signer CurrentSigner() => actor.Kind switch
    {
        ActorKind.Officer => new Signer(actor.RequireOfficerId(), null),
        ActorKind.Citizen => new Signer(null, actor.RequireCitizenId()),
        _ => throw new GdddException(ErrorCodes.AuthRequired),
    };
}
