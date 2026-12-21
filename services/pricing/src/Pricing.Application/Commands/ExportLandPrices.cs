using System.Globalization;
using Gddd.Errors;
using Gddd.Pricing.Application.Queries;
using Gddd.Pricing.Domain;
using Gddd.Time;

namespace Gddd.Pricing.Application.Commands;

/// <summary>Kết quả xuất bảng giá đất: tệp XLSX và tên tệp.</summary>
/// <param name="Content">Nội dung tệp XLSX.</param>
/// <param name="FileName">Tên tệp tải về.</param>
public sealed record LandPriceExportFile(byte[] Content, string FileName);

/// <summary>
/// Xuất bảng giá đất toàn thành phố dạng XLSX cho kỳ có hiệu lực tại ngày hiện tại (giờ Việt Nam):
/// mọi vùng đang hoạt động và mọi dòng giá của kỳ; hệ số K lấy theo đúng ngày hiệu lực, thiếu thì để trống
/// (không bịa hệ số 1 — docs/04 mục 3.10).
/// </summary>
public sealed class ExportLandPricesHandler(IPricingReadStore store, PricingOptions options, TimeProvider timeProvider)
{
    /// <summary>Mã loại nội dung tệp tải về.</summary>
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>Tên tệp tải về.</summary>
    public const string FileName = "bang-gia-dat.xlsx";

    /// <summary>Thực hiện xuất bảng giá.</summary>
    public async Task<LandPriceExportFile> HandleAsync(CancellationToken cancellationToken)
    {
        var day = PriceLookupSupport.Today(timeProvider);
        var period = await PriceLookupSupport.SelectPeriodAsync(store, null, day, cancellationToken).ConfigureAwait(false);
        var rows = await store.ListExportRowsAsync(period.PeriodId, cancellationToken).ConfigureAwait(false);
        var coefficients = await store.ListAllKCoefficientsAsync(cancellationToken).ConfigureAwait(false);
        var table = new List<IReadOnlyList<string?>>(rows.Count);
        foreach (var item in rows)
        {
            var row = item.Row;
            var zone = item.Zone;
            string? kText = null;
            string? afterText = null;
            try
            {
                var k = KCoefficient.SelectFor(coefficients, row.LandTypeCode, zone.AdminUnitCode, day);
                if (k is not null)
                {
                    kText = ReferencePriceResult.FormatCoefficient(k.Coefficient);
                    try
                    {
                        afterText = ReferencePriceCalculator.PriceAfterK(row.Price, k.Coefficient, options.RoundingPolicy)
                            .Dong.ToString(CultureInfo.InvariantCulture);
                    }
                    catch (PricingRuleException)
                    {
                        // Chưa có quy tắc làm tròn phù hợp (CC-105): để trống giá sau K, không bịa số.
                    }
                }
            }
            catch (PricingRuleException)
            {
                // Hệ số K mơ hồ: để trống, không tự chọn.
            }

            table.Add(
            [
                period.PeriodName,
                period.ValidFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                period.LegalBasis,
                zone.ZoneCode,
                zone.Name,
                zone.AdminUnitCode,
                zone.StreetName,
                zone.SegmentDesc,
                row.LandTypeCode,
                LandPricePositions.ToText(row.Position),
                row.PositionDesc,
                row.PricePerM2.ToString(CultureInfo.InvariantCulture),
                kText,
                afterText,
            ]);
        }

        var columns = new[]
        {
            "Tên kỳ", "Hiệu lực từ", "Căn cứ pháp lý", "Mã vùng", "Tên vùng", "Mã phường/xã", "Tên đường", "Đoạn đường",
            "Mã loại đất", "Vị trí", "Mô tả vị trí", "Giá bảng (đồng/m²)", "Hệ số K", "Giá sau K (đồng/m²)",
        };
        return new LandPriceExportFile(PriceTableXlsx.Write(columns, table), FileName);
    }
}
