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
/// Xác minh token vừa nhận từ realm công dân bằng cấu hình JwtBearer của scheme citizens (iss, chữ ký theo JWKS,
/// thời hạn): access_token với aud gddd-public-api, id_token với aud là client đổi mã (citizen-portal). Đọc định
/// danh theo <see cref="CitizenClaimOptions"/>, tìm ở access_token trước rồi tới id_token (realm citizens chỉ đưa
/// claim nhân thân vào id_token).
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

        parameters.ValidateAudience = true;
        parameters.ValidAudience = options.Audience;
        var sources = new List<ClaimsIdentity> { await ValidateAsync(tokens.AccessToken, parameters).ConfigureAwait(false) };
        if (!string.IsNullOrEmpty(tokens.IdToken))
        {
            var idParameters = parameters.Clone();
            idParameters.ValidAudience = auth.Value.CitizenIdTokenAudience;
            sources.Add(await ValidateAsync(tokens.IdToken, idParameters).ConfigureAwait(false));
        }

        var names = auth.Value.CitizenClaims;
        string? Value(string claim) => string.IsNullOrWhiteSpace(claim)
            ? null
            : sources.Select(i => i.FindFirst(claim)?.Value).FirstOrDefault(v => !string.IsNullOrEmpty(v));
        string Required(string claim) => Value(claim) ?? throw new TokenRejectedException($"Token thiếu claim định danh VNeID ({claim}).");
        var levelText = Required(names.IdentityLevel);
        if (!EnumText.TryParse<IdentityLevel>(levelText, out var level))
        {
            throw new TokenRejectedException("Mức định danh không hợp lệ.");
        }

        DateOnly? dob = DateOnly.TryParseExact(Value(names.DateOfBirth), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        return new CitizenClaims(
            Required(names.VneidSubject),
            Required(names.FullName),
            Required(names.NationalId),
            dob,
            Value(names.ResidenceAdminUnitCode),
            level);
    }

    private static async Task<ClaimsIdentity> ValidateAsync(string token, Microsoft.IdentityModel.Tokens.TokenValidationParameters parameters)
    {
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, parameters).ConfigureAwait(false);
        return result.IsValid
            ? result.ClaimsIdentity
            : throw new TokenRejectedException("Token realm công dân không hợp lệ.", result.Exception ?? new InvalidOperationException("Token không hợp lệ."));
    }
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
