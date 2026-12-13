using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Document.Domain;
using Gddd.Errors;
using Gddd.Signing;

namespace Gddd.Document.Application.Queries;

/// <summary>Đối tượng được ký bên gọi gửi kèm (proto <c>SignedObject</c>, docs/09 mục 9.4a, task T2.C5).</summary>
/// <param name="ActionCode">Mã thao tác, ví dụ <c>restriction.release</c>.</param>
/// <param name="TargetType">Loại đối tượng.</param>
/// <param name="TargetId">Mã đối tượng.</param>
/// <param name="TargetVersion">Chuỗi số thập phân của If-Match đã bỏ <c>W/</c> và nháy; null khi không dùng khoá lạc quan.</param>
/// <param name="BodyJson">Thân yêu cầu dạng JSON (đối tượng), khối <c>signature</c> nếu còn sẽ bị bỏ.</param>
public sealed record SignedObjectInput(string? ActionCode, string? TargetType, string? TargetId, string? TargetVersion, string? BodyJson);

/// <summary>Kiểm chữ ký số cá nhân của cán bộ hoặc công dân (gRPC VerifySignature, QT-R7, QT-SIG1).</summary>
/// <param name="SignatureId">Mã chữ ký của luồng ký từ xa.</param>
/// <param name="CertificateSerial">Số sê-ri chứng thư bên gọi khai.</param>
/// <param name="OfficerId">Cán bộ theo token của bên gọi; null khi người ký là công dân.</param>
/// <param name="SignedDigest">SHA-256 của nội dung đã ký, 32 byte.</param>
/// <param name="SignedObject">Đối tượng được ký; null thì chỉ kiểm chữ ký trên <paramref name="SignedDigest"/> (hành vi trước T2.C5).</param>
/// <param name="CitizenId">
/// Công dân ký khi nộp hồ sơ (proto trường 6, task T2.C10, QT-C18a); đúng một trong <paramref name="OfficerId"/>,
/// <paramref name="CitizenId"/> có giá trị.
/// </param>
public sealed record VerifyOfficerSignatureQuery(
    string? SignatureId,
    string? CertificateSerial,
    Guid? OfficerId,
    byte[] SignedDigest,
    SignedObjectInput? SignedObject = null,
    Guid? CitizenId = null);

/// <summary>
/// Kiểm đầu vào rồi giao cho <see cref="IOfficerSignatureVerifier"/>. Có đối tượng được ký thì tự tuần tự hoá
/// JCS (<see cref="SignedAction"/> của <c>libs/dotnet/Gddd.Signing</c>), băm SHA-256 và so với signed_digest
/// trước khi hỏi dịch vụ ký: lệch thì không hợp lệ với lý do <see cref="DigestMismatch"/>.
/// <para>
/// Lưu (T2.C8, V004, docs/03 mục 6.4a): mỗi lần kiểm có đối tượng được ký và đi tới kết luận (hợp lệ hay không,
/// kể cả <see cref="DigestMismatch"/>) ghi một dòng officer_signature_verification trước khi trả kết quả; ghi
/// không được thì INTEGRATION_UNAVAILABLE (gRPC UNAVAILABLE), bên gọi không thực hiện thao tác. Không ghi khi
/// đầu vào sai (VALIDATION_FAILED), khi không có kết luận (INTEGRATION_UNAVAILABLE từ OCSP, CRL) và khi không
/// có đối tượng được ký. Phiên ghi là phiên của người gọi hiện hành (gRPC nội bộ: system), đúng chính sách
/// p_osv_insert. Thời hạn lưu: CẦN CHỐT: CC-188.
/// </para>
/// </summary>
public sealed class VerifyOfficerSignatureHandler(IOfficerSignatureVerifier verifier, ISignatureVerificationLog log, TimeProvider time)
{
    /// <summary>Độ dài tối đa của signature_id, certificate_serial và các mã của đối tượng được ký.</summary>
    public const int MaxReferenceLength = 200;

    /// <summary>Lý do khi mã băm JCS của đối tượng được ký khác signed_digest (proto VerifySignatureRequest).</summary>
    public const string DigestMismatch = "digest_mismatch";

    /// <summary>Mã lỗi chi tiết khi bên gọi gửi cả officer_id và citizen_id (proto: INVALID_ARGUMENT).</summary>
    public const string SignerConflict = "conflicts_with_officer_id";

