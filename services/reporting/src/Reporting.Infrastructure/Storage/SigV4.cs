using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Gddd.Reporting.Infrastructure.Storage;

/// <summary>
/// Ký yêu cầu S3 theo AWS Signature Version 4 (MinIO dùng cùng giao thức). Chép từ document-service (libs/dotnet chưa có
/// client kho đối tượng dùng chung; Cần sửa hợp đồng ở báo cáo T4.1). Viết riêng để không kéo SDK
/// S3 lớn vào service; chỉ gồm phần service dùng: ký header và presigned URL dạng path-style.
/// </summary>
internal static class SigV4
{
    public const string Algorithm = "AWS4-HMAC-SHA256";
    public const string UnsignedPayload = "UNSIGNED-PAYLOAD";
    public const string EmptyPayloadHash = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    /// <summary>Mã hoá thành phần URI theo RFC 3986 (giữ '/' khi <paramref name="keepSlash"/>).</summary>
    public static string UriEncode(string value, bool keepSlash)
    {
        var builder = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(value))
        {
            var c = (char)b;
            if (char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '~' || (keepSlash && c == '/'))
            {
                builder.Append(c);
            }
            else
            {
                builder.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
        }

        return builder.ToString();
    }

    /// <summary>Chữ ký cho một yêu cầu chuẩn hoá.</summary>
    public static string Sign(
        string secretKey,
        string region,
        DateTimeOffset now,
        string method,
        string canonicalPath,
        string canonicalQuery,
        IReadOnlyList<KeyValuePair<string, string>> headers,
        string payloadHash)
    {
        var date = now.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var amzDate = AmzDate(now);
        var signedHeaders = SignedHeaders(headers);
        var canonicalHeaders = string.Concat(headers
            .OrderBy(h => h.Key, StringComparer.Ordinal)
            .Select(h => h.Key + ":" + h.Value.Trim() + "\n"));
        var canonicalRequest = string.Join('\n', method, canonicalPath, canonicalQuery, canonicalHeaders, signedHeaders, payloadHash);
        var scope = Scope(date, region);
        var stringToSign = string.Join('\n', Algorithm, amzDate, scope, Hex(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest))));
        var key = Hmac(Encoding.UTF8.GetBytes("AWS4" + secretKey), date);
        key = Hmac(key, region);
        key = Hmac(key, "s3");
        key = Hmac(key, "aws4_request");
        return Hex(Hmac(key, stringToSign));
    }

    public static string SignedHeaders(IReadOnlyList<KeyValuePair<string, string>> headers) =>
        string.Join(';', headers.Select(h => h.Key).Order(StringComparer.Ordinal));

    public static string AmzDate(DateTimeOffset now) => now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    public static string Scope(string date, string region) => date + "/" + region + "/s3/aws4_request";

    public static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(bytes);

    private static byte[] Hmac(byte[] key, string data) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));
}
