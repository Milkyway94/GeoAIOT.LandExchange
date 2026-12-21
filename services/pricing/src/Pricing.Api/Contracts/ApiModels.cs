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

/// <summary>Vỏ phản hồi có dữ liệu và meta: <c>{"data": ..., "meta": ...}</c>.</summary>
/// <typeparam name="T">Kiểu dữ liệu.</typeparam>
/// <typeparam name="TMeta">Kiểu meta.</typeparam>
/// <param name="Data">Dữ liệu.</param>
/// <param name="Meta">Meta.</param>
public sealed record DataMetaEnvelope<T, TMeta>(
    [property: JsonPropertyName("data")] T Data,
    [property: JsonPropertyName("meta")] TMeta Meta);

/// <summary>common.yaml AdminUnitRef. Chỉ dựng khi land-parcel-service trả được tên (name là bắt buộc).</summary>
/// <param name="Code">code.</param>
/// <param name="Name">name.</param>
/// <param name="Level">level; bỏ khi không rõ.</param>
/// <param name="LegacyProvinceCode">legacy_province_code.</param>
/// <param name="LegacyProvinceName">legacy_province_name (từ cấu hình, CẦN CHỐT: CC-99); null khi không có.</param>
public sealed record AdminUnitRefDto(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("level"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Level,
    [property: JsonPropertyName("legacy_province_code")] string? LegacyProvinceCode,
    [property: JsonPropertyName("legacy_province_name")] string? LegacyProvinceName);

/// <summary>
/// common.yaml LandTypeRef. Chỉ có code: tên loại đất do land-parcel-service sở hữu, chưa có nguồn tra
/// (CẦN CHỐT: CC-136); hợp đồng cho phép thiếu name.
/// </summary>
/// <param name="Code">code.</param>
public sealed record LandTypeRefDto([property: JsonPropertyName("code")] string Code);

/// <summary>pricing-service.openapi.yaml LandPriceZone. admin_unit bỏ khi không tra được tên phường, xã.</summary>
/// <param name="ZoneCode">zone_code.</param>
/// <param name="Name">name.</param>
/// <param name="AdminUnit">Phường, xã.</param>
/// <param name="StreetName">street_name.</param>
/// <param name="SegmentDesc">segment_desc.</param>
public sealed record LandPriceZoneDto(
    [property: JsonPropertyName("zone_code")] string ZoneCode,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("admin_unit"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AdminUnitRefDto? AdminUnit,
    [property: JsonPropertyName("street_name")] string? StreetName,
    [property: JsonPropertyName("segment_desc")] string? SegmentDesc);

/// <summary>pricing-service.openapi.yaml LandPricePeriod.</summary>
/// <param name="PeriodId">period_id.</param>
/// <param name="PeriodName">period_name.</param>
/// <param name="ValidFrom">valid_from.</param>
/// <param name="ValidTo">valid_to.</param>
/// <param name="LegalBasis">legal_basis.</param>
public sealed record LandPricePeriodDto(
    [property: JsonPropertyName("period_id")] Guid PeriodId,
    [property: JsonPropertyName("period_name")] string PeriodName,
    [property: JsonPropertyName("valid_from")] DateOnly ValidFrom,
    [property: JsonPropertyName("valid_to")] DateOnly? ValidTo,
    [property: JsonPropertyName("legal_basis")] string? LegalBasis);

/// <summary>pricing-service.openapi.yaml LandPriceMeta.</summary>
/// <param name="Period">Kỳ.</param>
/// <param name="EffectiveOn">Ngày tra đã dùng.</param>
public sealed record LandPriceMetaDto(
    [property: JsonPropertyName("period")] LandPricePeriodDto Period,
    [property: JsonPropertyName("effective_on")] DateOnly EffectiveOn);

/// <summary>Meta của <c>GET /land-prices/zones</c>: PageMeta cùng LandPriceMeta.</summary>
public sealed record ZoneListMetaDto
{
    /// <summary>page.</summary>
    [JsonPropertyName("page")]
    public required int Page { get; init; }

    /// <summary>page_size.</summary>
    [JsonPropertyName("page_size")]
    public required int PageSize { get; init; }

    /// <summary>total_items.</summary>
    [JsonPropertyName("total_items")]
    public required int TotalItems { get; init; }

    /// <summary>total_pages.</summary>
    [JsonPropertyName("total_pages")]
    public required int TotalPages { get; init; }

    /// <summary>period.</summary>
    [JsonPropertyName("period")]
    public required LandPricePeriodDto Period { get; init; }

    /// <summary>effective_on.</summary>
    [JsonPropertyName("effective_on")]
    public required DateOnly EffectiveOn { get; init; }
}

/// <summary>Giá một vị trí (docs/04 mục 3.10).</summary>
/// <param name="PositionCode">position_code.</param>
/// <param name="PositionDesc">position_desc; bỏ khi cột trống vì hợp đồng khai kiểu string không nhận null.</param>
/// <param name="PricePerM2">price_per_m2.</param>
/// <param name="PriceAfterKPerM2">price_after_k_per_m2.</param>
public sealed record PositionPriceDto(
    [property: JsonPropertyName("position_code")] string PositionCode,
    [property: JsonPropertyName("position_desc"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PositionDesc,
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
    [property: JsonPropertyName("zone")] LandPriceZoneDto Zone,
    [property: JsonPropertyName("land_type")] LandTypeRefDto LandType,
    [property: JsonPropertyName("period")] LandPricePeriodDto Period,
    [property: JsonPropertyName("k_coefficient")] decimal KCoefficient,
    [property: JsonPropertyName("positions")] IReadOnlyList<PositionPriceDto> Positions,
    [property: JsonPropertyName("notice")] string Notice);

/// <summary>Một phần tử của <c>GET /api/v1/land-prices/compare</c>.</summary>
/// <param name="Zone">Vùng.</param>
/// <param name="PricePerM2">price_per_m2.</param>
/// <param name="PriceAfterKPerM2">price_after_k_per_m2.</param>
public sealed record ComparedZoneDto(
    [property: JsonPropertyName("zone")] LandPriceZoneDto Zone,
    [property: JsonPropertyName("price_per_m2")] long PricePerM2,
    [property: JsonPropertyName("price_after_k_per_m2")] long? PriceAfterKPerM2);

/// <summary>Meta của <c>GET /api/v1/land-prices/compare</c>.</summary>
/// <param name="Period">Kỳ.</param>
/// <param name="EffectiveOn">Ngày tra đã dùng.</param>
/// <param name="LandType">Loại đất.</param>
/// <param name="PositionCode">Vị trí so sánh.</param>
/// <param name="KCoefficient">Hệ số K.</param>
public sealed record CompareMetaDto(
    [property: JsonPropertyName("period")] LandPricePeriodDto Period,
    [property: JsonPropertyName("effective_on")] DateOnly EffectiveOn,
    [property: JsonPropertyName("land_type")] LandTypeRefDto LandType,
    [property: JsonPropertyName("position_code")] string PositionCode,
    [property: JsonPropertyName("k_coefficient")] decimal? KCoefficient);

/// <summary>pricing-service.openapi.yaml ParcelLandPrice.</summary>
public sealed record ParcelLandPriceDto
{
    /// <summary>parcel_code.</summary>
    [JsonPropertyName("parcel_code")]
    public required string ParcelCode { get; init; }

    /// <summary>admin_unit; bỏ khi không tra được tên.</summary>
    [JsonPropertyName("admin_unit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AdminUnitRefDto? AdminUnit { get; init; }

    /// <summary>land_type.</summary>
    [JsonPropertyName("land_type")]
    public required LandTypeRefDto LandType { get; init; }

    /// <summary>area_m2, hai chữ số thập phân.</summary>
    [JsonPropertyName("area_m2")]
    public required decimal AreaM2 { get; init; }

    /// <summary>zone.</summary>
    [JsonPropertyName("zone")]
    public required LandPriceZoneDto Zone { get; init; }

    /// <summary>position_code.</summary>
    [JsonPropertyName("position_code")]
    public required string PositionCode { get; init; }

    /// <summary>price_per_m2.</summary>
    [JsonPropertyName("price_per_m2")]
    public required long PricePerM2 { get; init; }

    /// <summary>k_coefficient.</summary>
    [JsonPropertyName("k_coefficient")]
    public required decimal KCoefficient { get; init; }

    /// <summary>price_after_k_per_m2.</summary>
    [JsonPropertyName("price_after_k_per_m2")]
    public required long PriceAfterKPerM2 { get; init; }

    /// <summary>total_vnd: giá bảng × K × diện tích, đồng (CẦN CHỐT: CC-105 làm tròn).</summary>
    [JsonPropertyName("total_vnd")]
    public required long TotalVnd { get; init; }

    /// <summary>period.</summary>
    [JsonPropertyName("period")]
    public required LandPricePeriodDto Period { get; init; }
}

/// <summary>Bộ tuần tự hoá sinh sẵn (NativeAOT).</summary>
[JsonSourceGenerationOptions(WriteIndented = false)]
/// <summary>Thân phản hồi /healthz, /readyz: <c>{"status": "ok" | "ready" | "not_ready"}</c>.</summary>
/// <param name="Status">Trạng thái.</param>
public sealed record HealthStatusDto([property: JsonPropertyName("status")] string Status);

[JsonSerializable(typeof(IssuePricePeriodRequest))]
[JsonSerializable(typeof(DataEnvelope<IssuedPeriodDto>))]
[JsonSerializable(typeof(DataMetaEnvelope<LandPriceDto, LandPriceMetaDto>))]
[JsonSerializable(typeof(DataMetaEnvelope<IReadOnlyList<LandPriceZoneDto>, ZoneListMetaDto>))]
[JsonSerializable(typeof(DataMetaEnvelope<IReadOnlyList<ComparedZoneDto>, CompareMetaDto>))]
[JsonSerializable(typeof(DataMetaEnvelope<ParcelLandPriceDto, LandPriceMetaDto>))]
[JsonSerializable(typeof(PageEnvelope<PeriodDto>))]
[JsonSerializable(typeof(PageEnvelope<KCoefficientDto>))]
[JsonSerializable(typeof(DataEnvelope<KCoefficientDto>))]
[JsonSerializable(typeof(ErrorResponse))]
[JsonSerializable(typeof(HealthStatusDto))]
public sealed partial class PricingJsonContext : JsonSerializerContext;
