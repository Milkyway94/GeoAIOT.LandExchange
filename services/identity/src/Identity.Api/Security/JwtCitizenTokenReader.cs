using System.Globalization;
using System.Security.Claims;
using Identity.Application;
using Identity.Domain;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Identity.Api.Security;

/// <summary>
/// Xác minh access_token vừa nhận từ realm công dân bằng chính cấu hình JwtBearer của scheme citizens (iss, aud,
/// chữ ký theo JWKS, thời hạn), rồi đọc định danh theo <see cref="CitizenClaimOptions"/>.
/// </summary>
public sealed class JwtCitizenTokenReader(IOptionsMonitor<JwtBearerOptions> bearer, IOptions<IdentityAuthOptions> auth) : ICitizenTokenReader
{
    /// <inheritdoc />
    public async Task<CitizenClaims> ReadAsync(TokenSet tokens, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        var options = bearer.Get(IdentityAuthOptions.CitizenScheme);
        var parameters = options.TokenValidationParameters.Clone();
        if (options.ConfigurationManager is { } manager)
        {
            var config = await manager.GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
            parameters.IssuerSigningKeys = config.SigningKeys;
            parameters.ValidIssuers ??= [config.Issuer];
        }

        if (!string.IsNullOrEmpty(options.Audience))
        {
            parameters.ValidAudience = options.Audience;
        }

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(tokens.AccessToken, parameters).ConfigureAwait(false);
        if (!result.IsValid)
        {
            throw new TokenRejectedException("Token realm công dân không hợp lệ.", result.Exception ?? new InvalidOperationException("Token không hợp lệ."));
        }

        var identity = result.ClaimsIdentity;
        var names = auth.Value.CitizenClaims;
        string Required(string claim) => Value(identity, claim) ?? throw new TokenRejectedException($"Token thiếu claim định danh VNeID ({claim}).");
        var levelText = Required(names.IdentityLevel);
        if (!EnumText.TryParse<IdentityLevel>(levelText, out var level))
        {
            throw new TokenRejectedException("Mức định danh không hợp lệ.");
        }

        DateOnly? dob = DateOnly.TryParseExact(Value(identity, names.DateOfBirth), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        return new CitizenClaims(
            Required(names.VneidSubject),
            Required(names.FullName),
            Required(names.NationalId),
            dob,
            Value(identity, names.ResidenceAdminUnitCode),
            level);
    }

    private static string? Value(ClaimsIdentity identity, string claim) =>
        string.IsNullOrWhiteSpace(claim) ? null : identity.FindFirst(claim)?.Value is { Length: > 0 } v ? v : null;
}

/// <summary>Khoá công khai của hai realm (GET /.well-known/jwks.json).</summary>
public static class RealmKeys
{
    /// <summary>Khoá ký đang hiệu lực của một scheme, lấy từ cấu hình OIDC đã nạp.</summary>
    public static async Task<IReadOnlyList<Microsoft.IdentityModel.Tokens.JsonWebKey>> KeysAsync(JwtBearerOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.ConfigurationManager is null)
        {
            return [];
        }

        OpenIdConnectConfiguration config = await options.ConfigurationManager.GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
        return config.JsonWebKeySet?.Keys.ToList() ?? [];
    }
}
