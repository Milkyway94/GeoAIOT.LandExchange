using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Errors;
using LandParcel.Domain;

namespace LandParcel.Application;

/// <summary>Thân POST /admin/restrictions dạng chuỗi (multipart hoặc JSON), chưa kiểm kiểu.</summary>
public sealed record CreateRestrictionRequest
{
    /// <summary>parcel_code.</summary>
    public string? ParcelCode { get; init; }

    /// <summary>document_no.</summary>
    public string? DocumentNo { get; init; }

    /// <summary>restriction_type.</summary>
    public string? RestrictionType { get; init; }

    /// <summary>issuing_authority.</summary>
    public string? IssuingAuthority { get; init; }

    /// <summary>issued_date (yyyy-MM-dd).</summary>
    public string? IssuedDate { get; init; }

    /// <summary>effective_from (yyyy-MM-dd).</summary>
    public string? EffectiveFrom { get; init; }

    /// <summary>effective_to (yyyy-MM-dd).</summary>
    public string? EffectiveTo { get; init; }

    /// <summary>effective_to_note.</summary>
    public string? EffectiveToNote { get; init; }

    /// <summary>impact.</summary>
    public string? Impact { get; init; }

    /// <summary>affected_area_m2.</summary>
    public string? AffectedAreaM2 { get; init; }

    /// <summary>affects_condition.</summary>
    public IReadOnlyList<string> AffectsCondition { get; init; } = [];

    /// <summary>source.</summary>
    public string? Source { get; init; }
}

/// <summary>Bản scan văn bản giấy (scanned_file).</summary>
/// <param name="FileName">Tên tệp gốc.</param>
/// <param name="ContentType">Kiểu nội dung.</param>
/// <param name="Content">Nội dung.</param>
public sealed record ScanUpload(string FileName, string ContentType, ReadOnlyMemory<byte> Content)
{
    /// <summary>sha256 hex chữ thường của nội dung.</summary>
    public string Sha256Hex() => Convert.ToHexStringLower(SHA256.HashData(Content.Span));
}

/// <summary>Chữ ký số trên phiếu quyết định (common.yaml Signature).</summary>
/// <param name="SignatureId">signature_id.</param>
/// <param name="CertificateSerial">certificate_serial.</param>
/// <param name="SignedAt">signed_at.</param>
public sealed record SignatureInput(string? SignatureId, string? CertificateSerial, DateTimeOffset? SignedAt);

/// <summary>
/// Nơi lưu bản scan văn bản ngăn chặn nhập tay (BR-036). Trả khoá lưu (scanned_document_key).
/// CẦN CHỐT: T2.7-SCAN-STORAGE — hợp đồng chưa có đường nào để land-parcel-service gửi bản scan cho
/// document-service (chủ kho tệp); tạm ghi thẳng vào kho đối tượng MinIO của sàn.
/// </summary>
public interface IRestrictionScanStore
{
    /// <summary>Lưu <paramref name="file"/> dưới khoá <paramref name="key"/>.</summary>
    Task PutAsync(string key, ScanUpload file, CancellationToken cancellationToken);
}

/// <summary>Đọc kiểu cho đầu vào của văn bản ngăn chặn; sai thì VALIDATION_FAILED kèm tên trường.</summary>
public static class RestrictionInput
{
    // Trường chỉ đọc của ParcelRestriction: thân PATCH dùng lược đồ ParcelRestriction nên có thể gửi lại
    // nguyên đối tượng; các trường này bị bỏ qua, không sửa được qua PATCH.
    private static readonly HashSet<string> ReadOnlyFields = new(StringComparer.Ordinal)
    {
        "id", "parcel", "source", "entered_by", "released_by", "released_at", "release_note", "last_checked_at", "version",
    };

    /// <summary>Đọc thân POST.</summary>
    public static ManualRestrictionInput ParseCreate(CreateRestrictionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new List<ErrorDetail>();
        var type = Enum<RestrictionType>(request.RestrictionType, "restriction_type", errors, required: true);
        var impact = Enum<RestrictionImpact>(request.Impact, "impact", errors, required: true);
        var source = Enum<RestrictionSource>(request.Source, "source", errors, required: true);
        var from = Date(request.EffectiveFrom, "effective_from", errors, required: true);
        var to = Date(request.EffectiveTo, "effective_to", errors, required: false);
        var issued = Date(request.IssuedDate, "issued_date", errors, required: false);
        var area = Decimal(request.AffectedAreaM2, "affected_area_m2", errors);
        var conditions = Conditions(request.AffectsCondition, errors);
        if (string.IsNullOrWhiteSpace(request.ParcelCode))
        {
            errors.Add(new ErrorDetail("parcel_code", "required"));
        }

        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        return new ManualRestrictionInput(
            request.DocumentNo ?? string.Empty, type!.Value, request.IssuingAuthority ?? string.Empty, issued, from!.Value, to,
            request.EffectiveToNote, impact!.Value, area, conditions, source!.Value);
    }

