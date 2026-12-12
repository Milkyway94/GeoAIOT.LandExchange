using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Gddd.Pricing.Domain;

namespace Gddd.Pricing.Application;

/// <summary>Một vùng giá trị trong kỳ mới.</summary>
/// <param name="ZoneCode">zone_code.</param>
/// <param name="Name">name.</param>
/// <param name="AdminUnitCode">admin_unit_code.</param>
/// <param name="StreetName">street_name.</param>
/// <param name="SegmentDesc">segment_desc.</param>
public sealed record ZoneContent(string ZoneCode, string Name, string AdminUnitCode, string? StreetName, string? SegmentDesc);

/// <summary>Một dòng giá trong kỳ mới.</summary>
/// <param name="ZoneCode">Mã vùng (thuộc danh sách vùng của kỳ).</param>
/// <param name="LandTypeCode">land_type_code.</param>
/// <param name="Position">position_code.</param>
/// <param name="PositionDesc">position_desc.</param>
/// <param name="PricePerM2">price_per_m2, đồng.</param>
public sealed record PriceContent(string ZoneCode, string LandTypeCode, LandPricePosition Position, string? PositionDesc, long PricePerM2);

/// <summary>Một hệ số K áp dụng từ ngày bắt đầu của kỳ mới.</summary>
/// <param name="LandTypeCode">land_type_code.</param>
/// <param name="AdminUnitCode">admin_unit_code; null là toàn thành phố.</param>
/// <param name="Coefficient">coefficient.</param>
/// <param name="LegalBasis">legal_basis.</param>
public sealed record KContent(string LandTypeCode, string? AdminUnitCode, decimal Coefficient, string? LegalBasis);

/// <summary>Nội dung đầy đủ của một kỳ bảng giá đã kiểm hợp lệ.</summary>
/// <param name="PeriodId">period_id.</param>
/// <param name="PeriodName">period_name.</param>
/// <param name="ValidFrom">Ngày bắt đầu áp dụng.</param>
/// <param name="LegalBasis">Căn cứ ban hành.</param>
/// <param name="Zones">Vùng giá trị.</param>
/// <param name="Prices">Dòng giá.</param>
/// <param name="KCoefficients">Hệ số K ban hành cùng kỳ.</param>
public sealed record PricePeriodContent(
    Guid PeriodId,
    string PeriodName,
    DateOnly ValidFrom,
    string? LegalBasis,
    IReadOnlyList<ZoneContent> Zones,
    IReadOnlyList<PriceContent> Prices,
    IReadOnlyList<KContent> KCoefficients)
{
    /// <summary>
    /// Dấu vân tay của nội dung: sha256 của dạng chuẩn (sắp xếp, không phụ thuộc thứ tự gửi). Hai lần gửi
    /// cùng khoá idempotency được coi là cùng thân yêu cầu khi dấu vân tay bằng nhau (docs/04 mục 1.6).
    /// </summary>
    public string Fingerprint()
    {
        var builder = new StringBuilder();
        builder.Append(PeriodName).Append('\u001f').Append(ValidFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            .Append('\u001f').Append(LegalBasis).Append('\u001e');
        foreach (var z in Zones.OrderBy(z => z.ZoneCode, StringComparer.Ordinal))
        {
            builder.Append("Z\u001f").Append(z.ZoneCode).Append('\u001f').Append(z.Name).Append('\u001f').Append(z.AdminUnitCode)
                .Append('\u001f').Append(z.StreetName).Append('\u001f').Append(z.SegmentDesc).Append('\u001e');
        }

        foreach (var p in Prices.OrderBy(p => p.ZoneCode, StringComparer.Ordinal).ThenBy(p => p.LandTypeCode, StringComparer.Ordinal).ThenBy(p => p.Position))
        {
            builder.Append("P\u001f").Append(p.ZoneCode).Append('\u001f').Append(p.LandTypeCode).Append('\u001f')
                .Append(LandPricePositions.ToText(p.Position)).Append('\u001f').Append(p.PositionDesc).Append('\u001f')
                .Append(p.PricePerM2.ToString(CultureInfo.InvariantCulture)).Append('\u001e');
        }

        foreach (var k in KCoefficients.OrderBy(k => k.LandTypeCode, StringComparer.Ordinal).ThenBy(k => k.AdminUnitCode, StringComparer.Ordinal))
        {
            builder.Append("K\u001f").Append(k.LandTypeCode).Append('\u001f').Append(k.AdminUnitCode).Append('\u001f')
                .Append(ReferencePriceResult.FormatCoefficient(k.Coefficient)).Append('\u001f').Append(k.LegalBasis).Append('\u001e');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    /// <summary>
    /// Mã kỳ suy ra tất định từ khoá idempotency: gọi lại cùng khoá thì trùng mã kỳ, ràng buộc
    /// uq_land_price_zone chặn ghi lần hai ở tầng cơ sở dữ liệu. Lược đồ pricing không có bảng lưu khoá
    /// idempotency (ghi ở "Cần sửa hợp đồng" của báo cáo T1.8). UUID phiên bản 8 (RFC 9562) từ sha256.
    /// </summary>
    public static Guid PeriodIdFromIdempotencyKey(string idempotencyKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes("gddd.pricing.land_price_period:" + idempotencyKey), hash);
        var bytes = hash[..16].ToArray();
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80); // phiên bản 8
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // biến thể RFC 9562
        return new Guid(bytes, bigEndian: true);
    }
}
