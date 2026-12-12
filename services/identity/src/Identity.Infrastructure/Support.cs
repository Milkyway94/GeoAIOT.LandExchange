using System.Net;
using System.Security.Cryptography;
using System.Text;
using Gddd.Landparcel.V1;
using Grpc.Core;
using Identity.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;

namespace Identity.Infrastructure;

/// <summary>Khoá và muối của dữ liệu cá nhân, nạp từ biến môi trường (docs/09 mục 9.4, CC-123).</summary>
public sealed class PiiSecrets
{
    /// <summary>Độ dài tối thiểu của bí mật (cùng ngưỡng với integration-gateway).</summary>
    public const int MinLength = 16;

    /// <summary>Muối băm số định danh, dùng chung với land-parcel-service và integration-gateway.</summary>
    public required string NationalIdPepper { get; init; }

    /// <summary>Khoá mã hoá đối xứng của pgp_sym_encrypt.</summary>
    public required string EncryptionKey { get; init; }

    /// <summary>
    /// Muối HMAC của client_ip_hash (security.alert_raised v2). Đọc GDDD_IP_HASH_KEY hoặc Gddd:Security:IpHashKey;
    /// thiếu thì dẫn xuất từ <see cref="NationalIdPepper"/> bằng HMAC với nhãn cố định, để không dùng trực tiếp
    /// một muối cho hai mục đích. CẦN CHỐT: T2.2c-IP-HASH-KEY — muối hệ thống chung của QT-VC6 (cùng giá trị ở
    /// mọi service phát băm IP hay mỗi service một muối) và nguồn bí mật (CC-123).
    /// </summary>
    public required byte[] IpHashKey { get; init; }

    /// <summary>
    /// Đọc GDDD_NATIONAL_ID_PEPPER, GDDD_PII_ENCRYPTION_KEY (hoặc Gddd:Pii:*). Thiếu hoặc ngắn thì không khởi động.
    /// CẦN CHỐT: CC-123 — nguồn bí mật (hệ quản lý khoá) và xoay vòng.
    /// </summary>
    public static PiiSecrets From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var pepper = configuration["GDDD_NATIONAL_ID_PEPPER"] ?? configuration["Gddd:Pii:NationalIdPepper"];
        var key = configuration["GDDD_PII_ENCRYPTION_KEY"] ?? configuration["Gddd:Pii:EncryptionKey"];
        if (pepper is null || pepper.Length < MinLength || key is null || key.Length < MinLength)
        {
            throw new InvalidOperationException(
                $"Thiếu GDDD_NATIONAL_ID_PEPPER hoặc GDDD_PII_ENCRYPTION_KEY (tối thiểu {MinLength} ký tự).");
        }

        var ipKey = configuration["GDDD_IP_HASH_KEY"] ?? configuration["Gddd:Security:IpHashKey"];
        if (ipKey is not null && ipKey.Length < MinLength)
        {
            throw new InvalidOperationException($"GDDD_IP_HASH_KEY quá ngắn (tối thiểu {MinLength} ký tự).");
        }

        var ipHashKey = ipKey is null
            ? HMACSHA256.HashData(Encoding.UTF8.GetBytes(pepper), Encoding.UTF8.GetBytes("gddd/identity-service/client_ip_hash/v1"))
            : Encoding.UTF8.GetBytes(ipKey);
        return new PiiSecrets { NationalIdPepper = pepper, EncryptionKey = key, IpHashKey = ipHashKey };
    }
}

