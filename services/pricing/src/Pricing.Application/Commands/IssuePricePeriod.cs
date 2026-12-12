using System.Globalization;
using System.Text.Json.Serialization;
using Gddd.Errors;
using Gddd.Pricing.Domain;
using Gddd.Time;

namespace Gddd.Pricing.Application.Commands;

/// <summary>
/// Thân yêu cầu <c>POST /api/v1/admin/land-prices/periods</c>. OpenAPI để trống lược đồ ("chốt khi lập
/// trình; mọi tên trường lấy từ schema"); tên trường lấy từ cột của land_price_zone, land_price_table,
/// k_coefficient. Đề xuất của service, ghi ở báo cáo T1.8.
/// </summary>
public sealed record IssuePricePeriodRequest
{
    /// <summary>period_name.</summary>
    [JsonPropertyName("period_name")]
    public string? PeriodName { get; init; }

    /// <summary>valid_from, dạng YYYY-MM-DD.</summary>
    [JsonPropertyName("valid_from")]
    public string? ValidFrom { get; init; }

    /// <summary>legal_basis: nghị quyết ban hành.</summary>
    [JsonPropertyName("legal_basis")]
    public string? LegalBasis { get; init; }

    /// <summary>Vùng giá trị của kỳ.</summary>
    [JsonPropertyName("zones")]
    public IReadOnlyList<ZoneInput>? Zones { get; init; }

    /// <summary>Dòng giá.</summary>
    [JsonPropertyName("prices")]
    public IReadOnlyList<PriceInput>? Prices { get; init; }

    /// <summary>Hệ số K áp dụng từ valid_from của kỳ (không bắt buộc).</summary>
    [JsonPropertyName("k_coefficients")]
    public IReadOnlyList<KInput>? KCoefficients { get; init; }
}

/// <summary>Một vùng giá trị.</summary>
public sealed record ZoneInput
{
    /// <summary>zone_code.</summary>
    [JsonPropertyName("zone_code")]
    public string? ZoneCode { get; init; }

    /// <summary>name.</summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>admin_unit_code.</summary>
    [JsonPropertyName("admin_unit_code")]
    public string? AdminUnitCode { get; init; }

    /// <summary>street_name.</summary>
    [JsonPropertyName("street_name")]
    public string? StreetName { get; init; }

    /// <summary>segment_desc.</summary>
    [JsonPropertyName("segment_desc")]
    public string? SegmentDesc { get; init; }
}

/// <summary>Một dòng giá.</summary>
public sealed record PriceInput
{
    /// <summary>zone_code của vùng trong cùng yêu cầu.</summary>
    [JsonPropertyName("zone_code")]
    public string? ZoneCode { get; init; }

    /// <summary>land_type_code.</summary>
    [JsonPropertyName("land_type_code")]
    public string? LandTypeCode { get; init; }

    /// <summary>position_code.</summary>
    [JsonPropertyName("position_code")]
    public string? PositionCode { get; init; }

    /// <summary>position_desc.</summary>
    [JsonPropertyName("position_desc")]
    public string? PositionDesc { get; init; }

    /// <summary>price_per_m2: số nguyên đồng.</summary>
    [JsonPropertyName("price_per_m2")]
    public long? PricePerM2 { get; init; }
}

/// <summary>Một hệ số K.</summary>
public sealed record KInput
{
    /// <summary>land_type_code.</summary>
    [JsonPropertyName("land_type_code")]
    public string? LandTypeCode { get; init; }

    /// <summary>admin_unit_code; bỏ trống là toàn thành phố.</summary>
    [JsonPropertyName("admin_unit_code")]
    public string? AdminUnitCode { get; init; }

    /// <summary>coefficient, số thập phân tối đa bốn chữ số (đọc chính xác thành decimal, không qua số thực).</summary>
    [JsonPropertyName("coefficient")]
    public decimal? Coefficient { get; init; }

    /// <summary>legal_basis.</summary>
    [JsonPropertyName("legal_basis")]
    public string? LegalBasis { get; init; }
}

/// <summary>Kết quả ban hành kỳ.</summary>
/// <param name="Period">Kỳ đã ghi.</param>
/// <param name="ZoneCount">Số vùng.</param>
/// <param name="KCoefficientCount">Số hệ số K ban hành cùng kỳ.</param>
/// <param name="Replayed">true khi là lần gọi lại cùng khoá idempotency.</param>
public sealed record IssuePricePeriodResult(PricePeriodSummary Period, int ZoneCount, int KCoefficientCount, bool Replayed);

