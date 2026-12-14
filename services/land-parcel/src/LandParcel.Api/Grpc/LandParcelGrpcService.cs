using Gddd.Errors;
using Grpc.Core;
using LandParcel.Application;
using LandParcel.Domain;
using Microsoft.EntityFrameworkCore;
using CommonV1 = Gddd.Common.V1;
using Proto = Gddd.Landparcel.V1;

namespace LandParcel.Api.Grpc;

/// <summary>
/// gRPC <c>gddd.landparcel.v1.LandParcelService</c> cho service nội bộ (transaction-service...). Đọc, trừ
/// SetParcelCaseHold (QT-R8). Phạm vi dữ liệu do <see cref="InternalCallInterceptor"/> gắn trước mỗi lời gọi.
/// </summary>
public sealed class LandParcelGrpcService(
    ILandParcelDb db, ICatalogProvider catalogProvider, TimeProvider timeProvider, Application.Commands.ParcelCommands commands)
    : Proto.LandParcelService.LandParcelServiceBase
{
    /// <inheritdoc />
    public override async Task<Proto.SetParcelCaseHoldResponse> SetParcelCaseHold(Proto.SetParcelCaseHoldRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var id = ParseId(request.ParcelId, "parcel_id");
        Guid? caseId = request.HasCaseId ? ParseId(request.CaseId, "case_id") : null;
        var command = new Application.Commands.SetCaseHoldCommand(
            id,
            request.HasOpenCase,
            caseId,
            request.HasCaseCode && !string.IsNullOrWhiteSpace(request.CaseCode) ? request.CaseCode : null,
            request.HasCaseEnded ? request.CaseEnded : null);
        var change = await commands.SetCaseHoldAsync(command, context.CancellationToken);
        return new Proto.SetParcelCaseHoldResponse
        {
            TradeStatus = ProtoMap.Enum<Proto.ParcelTradeStatus>(change.Current),
            Changed = change.Changed,
        };
    }

    /// <inheritdoc />
    public override async Task<Proto.GetParcelResponse> GetParcel(Proto.GetParcelRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var id = ParseId(request.ParcelId, "parcel_id");
        var parcel = await db.Parcels.AsNoTracking().Include(p => p.Certificates)
            .FirstOrDefaultAsync(p => p.Id == id, context.CancellationToken)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var response = new Proto.GetParcelResponse { Parcel = ProtoMap.Parcel(parcel) };
        response.Certificates.AddRange(parcel.Certificates.Select(ProtoMap.Certificate));
        return response;
    }

    /// <inheritdoc />
    public override async Task<Proto.GetParcelByCodeResponse> GetParcelByCode(Proto.GetParcelByCodeRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrEmpty(request.ParcelCode))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("parcel_code", "required")]);
        }

        // So khớp nguyên văn (không đổi hoa thường, không bỏ khoảng trắng) theo hợp đồng.
        var parcel = await db.Parcels.AsNoTracking().Include(p => p.Certificates)
            .FirstOrDefaultAsync(p => p.ParcelCode == request.ParcelCode, context.CancellationToken)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var response = new Proto.GetParcelByCodeResponse { Parcel = ProtoMap.Parcel(parcel) };
        response.Certificates.AddRange(parcel.Certificates.Select(ProtoMap.Certificate));
        return response;
    }

    /// <inheritdoc />
    public override async Task<Proto.GetParcelByLocationResponse> GetParcelByLocation(Proto.GetParcelByLocationRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrWhiteSpace(request.MapSheetNo) || string.IsNullOrWhiteSpace(request.ParcelNo) || string.IsNullOrWhiteSpace(request.AdminUnitCode))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("admin_unit_code", "required")]);
        }

        var catalog = await catalogProvider.GetAsync(context.CancellationToken);
        if (!catalog.Units.TryGetValue(request.AdminUnitCode, out var requested))
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        // Mã cũ thì tra theo bản đồ chuyển đổi: một mã cũ có thể tách vào nhiều đơn vị hiện hành (mảng).
        var today = DateOnly.FromDateTime(Gddd.Time.VietnamTime.ToDisplay(timeProvider.GetUtcNow()).DateTime);
        var codes = LegacyAddressResolver.Resolve(requested.Code, today, catalog.Units, catalog.Mappings)
            .Candidates.Select(c => c.Unit.Code).Append(requested.Code).Distinct(StringComparer.Ordinal).ToList();
        var parcels = await db.Parcels.AsNoTracking()
            .Where(p => p.MapSheetNo == request.MapSheetNo && p.ParcelNo == request.ParcelNo
                && (codes.Contains(p.AdminUnitCode) || p.LegacyAdminUnitCode == requested.Code))
            .OrderBy(p => p.ParcelCode)
            .ToListAsync(context.CancellationToken);
        var response = new Proto.GetParcelByLocationResponse { RequestedAdminUnit = ProtoMap.AdminUnit(requested) };
        response.Parcels.AddRange(parcels.Select(ProtoMap.Parcel));
        return response;
    }

    /// <inheritdoc />
    public override async Task<Proto.GetParcelTradeStatusResponse> GetParcelTradeStatus(Proto.GetParcelTradeStatusRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var id = ParseId(request.ParcelId, "parcel_id");
        var p = await db.Parcels.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, context.CancellationToken)
            ?? throw new GdddException(ErrorCodes.NotFound);
        var response = new Proto.GetParcelTradeStatusResponse
        {
            ParcelId = p.Id.ToString("D"),
            TradeStatus = ProtoMap.Enum<Proto.ParcelTradeStatus>(p.TradeStatus),
            SyncStatus = ProtoMap.Enum<Proto.ParcelSyncStatus>(p.SyncStatus),
            Version = p.Version,
        };
        if (p.TradeStatusReason is not null)
        {
            response.TradeStatusReason = p.TradeStatusReason;
        }

        if (p.SyncedAt is { } synced)
        {
            response.SyncedAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(synced);
        }

        return response;
    }

    /// <inheritdoc />
    public override async Task<Proto.ListActiveRestrictionsResponse> ListActiveRestrictions(Proto.ListActiveRestrictionsRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var id = ParseId(request.ParcelId, "parcel_id");
        await EnsureParcelAsync(id, context.CancellationToken);
        var rows = await db.Restrictions.AsNoTracking()
            .Where(r => r.ParcelId == id && (r.Status == Domain.RestrictionStatus.Active || r.Status == Domain.RestrictionStatus.Expiring))
            .OrderBy(r => r.EffectiveFrom)
            .ToListAsync(context.CancellationToken);
        var response = new Proto.ListActiveRestrictionsResponse();
        response.Restrictions.AddRange(rows.Select(ProtoMap.Restriction));
        return response;
    }

    /// <inheritdoc />
    public override async Task<Proto.ListParcelOwnersResponse> ListParcelOwners(Proto.ListParcelOwnersRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var id = ParseId(request.ParcelId, "parcel_id");
        await EnsureParcelAsync(id, context.CancellationToken);
        var rows = await db.ParcelOwners.AsNoTracking()
            .Where(o => o.ParcelId == id && o.ValidTo == null)
            .OrderByDescending(o => o.IsPrimary).ThenBy(o => o.Id)
            .ToListAsync(context.CancellationToken);
        var response = new Proto.ListParcelOwnersResponse();
        response.Owners.AddRange(rows.Select(ProtoMap.Owner));
        return response;
    }

    /// <inheritdoc />
    public override async Task<Proto.GetAdminUnitResponse> GetAdminUnit(Proto.GetAdminUnitRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(context);
        var catalog = await catalogProvider.GetAsync(context.CancellationToken);
        if (!catalog.Units.TryGetValue(request.Code ?? string.Empty, out var unit))
        {
            throw new GdddException(ErrorCodes.NotFound);
        }

        var response = new Proto.GetAdminUnitResponse { AdminUnit = ProtoMap.AdminUnit(unit) };
        response.SuccessorMappings.AddRange(catalog.Mappings.Where(m => m.OldUnitCode == unit.Code)
            .OrderBy(m => m.NewUnitCode, StringComparer.Ordinal).Select(ProtoMap.Mapping));
        return response;
    }

    private async Task EnsureParcelAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!await db.Parcels.AnyAsync(p => p.Id == id, cancellationToken))
        {
            throw new GdddException(ErrorCodes.NotFound);
        }
    }

    private static Guid ParseId(string? value, string field) =>
        Guid.TryParse(value, out var id) ? id : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail(field, "invalid_format")]);
}

