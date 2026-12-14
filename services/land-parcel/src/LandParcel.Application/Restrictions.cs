using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Gddd.Time;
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
/// Nơi lưu bản scan văn bản ngăn chặn nhập tay (BR-036). Cài đặt chính gọi <c>DocumentService.StoreRestrictionScan</c>
/// (gRPC, task T2.C2): document-service là chủ kho tệp, land-parcel-service không ghi thẳng kho đối tượng.
/// </summary>
public interface IRestrictionScanStore
{
    /// <summary>Lưu bản scan của văn bản <paramref name="restrictionId"/>; trả khoá lưu (scanned_document_key).</summary>
    Task<string> StoreAsync(Guid restrictionId, Guid parcelId, ScanUpload file, Guid enteredByOfficerId, CancellationToken cancellationToken);
}

/// <summary>Kết quả kiểm một chữ ký số cá nhân của cán bộ.</summary>
/// <param name="Valid">Hợp lệ.</param>
/// <param name="FailureReason">Lý do khi không hợp lệ.</param>
/// <param name="SignedAt">Thời điểm ký.</param>
public sealed record SignatureVerification(bool Valid, string? FailureReason, DateTimeOffset? SignedAt);

/// <summary>
/// Kiểm chữ ký số qua <c>DocumentService.VerifySignature</c> (gRPC, docs/04 QT-R7). Gửi cả mã băm
/// (<c>signed_digest</c>) lẫn đối tượng được ký (<c>signed_object</c>) để document-service tự tuần tự hoá, băm,
/// so và lưu chuỗi JCS (docs/09 mục 9.4a dòng "Ai băm", task T2.C5). Không kiểm được (dịch vụ không phản hồi,
/// chưa kiểm được thu hồi) thì ném INTEGRATION_UNAVAILABLE: thao tác không chạy.
/// </summary>
public interface ISignatureVerifier
{
    /// <summary>Kiểm chữ ký <paramref name="signatureId"/> của cán bộ <paramref name="officerId"/> trên <paramref name="signedAction"/>.</summary>
    Task<SignatureVerification> VerifyAsync(
        string signatureId, string certificateSerial, Guid officerId, SignedActionDigest signedAction, CancellationToken cancellationToken);
}

/// <summary>Đọc kiểu cho đầu vào của văn bản ngăn chặn; sai thì VALIDATION_FAILED kèm tên trường.</summary>
public static class RestrictionInput
{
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
    /// Đọc thân PATCH theo RestrictionUpdateRequest (contracts/openapi, task T2.C2): ít nhất một trường, không
    /// nhận trường ngoài lược đồ; status chỉ nhận "active" để xác nhận mục pending_review vẫn hiệu lực.
    /// </summary>
    public static (RestrictionEdit Edit, RestrictionStatus? Status) ParsePatch(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var errors = new List<ErrorDetail>();
        var edit = new RestrictionEdit();
        RestrictionStatus? status = null;
        if (body.Count == 0)
        {
            errors.Add(new ErrorDetail("body", "min_properties_1"));
        }

        foreach (var (name, node) in body)
        {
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
                    // Task T2.C3: number|null, minimum 0, multipleOf 0.01. Bắt buộc khác null khi impact (sau khi áp
                    // thân) là partial_limit: kiểm ở tầng miền. Mốc so diện tích thửa: CẦN CHỐT: CC-165.
                    edit = edit with { AffectedAreaM2 = PatchValue.Of(Area(node, name, errors)) };
                    break;
                case "affects_condition":
                    // Task T2.C3: thay toàn bộ danh sách; minItems 1, uniqueItems kiểm ở tầng miền.
                    edit = ConditionList(node, name, errors) is { } list
                        ? edit with { AffectsCondition = PatchValue.Of<IReadOnlyList<VerificationConditionCode>>(list) }
                        : edit;
                    break;
                case "status":
                    // RestrictionUpdateRequest.status: const "active".
                    if (Text(node, name, errors) is { } wanted)
                    {
                        if (string.Equals(wanted, "active", StringComparison.Ordinal))
                        {
                            status = RestrictionStatus.Active;
                        }
                        else
                        {
                            errors.Add(new ErrorDetail(name, "only_active"));
                        }
                    }
                    else if (node is null)
                    {
                        errors.Add(new ErrorDetail(name, "required"));
                    }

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

    /// <summary>
    /// Đọc thân POST /admin/restrictions/{id}/release: release_note (chuỗi) và signature (common.yaml
    /// Signature). Sai kiểu thì VALIDATION_FAILED; thiếu chữ ký để <see cref="RequireSignature"/> báo.
    /// </summary>
    public static (string? ReleaseNote, SignatureInput? Signature) ParseRelease(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var errors = new List<ErrorDetail>();
        var note = Text(body["release_note"], "release_note", errors);
        SignatureInput? signature = null;
        switch (body["signature"])
        {
            case null:
                break;
            case JsonObject s:
                var signedAtText = Text(s["signed_at"], "signature.signed_at", errors);
                DateTimeOffset? signedAt = null;
                if (signedAtText is not null)
                {
                    if (DateTimeOffset.TryParse(signedAtText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at))
                    {
                        signedAt = VietnamTime.ToStorage(at);
                    }
                    else
                    {
                        errors.Add(new ErrorDetail("signature.signed_at", "invalid_format"));
                    }
                }

                signature = new SignatureInput(
                    Text(s["signature_id"], "signature.signature_id", errors),
                    Text(s["certificate_serial"], "signature.certificate_serial", errors),
                    signedAt);
                break;
            default:
                errors.Add(new ErrorDetail("signature", "must_be_object"));
                break;
        }

        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }

        return (note, signature);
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

    private static decimal? Area(JsonNode? node, string field, List<ErrorDetail> errors)
    {
        if (node is null)
        {
            return null;
        }

        // Đọc từ văn bản JSON của số: đúng với cả giá trị phân tích từ thân yêu cầu lẫn giá trị dựng sẵn.
        if (node is not JsonValue v || v.GetValueKind() != JsonValueKind.Number
            || !decimal.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            errors.Add(new ErrorDetail(field, "must_be_number"));
            return null;
        }

        if (value < 0)
        {
            errors.Add(new ErrorDetail(field, "minimum_0"));
            return null;
        }

        if (decimal.Round(value, 2) != value)
        {
            errors.Add(new ErrorDetail(field, "multiple_of_0_01"));
            return null;
        }

        return value;
    }

    private static List<VerificationConditionCode>? ConditionList(JsonNode? node, string field, List<ErrorDetail> errors)
    {
        if (node is not JsonArray array)
        {
            errors.Add(new ErrorDetail(field, "must_be_array"));
            return null;
        }

        var texts = new List<string>();
        foreach (var item in array)
        {
            if (item is JsonValue v && v.GetValueKind() == JsonValueKind.String)
            {
                texts.Add(v.GetValue<string>());
            }
            else
            {
                errors.Add(new ErrorDetail(field, "must_be_string"));
                return null;
            }
        }

        return Conditions(texts, errors);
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
