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

    /// <summary>Nạp các chứng thư gốc tin cậy.</summary>
    public X509Certificate2Collection LoadTrustAnchors()
    {
        var pem = !string.IsNullOrWhiteSpace(TrustAnchorsPemPath) ? File.ReadAllText(TrustAnchorsPemPath) : TrustAnchorsPem;
        var collection = new X509Certificate2Collection();
        if (!string.IsNullOrWhiteSpace(pem))
        {
            collection.ImportFromPem(pem);
        }

        return collection;
    }
}
