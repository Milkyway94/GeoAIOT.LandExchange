using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Gddd.Document.Application.Signing;

/// <summary>
/// Đối tượng được ký của một thao tác qua API (docs/09 mục 9.4a, đề xuất của tài liệu): đúng năm khoá
/// <c>action_code</c>, <c>target_type</c>, <c>target_id</c>, <c>target_version</c> (giá trị If-Match, null khi
/// thao tác không dùng khoá lạc quan) và <c>body</c> (thân yêu cầu đã bỏ khối <c>signature</c>). Không có thời
/// điểm: thời điểm ký do TSA chứng nhận. Mã băm là SHA-256 của chuỗi byte JCS; đó là giá trị gửi cho CA
/// (POST /ca/v1/signatures) và là <c>signed_digest</c> của VerifySignature.
/// </summary>
/// <param name="ActionCode">Mã thao tác, ví dụ <c>case.reject</c>.</param>
/// <param name="TargetType">Loại đối tượng.</param>
/// <param name="TargetId">Mã đối tượng.</param>
/// <param name="TargetVersion">Giá trị If-Match; null khi không dùng khoá lạc quan.</param>
/// <param name="Body">Thân yêu cầu.</param>
public sealed record SignedAction(string ActionCode, string TargetType, string TargetId, string? TargetVersion, JsonObject? Body)
{
    /// <summary>Tên khối chữ ký trong thân yêu cầu, bị bỏ trước khi băm.</summary>
    public const string SignatureProperty = "signature";

    /// <summary>Chuỗi byte JCS của đối tượng được ký.</summary>
    public byte[] ToCanonicalJson()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ActionCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(TargetType);
        ArgumentException.ThrowIfNullOrWhiteSpace(TargetId);
        var body = new JsonObject();
        foreach (var (name, value) in Body ?? [])
        {
            if (!string.Equals(name, SignatureProperty, StringComparison.Ordinal))
            {
                body[name] = value?.DeepClone();
            }
        }

        return JsonCanonicalizer.Canonicalize(new JsonObject
        {
            ["action_code"] = ActionCode,
            ["target_type"] = TargetType,
            ["target_id"] = TargetId,
            ["target_version"] = TargetVersion,
            ["body"] = body,
        });
    }

    /// <summary>SHA-256 của chuỗi byte JCS, 32 byte.</summary>
    public byte[] Digest() => SHA256.HashData(ToCanonicalJson());
}