/// <summary>
/// Mã hoá bằng pgcrypto pgp_sym_encrypt (ADR-011), khoá truyền làm tham số, không nằm trong cơ sở dữ liệu. Băm
/// sha256(giá trị || pepper), cùng công thức với integration-gateway (reconcile.HashNationalID).
/// </summary>
public sealed class PgCryptoPiiProtector(IdentityDbContext db, PiiSecrets secrets) : IPiiProtector
{
    /// <inheritdoc />
    public byte[] HashNationalId(string nationalId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nationalId);
        return SHA256.HashData(Encoding.UTF8.GetBytes(nationalId.Trim() + secrets.NationalIdPepper));
    }

    /// <inheritdoc />
    public byte[] HashContact(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return SHA256.HashData(Encoding.UTF8.GetBytes(value.Trim() + secrets.NationalIdPepper));
    }

    /// <inheritdoc />
    public async Task<byte[]> EncryptAsync(string plain, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plain);
        var key = secrets.EncryptionKey;
        return await db.Database.SqlQuery<byte[]>($"SELECT public.pgp_sym_encrypt({plain}, {key}) AS \"Value\"")
            .SingleAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<string> DecryptAsync(byte[] cipher, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cipher);
        var key = secrets.EncryptionKey;
        return await db.Database.SqlQuery<string>($"SELECT public.pgp_sym_decrypt({cipher}, {key}) AS \"Value\"")
            .SingleAsync(cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>client_ip_hash = HMAC-SHA256(muối, IP dạng chuẩn) hex chữ thường (security.alert_raised v2, QT-VC6).</summary>
public sealed class HmacClientIpHasher(PiiSecrets secrets) : IClientIpHasher
{
    /// <inheritdoc />
    public string? Hash(IPAddress? clientIp)
    {
        if (clientIp is null)
        {
            return null;
        }

        var normalized = clientIp.IsIPv4MappedToIPv6 ? clientIp.MapToIPv4() : clientIp;
        return Convert.ToHexStringLower(HMACSHA256.HashData(secrets.IpHashKey, Encoding.UTF8.GetBytes(normalized.ToString())));
    }
}

/// <summary>
/// state và code_verifier của luồng VNeID trong IDistributedCache. CẦN CHỐT: T2.2-AUTH-STATE-STORE — nhiều bản
/// chạy song song cần Redis (bảng 13.3); bản này đăng ký bộ nhớ trong tiến trình khi chưa cấu hình Redis.
/// </summary>
public sealed class DistributedAuthStateStore(IDistributedCache cache) : IAuthStateStore
{
    private const string Prefix = "identity:vneid-state:";

    /// <inheritdoc />
    public Task SaveAsync(string state, AuthState value, TimeSpan ttl, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(value);
        var text = string.Join('\n', value.CodeVerifier, value.CodeChallenge, value.RedirectUri.AbsoluteUri);
        return cache.SetStringAsync(Prefix + state, text, new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = ttl }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<AuthState?> TakeAsync(string state, CancellationToken cancellationToken)
    {
        var text = await cache.GetStringAsync(Prefix + state, cancellationToken).ConfigureAwait(false);
        if (text is null)
        {
            return null;
        }

        await cache.RemoveAsync(Prefix + state, cancellationToken).ConfigureAwait(false);
        var parts = text.Split('\n');
        return parts.Length == 3 ? new AuthState(parts[0], parts[1], new Uri(parts[2])) : null;
    }
}

/// <summary>Tên phường, xã qua gRPC LandParcelService (land-parcel-service sở hữu danh mục hành chính).</summary>
public sealed class GrpcAdminUnitDirectory(LandParcelService.LandParcelServiceClient client) : IAdminUnitDirectory
{
    /// <inheritdoc />
    public async Task<string?> FindNameAsync(string adminUnitCode, CancellationToken cancellationToken)
    {
        try
        {
            var response = await client.GetAdminUnitAsync(new GetAdminUnitRequest { Code = adminUnitCode }, cancellationToken: cancellationToken)
                .ResponseAsync.ConfigureAwait(false);
            return string.IsNullOrEmpty(response.AdminUnit?.Name) ? null : response.AdminUnit.Name;
        }
        catch (RpcException)
        {
            // Không tra được thì bỏ trường residence_admin_unit (không bắt buộc trong Citizen), không đoán tên.
            return null;
        }
    }
}
