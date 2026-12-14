using System.Globalization;
using System.Text.Json.Nodes;
using Gddd.Time;

namespace Gddd.Reporting.Application;

/// <summary>Dựng thân phản hồi JSON theo tên trường snake_case của contracts/openapi/reporting-service.openapi.yaml.</summary>
internal static class Json
{
    public static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static JsonNode? Date(DateOnly? value) => value is { } v ? JsonValue.Create(Date(v)) : null;

    /// <summary>Mốc thời gian RFC 3339 kèm múi giờ hiển thị Asia/Ho_Chi_Minh.</summary>
    public static JsonNode? Time(DateTimeOffset? value) => value is { } v ? JsonValue.Create(VietnamTime.ToDisplayRfc3339(v)) : null;

    /// <summary>AdminUnitRef: name null khi kho báo cáo chưa có tên; level chỉ có mặt khi biết.</summary>
    public static JsonObject AdminUnitRef(string code, DimensionRef? unit, LegacyProvinceNameOptions names)
    {
        var result = new JsonObject
        {
            ["code"] = code,
            ["name"] = unit?.Name,
            ["legacy_province_code"] = unit?.LegacyProvinceCode,
            ["legacy_province_name"] = names.Find(unit?.LegacyProvinceCode),
        };
        if (unit?.Level is { } level)
        {
            result["level"] = level;
        }

        return result;
    }

    /// <summary>
    /// Tham chiếu chi nhánh: chỉ id. Tên, mã chi nhánh nằm ở identity.registry_branch, không có trong kho báo cáo (bảng
    /// này không thuộc publication CDC); client tra theo id.
    /// </summary>
    public static JsonObject? BranchRef(Guid? id) => id is { } v ? new JsonObject { ["id"] = v.ToString("D") } : null;

    /// <summary>meta của báo cáo (ReportMeta, QT-RP2).</summary>
    public static JsonObject ReportMeta(DateTimeOffset aggregatedAt, DateOnly? from, DateOnly? to, bool scopeFiltered) => new()
    {
        ["aggregated_at"] = Time(aggregatedAt),
        ["period_from"] = Date(from),
        ["period_to"] = Date(to),
        ["scope_filtered"] = scopeFiltered,
    };

    public static JsonObject PageMeta(PageRequest page, long totalItems) => new()
    {
        ["page"] = page.Page,
        ["page_size"] = page.PageSize,
        ["total_items"] = totalItems,
        ["total_pages"] = page.TotalPages(totalItems),
    };

    public static JsonObject Envelope(JsonNode data, JsonObject? meta = null)
    {
        var result = new JsonObject { ["data"] = data };
        if (meta is not null)
        {
            result["meta"] = meta;
        }

        return result;
    }

    public static string Month(DateTimeOffset value) => VietnamTime.ToDisplay(value).ToString("yyyy-MM", CultureInfo.InvariantCulture);
}