/// <summary>
/// Lệnh ban hành bảng giá kỳ mới (quyền <c>config.land_price</c>, docs/06 mục 2.5). Ban hành bản mới thay
/// vì sửa bản đã ban hành: kỳ trước chỉ bị đóng hiệu lực từ ngày kỳ mới bắt đầu. Ghi kiểm toán qua outbox
/// trong cùng giao dịch (BR-023, AC-053).
/// </summary>
public sealed class IssuePricePeriodHandler(IPricingReadStore readStore, IPricePeriodWriter writer)
{
    /// <summary>Thực hiện lệnh.</summary>
    public async Task<IssuePricePeriodResult> HandleAsync(
        IssuePricePeriodRequest request,
        string? idempotencyKey,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            throw new GdddException(ErrorCodes.IdempotencyKeyRequired);
        }

        if (idempotencyKey.Length > 64)
        {
            throw Validation("Idempotency-Key", "too_long");
        }

        var content = IssuePricePeriodValidator.Validate(request, PricePeriodContent.PeriodIdFromIdempotencyKey(idempotencyKey));
        var existing = await readStore.LoadPeriodContentAsync(content.PeriodId, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            return await ReplayAsync(content, existing, cancellationToken).ConfigureAwait(false);
        }

        IssueWriteOutcome outcome;
        try
        {
            (outcome, _) = await writer.IssueAsync(content, actor, cancellationToken).ConfigureAwait(false);
        }
        catch (PricingRuleException ex)
        {
            throw Validation("valid_from", ex.Issue, ex.Message);
        }

        if (outcome == IssueWriteOutcome.AlreadyExists)
        {
            var stored = await readStore.LoadPeriodContentAsync(content.PeriodId, cancellationToken).ConfigureAwait(false)
                ?? throw new GdddException(ErrorCodes.ConflictDuplicate);
            return await ReplayAsync(content, stored, cancellationToken).ConfigureAwait(false);
        }

        var period = await readStore.FindPeriodAsync(content.PeriodId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Kỳ vừa ghi không đọc lại được.");
        return new IssuePricePeriodResult(period, content.Zones.Count, content.KCoefficients.Count, Replayed: false);
    }

    private async Task<IssuePricePeriodResult> ReplayAsync(PricePeriodContent requested, PricePeriodContent stored, CancellationToken cancellationToken)
    {
        if (requested.Fingerprint() != stored.Fingerprint())
        {
            throw new GdddException(ErrorCodes.IdempotencyKeyReused);
        }

        var period = await readStore.FindPeriodAsync(stored.PeriodId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Kỳ đã ghi không đọc lại được.");
        return new IssuePricePeriodResult(period, stored.Zones.Count, stored.KCoefficients.Count, Replayed: true);
    }

    internal static GdddException Validation(string field, string issue, string? message = null) =>
        new(ErrorCodes.ValidationFailed, message, [new ErrorDetail(field, issue)]);
}

/// <summary>Kiểm thân yêu cầu ban hành kỳ, gom mọi lỗi theo trường (docs/04 mục 1.4).</summary>
public static class IssuePricePeriodValidator
{
    /// <summary>Kiểm và dựng nội dung chuẩn; ném VALIDATION_FAILED kèm details khi có lỗi.</summary>
    public static PricePeriodContent Validate(IssuePricePeriodRequest request, Guid periodId)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new List<ErrorDetail>();
        Require(request.PeriodName, "period_name", errors);
        DateOnly validFrom = default;
        if (string.IsNullOrWhiteSpace(request.ValidFrom))
        {
            errors.Add(new ErrorDetail("valid_from", "required"));
        }
        else if (!DateOnly.TryParseExact(request.ValidFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out validFrom))
        {
            errors.Add(new ErrorDetail("valid_from", "invalid_date"));
        }

        var zones = ValidateZones(request.Zones, errors);
        var prices = ValidatePrices(request.Prices, zones, errors);
        var ks = ValidateK(request.KCoefficients, errors);
        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        return new PricePeriodContent(periodId, request.PeriodName!.Trim(), validFrom, Trim(request.LegalBasis), zones, prices, ks);
    }

