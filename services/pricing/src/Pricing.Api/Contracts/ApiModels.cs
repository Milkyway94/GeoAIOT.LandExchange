using System.Text.Json.Serialization;
using Gddd.Errors;
using Gddd.Pricing.Application.Commands;

namespace Gddd.Pricing.Api.Contracts;

/// <summary>Vỏ phản hồi một đối tượng: <c>{"data": ...}</c>.</summary>
/// <typeparam name="T">Kiểu dữ liệu.</typeparam>
/// <param name="Data">Dữ liệu.</param>
public sealed record DataEnvelope<T>([property: JsonPropertyName("data")] T Data);

/// <summary>Vỏ phản hồi danh sách có phân trang (common.yaml PageMeta).</summary>
/// <typeparam name="T">Kiểu phần tử.</typeparam>
/// <param name="Data">Phần tử.</param>
/// <param name="Meta">Phân trang.</param>
public sealed record PageEnvelope<T>(
    [property: JsonPropertyName("data")] IReadOnlyList<T> Data,
    [property: JsonPropertyName("meta")] PageMeta Meta);

/// <summary>common.yaml#/components/schemas/PageMeta.</summary>
/// <param name="Page">Trang.</param>
/// <param name="PageSize">Cỡ trang.</param>
/// <param name="TotalItems">Tổng số phần tử.</param>
/// <param name="TotalPages">Tổng số trang.</param>
public sealed record PageMeta(
    [property: JsonPropertyName("page")] int Page,
    [property: JsonPropertyName("page_size")] int PageSize,
    [property: JsonPropertyName("total_items")] int TotalItems,
    [property: JsonPropertyName("total_pages")] int TotalPages);

/// <summary>Một kỳ bảng giá.</summary>
public sealed record PeriodDto
{
    /// <summary>period_id.</summary>
    [JsonPropertyName("period_id")]
    public required Guid PeriodId { get; init; }

    /// <summary>period_name.</summary>
    [JsonPropertyName("period_name")]
    public required string PeriodName { get; init; }

    /// <summary>valid_from.</summary>
    [JsonPropertyName("valid_from")]
    public required DateOnly ValidFrom { get; init; }

    /// <summary>valid_to; null là đang áp dụng.</summary>
    [JsonPropertyName("valid_to")]
    public DateOnly? ValidTo { get; init; }

    /// <summary>legal_basis.</summary>
    [JsonPropertyName("legal_basis")]
    public string? LegalBasis { get; init; }

    /// <summary>Số dòng giá.</summary>
    [JsonPropertyName("price_row_count")]
    public int PriceRowCount { get; init; }
}

/// <summary>Kết quả ban hành kỳ.</summary>
public sealed record IssuedPeriodDto
{
    /// <summary>Kỳ.</summary>
    [JsonPropertyName("period")]
    public required PeriodDto Period { get; init; }

    /// <summary>Số vùng giá trị.</summary>
    [JsonPropertyName("zone_count")]
    public int ZoneCount { get; init; }

    /// <summary>Số hệ số K ban hành cùng kỳ.</summary>
    [JsonPropertyName("k_coefficient_count")]
    public int KCoefficientCount { get; init; }
}

/// <summary>Một hệ số K.</summary>
public sealed record KCoefficientDto
{
    /// <summary>id.</summary>
    [JsonPropertyName("id")]
    public required Guid Id { get; init; }

    /// <summary>land_type_code.</summary>
    [JsonPropertyName("land_type_code")]
    public required string LandTypeCode { get; init; }

    /// <summary>admin_unit_code; null là toàn thành phố.</summary>
    [JsonPropertyName("admin_unit_code")]
    public string? AdminUnitCode { get; init; }

    /// <summary>coefficient (numeric(6,4), số JSON chính xác, không qua số thực).</summary>
    [JsonPropertyName("coefficient")]
    public required decimal Coefficient { get; init; }

    /// <summary>valid_from.</summary>
    [JsonPropertyName("valid_from")]
    public required DateOnly ValidFrom { get; init; }

    /// <summary>valid_to.</summary>
    [JsonPropertyName("valid_to")]
    public DateOnly? ValidTo { get; init; }

    /// <summary>legal_basis.</summary>
    [JsonPropertyName("legal_basis")]
    public string? LegalBasis { get; init; }

    /// <summary>version.</summary>
    [JsonPropertyName("version")]
    public int Version { get; init; }
}

/// <summary>Một vùng giá trị.</summary>
public sealed record ZoneDto
{
    /// <summary>id.</summary>
    [JsonPropertyName("id")]
    public required Guid Id { get; init; }

