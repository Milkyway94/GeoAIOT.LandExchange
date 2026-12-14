using System.Globalization;
using System.Text;
using Gddd.Errors;

namespace Gddd.Document.Domain;

/// <summary>Kiểu nội dung nhận diện theo chữ ký đầu tệp (magic bytes), không tin tên tệp hay Content-Type.</summary>
public static class FileContentSniffer
{
    /// <summary>application/pdf.</summary>
    public const string Pdf = "application/pdf";

    /// <summary>image/jpeg.</summary>
    public const string Jpeg = "image/jpeg";

    /// <summary>image/png.</summary>
    public const string Png = "image/png";

    /// <summary>Số byte đầu cần đọc để nhận diện.</summary>
    public const int HeaderLength = 8;

    private static readonly byte[] PdfMagic = "%PDF-"u8.ToArray();
    private static readonly byte[] JpegMagic = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] PngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Kiểu nội dung của tệp; null khi không thuộc kiểu nào sàn nhận.</summary>
    public static string? Detect(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith(PdfMagic))
        {
            return Pdf;
        }

        if (header.StartsWith(PngMagic))
        {
            return Png;
        }

        return header.StartsWith(JpegMagic) ? Jpeg : null;
    }
}

/// <summary>
/// Chặn loại giấy tờ nhân thân (CLAUDE.md ràng buộc 8, QT-C13): căn cước, chứng minh nhân dân, hộ khẩu,
/// hộ chiếu lấy từ VNeID, công dân không nộp. Danh mục db/document không có các loại này; bộ chặn là lớp
/// phòng vệ thứ hai nếu danh mục bị thêm nhầm.
/// </summary>
public static class IdentityDocumentGuard
{
    // So khớp trên mã và tên đã bỏ dấu, chữ thường. Danh sách là đề xuất của service, không phải danh mục pháp lý.
    private static readonly string[] Markers =
    [
        "can cuoc", "cccd", "cmnd", "chung minh nhan dan", "ho khau", "so ho khau", "ho chieu",
        "dinh danh ca nhan", "national_id", "citizen_id_card", "identity_card", "id_card", "passport",
        "household_registration", "residence_book",
    ];

    // Chữ thường có dấu tiếng Việt và chữ gốc tương ứng (cùng vị trí).
    private const string VietnameseMarked = "àáảãạăằắẳẵặâầấẩẫậèéẻẽẹêềếểễệìíỉĩịòóỏõọôồốổỗộơờớởỡợùúủũụưừứửữựỳýỷỹỵđ";
    private const string VietnameseBase = "aaaaaaaaaaaaaaaaaeeeeeeeeeeeiiiiiooooooooooooooooouuuuuuuuuuuyyyyyd";

    /// <summary>Loại giấy tờ có phải giấy tờ nhân thân không.</summary>
    public static bool IsIdentityDocument(string code, string name)
    {
        var text = Fold(code) + " " + Fold(name);
        return Markers.Any(m => text.Contains(m, StringComparison.Ordinal));
    }

    /// <summary>Bỏ dấu tiếng Việt, chữ thường, giữ chữ, số, gạch dưới; ký tự khác thành dấu cách.</summary>
    public static string Fold(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        // Bảng tra thay cho string.Normalize: service chạy InvariantGlobalization, không có ICU để tách dấu.
        var builder = new StringBuilder(value.Length);
        foreach (var raw in value)
        {
            var lower = char.ToLowerInvariant(raw);
            var index = VietnameseMarked.IndexOf(lower, StringComparison.Ordinal);
            var c = index >= 0 ? VietnameseBase[index] : lower;
            builder.Append(char.IsAsciiLetterOrDigit(c) || c == '_' ? c : ' ');
        }

        return builder.ToString();
    }
}

/// <summary>Quy tắc nhận tệp theo danh mục loại giấy tờ (docs/04 mục 3.5: kích thước, kiểu tệp).</summary>
public static class UploadPolicy
{
    /// <summary>Mã vấn đề: tệp rỗng.</summary>
    public const string IssueEmpty = "file_empty";