    /// <summary>Lý do ghi lại khi bộ kiểm trả không hợp lệ mà không nêu lý do (ràng buộc chk_osv_result).</summary>
    public const string UnspecifiedFailure = "invalid";

    /// <summary>Chạy truy vấn.</summary>
    public async Task<OfficerSignatureCheck> HandleAsync(VerifyOfficerSignatureQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var details = new List<ErrorDetail>();
        if (string.IsNullOrWhiteSpace(query.SignatureId) || query.SignatureId.Length > MaxReferenceLength)
        {
            details.Add(new ErrorDetail("signature_id", "required"));
        }

        if (string.IsNullOrWhiteSpace(query.CertificateSerial) || query.CertificateSerial.Length > MaxReferenceLength)
        {
            details.Add(new ErrorDetail("certificate_serial", "required"));
        }

        var signer = ResolveSigner(query, details);

        if (query.SignedDigest is not { Length: 32 })
        {
            details.Add(new ErrorDetail("signed_digest", "invalid_length"));
        }

        var canonical = query.SignedObject is { } signedObject ? Canonicalize(signedObject, details) : null;
        if (details.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: details);
        }

        var signatureId = query.SignatureId!.Trim();
        var certificateSerial = query.CertificateSerial!.Trim();
        if (canonical is null)
        {
            // Không có đối tượng được ký: không có chuỗi JCS để lưu (V004).
            return MachineReadable(await verifier.VerifyAsync(signatureId, certificateSerial, signer!, query.SignedDigest, cancellationToken)
                .ConfigureAwait(false));
        }