/// <summary>Ánh xạ thực thể sang thông điệp proto. Diện tích dạng chuỗi thập phân hai chữ số ("125.40").</summary>
internal static class ProtoMap
{
    public static TProto Enum<TProto>(System.Enum value)
        where TProto : struct, System.Enum =>
        System.Enum.Parse<TProto>(value.ToString());

    public static CommonV1.CalendarDate Date(DateOnly d) => new() { Year = d.Year, Month = d.Month, Day = d.Day };

    public static string Area(decimal value) => value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    public static Proto.Parcel Parcel(Domain.Parcel p)
    {
        var m = new Proto.Parcel
        {
            Id = p.Id.ToString("D"),
            ParcelCode = p.ParcelCode,
            MapSheetNo = p.MapSheetNo,
            ParcelNo = p.ParcelNo,
            AdminUnitCode = p.AdminUnitCode,
            AddressResolutionStatus = p.AddressResolutionStatus,
            LandTypeCode = p.LandTypeCode,
            AreaM2 = Area(p.AreaM2),
            OwnershipForm = p.OwnershipForm is { } f ? Enum<Proto.OwnershipForm>(f) : Proto.OwnershipForm.Unspecified,
            TermType = Enum<CommonV1.LandUseTermType>(p.TermType),
            TradeStatus = Enum<Proto.ParcelTradeStatus>(p.TradeStatus),
            SyncStatus = Enum<Proto.ParcelSyncStatus>(p.SyncStatus),
            IsDigitized = p.IsDigitized,
            Version = p.Version,
        };
        SetIf(p.IlisParcelId, v => m.IlisParcelId = v);
        SetIf(p.AddressText, v => m.AddressText = v);
        SetIf(p.LegacyAddressText, v => m.LegacyAddressText = v);
        SetIf(p.LegacyAdminUnitCode, v => m.LegacyAdminUnitCode = v);
        SetIf(p.PlanningStatus, v => m.PlanningStatus = v);
        SetIf(p.TradeStatusReason, v => m.TradeStatusReason = v);
        if (p.AreaM2Cadastral is { } cad)
        {
            m.AreaM2Cadastral = Area(cad);
        }

        if (p.PlanningAffectedAreaM2 is { } aff)
        {
            m.PlanningAffectedAreaM2 = Area(aff);
        }

        if (p.TermEndDate is { } end)
        {
            m.TermEndDate = Date(end);
        }

        if (p.SourceUpdatedAt is { } sourceUpdated)
        {
            m.SourceUpdatedAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(sourceUpdated);
        }

        if (p.SyncedAt is { } synced)
        {
            m.SyncedAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(synced);
        }

        return m;
    }

