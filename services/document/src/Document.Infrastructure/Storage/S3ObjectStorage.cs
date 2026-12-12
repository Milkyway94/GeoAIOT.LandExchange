using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using Gddd.Document.Application;
using Gddd.Errors;
using Microsoft.Extensions.Options;

namespace Gddd.Document.Infrastructure.Storage;

/// <summary>Cấu hình kho đối tượng (mục <c>Storage</c>). Khoá truy cập lấy từ kho bí mật, không ghi trong tệp cấu hình.</summary>
public sealed class StorageOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Storage";

    /// <summary>Địa chỉ MinIO trong cụm, ví dụ http://minio:9000.</summary>
    public Uri? Endpoint { get; set; }

    /// <summary>
    /// Địa chỉ công dân dùng để tải tệp qua presigned URL (chữ ký SigV4 gắn với host nên phải ký đúng host
    /// công dân gọi). Trống thì dùng <see cref="Endpoint"/>.
    /// CẦN CHỐT: T2.5-PRESIGN-HOST — tệp tải trực tiếp từ MinIO qua tên miền riêng hay qua API Gateway.
    /// Người trả lời: đơn vị vận hành hạ tầng của Sở Nông nghiệp và Môi trường.
    /// </summary>
    public Uri? PublicEndpoint { get; set; }

    /// <summary>Bucket chứa giấy tờ của hồ sơ.</summary>
    public string Bucket { get; set; } = "case-documents";

    /// <summary>Vùng ký SigV4 (MinIO mặc định us-east-1).</summary>
    public string Region { get; set; } = "us-east-1";

    /// <summary>Access key.</summary>
    public string AccessKey { get; set; } = string.Empty;

    /// <summary>Secret key.</summary>
    public string SecretKey { get; set; } = string.Empty;

    /// <summary>
    /// Mã hoá từng đối tượng phía máy chủ (docs/09 mục 9.4: "mã hoá từng đối tượng"). "none" hoặc "sse-s3"
    /// (MinIO cần KMS). CẦN CHỐT: T2.5-SSE-KMS — hệ quản lý khoá (docs/09 mục 9.4 [CẦN CHỐT] HSM hay KMS).
    /// Người trả lời: đơn vị quản lý hạ tầng của Sở Nông nghiệp và Môi trường.
    /// </summary>
    public string ServerSideEncryption { get; set; } = "none";
}

/// <summary>Kho đối tượng MinIO qua giao thức S3, ký SigV4, đường dẫn path-style.</summary>
public sealed class S3ObjectStorage(HttpClient http, IOptions<StorageOptions> options, TimeProvider time) : IObjectStorage
{
    private StorageOptions Options => options.Value;

    /// <inheritdoc />
    public async Task PutAsync(
        string key,
        Stream content,
        long length,
        string contentType,
        ReadOnlyMemory<byte> sha256,
        IReadOnlyDictionary<string, string>? metadata,
        CancellationToken cancellationToken)
    {
        var payloadHash = SigV4.Hex(sha256.Span);
        var extra = new List<KeyValuePair<string, string>>
        {
            // Không ghi đè: khoá là khoá mới, và MinIO từ chối nếu đối tượng đã có (If-None-Match).
            new("if-none-match", "*"),
        };
        if (string.Equals(Options.ServerSideEncryption, "sse-s3", StringComparison.OrdinalIgnoreCase))
        {
            extra.Add(new("x-amz-server-side-encryption", "AES256"));
        }

        foreach (var (name, value) in metadata ?? new Dictionary<string, string>())
        {
            if (!IsMetadataToken(name) || !IsMetadataValue(value))
            {
                throw new ArgumentException("Siêu dữ liệu đối tượng chỉ nhận tên chữ thường và giá trị ASCII in được.", nameof(metadata));
            }

            extra.Add(new(MetadataPrefix + name, value));
        }

        using var request = Signed(HttpMethod.Put, ObjectPath(key), payloadHash, extra);
        var body = new StreamContent(content);
        body.Headers.ContentLength = length;
        body.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        request.Content = body;
        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            throw new GdddException(ErrorCodes.ConflictDuplicate);
        }

