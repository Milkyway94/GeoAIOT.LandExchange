using System.Text.Json;
using LandParcel.Domain;

namespace LandParcel.Application;

/// <summary>Đổi enum miền sang chuỗi giá trị enum Postgres.</summary>
public static class EnumText
{
    /// <summary>Tên giá trị snake_case, ví dụ NotDigitized thành not_digitized.</summary>
    public static string Of<TEnum>(TEnum value)
        where TEnum : struct, Enum => JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    /// <summary>Giá trị enum sync_error_code (tiền tố e_).</summary>
    public static string Of(SyncErrorCode value) => "e_" + JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    /// <summary>Đọc chuỗi giá trị Postgres; false nếu không thuộc enum.</summary>
    public static bool TryParse<TEnum>(string? text, out TEnum value)
        where TEnum : struct, Enum
    {
        foreach (var candidate in Enum.GetValues<TEnum>())
        {
            if (string.Equals(Of(candidate), text, StringComparison.Ordinal))
            {
                value = candidate;
                return true;
            }
        }

        value = default;
        return false;
    }
}

/// <summary>
/// Ảnh chụp danh mục công khai: đơn vị hành chính (cả lịch sử), ánh xạ, loại đất. Danh mục không phải
/// dữ liệu nghiệp vụ có phạm vi; đọc ngoài phiên công khai (vai trò gddd_public_read không đọc được
/// bảng danh mục).
/// </summary>
public sealed class CatalogSnapshot
{
    /// <summary>Dựng ảnh chụp.</summary>
    public CatalogSnapshot(IEnumerable<AdminUnit> units, IEnumerable<AdminUnitMapping> mappings, IEnumerable<LandType> landTypes)
    {
        Units = units.ToDictionary(u => u.Code, StringComparer.Ordinal);
        Mappings = [.. mappings];
        LandTypes = landTypes.ToDictionary(t => t.Code, StringComparer.Ordinal);
    }

    /// <summary>Đơn vị theo mã.</summary>
    public IReadOnlyDictionary<string, AdminUnit> Units { get; }

    /// <summary>Mọi dòng ánh xạ.</summary>
    public IReadOnlyList<AdminUnitMapping> Mappings { get; }

    /// <summary>Loại đất theo mã.</summary>
    public IReadOnlyDictionary<string, LandType> LandTypes { get; }

    /// <summary>AdminUnitRef của một mã; null nếu không có.</summary>
    public AdminUnitRefDto? UnitRef(string? code) =>
        code is not null && Units.TryGetValue(code, out var u)
            ? new AdminUnitRefDto(u.Code, u.Name, EnumText.Of(u.Level), u.LegacyProvinceCode)
            : null;

    /// <summary>LandTypeRef của một mã; null nếu không có.</summary>
    public LandTypeRefDto? LandTypeRef(string? code) =>
        code is not null && LandTypes.TryGetValue(code, out var t) ? new LandTypeRefDto(t.Code, t.Name) : null;

    /// <summary>Tên các đơn vị cũ đã sáp nhập (trực tiếp hoặc qua chuỗi) vào <paramref name="currentCode"/>.</summary>
    public IReadOnlyList<string> LegacyNamesOf(string currentCode)
    {
        var names = new List<string>();
        var visited = new HashSet<string>(StringComparer.Ordinal) { currentCode };
        var queue = new Queue<string>([currentCode]);
        while (queue.Count > 0 && visited.Count <= 256)
        {
            var code = queue.Dequeue();
            var predecessors = Mappings.Where(m => m.NewUnitCode == code).Select(m => m.OldUnitCode)
                .Concat(Units.Values.Where(u => u.Code == code && u.PreviousCode is not null).Select(u => u.PreviousCode!));
            foreach (var old in predecessors)
            {
                if (visited.Add(old) && Units.TryGetValue(old, out var unit))
                {
                    names.Add(unit.Name);
                    queue.Enqueue(old);
                }
            }
        }

        return names;
    }
}

/// <summary>Nguồn ảnh chụp danh mục (có bộ nhớ đệm ngắn hạn).</summary>
public interface ICatalogProvider
{
    /// <summary>Ảnh chụp hiện hành.</summary>
    Task<CatalogSnapshot> GetAsync(CancellationToken cancellationToken);

    /// <summary>Bỏ bộ nhớ đệm sau khi danh mục đổi.</summary>
    void Invalidate();
}
