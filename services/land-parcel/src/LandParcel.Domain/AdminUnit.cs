using Gddd.Errors;
using NetTopologySuite.Geometries;

namespace LandParcel.Domain;

/// <summary>
/// Đơn vị hành chính có phiên bản (bảng land_parcel.admin_unit; CLAUDE.md ràng buộc 1 và 2). Không có
/// cấp huyện. Bản ghi không bao giờ bị sửa trực tiếp: đổi tên, mã, ranh giới là tạo bản ghi mới và
/// đóng hiệu lực bản ghi cũ. Hai cột vòng đời được đổi là <see cref="ValidTo"/> (một lần) và
/// <see cref="Status"/> (active sang merged hoặc dissolved), khớp trigger trg_admin_unit_versioned.
/// </summary>
public sealed class AdminUnit
{
    private AdminUnit()
    {
        Code = string.Empty;
        Name = string.Empty;
    }

    /// <summary>admin_unit.code.</summary>
    public string Code { get; private set; }

    /// <summary>admin_unit.name.</summary>
    public string Name { get; private set; }

    /// <summary>admin_unit.short_code (hai chữ cái in hoa).</summary>
    public string? ShortCode { get; private set; }

    /// <summary>admin_unit.level.</summary>
    public AdminUnitLevel Level { get; private set; }

    /// <summary>admin_unit.parent_code.</summary>
    public string? ParentCode { get; private set; }

    /// <summary>admin_unit.status.</summary>
    public AdminUnitStatus Status { get; private set; }

    /// <summary>admin_unit.valid_from.</summary>
    public DateOnly ValidFrom { get; private set; }

    /// <summary>admin_unit.valid_to; null khi đang hiệu lực.</summary>
    public DateOnly? ValidTo { get; private set; }

    /// <summary>admin_unit.previous_code (quan hệ một đối một).</summary>
    public string? PreviousCode { get; private set; }

    /// <summary>admin_unit.legal_basis.</summary>
    public string? LegalBasis { get; private set; }

    /// <summary>admin_unit.legacy_province_code.</summary>
    public string? LegacyProvinceCode { get; private set; }

    /// <summary>admin_unit.centroid.</summary>
    public Point? Centroid { get; private set; }

    /// <summary>admin_unit.boundary.</summary>
    public MultiPolygon? Boundary { get; private set; }

    /// <summary>admin_unit.created_at.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>admin_unit.updated_at.</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>admin_unit.version.</summary>
    public int Version { get; private set; }

    /// <summary>Đang hiệu lực tại ngày <paramref name="date"/>.</summary>
    public bool IsValidOn(DateOnly date) => ValidFrom <= date && (ValidTo is null || date < ValidTo.Value);

    /// <summary>Đơn vị hiện hành: active và chưa đóng hiệu lực.</summary>
    public bool IsCurrent => Status == AdminUnitStatus.Active && ValidTo is null;

    /// <summary>Tạo một phiên bản (bản ghi) mới. Chỉ cấp thành phố, phường, xã.</summary>
    public static AdminUnit Create(
        string code,
        string name,
        AdminUnitLevel level,
        DateOnly validFrom,
        string? parentCode = null,
        string? shortCode = null,
        string? previousCode = null,
        string? legalBasis = null,
        string? legacyProvinceCode = null,
        AdminUnitStatus status = AdminUnitStatus.Active,
        DateOnly? validTo = null,
        Point? centroid = null,
        MultiPolygon? boundary = null)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw Invalid("code", "required");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw Invalid("name", "required");
        }

        if (shortCode is not null && (shortCode.Length != 2 || !shortCode.All(char.IsAsciiLetterUpper)))
        {
            throw Invalid("short_code", "must_be_two_uppercase_letters");
        }

        if (validTo is { } to && to <= validFrom)
        {
            throw Invalid("valid_to", "must_be_after_valid_from");
        }

        if (string.Equals(previousCode, code, StringComparison.Ordinal))
        {
            throw Invalid("previous_code", "must_differ_from_code");
        }

        return new AdminUnit
        {
            Code = code.Trim(),
            Name = name.Trim(),
            Level = level,
            ValidFrom = validFrom,
            ValidTo = validTo,
            ParentCode = parentCode,
            ShortCode = shortCode,
            PreviousCode = previousCode,
            LegalBasis = legalBasis,
            LegacyProvinceCode = legacyProvinceCode,
            Status = status,
            Centroid = centroid,
            Boundary = boundary,
            Version = 1,
        };
    }

    /// <summary>
    /// Đóng hiệu lực từ <paramref name="effectiveDate"/>, chuyển sang <paramref name="newStatus"/>. Chỉ
    /// làm được một lần với đơn vị đang hiệu lực; không mở lại, không dời ngày (trg_admin_unit_versioned).
    /// </summary>
    public void Close(DateOnly effectiveDate, AdminUnitStatus newStatus)
    {
        if (newStatus is not (AdminUnitStatus.Merged or AdminUnitStatus.Dissolved))
        {
            throw Invalid("status", "must_be_merged_or_dissolved");
        }

        if (!IsCurrent)
        {
            throw new GdddException(ErrorCodes.ConflictStaleVersion, "Đơn vị hành chính đã đóng hiệu lực, không đóng lại được.");
        }

        if (effectiveDate <= ValidFrom)
        {
            throw Invalid("effective_date", "must_be_after_valid_from");
        }

        ValidTo = effectiveDate;
        Status = newStatus;
        Version++;
    }

    private static GdddException Invalid(string field, string issue) =>
        new(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, issue)]);
}