        await EnsureSuccessAsync(response, "ghi", cancellationToken);
    }

    /// <inheritdoc />
    public async Task<StoredObjectInfo?> HeadAsync(string key, CancellationToken cancellationToken)
    {
        using var request = Signed(HttpMethod.Head, ObjectPath(key), SigV4.EmptyPayloadHash, []);
        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response, "đọc thông tin", cancellationToken);
        var metadata = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, values) in response.Headers)
        {
            if (name.StartsWith(MetadataPrefix, StringComparison.OrdinalIgnoreCase))
            {
                metadata[name[MetadataPrefix.Length..].ToLowerInvariant()] = string.Join(',', values);
            }
        }

        return new StoredObjectInfo(response.Content.Headers.ContentLength ?? 0, metadata);
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        using var request = Signed(HttpMethod.Delete, ObjectPath(key), SigV4.EmptyPayloadHash, []);
        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            await EnsureSuccessAsync(response, "xoá", cancellationToken);
        }
    }

    /// <inheritdoc />
    public async Task<byte[]> GetAsync(string key, CancellationToken cancellationToken)
    {
        using var request = Signed(HttpMethod.Get, ObjectPath(key), SigV4.EmptyPayloadHash, []);
        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        await EnsureSuccessAsync(response, "đọc", cancellationToken);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Uri PresignGet(string key, TimeSpan lifetime, DateTimeOffset now)
    {
        var endpoint = Options.PublicEndpoint ?? Endpoint;
        var path = ObjectPath(key);
        var date = now.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var query = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["X-Amz-Algorithm"] = SigV4.Algorithm,
            ["X-Amz-Credential"] = Options.AccessKey + "/" + SigV4.Scope(date, Options.Region),
            ["X-Amz-Date"] = SigV4.AmzDate(now),
            ["X-Amz-Expires"] = ((int)lifetime.TotalSeconds).ToString(CultureInfo.InvariantCulture),
            ["X-Amz-SignedHeaders"] = "host",
        };
        var canonicalQuery = CanonicalQuery(query);
        var signature = SigV4.Sign(Options.SecretKey, Options.Region, now, "GET", path, canonicalQuery,
            [new("host", HostHeader(endpoint))], SigV4.UnsignedPayload);
        return new Uri(endpoint, path + "?" + canonicalQuery + "&X-Amz-Signature=" + signature);
    }

    /// <inheritdoc />
    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var request = Signed(HttpMethod.Head, "/" + SigV4.UriEncode(Options.Bucket, false), SigV4.EmptyPayloadHash, []);
            using var response = await http.SendAsync(request, cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    /// <summary>Tạo bucket nếu chưa có (chỉ dùng ở máy phát triển và kiểm thử).</summary>
    public async Task EnsureBucketAsync(CancellationToken cancellationToken)
    {
        if (await IsReadyAsync(cancellationToken))
        {
            return;
        }

        using var request = Signed(HttpMethod.Put, "/" + SigV4.UriEncode(Options.Bucket, false), SigV4.EmptyPayloadHash, []);
        using var response = await http.SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response, "tạo bucket", cancellationToken);
    }

    private const string MetadataPrefix = "x-amz-meta-";

    private static bool IsMetadataToken(string name) =>
        name.Length is > 0 and <= 64 && name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');

    private static bool IsMetadataValue(string value) =>
        value.Length <= 256 && value.All(c => c is >= ' ' and <= '~');

    private Uri Endpoint => Options.Endpoint ?? throw new InvalidOperationException("Thiếu Storage:Endpoint.");

    private string ObjectPath(string key) =>
        "/" + SigV4.UriEncode(Options.Bucket, false) + "/" + SigV4.UriEncode(key, true);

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
        var signature = SigV4.Sign(Options.SecretKey, Options.Region, now, method.Method, path, string.Empty, headers, payloadHash);
        var date = now.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var request = new HttpRequestMessage(method, new Uri(Endpoint, path));
        foreach (var (name, value) in headers.Where(h => h.Key != "host"))
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        request.Headers.TryAddWithoutValidation("Authorization",
            SigV4.Algorithm + " Credential=" + Options.AccessKey + "/" + SigV4.Scope(date, Options.Region)
            + ", SignedHeaders=" + SigV4.SignedHeaders(headers) + ", Signature=" + signature);
        return request;
    }

    private static string HostHeader(Uri endpoint) => endpoint.IsDefaultPort ? endpoint.Host : endpoint.Host + ":" + endpoint.Port.ToString(CultureInfo.InvariantCulture);

    private static string CanonicalQuery(SortedDictionary<string, string> query) =>
        string.Join('&', query.Select(kv => SigV4.UriEncode(kv.Key, false) + "=" + SigV4.UriEncode(kv.Value, false)));

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, string action, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        // Không đưa thân phản hồi của kho ra ngoài; chỉ mã trạng thái để ghi nhật ký kỹ thuật.
        _ = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
            $"Kho đối tượng từ chối thao tác {action}: HTTP {(int)response.StatusCode}."));
    }
}
