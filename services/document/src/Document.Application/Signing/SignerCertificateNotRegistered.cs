using Gddd.Errors;

namespace Gddd.Document.Application.Signing;

/// <summary>
/// Lỗi <c>SIGNER_CERTIFICATE_NOT_REGISTERED</c> (422, docs/04 mục 1.5, thêm ở T2.C11): chưa có chứng thư cá nhân dùng
/// được để ký từ xa (QT-SR2, QT-SR3, QT-SB3).
/// <para>
/// Hiện thực cục bộ: <c>libs/dotnet/Gddd.Errors</c> chưa có mã này (task platform-infra đang thêm song song), nên
/// <see cref="GdddException"/> không dựng được với mã này. Tầng API đổi lỗi này sang thân lỗi chuẩn mục 1.4 bằng
/// bộ xử lý riêng. Khi <c>ErrorCodes.SignerCertificateNotRegistered</c> có trong thư viện: thay lớp này bằng
/// <c>new GdddException(ErrorCodes.SignerCertificateNotRegistered, details: ...)</c> và bỏ bộ xử lý riêng.
/// </para>
/// </summary>
public sealed class SignerCertificateNotRegisteredException : Exception
{
    /// <summary>Mã lỗi (docs/04 mục 1.5).</summary>
    public const string Code = "SIGNER_CERTIFICATE_NOT_REGISTERED";

    /// <summary>HTTP status theo bảng mục 1.5.</summary>
    public const int HttpStatus = 422;

    /// <summary>Câu hiển thị theo bảng mục 1.5.</summary>
    public const string DefaultMessage = "Chưa có chứng thư số cá nhân dùng được để ký. Vui lòng đăng ký chứng thư số rồi thử lại.";

    /// <summary>Tạo lỗi kèm chi tiết theo trường.</summary>
    public SignerCertificateNotRegisteredException(IReadOnlyList<ErrorDetail> details)
        : base(DefaultMessage) => Details = details;

    /// <summary>Tạo lỗi không chi tiết.</summary>
    public SignerCertificateNotRegisteredException() : base(DefaultMessage) => Details = [];

    /// <summary>Không dùng.</summary>
    public SignerCertificateNotRegisteredException(string message) : base(message) => Details = [];

    /// <summary>Không dùng.</summary>
    public SignerCertificateNotRegisteredException(string message, Exception innerException) : base(message, innerException) => Details = [];

    /// <summary>Lỗi theo trường; không chứa dữ liệu cá nhân.</summary>
    public IReadOnlyList<ErrorDetail> Details { get; }
}
