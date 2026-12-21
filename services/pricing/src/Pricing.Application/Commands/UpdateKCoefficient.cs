using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Pricing.Domain;
using Gddd.Time;

namespace Gddd.Pricing.Application.Commands;

/// <summary>Kiểm thân PUT /admin/k-coefficients/{id} (đề xuất của service theo lược đồ hợp đồng).</summary>
public static class KCoefficientUpdateValidator
{
    /// <summary>Đọc thân yêu cầu; khoá lạ và mọi lỗi trường gom vào details của VALIDATION_FAILED.</summary>
    public static KCoefficientUpdate Parse(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var errors = new List<ErrorDetail>();
        var allowed = new HashSet<string>(StringComparer.Ordinal) { "coefficient", "valid_from", "valid_to", "legal_basis" };
        foreach (var (key, _) in body)
        {
            if (!allowed.Contains(key))
            {
                errors.Add(new ErrorDetail(key, "unknown_field"));
            }
        }

        decimal? coefficient = null;
        if (!body.TryGetPropertyValue("coefficient", out var coefficientNode) || coefficientNode is null)
        {
            errors.Add(new ErrorDetail("coefficient", "required"));
        }
        else if (coefficientNode is not JsonValue value || !value.TryGetValue<decimal>(out var number))
        {
            errors.Add(new ErrorDetail("coefficient", "invalid_value"));
        }
        else
        {
            try
            {
                KCoefficient.EnsureValid(number);
                coefficient = number;
            }
            catch (PricingRuleException ex)
            {
                errors.Add(new ErrorDetail("coefficient", ex.Issue));
            }
        }

        DateOnly? validFrom = null;
        if (body.TryGetPropertyValue("valid_from", out var validFromNode))
        {
            if (TryDate(validFromNode, out var parsed))
            {
                validFrom = parsed;
            }
            else
            {
                errors.Add(new ErrorDetail("valid_from", "invalid_date"));
            }
        }

        var validToSpecified = body.TryGetPropertyValue("valid_to", out var validToNode);
        DateOnly? validTo = null;
        if (validToSpecified && validToNode is not null)
        {
            if (TryDate(validToNode, out var parsed))
            {
                validTo = parsed;
            }
            else
            {
                errors.Add(new ErrorDetail("valid_to", "invalid_date"));
            }
        }

        var legalBasisSpecified = body.TryGetPropertyValue("legal_basis", out var legalBasisNode);
        string? legalBasis = null;
        if (legalBasisSpecified && legalBasisNode is not null)
        {
            if (legalBasisNode is JsonValue basisValue && basisValue.TryGetValue<string>(out var basis))
            {
                legalBasis = string.IsNullOrWhiteSpace(basis) ? null : basis.Trim();
            }
            else
            {
                errors.Add(new ErrorDetail("legal_basis", "invalid_value"));
            }
        }

        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        return new KCoefficientUpdate(coefficient!.Value, validFrom, validTo, validToSpecified, legalBasis, legalBasisSpecified);
    }

    private static bool TryDate(JsonNode? node, out DateOnly value)
    {
        value = default;
        return node is JsonValue v
            && v.TryGetValue<string>(out var text)
            && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }
}

/// <summary>Lệnh cập nhật hệ số K (quyền config.land_price, If-Match bắt buộc, ghi kiểm toán).</summary>
public sealed class UpdateKCoefficientHandler(IKCoefficientWriter writer)
{
    /// <summary>Thực hiện lệnh.</summary>
    public Task<KCoefficient> HandleAsync(Guid id, string? ifMatch, KCoefficientUpdate update, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(actor);
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("If-Match", "required")]);
        }

        if (!TryParseVersion(ifMatch, out var version))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("If-Match", "invalid_value")]);
        }

        return writer.UpdateAsync(id, version, update, actor, cancellationToken);
    }

    internal static bool TryParseVersion(string? ifMatch, out int version)
    {
        version = 0;
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return false;
        }

        var value = ifMatch.Trim();
        if (value.StartsWith("W/", StringComparison.Ordinal))
        {
            value = value[2..];
        }

        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            value = value[1..^1];
        }

        return value.Length > 0
            && (value == "0" || value[0] != '0')
            && value.All(char.IsAsciiDigit)
            && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out version)
            && version >= 0;
    }
}