        var evidence = Evidence(canonical);
        OfficerSignatureCheck check;
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(canonical), query.SignedDigest))
        {
            evidence["result"] = "invalid";
            evidence["reason"] = DigestMismatch;
            if (signer!.IsCitizen)
            {
                // Lệch mã băm thì không tới nhà cung cấp nên chưa kiểm gắn chứng thư (QT-SIG6; CẦN CHỐT: CC-189).
                evidence["signer_binding"] = SignatureSigner.CitizenBindingNotChecked;
            }

            check = new OfficerSignatureCheck(false, DigestMismatch, null, evidence);
        }
        else
        {
            // Không có kết luận (OCSP, CRL không phản hồi) thì ngoại lệ đi thẳng ra, không ghi.
            check = await verifier.VerifyAsync(signatureId, certificateSerial, signer!, query.SignedDigest, cancellationToken)
                .ConfigureAwait(false);
            check.Evidence["signed_object"] = evidence;
        }

        check = MachineReadable(check);

        await RecordAsync(query, signer!, signatureId, certificateSerial, canonical, check, cancellationToken).ConfigureAwait(false);
        return check;
    }

    private async Task RecordAsync(
        VerifyOfficerSignatureQuery query, SignatureSigner signer, string signatureId, string certificateSerial, byte[] canonical, OfficerSignatureCheck check, CancellationToken cancellationToken)
    {
        var signed = query.SignedObject!;
        var row = OfficerSignatureVerification.Record(
            signatureId,
            certificateSerial,
            signer,
            new SignedObjectKeys(signed.ActionCode!, signed.TargetType!, signed.TargetId!, signed.TargetVersion),
            query.SignedDigest,
            canonical,
            JsonCanonicalizer.Version,
            check.Valid,
            check.Valid ? null : check.FailureReason ?? UnspecifiedFailure,
            check.Evidence.ToJsonString(),
            check.SignedAt,
            time.GetUtcNow());
        try
        {
            await log.RecordAsync(row, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Không lưu được chuỗi JCS thì không trả kết luận: bên gọi không thực hiện thao tác (docs/03 mục 6.4a).
            throw new GdddException(ErrorCodes.IntegrationUnavailable, innerException: ex);
        }
    }

    /// <summary>
    /// failure_reason là mã dạng <c>^[a-z][a-z0-9_]*$</c> (proto VerifySignatureResponse từ T2.C11: bên gọi đưa nguyên
    /// vào details của 403 AUTH_SIGNATURE_INVALID). Lý do khác dạng (lỗi lập trình của bộ kiểm) thành
    /// <see cref="UnspecifiedFailure"/>.
    /// </summary>
    public static OfficerSignatureCheck MachineReadable(OfficerSignatureCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        if (check.Valid || IsReasonCode(check.FailureReason))
        {
            return check;
        }

        return check with { FailureReason = UnspecifiedFailure };
    }

    /// <summary>Mã lý do dạng <c>^[a-z][a-z0-9_]*$</c>.</summary>
    public static bool IsReasonCode(string? reason) =>
        reason is { Length: > 0 } r && char.IsAsciiLetterLower(r[0]) && r.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_');

    /// <summary>
    /// Người ký (proto VerifySignatureRequest, T2.C10): đúng một trong officer_id, citizen_id. Thiếu cả hai thì
    /// lỗi ở officer_id (hành vi trước T2.C10); có cả hai thì lỗi ở citizen_id. Sai thì trả null và thêm lỗi.
    /// </summary>
    public static SignatureSigner? ResolveSigner(VerifyOfficerSignatureQuery query, List<ErrorDetail> details)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(details);
        switch (query.OfficerId, query.CitizenId)
        {
            case (not null, not null):
                details.Add(new ErrorDetail("citizen_id", SignerConflict));
                return null;
            case (null, { } citizen) when citizen != Guid.Empty:
                return SignatureSigner.Citizen(citizen);
            case (null, not null):
                details.Add(new ErrorDetail("citizen_id", "invalid_uuid"));
                return null;
            case ({ } officer, null) when officer != Guid.Empty:
                return SignatureSigner.Officer(officer);
            default:
                details.Add(new ErrorDetail("officer_id", "invalid_uuid"));
                return null;
        }
    }

    /// <summary>
    /// Chuỗi byte JCS của đối tượng được ký; đầu vào sai thì thêm lỗi vào <paramref name="details"/> và trả null.
    /// </summary>
    public static byte[]? Canonicalize(SignedObjectInput input, List<ErrorDetail> details)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(details);
        var before = details.Count;
        RequireReference(input.ActionCode, "signed_object.action_code", details);
        RequireReference(input.TargetType, "signed_object.target_type", details);
        RequireReference(input.TargetId, "signed_object.target_id", details);
        if (input.TargetVersion is { } version && (version.Length > MaxReferenceLength || !OfficerSignatureVerification.IsShortestDecimal(version)))
        {
            // Bên gọi đã bỏ W/ và nháy (docs/09 mục 9.4a); không tự chuẩn hoá ở đây để không che lỗi của bên gọi.
            // Số 0 đứng đầu ("007") bị từ chối, không đổi thành "7" (docs/09 mục 9.4a, T2.C8): tự kiểm ở đây, không
            // trông vào Gddd.Signing.
            details.Add(new ErrorDetail("signed_object.target_version", "invalid_value"));
        }

        var body = ParseBody(input.BodyJson, details);
        if (details.Count > before)
        {
            return null;
        }

        try
        {
            return new SignedAction(input.ActionCode!, input.TargetType!, input.TargetId!, input.TargetVersion, body).ToCanonicalJson();
        }
        catch (ArgumentException)
        {
            details.Add(new ErrorDetail("signed_object.body_json", "invalid_json"));
            return null;
        }
    }

    private static JsonObject? ParseBody(string? bodyJson, List<ErrorDetail> details)
    {
        if (string.IsNullOrWhiteSpace(bodyJson))
        {
            details.Add(new ErrorDetail("signed_object.body_json", "required"));
            return null;
        }

        try
        {
            // Kiểm I-JSON trước bằng thư viện chung (khoá trùng, nửa cặp thay thế lẻ, số ngoài miền double).
            _ = JsonCanonicalizer.Canonicalize(Encoding.UTF8.GetBytes(bodyJson));
            if (JsonNode.Parse(bodyJson) is JsonObject body)
            {
                return body;
            }

            details.Add(new ErrorDetail("signed_object.body_json", "not_object"));
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or InvalidOperationException)
        {
            details.Add(new ErrorDetail("signed_object.body_json", "invalid_json"));
            return null;
        }
    }

    private static void RequireReference(string? value, string field, List<ErrorDetail> details)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxReferenceLength)
        {
            details.Add(new ErrorDetail(field, "required"));
        }
    }

    // Bằng chứng về đối tượng được ký; chuỗi JCS lưu ở cột canonical_json (V004), không ghi vào nhật ký kiểm toán
    // vì thân yêu cầu có thể chứa dữ liệu cá nhân (docs/09 mục 9.4).
    private static JsonObject Evidence(byte[] canonical) => new()
    {
        ["canonicalization"] = JsonCanonicalizer.Version,
        ["jcs_sha256"] = Convert.ToHexStringLower(SHA256.HashData(canonical)),
    };
}
