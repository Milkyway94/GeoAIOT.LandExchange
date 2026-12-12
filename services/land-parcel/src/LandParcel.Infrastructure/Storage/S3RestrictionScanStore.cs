using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Gddd.Errors;
using LandParcel.Application;
using Microsoft.Extensions.Options;

namespace LandParcel.Infrastructure.Storage;

/// <summary>
/// Cấu hình kho bản scan văn bản ngăn chặn (mục <c>RestrictionScans</c>). Khoá truy cập lấy từ biến môi
/// trường hoặc kho bí mật, không đặt trong tệp cấu hình.
/// Đường chính là document-service StoreRestrictionScan (task T2.C2); MinIO ở đây chỉ là phương án dự phòng khi
/// RPC đó chưa hiện thực (xem DocumentServiceScanStore).
/// </summary>
public sealed class RestrictionScanOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "RestrictionScans";

    /// <summary>Địa chỉ S3 tương thích (MinIO), ví dụ http://minio:9000.</summary>
    public Uri? Endpoint { get; set; }

    /// <summary>Bucket.</summary>
    public string Bucket { get; set; } = "land-parcel-restriction-scans";

    /// <summary>Vùng ký SigV4 (MinIO mặc định us-east-1).</summary>
    public string Region { get; set; } = "us-east-1";

    /// <summary>Khoá truy cập.</summary>
    public string? AccessKey { get; set; }

    /// <summary>Khoá bí mật.</summary>
    public string? SecretKey { get; set; }

    /// <summary>
    /// Ghi thẳng MinIO khi document-service trả UNIMPLEMENTED cho StoreRestrictionScan (RPC chưa sẵn). Tắt khi
    /// document-service đã hiện thực RPC ở mọi môi trường.
    /// </summary>
    public bool S3FallbackWhenUnimplemented { get; set; } = true;
}

/// <summary>
/// Phương án dự phòng: ghi bản scan bằng PUT Object của S3 (MinIO), ký AWS Signature Version 4 có băm nội dung. Không ghi đè
/// được thì báo INTEGRATION_UNAVAILABLE và giao dịch nghiệp vụ không chạy (văn bản nhập tay phải có bản scan).
/// </summary>
public sealed class S3RestrictionScanStore(HttpClient http, IOptions<RestrictionScanOptions> options, TimeProvider timeProvider)
{
    private const string Algorithm = "AWS4-HMAC-SHA256";
    private const string Service = "s3";

    /// <summary>Lưu <paramref name="file"/> dưới khoá <paramref name="key"/>.</summary>
    public async Task PutAsync(string key, ScanUpload file, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(file);
        var o = options.Value;
        if (o.Endpoint is null || string.IsNullOrWhiteSpace(o.AccessKey) || string.IsNullOrWhiteSpace(o.SecretKey))
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, "Chưa cấu hình kho lưu bản scan văn bản.");
        }

        var bucketUri = new Uri(o.Endpoint, "/" + Uri.EscapeDataString(o.Bucket));
        var uri = new Uri(o.Endpoint, bucketUri.AbsolutePath + "/" + string.Join('/', key.Split('/').Select(Uri.EscapeDataString)));
        var status = await PutAsync(uri, file.Content, file.ContentType, o, cancellationToken);
        if (status == HttpStatusCode.NotFound)
        {
            // Bucket chưa có (máy phát triển mới dựng): tạo rồi ghi lại một lần.
            var created = await PutAsync(bucketUri, ReadOnlyMemory<byte>.Empty, null, o, cancellationToken);
            if (created is not (HttpStatusCode.OK or HttpStatusCode.Conflict))
            {
                throw Unavailable(created);
            }

            status = await PutAsync(uri, file.Content, file.ContentType, o, cancellationToken);
        }

        if (status != HttpStatusCode.OK)
        {
            throw Unavailable(status);
        }
    }

    private static GdddException Unavailable(HttpStatusCode status) =>
        new(ErrorCodes.IntegrationUnavailable,
            "Không lưu được bản scan văn bản (HTTP " + ((int)status).ToString(CultureInfo.InvariantCulture) + ").");

    private async Task<HttpStatusCode> PutAsync(Uri uri, ReadOnlyMemory<byte> content, string? contentType, RestrictionScanOptions o, CancellationToken cancellationToken)
    {
        var payloadHash = Convert.ToHexStringLower(SHA256.HashData(content.Span));
        using var request = new HttpRequestMessage(HttpMethod.Put, uri) { Content = new ReadOnlyMemoryContent(content) };
        if (contentType is not null)
        {
            request.Content.Headers.ContentType = MediaTypeHeaderValue.TryParse(contentType, out var type)
                ? type
                : new MediaTypeHeaderValue("application/octet-stream");
        }

        Sign(request, uri, payloadHash, o, timeProvider.GetUtcNow());
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            return response.StatusCode;
        }
        catch (HttpRequestException ex)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, innerException: ex);
        }
    }

    /// <summary>Ký yêu cầu theo SigV4 (header Authorization). Công khai để kiểm thử với ví dụ của AWS.</summary>
    public static void Sign(HttpRequestMessage request, Uri uri, string payloadHash, RestrictionScanOptions options, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(options);
        var amzDate = now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var date = amzDate[..8];
        var host = uri.IsDefaultPort ? uri.Host : uri.Host + ":" + uri.Port.ToString(CultureInfo.InvariantCulture);
        request.Headers.Host = host;
        request.Headers.Add("x-amz-date", amzDate);
        request.Headers.Add("x-amz-content-sha256", payloadHash);

        const string signedHeaders = "host;x-amz-content-sha256;x-amz-date";
        var canonical = string.Join('\n',
            request.Method.Method,
            uri.AbsolutePath,
            string.Empty,
            "host:" + host,
            "x-amz-content-sha256:" + payloadHash,
            "x-amz-date:" + amzDate,
            string.Empty,
            signedHeaders,
            payloadHash);
        var scope = $"{date}/{options.Region}/{Service}/aws4_request";
        var toSign = string.Join('\n', Algorithm, amzDate, scope, Hex(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))));
        var key = Hmac(Encoding.UTF8.GetBytes("AWS4" + options.SecretKey), date);
        key = Hmac(key, options.Region);
        key = Hmac(key, Service);
        key = Hmac(key, "aws4_request");
        var signature = Hex(Hmac(key, toSign));
        request.Headers.TryAddWithoutValidation("Authorization",
            $"{Algorithm} Credential={options.AccessKey}/{scope}, SignedHeaders={signedHeaders}, Signature={signature}");
    }

    private static byte[] Hmac(byte[] key, string data) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));

    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);
}