    /// <summary>
    /// Đọc thân PATCH (lược đồ ParcelRestriction, cho phép một phần). Trả thay đổi nội dung và trạng thái
    /// muốn đặt (chỉ nhận "active" để xác nhận mục pending_review vẫn hiệu lực).
    /// </summary>
    public static (RestrictionEdit Edit, RestrictionStatus? Status) ParsePatch(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var errors = new List<ErrorDetail>();
        var edit = new RestrictionEdit();
        RestrictionStatus? status = null;
        foreach (var (name, node) in body)
        {
            if (ReadOnlyFields.Contains(name))
            {
                continue;
            }

            switch (name)
            {
                case "document_no":
                    edit = edit with { DocumentNo = PatchValue.Of(Text(node, name, errors) ?? string.Empty) };
                    break;
                case "issuing_authority":
                    edit = edit with { IssuingAuthority = PatchValue.Of(Text(node, name, errors) ?? string.Empty) };
                    break;
                case "restriction_type":
                    edit = Enum<RestrictionType>(Text(node, name, errors), name, errors, required: true) is { } t
                        ? edit with { RestrictionType = PatchValue.Of(t) }
                        : edit;
                    break;
                case "issued_date":
                    edit = edit with { IssuedDate = PatchValue.Of(Date(Text(node, name, errors), name, errors, required: false)) };
                    break;
                case "effective_from":
                    edit = Date(Text(node, name, errors), name, errors, required: true) is { } f
                        ? edit with { EffectiveFrom = PatchValue.Of(f) }
                        : edit;
                    break;
                case "effective_to":
                    edit = edit with { EffectiveTo = PatchValue.Of(Date(Text(node, name, errors), name, errors, required: false)) };
                    break;
                case "effective_to_note":
                    edit = edit with { EffectiveToNote = PatchValue.Of(Text(node, name, errors)) };
                    break;
                case "impact":
                    edit = Enum<RestrictionImpact>(Text(node, name, errors), name, errors, required: true) is { } i
                        ? edit with { Impact = PatchValue.Of(i) }
                        : edit;
                    break;
                case "affected_area_m2":
                    edit = edit with { AffectedAreaM2 = PatchValue.Of(Number(node, name, errors)) };
                    break;
                case "affects_condition":
                    edit = edit with { AffectsCondition = PatchValue.Of<IReadOnlyList<VerificationConditionCode>>(Conditions(Strings(node, name, errors), errors)) };
                    break;
                case "status":
                    status = Enum<RestrictionStatus>(Text(node, name, errors), name, errors, required: true);
                    break;
                default:
                    errors.Add(new ErrorDetail(name, "unknown_field"));
                    break;
            }
        }

        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        return (edit, status);
    }

    /// <summary>Đọc chữ ký số; thiếu thì AUTH_SIGNATURE_REQUIRED.</summary>
    public static SignatureInput RequireSignature(SignatureInput? signature)
    {
        if (signature is null || string.IsNullOrWhiteSpace(signature.SignatureId) || string.IsNullOrWhiteSpace(signature.CertificateSerial))
        {
            throw new GdddException(ErrorCodes.AuthSignatureRequired);
        }

        return signature;
    }

    private static TEnum? Enum<TEnum>(string? text, string field, List<ErrorDetail> errors, bool required)
        where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            if (required)
            {
                errors.Add(new ErrorDetail(field, "required"));
            }

            return null;
        }

        if (EnumText.TryParse<TEnum>(text.Trim(), out var value))
        {
            return value;
        }

        errors.Add(new ErrorDetail(field, "unknown_value"));
        return null;
    }

    private static DateOnly? Date(string? text, string field, List<ErrorDetail> errors, bool required)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            if (required)
            {
                errors.Add(new ErrorDetail(field, "required"));
            }

            return null;
        }

        if (DateOnly.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
        {
            return d;
        }

        errors.Add(new ErrorDetail(field, "invalid_format"));
        return null;
    }

    private static decimal? Decimal(string? text, string field, List<ErrorDetail> errors)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var d))
        {
            return d;
        }

        errors.Add(new ErrorDetail(field, "invalid_format"));
        return null;
    }

    private static List<VerificationConditionCode> Conditions(IEnumerable<string> values, List<ErrorDetail> errors)
    {
        var result = new List<VerificationConditionCode>();
        foreach (var text in values)
        {
            if (EnumText.TryParse<VerificationConditionCode>(text.Trim(), out var code))
            {
                result.Add(code);
            }
            else
            {
                errors.Add(new ErrorDetail("affects_condition", "unknown_value"));
            }
        }

        return result;
    }

    private static string? Text(JsonNode? node, string field, List<ErrorDetail> errors)
    {
        if (node is null)
        {
            return null;
        }

        if (node is JsonValue v && v.GetValueKind() == JsonValueKind.String)
        {
            return v.GetValue<string>();
        }

        errors.Add(new ErrorDetail(field, "must_be_string"));
        return null;
    }

    private static decimal? Number(JsonNode? node, string field, List<ErrorDetail> errors)
    {
        if (node is null)
        {
            return null;
        }

        // Đọc từ văn bản số JSON: đúng cho cả nút đọc từ thân yêu cầu lẫn nút dựng trong mã (double, int).
        if (node is JsonValue v && v.GetValueKind() == JsonValueKind.Number
            && decimal.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
        {
            return d;
        }

        errors.Add(new ErrorDetail(field, "must_be_number"));
        return null;
    }

    private static List<string> Strings(JsonNode? node, string field, List<ErrorDetail> errors)
    {
        if (node is JsonArray array)
        {
            var result = new List<string>();
            foreach (var item in array)
            {
                if (Text(item, field, errors) is { } text)
                {
                    result.Add(text);
                }
            }

            return result;
        }

        errors.Add(new ErrorDetail(field, "must_be_array"));
        return [];
    }
}

/// <summary>Mã định danh suy ra tất định từ một chuỗi (UUID dạng 8, sha256).</summary>
public static class DeterministicIds
{
    /// <summary>UUID phiên bản 8 (RFC 9562) từ sha256 của <paramref name="name"/>.</summary>
    public static Guid From(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(name)).AsSpan(0, 16).ToArray();
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80); // phiên bản 8
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // biến thể RFC
        return new Guid(bytes, bigEndian: true);
    }
}