/// <summary>Dòng ánh xạ đơn vị cũ sang đơn vị hiện hành (bảng land_parcel.admin_unit_mapping).</summary>
public sealed class AdminUnitMapping
{
    private AdminUnitMapping()
    {
        OldUnitCode = string.Empty;
        NewUnitCode = string.Empty;
    }

    /// <summary>admin_unit_mapping.id.</summary>
    public Guid Id { get; private set; }

    /// <summary>admin_unit_mapping.old_unit_code.</summary>
    public string OldUnitCode { get; private set; }

    /// <summary>admin_unit_mapping.new_unit_code.</summary>
    public string NewUnitCode { get; private set; }

    /// <summary>admin_unit_mapping.is_ambiguous: đơn vị cũ tách vào nhiều đơn vị mới.</summary>
    public bool IsAmbiguous { get; private set; }

    /// <summary>admin_unit_mapping.resolution_hint.</summary>
    public string? ResolutionHint { get; private set; }

    /// <summary>admin_unit_mapping.effective_date.</summary>
    public DateOnly EffectiveDate { get; private set; }

    /// <summary>admin_unit_mapping.legal_basis.</summary>
    public string? LegalBasis { get; private set; }

    /// <summary>admin_unit_mapping.created_at.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>admin_unit_mapping.updated_at.</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>admin_unit_mapping.version.</summary>
    public int Version { get; private set; }

    /// <summary>Tạo một dòng ánh xạ.</summary>
    public static AdminUnitMapping Create(
        string oldUnitCode,
        string newUnitCode,
        DateOnly effectiveDate,
        bool isAmbiguous,
        string? resolutionHint = null,
        string? legalBasis = null,
        Guid? id = null)
    {
        if (string.IsNullOrWhiteSpace(oldUnitCode) || string.IsNullOrWhiteSpace(newUnitCode))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("old_unit_code", "required")]);
        }

        if (string.Equals(oldUnitCode, newUnitCode, StringComparison.Ordinal))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("new_unit_code", "must_differ_from_old_unit_code")]);
        }

        return new AdminUnitMapping
        {
            Id = id ?? Guid.CreateVersion7(),
            OldUnitCode = oldUnitCode,
            NewUnitCode = newUnitCode,
            EffectiveDate = effectiveDate,
            IsAmbiguous = isAmbiguous,
            ResolutionHint = resolutionHint,
            LegalBasis = legalBasis,
            Version = 1,
        };
    }
}

/// <summary>Loại đất (bảng land_parcel.land_type).</summary>
public sealed class LandType
{
    private LandType()
    {
        Code = string.Empty;
        Name = string.Empty;
        GroupCode = string.Empty;
    }

    /// <summary>land_type.code.</summary>
    public string Code { get; private set; }

    /// <summary>land_type.name.</summary>
    public string Name { get; private set; }

    /// <summary>land_type.group_code.</summary>
    public string GroupCode { get; private set; }

    /// <summary>land_type.default_term_type.</summary>
    public LandUseTermType DefaultTermType { get; private set; }

    /// <summary>land_type.is_tradable.</summary>
    public bool IsTradable { get; private set; }

    /// <summary>land_type.sort_order.</summary>
    public int SortOrder { get; private set; }

    /// <summary>land_type.is_active.</summary>
    public bool IsActive { get; private set; }
}
