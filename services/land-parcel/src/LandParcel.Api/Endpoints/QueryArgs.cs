using System.Globalization;
using Gddd.Errors;
using LandParcel.Application;

namespace LandParcel.Api.Endpoints;

/// <summary>
/// Đọc tham số truy vấn dạng chuỗi rồi kiểm ở đây để lỗi trả đúng VALIDATION_FAILED kèm tên trường
/// (docs/04 mục 1.5), thay vì lỗi ràng buộc mặc định của ASP.NET Core.
/// </summary>
internal static class QueryArgs
{
    public static int? Int(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? n
            : throw Invalid(field);
    }

    public static long? Long(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? n
            : throw Invalid(field);
    }

    public static double? Double(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)
            ? n
            : throw Invalid(field);
    }

    public static DateOnly? Date(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : throw Invalid(field);
    }

    public static PageRequest Page(string? page, string? pageSize) =>
        PageRequest.Create(Int(page, "page"), Int(pageSize, "page_size"));

    private static GdddException Invalid(string field) =>
        new(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, "invalid_format")]);
}
