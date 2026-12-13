using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Gddd.Signing;

/// <summary>
/// Đối tượng được ký của một thao tác qua API (docs/09 mục 9.4a, đề xuất của tài liệu): đúng năm khoá
/// <c>action_code</c>, <c>target_type</c>, <c>target_id</c>, <c>target_version</c> (chuỗi số thập phân lấy từ
/// If-Match đã bỏ <c>W/</c> và cặp nháy; null khi thao tác không dùng khoá lạc quan) và <c>body</c> (thân yêu
/// cầu đã bỏ khối <c>signature</c> ở cấp đầu). Không có thời điểm: thời điểm ký do TSA chứng nhận. Mã băm là
/// SHA-256 của chuỗi byte JCS; đó là giá trị gửi cho CA (POST /ca/v1/signatures) và là <c>signed_digest</c> của
/// VerifySignature. Bản Go tương đương: <c>libs/go/jcs.SignedAction</c>.
/// </summary>
/// <param name="ActionCode">Mã thao tác, ví dụ <c>case.reject</c>.</param>
/// <param name="TargetType">Loại đối tượng.</param>
/// <param name="TargetId">Mã đối tượng.</param>
/// <param name="TargetVersion">Chuỗi số thập phân (đã chuẩn hoá bằng <see cref="NormalizeTargetVersion"/>);
/// null khi không dùng khoá lạc quan.</param>
/// <param name="Body">Thân yêu cầu; null coi như đối tượng rỗng.</param>
public sealed record SignedAction(string ActionCode, string TargetType, string TargetId, string? TargetVersion, JsonObject? Body)
{
    /// <summary>Tên khối chữ ký trong thân yêu cầu, bị bỏ trước khi băm.</summary>
    public const string SignatureProperty = "signature";

    /// <summary>Dựng từ giá trị header If-Match nguyên văn (null hoặc rỗng khi không có header).</summary>
    /// <exception cref="ArgumentException">If-Match không phải số thập phân (có thể kèm <c>W/</c> và nháy).</exception>
    public static SignedAction FromIfMatch(string actionCode, string targetType, string targetId, string? ifMatch, JsonObject? body) =>
        new(actionCode, targetType, targetId, NormalizeTargetVersion(ifMatch), body);

    /// <summary>
    /// Chuẩn hoá If-Match thành <c>target_version</c> (docs/09 mục 9.4a, task T2.C5, T2.C8): bỏ khoảng trắng hai đầu,
    /// bỏ tiền tố <c>W/</c> nếu có, bỏ cặp nháy kép nếu có; phần còn lại phải là số thập phân dạng ngắn nhất
    /// (<c>0</c> hoặc chữ số đầu khác <c>0</c>). Null, rỗng → null. Ví dụ <c>"3"</c>, <c>W/"3"</c>, <c>3</c> đều cho
    /// <c>3</c>; <c>"007"</c>, <c>007</c> bị từ chối (không chuẩn hoá thành <c>7</c>: client đã ký <c>007</c> thì mã
    /// băm sẽ lệch).
    /// </summary>
    /// <exception cref="ArgumentException">Giá trị không phải số thập phân dạng ngắn nhất (ví dụ <c>*</c>,
    /// <c>"abc"</c>, <c>"007"</c>).</exception>
    public static string? NormalizeTargetVersion(string? ifMatch)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return null;
        }

        var value = ifMatch.Trim();
        if (value.StartsWith("W/", StringComparison.Ordinal))
        {
            value = value[2..];
        }

        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            value = value[1..^1];
        }

        if (!IsDecimal(value))
        {
            throw new ArgumentException("If-Match phải là số phiên bản thập phân, không có số 0 đứng đầu.", nameof(ifMatch));
        }

        return value;
    }

    /// <summary>Chuỗi byte JCS của đối tượng được ký.</summary>
    /// <exception cref="ArgumentException">Thiếu mã thao tác, loại hoặc mã đối tượng; phiên bản không phải số
    /// thập phân; thân yêu cầu chứa giá trị ngoài I-JSON.</exception>
    public byte[] ToCanonicalJson()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ActionCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(TargetType);
        ArgumentException.ThrowIfNullOrWhiteSpace(TargetId);
        if (TargetVersion is not null && !IsDecimal(TargetVersion))
        {
            throw new ArgumentException("target_version phải là chuỗi số thập phân dạng ngắn nhất; dùng NormalizeTargetVersion.", nameof(TargetVersion));
        }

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

    /// <summary>Số thập phân dạng ngắn nhất: <c>0</c> hoặc chữ số đầu khác <c>0</c> (docs/09 mục 9.4a, T2.C8).</summary>
    private static bool IsDecimal(string value) =>
        value.Length > 0 && value.All(char.IsAsciiDigit) && (value.Length == 1 || value[0] != '0');
}
