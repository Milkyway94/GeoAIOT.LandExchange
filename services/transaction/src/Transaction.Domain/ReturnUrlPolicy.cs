namespace Transaction.Domain;

/// <summary>
/// Kiểm return_url của POST /payment-orders/{id}/transactions (docs/04 QT-F28, task T4.C2): chống chuyển hướng mở qua Cổng
/// thanh toán. Địa chỉ phải tuyệt đối, dài tối đa <see cref="MaxLength"/> ký tự, không ký tự điều khiển, và bắt đầu bằng
/// một tiền tố trong danh sách cấu hình (so khớp phân biệt hoa thường, không ký tự đại diện). Danh sách rỗng thì không
/// nhận địa chỉ nào. CẦN CHỐT: CC-229 (Cổng thanh toán có nhận lược đồ liên kết sâu riêng của ứng dụng không; lược đồ đặt theo bản triển khai).
/// </summary>
public static class ReturnUrlPolicy
{
    /// <summary>Độ dài tối đa (OpenAPI maxLength 512).</summary>
    public const int MaxLength = 512;

    /// <summary>Issue khi không khớp tiền tố nào (QT-F28).</summary>
    public const string NotAllowed = "not_allowed";

    /// <summary>Issue của địa chỉ sai dạng hoặc có ký tự điều khiển.</summary>
    public const string Invalid = "invalid";

    /// <summary>Issue khi quá dài.</summary>
    public const string TooLong = "max_length";

    /// <summary>Trả issue khi <paramref name="url"/> không được nhận; null khi hợp lệ.</summary>
    public static string? Check(string url, IReadOnlyList<string> allowedPrefixes)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(allowedPrefixes);
        if (url.Length > MaxLength)
        {
            return TooLong;
        }

        if (url.Any(char.IsControl) || !Uri.TryCreate(url, UriKind.Absolute, out _))
        {
            return Invalid;
        }

        return allowedPrefixes.Any(p => !string.IsNullOrWhiteSpace(p) && url.StartsWith(p, StringComparison.Ordinal)) ? null : NotAllowed;
    }
}
