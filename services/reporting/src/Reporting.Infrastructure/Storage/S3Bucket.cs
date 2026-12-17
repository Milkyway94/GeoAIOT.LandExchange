using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Gddd.Errors;
using Gddd.Reporting.Application;

namespace Gddd.Reporting.Infrastructure.Storage;

/// <summary>
/// Cấu hình kho đối tượng (mục <c>Storage</c>). Khoá truy cập lấy từ kho bí mật, không ghi trong tệp cấu hình.
/// </summary>
public sealed class StorageOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Storage";

    /// <summary>Địa chỉ MinIO trong cụm, ví dụ http://minio:9000.</summary>
    public Uri? Endpoint { get; set; }

    /// <summary>
    /// Địa chỉ cán bộ dùng để tải tệp qua presigned URL (chữ ký SigV4 gắn với host). Trống thì dùng
    /// <see cref="Endpoint"/>. CẦN CHỐT: T2.5-PRESIGN-HOST (như document-service).
    /// </summary>
    public Uri? PublicEndpoint { get; set; }

    /// <summary>Bucket chứa tệp kết xuất.</summary>
    public string ExportBucket { get; set; } = "report-exports";

    /// <summary>Bucket Data Lake chứa dòng thay đổi CDC (docs/03 mục 14.1).</summary>
    public string LakeBucket { get; set; } = "data-lake";

    /// <summary>Vùng ký SigV4 (MinIO mặc định us-east-1).</summary>
    public string Region { get; set; } = "us-east-1";

    /// <summary>Access key.</summary>
    public string AccessKey { get; set; } = string.Empty;

    /// <summary>Secret key.</summary>
    public string SecretKey { get; set; } = string.Empty;
}

/// <summary>Một bucket MinIO qua giao thức S3, ký SigV4, đường dẫn path-style.</summary>
public sealed class S3Bucket(HttpClient http, StorageOptions options, string bucket, TimeProvider time)
{
    /// <summary>Tên bucket.</summary>
    public string Name => bucket;

    /// <summary>Ghi đối tượng mới; đã có thì <c>false</c> (If-None-Match, không ghi đè).</summary>
    public async Task<bool> PutIfAbsentAsync(string key, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var payloadHash = SigV4.Hex(SHA256.HashData(content));
        using var request = Signed(HttpMethod.Put, ObjectPath(key), payloadHash, [new("if-none-match", "*")]);
        var body = new ByteArrayContent(content);
        body.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        request.Content = body;
        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            return false;
        }