    public static Proto.Certificate Certificate(Domain.Certificate c)
    {
        var m = new Proto.Certificate
        {
            Id = c.Id.ToString("D"),
            ParcelId = c.ParcelId.ToString("D"),
            CertificateNo = c.CertificateNo,
            Status = Enum<Proto.CertificateStatus>(c.Status),
            TermType = c.TermType is { } t ? Enum<CommonV1.LandUseTermType>(t) : CommonV1.LandUseTermType.Unspecified,
        };
        if (c.IssuedDate is { } issued)
        {
            m.IssuedDate = Date(issued);
        }

        SetIf(c.IssuedBy, v => m.IssuedBy = v);
        SetIf(c.IssuedAddressText, v => m.IssuedAddressText = v);
        SetIf(c.IssuedAdminUnitCode, v => m.IssuedAdminUnitCode = v);
        if (c.AreaM2 is { } area)
        {
            m.AreaM2 = Area(area);
        }

        if (c.TermEndDate is { } end)
        {
            m.TermEndDate = Date(end);
        }

        if (c.ReplacedById is { } rep)
        {
            m.ReplacedById = rep.ToString("D");
        }

        if (c.SyncedAt is { } synced)
        {
            m.SyncedAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(synced);
        }

        return m;
    }

    public static Proto.Restriction Restriction(ParcelRestriction r)
    {
        var m = new Proto.Restriction
        {
            Id = r.Id.ToString("D"),
            ParcelId = r.ParcelId.ToString("D"),
            DocumentNo = r.DocumentNo,
            RestrictionType = Enum<Proto.RestrictionType>(r.RestrictionType),
            IssuingAuthority = r.IssuingAuthority,
            EffectiveFrom = Date(r.EffectiveFrom),
            Status = Enum<Proto.RestrictionStatus>(r.Status),
            Impact = Enum<Proto.RestrictionImpact>(r.Impact),
            Source = Enum<Proto.RestrictionSource>(r.Source),
        };
        if (r.IssuedDate is { } issued)
        {
            m.IssuedDate = Date(issued);
        }

        if (r.EffectiveTo is { } to)
        {
            m.EffectiveTo = Date(to);
        }

        if (r.AffectedAreaM2 is { } area)
        {
            m.AffectedAreaM2 = Area(area);
        }

        m.AffectsCondition.AddRange(r.AffectsCondition.Select(c => Enum<CommonV1.VerificationConditionCode>(c)));
        if (r.LastCheckedAt is { } checkedAt)
        {
            m.LastCheckedAt = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(checkedAt);
        }

        return m;
    }

