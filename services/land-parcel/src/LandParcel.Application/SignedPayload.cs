using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Gddd.Errors;

namespace LandParcel.Application;

/// <summary>Đối tượng được ký ở dạng JCS và SHA-256 của nó.</summary>
/// <param name="Canonical">Chuỗi JCS đã băm (lưu cùng chữ ký, docs/09 mục 9.4a).</param>
/// <param name="Digest">SHA-256 của chuỗi byte UTF-8 của <paramref name="Canonical"/>.</param>
public sealed record SignedPayloadDigest(string Canonical, byte[] Digest)
{
    /// <summary>Mã băm dạng hex chữ thường.</summary>
    public string DigestHex => Convert.ToHexStringLower(Digest);
}

/// <summary>
/// Dạng chuẩn của dữ liệu ký số khi thao tác qua API (docs/09 mục 9.4a, đề xuất của tài liệu từ task T2.C3):
/// đối tượng gồm đúng năm khoá <c>action_code</c>, <c>target_type</c>, <c>target_id</c>, <c>target_version</c>,
/// <c>body</c> (thân yêu cầu bỏ khối <c>signature</c>), tuần tự hoá RFC 8785 rồi băm SHA-256. Không có thời
/// điểm: thời điểm ký do TSA chứng nhận.
/// </summary>
public static class SignedPayload
{
    /// <summary>Dựng đối tượng được ký và mã băm.</summary>
    /// <param name="actionCode">Mã thao tác, ví dụ <c>restriction.release</c>.</param>
    /// <param name="targetType">Loại đối tượng, ví dụ <c>parcel_restriction</c>.</param>
    /// <param name="targetId">Mã đối tượng.</param>
    /// <param name="targetVersion">
    /// Giá trị If-Match dạng chuỗi chữ số thập phân của version (bỏ nháy kép và tiền tố <c>W/</c>); null khi thao
    /// tác không dùng khoá lạc quan.
    /// </param>
    /// <param name="body">Thân yêu cầu như client gửi; khối <c>signature</c> bị bỏ, thân gốc không bị đổi.</param>
    public static SignedPayloadDigest Create(string actionCode, string targetType, Guid targetId, string? targetVersion, JsonObject body)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetType);
        ArgumentNullException.ThrowIfNull(body);
        var unsigned = body.DeepClone().AsObject();
        unsigned.Remove("signature");
        var payload = new JsonObject
        {
            ["action_code"] = actionCode,
            ["target_type"] = targetType,
            ["target_id"] = targetId.ToString("D"),
            ["target_version"] = targetVersion,
            ["body"] = unsigned,
        };
        var canonical = JsonCanonicalizer.Serialize(payload);
        return new SignedPayloadDigest(canonical, SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}

/// <summary>Chữ ký số có nhưng không hợp lệ, khi thư viện lỗi chưa có mã <see cref="SignatureErrors.AuthSignatureInvalid"/>.</summary>
public sealed class SignatureInvalidException : Exception
{
    /// <summary>Tạo lỗi.</summary>
    public SignatureInvalidException(string? reason)
        : base(SignatureErrors.DefaultMessage) => Reason = reason;

    /// <summary>Không dùng.</summary>
    public SignatureInvalidException()
        : base(SignatureErrors.DefaultMessage)
    {
    }

    /// <summary>Không dùng.</summary>
    public SignatureInvalidException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Lý do do bên kiểm chữ ký trả (vd certificate_revoked).</summary>
    public string? Reason { get; }
}

/// <summary>Lỗi chữ ký số sai (docs/04 mục 1.5, mã AUTH_SIGNATURE_INVALID, HTTP 403, task T2.C3).</summary>
public static class SignatureErrors
{
    /// <summary>Mã lỗi theo docs/04 mục 1.5.</summary>
    public const string AuthSignatureInvalid = "AUTH_SIGNATURE_INVALID";

    /// <summary>Câu hiển thị theo docs/04 mục 1.5.</summary>
    public const string DefaultMessage = "Chữ ký số không hợp lệ. Vui lòng kiểm tra chứng thư số và ký lại.";

    /// <summary>
    /// Lỗi trả cho chữ ký sai. Gddd.Errors có mã thì dùng <see cref="GdddException"/>; chưa có (task libs đang
    /// thêm) thì <see cref="SignatureInvalidException"/>, tầng API trả đúng mã và HTTP 403 qua bộ xử lý riêng.
    /// </summary>
    public static Exception Invalid(string? reason)
    {
        var details = new[] { new ErrorDetail("signature", string.IsNullOrWhiteSpace(reason) ? "invalid" : reason) };
        return ErrorCatalog.IsKnown(AuthSignatureInvalid)
            ? new GdddException(AuthSignatureInvalid, DefaultMessage, details)
            : new SignatureInvalidException(reason);
    }
}
