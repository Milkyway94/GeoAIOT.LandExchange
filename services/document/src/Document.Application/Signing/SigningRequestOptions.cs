namespace Gddd.Document.Application.Signing;

/// <summary>
/// Thời hạn và nhịp của yêu cầu ký từ xa (mục <c>Signatures</c>, docs/04 QT-SR5, QT-SR6).
/// CẦN CHỐT: CC-194 — thời hạn yêu cầu ký và tần suất tạo, thăm dò; mặc định là đề xuất của tài liệu.
/// </summary>
public sealed class SigningRequestOptions
{
    /// <summary>Mục cấu hình (chung với SignatureOptions của tầng hạ tầng).</summary>
    public const string SectionName = "Signatures";

    /// <summary>
    /// <c>Signatures:SigningRequestTtl</c>: thời hạn từ lúc gửi lời mời tới khi hết hạn. Mặc định 5 phút (đề xuất,
    /// CẦN CHỐT: CC-194); không dài hơn hạn nhà cung cấp trả về.
    /// </summary>
    public TimeSpan SigningRequestTtl { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// <c>Signatures:SigningRequestPollAfterSeconds</c>: <c>poll_after_seconds</c> trả cho client khi còn pending.
    /// Mặc định 2 (đề xuất, CẦN CHỐT: CC-194).
    /// </summary>
    public int SigningRequestPollAfterSeconds { get; set; } = 2;

    /// <summary>
    /// <c>Signatures:SigningRequestSweepInterval</c>: nhịp tiến trình nền đánh dấu <c>expired</c> các yêu cầu pending
    /// quá hạn mà client không hỏi lại (QT-SR5). Mặc định 30 giây (giá trị kỹ thuật của hiện thực, không phải số
    /// nghiệp vụ).
    /// </summary>
    public TimeSpan SigningRequestSweepInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Kiểm cấu hình; sai thì lỗi khởi động.</summary>
    public void Validate()
    {
        if (SigningRequestTtl <= TimeSpan.Zero || SigningRequestPollAfterSeconds < 1 || SigningRequestSweepInterval <= TimeSpan.Zero)
        {
            throw new InvalidOperationException(
                "Signatures:SigningRequestTtl, SigningRequestSweepInterval phải dương; SigningRequestPollAfterSeconds phải từ 1.");
        }
    }
}