    /// <summary>zone_code.</summary>
    [JsonPropertyName("zone_code")]
    public required string ZoneCode { get; init; }

    /// <summary>name.</summary>
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>admin_unit_code.</summary>
    [JsonPropertyName("admin_unit_code")]
    public required string AdminUnitCode { get; init; }

    /// <summary>street_name.</summary>
    [JsonPropertyName("street_name")]
    public string? StreetName { get; init; }

    /// <summary>segment_desc.</summary>
    [JsonPropertyName("segment_desc")]
    public string? SegmentDesc { get; init; }
}

/// <summary>Đơn vị hành chính rút gọn.</summary>
/// <param name="Code">code.</param>
/// <param name="Name">name (từ land-parcel-service).</param>
public sealed record AdminUnitRefDto([property: JsonPropertyName("code")] string Code, [property: JsonPropertyName("name")] string? Name);

/// <summary>Vùng trong phản hồi tra giá.</summary>
/// <param name="ZoneCode">zone_code.</param>
/// <param name="Name">name.</param>
/// <param name="AdminUnit">Phường, xã.</param>
public sealed record LookupZoneDto(
    [property: JsonPropertyName("zone_code")] string ZoneCode,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("admin_unit")] AdminUnitRefDto AdminUnit);

/// <summary>Loại đất. Tên loại đất do land-parcel-service sở hữu, chưa có RPC tra (báo cáo T1.8).</summary>
/// <param name="Code">code.</param>
public sealed record LandTypeRefDto([property: JsonPropertyName("code")] string Code);

/// <summary>Kỳ trong phản hồi tra giá.</summary>
/// <param name="PeriodId">period_id.</param>
/// <param name="PeriodName">period_name.</param>
/// <param name="ValidFrom">valid_from.</param>
/// <param name="ValidTo">valid_to.</param>
public sealed record LookupPeriodDto(
    [property: JsonPropertyName("period_id")] Guid PeriodId,
    [property: JsonPropertyName("period_name")] string PeriodName,
    [property: JsonPropertyName("valid_from")] DateOnly ValidFrom,
    [property: JsonPropertyName("valid_to")] DateOnly? ValidTo);

/// <summary>Giá một vị trí (docs/04 mục 3.10).</summary>
/// <param name="PositionCode">position_code.</param>
/// <param name="PositionDesc">position_desc.</param>
/// <param name="PricePerM2">price_per_m2.</param>
/// <param name="PriceAfterKPerM2">price_after_k_per_m2.</param>
public sealed record PositionPriceDto(
    [property: JsonPropertyName("position_code")] string PositionCode,
    [property: JsonPropertyName("position_desc")] string? PositionDesc,
    [property: JsonPropertyName("price_per_m2")] long PricePerM2,
    [property: JsonPropertyName("price_after_k_per_m2")] long PriceAfterKPerM2);

/// <summary>Phản hồi <c>GET /api/v1/land-prices</c>.</summary>
/// <param name="Zone">Vùng.</param>
/// <param name="LandType">Loại đất.</param>
/// <param name="Period">Kỳ.</param>
/// <param name="KCoefficient">Hệ số K.</param>
/// <param name="Positions">Giá theo vị trí.</param>
/// <param name="Notice">Lưu ý pháp lý.</param>
public sealed record LandPriceDto(
    [property: JsonPropertyName("zone")] LookupZoneDto Zone,
    [property: JsonPropertyName("land_type")] LandTypeRefDto LandType,
    [property: JsonPropertyName("period")] LookupPeriodDto Period,
    [property: JsonPropertyName("k_coefficient")] decimal KCoefficient,
    [property: JsonPropertyName("positions")] IReadOnlyList<PositionPriceDto> Positions,
    [property: JsonPropertyName("notice")] string Notice);

/// <summary>Bộ tuần tự hoá sinh sẵn (NativeAOT).</summary>
[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(IssuePricePeriodRequest))]
[JsonSerializable(typeof(DataEnvelope<IssuedPeriodDto>))]
[JsonSerializable(typeof(DataEnvelope<LandPriceDto>))]
[JsonSerializable(typeof(PageEnvelope<PeriodDto>))]
[JsonSerializable(typeof(PageEnvelope<KCoefficientDto>))]
[JsonSerializable(typeof(PageEnvelope<ZoneDto>))]
[JsonSerializable(typeof(ErrorResponse))]
public sealed partial class PricingJsonContext : JsonSerializerContext;
