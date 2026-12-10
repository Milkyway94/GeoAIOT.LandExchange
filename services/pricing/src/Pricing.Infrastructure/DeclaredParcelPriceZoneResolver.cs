using Gddd.Pricing.Application;
using Gddd.Pricing.Domain;
using Microsoft.Extensions.Options;

namespace Gddd.Pricing.Infrastructure;

/// <summary>Một khai báo tường minh: thửa nào thuộc vùng giá trị nào, vị trí nào.</summary>
public sealed class ParcelZoneDeclaration
{
    /// <summary>shared.land_parcel.id.</summary>
    public Guid ParcelId { get; set; }

    /// <summary>Kỳ áp dụng khai báo; bỏ trống là mọi kỳ có vùng cùng mã.</summary>
    public Guid? PeriodId { get; set; }

    /// <summary>land_price_zone.zone_code.</summary>
    public string ZoneCode { get; set; } = string.Empty;

    /// <summary>Giá trị enum land_price_position, ví dụ position_1.</summary>
    public string PositionCode { get; set; } = string.Empty;
}

/// <summary>Cấu hình của <see cref="DeclaredParcelPriceZoneResolver"/> (mục <c>Pricing:ZoneDeclarations</c>).</summary>
public sealed class ParcelZoneDeclarationOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Pricing:ZoneDeclarations";

    /// <summary>Danh sách khai báo. Mặc định rỗng: mọi thửa chưa xác định được vùng.</summary>
    public IList<ParcelZoneDeclaration> Items { get; } = [];
}

/// <summary>
/// Hiện thực mặc định của <see cref="IParcelPriceZoneResolver"/>: chỉ đọc khai báo tường minh do người có
/// thẩm quyền nhập, không suy đoán vùng hay vị trí từ hình học, tên đường hay địa chỉ.
/// CẦN CHỐT: CC-104 (T0.5-PRICE-POSITION) — quy tắc và nguồn dữ liệu xác định vùng giá trị, vị trí của một
/// thửa chưa chốt; lược đồ chưa có cột hay bảng nối thửa với vùng. Khi chốt, thay hiện thực này (đăng ký
/// DI), không sửa truy vấn giá tham chiếu. Khai báo nằm trong cấu hình vì lược đồ pricing chưa có bảng.
/// </summary>
public sealed class DeclaredParcelPriceZoneResolver(IOptionsMonitor<ParcelZoneDeclarationOptions> options) : IParcelPriceZoneResolver
{
    /// <inheritdoc />
    public ValueTask<ParcelZoneAssignment?> ResolveAsync(ParcelSnapshot parcel, Guid periodId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(parcel);
        var matches = options.CurrentValue.Items
            .Where(d => d.ParcelId == parcel.Id && (d.PeriodId is null || d.PeriodId == periodId))
            .ToList();

        // Khai báo riêng cho kỳ ưu tiên hơn khai báo chung. Mâu thuẫn hoặc sai enum thì coi như chưa xác định.
        var specific = matches.Where(d => d.PeriodId == periodId).ToList();
        var chosen = specific.Count > 0 ? specific : matches;
        if (chosen.Count != 1
            || string.IsNullOrWhiteSpace(chosen[0].ZoneCode)
            || !LandPricePositions.TryParse(chosen[0].PositionCode, out var position))
        {
            return ValueTask.FromResult<ParcelZoneAssignment?>(null);
        }

        return ValueTask.FromResult<ParcelZoneAssignment?>(new ParcelZoneAssignment(chosen[0].ZoneCode.Trim(), position));
    }
}