    /// <summary>Mã vấn đề: vượt max_file_size_mb.</summary>
    public const string IssueTooLarge = "file_too_large";

    /// <summary>Mã vấn đề: kiểu tệp không thuộc allowed_mime_types hoặc không nhận diện được.</summary>
    public const string IssueMimeNotAllowed = "mime_type_not_allowed";

    /// <summary>Mã vấn đề: loại giấy tờ nhân thân, lấy từ VNeID.</summary>
    public const string IssueIdentityDocument = "identity_document_from_vneid";

    /// <summary>Mã vấn đề: loại giấy tờ không có hoặc ngừng dùng.</summary>
    public const string IssueUnknownType = "unknown_document_type";

    /// <summary>Mã vấn đề: loại giấy tờ không áp cho hình thức giao dịch của hồ sơ.</summary>
    public const string IssueNotApplicable = "document_type_not_applicable";

    /// <summary>Kiểm loại giấy tờ trước khi nhận tệp.</summary>
    public static void EnsureTypeAccepted(DocumentType? type, CaseType caseType)
    {
        if (type is null || !type.IsActive)
        {
            throw Invalid("document_type_code", IssueUnknownType);
        }

        if (IdentityDocumentGuard.IsIdentityDocument(type.Code, type.Name))
        {
            throw Invalid("document_type_code", IssueIdentityDocument,
                "Giấy tờ nhân thân lấy từ VNeID, công dân không phải nộp.");
        }

        if (!type.AppliesTo(caseType))
        {
            throw Invalid("document_type_code", IssueNotApplicable);
        }
    }

    /// <summary>Kiểm kích thước và kiểu nội dung; trả kiểu nội dung nhận diện được.</summary>
    public static string EnsureFileAccepted(DocumentType type, long sizeBytes, ReadOnlySpan<byte> header)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (sizeBytes <= 0)
        {
            throw Invalid("file", IssueEmpty);
        }

        if (sizeBytes > type.MaxFileSizeBytes)
        {
            throw Invalid("file", IssueTooLarge,
                string.Create(CultureInfo.InvariantCulture, $"Tệp vượt quá {type.MaxFileSizeMb} MB cho phép của loại giấy tờ này."));
        }

        var mime = FileContentSniffer.Detect(header);
        if (mime is null || !type.AllowedMimeTypes.Contains(mime, StringComparer.Ordinal))
        {
            throw Invalid("file", IssueMimeNotAllowed, "Kiểu tệp không được nhận cho loại giấy tờ này.");
        }

        return mime;
    }

    /// <summary>Tên tệp an toàn: chỉ phần tên, bỏ ký tự điều khiển và dấu phân cách đường dẫn, tối đa 255 ký tự.</summary>
    public static string SanitizeFileName(string? fileName, string mimeType)
    {
        var name = (fileName ?? string.Empty).Replace('\\', '/');
        var slash = name.LastIndexOf('/');
        if (slash >= 0)
        {
            name = name[(slash + 1)..];
        }

        var builder = new StringBuilder(name.Length);
        foreach (var c in name.Normalize(NormalizationForm.FormC))
        {
            if (!char.IsControl(c) && c is not ('"' or '<' or '>' or '|' or ':' or '*' or '?'))
            {
                builder.Append(c);
            }
        }

        var cleaned = builder.ToString().Trim().Trim('.');
        if (cleaned.Length == 0)
        {
            cleaned = "tep" + DefaultExtension(mimeType);
        }

        return cleaned.Length <= CaseDocument.MaxFileNameLength ? cleaned : cleaned[..CaseDocument.MaxFileNameLength];
    }

    private static string DefaultExtension(string mimeType) => mimeType switch
    {
        FileContentSniffer.Pdf => ".pdf",
        FileContentSniffer.Png => ".png",
        FileContentSniffer.Jpeg => ".jpg",
        _ => string.Empty,
    };

    private static GdddException Invalid(string field, string issue, string? message = null) =>
        new(ErrorCodes.ValidationFailed, message, [new ErrorDetail(field, issue)]);
}
