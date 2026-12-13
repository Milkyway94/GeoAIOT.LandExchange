using System.Security.Cryptography.X509Certificates;

namespace Gddd.Document.Infrastructure.Signatures;

/// <summary>
/// Cấu hình kiểm và tạo chữ ký số (mục <c>Signatures</c>). Nhà cung cấp chứng thực là cấu hình, không gắn
/// chặt (docs/05 mục 5.16): trust anchor và địa chỉ ký từ xa đổi theo nhà cung cấp.
/// </summary>
public sealed class SignatureOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Signatures";

    /// <summary>
    /// Chứng thư gốc tin cậy, dạng PEM (một hoặc nhiều khối). Máy phát triển: gốc của giả lập
    /// infra/mocks/ca (/ca/v1/certs/root.pem).
    /// CẦN CHỐT: docs/09 mục 9.3 — chứng thư số công vụ (Ban Cơ yếu Chính phủ) hay công cộng, tức gốc nào
    /// được tin cậy. Người trả lời: Sở Nông nghiệp và Môi trường.
    /// </summary>
    public string TrustAnchorsPem { get; set; } = string.Empty;

    /// <summary>Đường dẫn tệp PEM thay cho <see cref="TrustAnchorsPem"/> (gắn từ Secret/ConfigMap).</summary>
    public string? TrustAnchorsPemPath { get; set; }

    /// <summary>Bắt buộc phản hồi OCSP trả lại nonce của yêu cầu (chống phát lại).</summary>
    public bool RequireOcspNonce { get; set; } = true;

    /// <summary>Độ lệch đồng hồ chấp nhận khi kiểm thisUpdate, nextUpdate.</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Thời hạn chờ mỗi lời gọi OCSP, CRL, ký từ xa.</summary>
    public TimeSpan HttpTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Địa chỉ dịch vụ ký số từ xa. Máy phát triển: giả lập infra/mocks/ca.
    /// CẦN CHỐT: docs/05 mục 5.16 — hình thức ký (USB token tại máy cán bộ, ký từ xa, hay cả hai).
    /// </summary>
    public Uri? RemoteSigningUrl { get; set; }

    /// <summary>Mã Bearer gọi dịch vụ ký từ xa (từ kho bí mật).</summary>
    public string? RemoteSigningToken { get; set; }

    /// <summary>
    /// Địa chỉ TSA RFC 3161 (POST, application/timestamp-query). Máy phát triển: giả lập infra/mocks/tsa
    /// (<c>/tsa</c>); gốc của TSA phải nằm trong tập tin cậy. CẦN CHỐT: docs/05 mục 5.17 — nhà cung cấp TSA.
    /// </summary>
    public Uri? TsaUrl { get; set; }

    /// <summary>
    /// Chứng thư ký của TSA (PEM), ghim: yêu cầu dấu thời gian gửi certReq = false và service tự gắn chứng thư TSA
    /// vào tập chứng thư của chữ ký PAdES. Máy phát triển: <c>GET /tsa.pem</c> của giả lập infra/mocks/tsa (EKU
    /// timeStamping critical từ T2.12). Trống thì không kiểm được chữ ký TSA (lỗi cấu hình).
    /// </summary>
    public string TsaCertificatesPem { get; set; } = string.Empty;

    /// <summary>Đường dẫn tệp PEM thay cho <see cref="TsaCertificatesPem"/>.</summary>
    public string? TsaCertificatesPemPath { get; set; }

    /// <summary>
    /// Hồ sơ khoá ở dịch vụ ký dùng ký phiếu quyết định (SignDocument, QT-AC12).
    /// CẦN CHỐT: CC-150 — chứng thư cá nhân của cán bộ ra quyết định hay chứng thư tổ chức của Văn phòng Đăng
    /// ký đất đai, khoá đặt ở HSM nào. Tới khi chốt: chứng thư tổ chức giả lập (<c>registry-office-org</c> của
    /// infra/mocks/ca, mặc định trong appsettings.json), người quyết định ghi vào lý do ký.
    /// </summary>
    public string? DecisionSigningKeyId { get; set; }

    /// <summary>
    /// Mã nhà cung cấp ký từ xa đang cấu hình (<c>provider_code</c> của signer_certificate_binding, signing_request;
    /// dạng <c>^[a-z][a-z0-9_]*$</c>). Máy phát triển và Compose: <c>ca_mock</c> (giả lập infra/mocks/ca, docs/03 mục
    /// 6.4b). CẦN CHỐT: CC-169 — nhà cung cấp thật.
    /// <para>
    /// Từ T2.5g (hợp đồng T2.C11, docs/04 QT-SIG6) không còn cấu hình gắn cán bộ với chứng thư
    /// (<c>Signatures:SignerBindings</c> của T2.5b đã bỏ): nguồn gắn duy nhất là bảng signer_certificate_binding do
    /// quản trị hệ thống khai (CẦN CHỐT: CC-176 còn mở, đang áp đề xuất mặc định).
    /// </para>
    /// </summary>
    public string RemoteSigningProviderCode { get; set; } = "ca_mock";

    /// <summary>
    /// <c>Signatures:CitizenCertificateIdentity</c> (docs/04 QT-SIG6 bước c, task T2.C12): cách xử lý chữ ký của công dân
    /// bằng chứng thư không mang số định danh nhận ra được. <c>required</c> (mặc định, mọi môi trường): từ chối,
    /// <c>signer_identity_unverifiable</c>. <c>when_present</c> (cách của T2.C10, T2.C11): không kiểm gắn, ghi
    /// <c>evidence.signer_binding = not_checked_cc189</c>; chỉ đặt khi chủ đầu tư chốt CC-189 theo hướng đó.
    /// Tham số này chỉ đổi bước c: không bỏ được kiểm chuỗi, hiệu lực, thu hồi, mã băm, bước a (chứng thư đã gắn cho cán
    /// bộ) và bước b (so số định danh khi chứng thư có). Giá trị khác hai giá trị trên: service không khởi động.
    /// CẦN CHỐT: CC-189 — công dân có bắt buộc chứng thư mang số định danh không.
    /// </summary>
    public string CitizenCertificateIdentity { get; set; } = CitizenCertificateIdentityRequired;

    /// <summary>Giá trị <c>required</c> của <see cref="CitizenCertificateIdentity"/>.</summary>
    public const string CitizenCertificateIdentityRequired = "required";

    /// <summary>Giá trị <c>when_present</c> của <see cref="CitizenCertificateIdentity"/>.</summary>
    public const string CitizenCertificateIdentityWhenPresent = "when_present";

    /// <summary>
    /// Đọc <see cref="CitizenCertificateIdentity"/>; vắng mặt là <c>required</c>. Giá trị khác hai giá trị của hợp đồng
    /// thì <see cref="InvalidOperationException"/> (lỗi khởi động, không đoán).
    /// </summary>
    public static CitizenCertificateIdentityMode ParseCitizenCertificateIdentity(string? value) => value switch
    {
        null or CitizenCertificateIdentityRequired => CitizenCertificateIdentityMode.Required,
        CitizenCertificateIdentityWhenPresent => CitizenCertificateIdentityMode.WhenPresent,
        _ => throw new InvalidOperationException(
            "Signatures:CitizenCertificateIdentity chỉ nhận \"required\" hoặc \"when_present\" (docs/04 QT-SIG6)."),
    };

    /// <summary>Nạp chứng thư ký của TSA.</summary>
    public X509Certificate2Collection LoadTsaCertificates() => LoadPem(TsaCertificatesPemPath, TsaCertificatesPem);

    /// <summary>Nạp các chứng thư gốc tin cậy.</summary>
    public X509Certificate2Collection LoadTrustAnchors()
    {
        return LoadPem(TrustAnchorsPemPath, TrustAnchorsPem);
    }

    private static X509Certificate2Collection LoadPem(string? path, string inline)
    {
        var pem = !string.IsNullOrWhiteSpace(path) ? File.ReadAllText(path) : inline;
        var collection = new X509Certificate2Collection();
        if (!string.IsNullOrWhiteSpace(pem))
        {
            collection.ImportFromPem(pem);
        }

        return collection;
    }
}

/// <summary>Cách xử lý chứng thư công dân không mang số định danh (docs/04 QT-SIG6 bước c). CẦN CHỐT: CC-189.</summary>
public enum CitizenCertificateIdentityMode
{
    /// <summary>Từ chối: <c>signer_identity_unverifiable</c> (mặc định).</summary>
    Required,

    /// <summary>Không kiểm gắn: <c>not_checked_cc189</c>.</summary>
    WhenPresent,
}