    public static Proto.ParcelOwner Owner(Domain.ParcelOwner o)
    {
        var m = new Proto.ParcelOwner
        {
            Id = o.Id.ToString("D"),
            OwnerKind = Enum<CommonV1.PartyKind>(o.OwnerKind),
            FullName = o.FullName,
            IsPrimary = o.IsPrimary,
            MatchStatus = o.MatchStatus,
        };
        if (o.CertificateId is { } cert)
        {
            m.CertificateId = cert.ToString("D");
        }

        if (o.NationalIdHash is { } hash)
        {
            m.NationalIdHash = Google.Protobuf.ByteString.CopyFrom(hash);
        }

        SetIf(o.NationalIdMasked, v => m.NationalIdMasked = v);
        if (o.CitizenId is { } citizen)
        {
            m.CitizenId = citizen.ToString("D");
        }

        if (o.OrganizationId is { } org)
        {
            m.OrganizationId = org.ToString("D");
        }

        if (o.ShareRatio is { } share)
        {
            m.ShareRatio = share.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        }

        if (o.ValidFrom is { } from)
        {
            m.ValidFrom = Date(from);
        }

        if (o.ValidTo is { } to)
        {
            m.ValidTo = Date(to);
        }

        return m;
    }

    public static Proto.AdminUnit AdminUnit(Domain.AdminUnit u)
    {
        var m = new Proto.AdminUnit
        {
            Code = u.Code,
            Name = u.Name,
            Level = Enum<Proto.AdminUnitLevel>(u.Level),
            Status = Enum<Proto.AdminUnitStatus>(u.Status),
            ValidFrom = Date(u.ValidFrom),
        };
        SetIf(u.ShortCode, v => m.ShortCode = v);
        SetIf(u.ParentCode, v => m.ParentCode = v);
        SetIf(u.PreviousCode, v => m.PreviousCode = v);
        SetIf(u.LegalBasis, v => m.LegalBasis = v);
        SetIf(u.LegacyProvinceCode, v => m.LegacyProvinceCode = v);
        if (u.ValidTo is { } to)
        {
            m.ValidTo = Date(to);
        }

        return m;
    }

    public static Proto.AdminUnitMapping Mapping(Domain.AdminUnitMapping x)
    {
        var m = new Proto.AdminUnitMapping
        {
            Id = x.Id.ToString("D"),
            OldUnitCode = x.OldUnitCode,
            NewUnitCode = x.NewUnitCode,
            IsAmbiguous = x.IsAmbiguous,
            EffectiveDate = Date(x.EffectiveDate),
        };
        SetIf(x.ResolutionHint, v => m.ResolutionHint = v);
        SetIf(x.LegalBasis, v => m.LegalBasis = v);
        return m;
    }

    private static void SetIf(string? value, Action<string> set)
    {
        if (value is not null)
        {
            set(value);
        }
    }
}