        await EnsureSuccessAsync(response, "ghi", cancellationToken);
        return true;
    }

    /// <summary>Đọc đối tượng; không có thì null.</summary>
    public async Task<byte[]?> GetAsync(string key, CancellationToken cancellationToken)
    {
        using var request = Signed(HttpMethod.Get, ObjectPath(key), SigV4.EmptyPayloadHash, []);
        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response, "đọc", cancellationToken);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    /// <summary>Presigned URL tải đối tượng, kèm tên tệp gợi ý (response-content-disposition nằm trong phần được ký).</summary>
    public Uri PresignGet(string key, TimeSpan lifetime, DateTimeOffset now, string? downloadFileName = null)
    {
        var endpoint = options.PublicEndpoint ?? Endpoint;
        var path = ObjectPath(key);
        var date = now.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var query = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["X-Amz-Algorithm"] = SigV4.Algorithm,
            ["X-Amz-Credential"] = options.AccessKey + "/" + SigV4.Scope(date, options.Region),
            ["X-Amz-Date"] = SigV4.AmzDate(now),
            ["X-Amz-Expires"] = ((int)lifetime.TotalSeconds).ToString(CultureInfo.InvariantCulture),
            ["X-Amz-SignedHeaders"] = "host",
        };
        if (downloadFileName is not null)
        {
            query["response-content-disposition"] = "attachment; filename=\"" + downloadFileName + "\"";
        }

        var canonicalQuery = string.Join('&', query.Select(kv => SigV4.UriEncode(kv.Key, false) + "=" + SigV4.UriEncode(kv.Value, false)));
        var signature = SigV4.Sign(options.SecretKey, options.Region, now, "GET", path, canonicalQuery,
            [new("host", HostHeader(endpoint))], SigV4.UnsignedPayload);
        return new Uri(endpoint, path + "?" + canonicalQuery + "&X-Amz-Signature=" + signature);
    }

    /// <summary>Bucket có truy cập được không.</summary>
    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var request = Signed(HttpMethod.Head, "/" + SigV4.UriEncode(bucket, false), SigV4.EmptyPayloadHash, []);
            using var response = await http.SendAsync(request, cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    /// <summary>Tạo bucket nếu chưa có.</summary>
    public async Task EnsureAsync(CancellationToken cancellationToken)
    {
        if (await IsReadyAsync(cancellationToken))
        {
            return;
        }

        using var request = Signed(HttpMethod.Put, "/" + SigV4.UriEncode(bucket, false), SigV4.EmptyPayloadHash, []);
        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            return;
        }

        await EnsureSuccessAsync(response, "tạo bucket", cancellationToken);
    }

    private Uri Endpoint => options.Endpoint ?? throw new InvalidOperationException("Thiếu Storage:Endpoint.");

    private string ObjectPath(string key) => "/" + SigV4.UriEncode(bucket, false) + "/" + SigV4.UriEncode(key, true);

    private HttpRequestMessage Signed(HttpMethod method, string path, string payloadHash, IReadOnlyList<KeyValuePair<string, string>> extra)
    {
        var now = time.GetUtcNow();
        var headers = new List<KeyValuePair<string, string>>
        {
            new("host", HostHeader(Endpoint)),
            new("x-amz-content-sha256", payloadHash),
            new("x-amz-date", SigV4.AmzDate(now)),
        };
        headers.AddRange(extra);
        var signature = SigV4.Sign(options.SecretKey, options.Region, now, method.Method, path, string.Empty, headers, payloadHash);
        var date = now.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var request = new HttpRequestMessage(method, new Uri(Endpoint, path));
        foreach (var (name, value) in headers.Where(h => h.Key != "host"))
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        request.Headers.TryAddWithoutValidation("Authorization",
            SigV4.Algorithm + " Credential=" + options.AccessKey + "/" + SigV4.Scope(date, options.Region)
            + ", SignedHeaders=" + SigV4.SignedHeaders(headers) + ", Signature=" + signature);
        return request;
    }

    private static string HostHeader(Uri endpoint) =>
        endpoint.IsDefaultPort ? endpoint.Host : endpoint.Host + ":" + endpoint.Port.ToString(CultureInfo.InvariantCulture);

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, string action, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        // Không đưa thân phản hồi của kho ra ngoài; chỉ mã trạng thái.
        _ = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        throw new GdddException(ErrorCodes.IntegrationUnavailable, string.Create(CultureInfo.InvariantCulture,
            $"Kho tệp từ chối thao tác {action}: HTTP {(int)response.StatusCode}."));
    }
}

/// <summary>Kho tệp kết xuất trên bucket <see cref="StorageOptions.ExportBucket"/>.</summary>
public sealed class S3ExportFileStorage(ExportBucket bucket) : IExportFileStorage
{
    /// <inheritdoc />
    public async Task PutAsync(string key, byte[] content, string contentType, CancellationToken cancellationToken) =>

        // Khoá tệp theo id yêu cầu: đã có nghĩa là lần sinh trước đã ghi xong mà chưa kịp lưu trạng thái; tệp cũ dựng
        // cùng bộ lọc, giữ nguyên (không ghi đè).
        _ = await bucket.Bucket.PutIfAbsentAsync(key, content, contentType, cancellationToken);

    /// <inheritdoc />
    public Uri PresignGet(string key, TimeSpan lifetime, DateTimeOffset now, string downloadFileName) =>
        bucket.Bucket.PresignGet(key, lifetime, now, downloadFileName);
}

/// <summary>Bucket tệp kết xuất (đăng ký riêng để phân biệt với bucket Data Lake).</summary>
/// <param name="Bucket">Bucket.</param>
public sealed record ExportBucket(S3Bucket Bucket);

/// <summary>Bucket Data Lake.</summary>
/// <param name="Bucket">Bucket.</param>
public sealed record LakeBucket(S3Bucket Bucket);
