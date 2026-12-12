using Gddd.Errors;

namespace LandParcel.Application;

/// <summary>Phân trang theo trang (common.yaml Page, PageSize).</summary>
public readonly record struct PageRequest(int Page, int PageSize)
{
    /// <summary>Cỡ trang mặc định.</summary>
    public const int DefaultPageSize = 20;

    /// <summary>Cỡ trang tối đa.</summary>
    public const int MaxPageSize = 100;

    /// <summary>Kiểm và dựng; sai thì VALIDATION_FAILED.</summary>
    public static PageRequest Create(int? page, int? pageSize)
    {
        var p = page ?? 1;
        var s = pageSize ?? DefaultPageSize;
        if (p < 1)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("page", "must_be_at_least_1")]);
        }

        if (s is < 1 or > MaxPageSize)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("page_size", "must_be_between_1_and_100")]);
        }

        return new PageRequest(p, s);
    }

    /// <summary>Số dòng bỏ qua.</summary>
    public int Skip => (Page - 1) * PageSize;

    /// <summary>Meta của trang.</summary>
    public PageMetaDto Meta(int totalItems, string? sort = null, bool? scopeFiltered = null) =>
        new(Page, PageSize, totalItems, totalItems == 0 ? 0 : (int)Math.Ceiling(totalItems / (double)PageSize), sort, scopeFiltered);
}

/// <summary>Kiểm giá trị đầu vào chung.</summary>
public static class Input
{
    /// <summary>Đọc danh sách giá trị enum; giá trị lạ thì VALIDATION_FAILED.</summary>
    public static IReadOnlyList<TEnum> Enums<TEnum>(IEnumerable<string>? values, string field)
        where TEnum : struct, Enum
    {
        var result = new List<TEnum>();
        foreach (var text in values ?? [])
        {
            if (!EnumText.TryParse<TEnum>(text, out var value))
            {
                throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, "unknown_value")]);
            }

            result.Add(value);
        }

        return result;
    }

    /// <summary>Tách chuỗi dạng a,b,c (style form, explode false).</summary>
    public static IReadOnlyList<string> Csv(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
