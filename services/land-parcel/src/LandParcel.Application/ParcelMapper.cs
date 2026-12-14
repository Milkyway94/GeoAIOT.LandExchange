using LandParcel.Domain;

namespace LandParcel.Application;

/// <summary>Đổi thực thể sang mô hình phản hồi.</summary>
public static class ParcelMapper
{
    /// <summary>
    /// Thửa cho công dân (MyParcel). Không có chủ sử dụng, không có địa chỉ cũ. <paramref name="openCase"/> là hồ sơ
    /// đang mở mới nhất theo bản chiếu parcel_open_case (QT-P7); null khi không có.
    /// </summary>
    public static ParcelDto ToCitizenDto(Parcel parcel, CatalogSnapshot catalog, OpenCaseDto? openCase = null)
    {
        ArgumentNullException.ThrowIfNull(parcel);
        ArgumentNullException.ThrowIfNull(catalog);
        return Base(parcel, catalog) with { OpenCase = openCase };
    }

    /// <summary>Thửa cho cán bộ (AdminParcel); <paramref name="detail"/> thêm danh sách Giấy chứng nhận và ứng viên.</summary>
    public static ParcelDto ToOfficerDto(Parcel parcel, CatalogSnapshot catalog, bool detail, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(parcel);
        ArgumentNullException.ThrowIfNull(catalog);
        var dto = Base(parcel, catalog) with
        {
            Owners = [.. parcel.Owners
                .Where(o => o.ValidTo is null)
                .OrderByDescending(o => o.IsPrimary)
                .Select(o => new ParcelOwnerDto(o.FullName, o.NationalIdMasked, EnumText.Of(o.OwnerKind), o.ShareRatio, o.MatchStatus))],
            AddressResolutionStatus = parcel.AddressResolutionStatus,
            LegacyAddressText = parcel.LegacyAddressText,
            LegacyAdminUnit = catalog.UnitRef(parcel.LegacyAdminUnitCode),
        };
        if (!detail)
        {
            return dto;
        }

        return dto with
        {
            Certificates = [.. parcel.Certificates.OrderByDescending(c => c.IssuedDate).Select(c => ToDto(c, catalog))],
            AdminUnitCandidates = Candidates(parcel, catalog, today),
        };
    }

    /// <summary>Ứng viên đơn vị hiện hành khi địa chỉ cũ chưa xác nhận.</summary>
    public static IReadOnlyList<AdminUnitCandidateDto> Candidates(Parcel parcel, CatalogSnapshot catalog, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(parcel);
        ArgumentNullException.ThrowIfNull(catalog);
        if (parcel.LegacyAdminUnitCode is null || parcel.AddressResolutionStatus == AddressResolutionStatus.Confirmed)
        {
            return [];
        }

        var result = LegacyAddressResolver.Resolve(parcel.LegacyAdminUnitCode, today, catalog.Units, catalog.Mappings);
        return [.. result.Candidates.Select(c => new AdminUnitCandidateDto(catalog.UnitRef(c.Unit.Code)!, c.ResolutionHint))];
    }

    /// <summary>Certificate.</summary>
    public static CertificateDto ToDto(Certificate c, CatalogSnapshot catalog)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(catalog);
        return new CertificateDto(
            c.Id, c.CertificateNo, c.IssuedDate, c.IssuedBy, EnumText.Of(c.Status), c.IssuedAddressText,
            catalog.UnitRef(c.IssuedAdminUnitCode), c.AreaM2, c.TermType is { } t ? EnumText.Of(t) : null, c.TermEndDate);
    }

    /// <summary>ParcelRestriction.</summary>
    public static RestrictionDto ToDto(ParcelRestriction r, CatalogSnapshot catalog)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(catalog);
        return new RestrictionDto(
            r.Id, r.DocumentNo, EnumText.Of(r.RestrictionType), r.IssuingAuthority,
            r.Parcel is { } p ? new RestrictionParcelDto(p.ParcelCode, catalog.UnitRef(p.AdminUnitCode)) : null,
            r.IssuedDate, r.EffectiveFrom, r.EffectiveTo, r.EffectiveToNote, EnumText.Of(r.Status), EnumText.Of(r.Impact),
            r.AffectedAreaM2, [.. r.AffectsCondition.Select(EnumText.Of)], EnumText.Of(r.Source),
            r.EnteredBy is { } e ? new OfficerRefDto(e) : null,
            r.ReleasedBy is { } rb ? new OfficerRefDto(rb) : null,
            r.ReleasedAt, r.ReleaseNote, r.LastCheckedAt, r.Version);
    }

    /// <summary>Đơn vị hành chính trong danh mục.</summary>
    public static AdminUnitDto ToDto(AdminUnit u)
    {
        ArgumentNullException.ThrowIfNull(u);
        return new AdminUnitDto(u.Code, u.Name, u.ShortCode, EnumText.Of(u.Level), u.ParentCode, EnumText.Of(u.Status),
            u.ValidFrom, u.ValidTo, u.PreviousCode, u.LegalBasis, u.LegacyProvinceCode, u.Version);
    }

    /// <summary>Dòng ánh xạ (AdminUnitMapping).</summary>
    public static AdminUnitMappingDto ToDto(AdminUnitMapping m, CatalogSnapshot catalog)
    {
        ArgumentNullException.ThrowIfNull(m);
        ArgumentNullException.ThrowIfNull(catalog);
        catalog.Units.TryGetValue(m.OldUnitCode, out var old);
        return new AdminUnitMappingDto(
            m.Id,
            m.OldUnitCode,
            m.NewUnitCode,
            m.IsAmbiguous,
            m.ResolutionHint,
            m.EffectiveDate,
            m.LegalBasis,
            old?.Name ?? m.OldUnitCode,
            m.OldUnitCode,
            old?.LegacyProvinceCode,
            catalog.UnitRef(m.NewUnitCode),
            m.IsAmbiguous ? "needs_officer_confirmation" : "exact",
            m.EffectiveDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            m.EffectiveDate,
            m.ResolutionHint,
            m.Version);
    }

    /// <summary>Độ chắc chắn dạng chuỗi của hợp đồng.</summary>
    public static string ConfidenceText(ResolutionConfidence c) => c switch
    {
        ResolutionConfidence.Exact => "exact",
        ResolutionConfidence.Probable => "probable",
        _ => "needs_officer_confirmation",
    };

    private static ParcelDto Base(Parcel p, CatalogSnapshot catalog)
    {
        var certificate = p.Certificates
            .Where(c => c.Status == CertificateStatus.Issued)
            .OrderByDescending(c => c.IssuedDate)
            .FirstOrDefault();
        return new ParcelDto(
            p.Id, p.ParcelCode, p.MapSheetNo, p.ParcelNo, p.AddressText,
            catalog.UnitRef(p.AdminUnitCode), catalog.LandTypeRef(p.LandTypeCode), p.AreaM2,
            EnumText.Of(p.TermType), p.TermEndDate,
            certificate is null ? null : ToDto(certificate, catalog),
            EnumText.Of(p.TradeStatus), p.TradeStatusReason,
            [.. p.Restrictions.Where(r => r.IsInForce).OrderBy(r => r.EffectiveFrom).Select(r => ToDto(r, catalog))],
            p.PlanningStatus, p.PlanningAffectedAreaM2, EnumText.Of(p.SyncStatus), p.SyncedAt, p.Version);
    }
}