    private static List<ZoneContent> ValidateZones(IReadOnlyList<ZoneInput>? input, List<ErrorDetail> errors)
    {
        var result = new List<ZoneContent>();
        if (input is null || input.Count == 0)
        {
            errors.Add(new ErrorDetail("zones", "required"));
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < input.Count; i++)
        {
            var z = input[i];
            var prefix = $"zones[{i}].";
            var ok = Require(z?.ZoneCode, prefix + "zone_code", errors)
                & Require(z?.Name, prefix + "name", errors)
                & Require(z?.AdminUnitCode, prefix + "admin_unit_code", errors);
            if (!ok)
            {
                continue;
            }

            if (!seen.Add(z!.ZoneCode!.Trim()))
            {
                errors.Add(new ErrorDetail(prefix + "zone_code", "duplicate"));
                continue;
            }

            result.Add(new ZoneContent(z.ZoneCode.Trim(), z.Name!.Trim(), z.AdminUnitCode!.Trim(), Trim(z.StreetName), Trim(z.SegmentDesc)));
        }

        return result;
    }

    private static List<PriceContent> ValidatePrices(IReadOnlyList<PriceInput>? input, List<ZoneContent> zones, List<ErrorDetail> errors)
    {
        var result = new List<PriceContent>();
        if (input is null || input.Count == 0)
        {
            errors.Add(new ErrorDetail("prices", "required"));
            return result;
        }

        var zoneCodes = zones.Select(z => z.ZoneCode).ToHashSet(StringComparer.Ordinal);
        var seen = new HashSet<(string, string, LandPricePosition)>();
        for (var i = 0; i < input.Count; i++)
        {
            var p = input[i];
            var prefix = $"prices[{i}].";
            var ok = Require(p?.ZoneCode, prefix + "zone_code", errors) & Require(p?.LandTypeCode, prefix + "land_type_code", errors);
            if (!LandPricePositions.TryParse(p?.PositionCode, out var position))
            {
                errors.Add(new ErrorDetail(prefix + "position_code", "invalid_enum"));
                ok = false;
            }

            if (p?.PricePerM2 is not { } price || price <= 0 || price > MoneyVnd.MaxDong)
            {
                errors.Add(new ErrorDetail(prefix + "price_per_m2", "must_be_positive_integer"));
                ok = false;
            }

            if (!ok)
            {
                continue;
            }

            var zoneCode = p!.ZoneCode!.Trim();
            if (!zoneCodes.Contains(zoneCode))
            {
                errors.Add(new ErrorDetail(prefix + "zone_code", "unknown_zone"));
                continue;
            }

            var landType = p.LandTypeCode!.Trim();
            if (!seen.Add((zoneCode, landType, position)))
            {
                errors.Add(new ErrorDetail(prefix + "position_code", "duplicate"));
                continue;
            }

            result.Add(new PriceContent(zoneCode, landType, position, Trim(p.PositionDesc), p.PricePerM2!.Value));
        }

        return result;
    }

    private static List<KContent> ValidateK(IReadOnlyList<KInput>? input, List<ErrorDetail> errors)
    {
        var result = new List<KContent>();
        if (input is null)
        {
            return result;
        }

        var seen = new HashSet<(string, string)>();
        for (var i = 0; i < input.Count; i++)
        {
            var k = input[i];
            var prefix = $"k_coefficients[{i}].";
            if (!Require(k?.LandTypeCode, prefix + "land_type_code", errors))
            {
                continue;
            }

            if (k!.Coefficient is not { } coefficient)
            {
                errors.Add(new ErrorDetail(prefix + "coefficient", "required"));
                continue;
            }

            try
            {
                KCoefficient.EnsureValid(coefficient);
            }
            catch (PricingRuleException ex)
            {
                errors.Add(new ErrorDetail(prefix + "coefficient", ex.Issue));
                continue;
            }

            var landType = k.LandTypeCode!.Trim();
            var unit = Trim(k.AdminUnitCode);
            if (!seen.Add((landType, unit ?? string.Empty)))
            {
                errors.Add(new ErrorDetail(prefix + "land_type_code", "duplicate"));
                continue;
            }

            result.Add(new KContent(landType, unit, coefficient, Trim(k.LegalBasis)));
        }

        return result;
    }

    private static bool Require(string? value, string field, List<ErrorDetail> errors)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        errors.Add(new ErrorDetail(field, "required"));
        return false;
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
