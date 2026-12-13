using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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

/// <summary>Kiểm chữ ký số cá nhân của cán bộ (gRPC VerifySignature, QT-R7).</summary>
/// <param name="SignatureId">Mã chữ ký của luồng ký từ xa.</param>
/// <param name="CertificateSerial">Số sê-ri chứng thư bên gọi khai.</param>
/// <param name="OfficerId">Cán bộ theo token của bên gọi.</param>
/// <param name="SignedDigest">SHA-256 của nội dung đã ký, 32 byte.</param>
/// <param name="SignedObject">Đối tượng được ký; null thì chỉ kiểm chữ ký trên <paramref name="SignedDigest"/> (hành vi trước T2.C5).</param>
public sealed record VerifyOfficerSignatureQuery(
    string? SignatureId, string? CertificateSerial, Guid OfficerId, byte[] SignedDigest, SignedObjectInput? SignedObject = null);

/// <summary>
/// Kiểm đầu vào rồi giao cho <see cref="IOfficerSignatureVerifier"/>. Có đối tượng được ký thì tự tuần tự hoá
/// JCS (<see cref="SignedAction"/> của <c>libs/dotnet/Gddd.Signing</c>), băm SHA-256 và so với signed_digest
/// trước khi hỏi dịch vụ ký: lệch thì không hợp lệ với lý do <see cref="DigestMismatch"/>.
/// </summary>
public sealed class VerifyOfficerSignatureHandler(IOfficerSignatureVerifier verifier)
{
    /// <summary>Độ dài tối đa của signature_id, certificate_serial và các mã của đối tượng được ký.</summary>
    public const int MaxReferenceLength = 200;

    /// <summary>Lý do khi mã băm JCS của đối tượng được ký khác signed_digest (proto VerifySignatureRequest).</summary>
    public const string DigestMismatch = "digest_mismatch";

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

        if (query.OfficerId == Guid.Empty)
        {
            details.Add(new ErrorDetail("officer_id", "invalid_uuid"));
        }

        if (query.SignedDigest is not { Length: 32 })
        {
            details.Add(new ErrorDetail("signed_digest", "invalid_length"));
        }

        var canonical = query.SignedObject is { } signedObject ? Canonicalize(signedObject, details) : null;
        if (details.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: details);
        }

        var evidence = canonical is null ? null : Evidence(canonical);
        if (canonical is not null && !CryptographicOperations.FixedTimeEquals(SHA256.HashData(canonical), query.SignedDigest))
        {
            evidence!["result"] = "invalid";
            evidence["reason"] = DigestMismatch;
            return new OfficerSignatureCheck(false, DigestMismatch, null, evidence);
        }

        var check = await verifier.VerifyAsync(
            query.SignatureId!.Trim(), query.CertificateSerial!.Trim(), query.OfficerId, query.SignedDigest, cancellationToken).ConfigureAwait(false);
        if (evidence is not null)
        {
            check.Evidence["signed_object"] = evidence;
        }

        return check;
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
        if (input.TargetVersion is { } version && (version.Length is 0 or > MaxReferenceLength || !version.All(char.IsAsciiDigit)))
        {
            // Bên gọi đã bỏ W/ và nháy (docs/09 mục 9.4a); không tự chuẩn hoá ở đây để không che lỗi của bên gọi.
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

    // CẦN CHỐT: T2.5d-JCS-STORAGE — docs/09 mục 9.4a (cột "Lưu") và proto yêu cầu lưu chuỗi JCS kèm chữ ký,
    // nhưng schema document không có bảng hay cột cho bản ghi kiểm chữ ký cá nhân (db/document/migrations).
    // Tới khi hợp đồng có chỗ lưu, chuỗi JCS chỉ đi trong bằng chứng kiểm (không ghi bền); không ghi vào nhật
    // ký kiểm toán vì thân yêu cầu có thể chứa dữ liệu cá nhân (docs/09 mục 9.4).
    private static JsonObject Evidence(byte[] canonical) => new()
    {
        ["canonicalization"] = JsonCanonicalizer.Version,
        ["jcs_sha256"] = Convert.ToHexStringLower(SHA256.HashData(canonical)),
    };
}
