using System.Text.RegularExpressions;
using Gddd.Errors;

namespace Gddd.Document.Domain;

/// <summary>
/// Loại giấy tờ (bảng document.document_type, docs/03 mục 3.9). Giấy tờ nhân thân không nằm trong
/// danh mục vì lấy từ VNeID (CLAUDE.md ràng buộc 8, QT-C13). Danh mục chỉ đọc ở task này.
/// </summary>
public sealed partial class DocumentType
{
    /// <summary>Mỗi MB là 1.048.576 byte.</summary>
    public const long BytesPerMegabyte = 1024L * 1024L;

    /// <summary>Độ dài tối đa của mã dòng danh mục thời hạn (document_type.retention_policy_code, OpenAPI 64).</summary>
    public const int MaxRetentionPolicyCodeLength = 64;

    /// <summary>Cho EF Core.</summary>
    private DocumentType()
    {
        Code = string.Empty;
        Name = string.Empty;
        AppliesToCaseTypes = [];
        AllowedMimeTypes = [];
    }

    /// <summary>Tạo loại giấy tờ (dùng trong kiểm thử và khi đọc danh mục).</summary>
    public DocumentType(
        string code,
        string name,
        IEnumerable<CaseType> appliesToCaseTypes,
        bool isRequired,
        bool requiresDigitalSignature,
        bool requiresNotarization,
        int maxFileSizeMb,
        IEnumerable<string> allowedMimeTypes,
        string? legalBasis = null,
        int sortOrder = 0,
        bool isActive = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(appliesToCaseTypes);
        ArgumentNullException.ThrowIfNull(allowedMimeTypes);
        Code = code;
        Name = name;
        AppliesToCaseTypes = [.. appliesToCaseTypes];
        IsRequired = isRequired;
        RequiresDigitalSignature = requiresDigitalSignature;
        RequiresNotarization = requiresNotarization;
        MaxFileSizeMb = maxFileSizeMb;
        AllowedMimeTypes = [.. allowedMimeTypes];
        LegalBasis = legalBasis;
        SortOrder = sortOrder;
        IsActive = isActive;
    }

    /// <summary>code.</summary>
    public string Code { get; private set; }

    /// <summary>name.</summary>
    public string Name { get; private set; }

    /// <summary>applies_to_case_types.</summary>
    public CaseType[] AppliesToCaseTypes { get; private set; }

    /// <summary>is_required.</summary>
    public bool IsRequired { get; private set; }

    /// <summary>requires_digital_signature.</summary>
    public bool RequiresDigitalSignature { get; private set; }

    /// <summary>requires_notarization.</summary>
    public bool RequiresNotarization { get; private set; }

    /// <summary>max_file_size_mb (1–100, chk_doc_type_size).</summary>
    public int MaxFileSizeMb { get; private set; }

    /// <summary>allowed_mime_types.</summary>
    public string[] AllowedMimeTypes { get; private set; }

    /// <summary>legal_basis.</summary>
    public string? LegalBasis { get; private set; }

    /// <summary>sort_order.</summary>
    public int SortOrder { get; private set; }

    /// <summary>is_active.</summary>
    public bool IsActive { get; private set; }

    /// <summary>
    /// retention_policy_code (V007, QT-RT5a): dòng danh mục thời hạn áp cho loại giấy tờ; null thì chưa gắn, tiến
    /// trình nền không lập mục đến hạn cho loại này (QT-RT6).
    /// </summary>
    public string? RetentionPolicyCode { get; private set; }

    /// <summary>version (khoá lạc quan).</summary>
    public int Version { get; private set; } = 1;

    /// <summary>Kích thước tối đa theo byte.</summary>
    public long MaxFileSizeBytes => MaxFileSizeMb * BytesPerMegabyte;

    /// <summary>
    /// Loại giấy tờ có áp cho hình thức giao dịch không. Mảng rỗng được hiểu là áp cho mọi hình thức:
    /// dữ liệu khởi tạo db/document V001 để '{}' cho Giấy chứng nhận, đơn đăng ký biến động, trích lục là
    /// giấy tờ chung của mọi hồ sơ.
    /// CẦN CHỐT: T2.5-APPLIES-EMPTY — docs/03 mục 3.9 chưa nói nghĩa của mảng rỗng. Người trả lời:
    /// Văn phòng Đăng ký đất đai (nghiệp vụ) cùng contract-owner.
    /// </summary>
    public bool AppliesTo(CaseType caseType) => AppliesToCaseTypes.Length == 0 || AppliesToCaseTypes.Contains(caseType);

    /// <summary>
    /// Gắn hoặc gỡ dòng danh mục thời hạn lưu trữ (docs/04 QT-RT6b): <paramref name="policyCode"/> null là gỡ.
    /// <paramref name="expectedVersion"/> là If-Match; lệch trả CONFLICT_STALE_VERSION. Tăng version.
    /// </summary>
    public void SetRetentionPolicy(string? policyCode, int expectedVersion)
    {
        if (expectedVersion != Version)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion);
        }

        if (policyCode is not null && (policyCode.Length > MaxRetentionPolicyCodeLength || !RetentionPolicyCodePattern().IsMatch(policyCode)))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details:
                [new ErrorDetail("retention_policy_code", policyCode.Length > MaxRetentionPolicyCodeLength ? "max_length" : "invalid_value")]);
        }

        RetentionPolicyCode = policyCode;
        Version++;
    }

    [GeneratedRegex("^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex RetentionPolicyCodePattern();
}
