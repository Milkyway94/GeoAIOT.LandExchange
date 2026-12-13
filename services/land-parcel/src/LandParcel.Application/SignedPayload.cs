using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Signing;

namespace LandParcel.Application;

/// <summary>
/// Đối tượng được ký của một thao tác (docs/09 mục 9.4a) cùng chuỗi JCS và SHA-256 của nó. Tuần tự hoá và băm
/// đều do thư viện dùng chung <c>Gddd.Signing</c> (task T2.15): service không giữ bản JCS riêng.
/// </summary>
/// <param name="Action">Đối tượng năm khoá gửi cho document-service (<c>VerifySignatureRequest.signed_object</c>).</param>
/// <param name="Canonical">Chuỗi JCS đã băm (lưu cùng chữ ký, docs/09 mục 9.4a dòng "Lưu").</param>
/// <param name="Digest">SHA-256 của chuỗi byte JCS, 32 byte (<c>signed_digest</c>).</param>
public sealed record SignedActionDigest(SignedAction Action, string Canonical, byte[] Digest)
{
    /// <summary>Ghi chú phiên bản cách tuần tự hoá lưu kèm chữ ký.</summary>
    public const string Canonicalization = JsonCanonicalizer.Version;

    /// <summary>Mã băm dạng hex chữ thường.</summary>
    public string DigestHex => Convert.ToHexStringLower(Digest);

    /// <summary>Dựng từ đối tượng được ký: tuần tự hoá JCS một lần, băm SHA-256 trên đúng chuỗi byte đó.</summary>
    public static SignedActionDigest Of(SignedAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var bytes = action.ToCanonicalJson();
        return new SignedActionDigest(action, Encoding.UTF8.GetString(bytes), System.Security.Cryptography.SHA256.HashData(bytes));
    }

    /// <summary>
    /// Dựng từ header If-Match nguyên văn (<c>target_version</c> chuẩn hoá bằng
    /// <see cref="SignedAction.NormalizeTargetVersion"/>) và thân yêu cầu như client gửi (khối <c>signature</c>
    /// cấp đầu bị bỏ khi băm, thân gốc không bị đổi).
    /// </summary>
    public static SignedActionDigest Create(string actionCode, string targetType, string targetId, string? ifMatch, JsonObject? body) =>
        Of(SignedAction.FromIfMatch(actionCode, targetType, targetId, ifMatch, body));

    /// <summary>Thân đã bỏ khối <c>signature</c> cấp đầu, dạng JCS (<c>SignedObject.body_json</c>).</summary>
    public string BodyJson()
    {
        var body = new JsonObject();
        foreach (var (name, value) in Action.Body ?? [])
        {
            if (!string.Equals(name, SignedAction.SignatureProperty, StringComparison.Ordinal))
            {
                body[name] = value?.DeepClone();
            }
        }

        return Encoding.UTF8.GetString(JsonCanonicalizer.Canonicalize(body));
    }
}

/// <summary>
/// Header If-Match của thao tác có khoá lạc quan (docs/04 mục 1.8): số phiên bản để so với <c>version</c> và
/// <c>target_version</c> dạng chuỗi số thập phân cho đối tượng được ký (docs/09 mục 9.4a, task T2.C5).
/// </summary>
/// <param name="Version">Phiên bản dạng số để so.</param>
/// <param name="TargetVersion">Chuỗi đã chuẩn hoá (bỏ <c>W/</c>, bỏ cặp nháy), đưa vào đối tượng được ký.</param>
public sealed record VersionPrecondition(int Version, string TargetVersion)
{
    /// <summary>
    /// Đọc header If-Match nguyên văn. Thiếu thì VALIDATION_FAILED <c>If-Match: required</c>; sai dạng (không phải
    /// số thập phân theo quy tắc của <c>Gddd.Signing</c>, hoặc vượt giới hạn int) thì <c>If-Match: invalid_format</c>.
    /// </summary>
    public static VersionPrecondition Parse(string? ifMatch)
    {
        string? normalized;
        try
        {
            normalized = SignedAction.NormalizeTargetVersion(ifMatch);
        }
        catch (ArgumentException ex)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("If-Match", "invalid_format")], innerException: ex);
        }

        if (normalized is null)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("If-Match", "required")]);
        }

        return int.TryParse(normalized, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
            ? new VersionPrecondition(version, normalized)
            : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("If-Match", "invalid_format")]);
    }
}

/// <summary>Lỗi chữ ký số sai (docs/04 mục 1.5, mã AUTH_SIGNATURE_INVALID, HTTP 403, task T2.C3; Gddd.Errors từ T2.12).</summary>
public static class SignatureErrors
{
    /// <summary>Lỗi trả cho chữ ký sai; <paramref name="reason"/> là lý do của bên kiểm (vd certificate_revoked).</summary>
    public static GdddException Invalid(string? reason) =>
        new(ErrorCodes.AuthSignatureInvalid,
            details: [new ErrorDetail("signature", string.IsNullOrWhiteSpace(reason) ? "invalid" : reason)]);
}
