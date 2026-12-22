using System.Globalization;
using Gddd.Errors;
using Gddd.Integrationgateway.V1;
using Grpc.Core;
using LandParcel.Application;
using LandParcel.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using CommonV1 = Gddd.Common.V1;
using LandParcelV1 = Gddd.Landparcel.V1;

namespace LandParcel.Infrastructure.Integration;

/// <summary>
/// Đọc trực tiếp ảnh dữ liệu một thửa qua <c>gddd.integrationgateway.v1.IlisService/GetIlisParcelSnapshot</c> (tra cứu
/// theo yêu cầu, docs/05 mục 5.2; ở môi trường phát triển integration-gateway gọi giả lập infra/mocks/ilis). Mã lỗi
/// theo contracts/proto/LOI.md mục 6:
/// <list type="bullet">
/// <item><c>NOT_FOUND</c>: iLIS không có thửa, trả null.</item>
/// <item><c>INVALID_ARGUMENT</c>: lỗi theo ErrorInfo của gateway.</item>
/// <item>Mọi lỗi khác (UNAVAILABLE với INTEGRATION_UNAVAILABLE, hết hạn chờ, không gọi được gateway) và phản hồi sai
/// dạng: 502 INTEGRATION_UNAVAILABLE.</item>
/// </list>
/// Họ tên, băm số định danh là dữ liệu cá nhân: không ghi log kỹ thuật.
/// </summary>
public sealed partial class GrpcIlisSnapshotSource(
    IlisService.IlisServiceClient client,
    IOptions<IntegrationGatewayOptions> options,
    ILogger<GrpcIlisSnapshotSource> logger) : IIlisSnapshotSource
{
    private const string UnavailableMessage = "Chưa đọc được dữ liệu thửa đất từ VNPT iLIS. Vui lòng thử lại sau.";

    /// <inheritdoc />
    public async Task<IlisOnDemandSnapshot?> GetAsync(IlisParcelLookup lookup, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        GetIlisParcelSnapshotResponse response;
        try
        {
            response = await client.GetIlisParcelSnapshotAsync(
                BuildRequest(lookup),
                deadline: DateTime.UtcNow.Add(options.Value.CallTimeout),
                cancellationToken: cancellationToken);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.InvalidArgument)
        {
            throw GrpcErrors.FromRpcException(ex);
        }
        catch (RpcException ex) when (ex.StatusCode != StatusCode.Cancelled || !cancellationToken.IsCancellationRequested)
        {
            LogUnavailable(logger, ex.StatusCode);
            throw new GdddException(ErrorCodes.IntegrationUnavailable, UnavailableMessage, innerException: ex);
        }

        try
        {
            return Map(response);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException or OverflowException)
        {
            LogMalformed(logger);
            throw new GdddException(ErrorCodes.IntegrationUnavailable, UnavailableMessage, innerException: ex);
        }
    }

    /// <summary>Khoá tra: ilis_parcel_id nếu bản sao đã có, không thì số tờ, số thửa, mã phường xã.</summary>
    public static GetIlisParcelSnapshotRequest BuildRequest(IlisParcelLookup lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        return lookup.IlisParcelId is { Length: > 0 } id
            ? new GetIlisParcelSnapshotRequest { IlisParcelId = id }
            : new GetIlisParcelSnapshotRequest
            {
                Location = new IlisParcelLocation { MapSheetNo = lookup.MapSheetNo, ParcelNo = lookup.ParcelNo, AdminUnitCode = lookup.AdminUnitCode },
            };
    }

    /// <summary>Đổi phản hồi gRPC sang mô hình của Application; giá trị UNSPECIFIED hay thiếu trường bắt buộc thì ném lỗi.</summary>
    public static IlisOnDemandSnapshot Map(GetIlisParcelSnapshotResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var p = response.Parcel ?? throw new InvalidOperationException("Thiếu parcel.");
        if (string.IsNullOrEmpty(p.IlisParcelId) || response.FetchedAt is null)
        {
            throw new InvalidOperationException("Thiếu ilis_parcel_id hoặc fetched_at.");
        }

        var parcel = new IlisSnapshotParcel(
            p.MapSheetNo,
            p.ParcelNo,
            p.HasAdminUnitCode && p.AdminUnitCode.Length > 0 ? p.AdminUnitCode : null,
            p.HasAddressText ? p.AddressText : null,
            decimal.Parse(p.AreaM2, NumberStyles.Number, CultureInfo.InvariantCulture),
            p.LandTypeCode,
            TermType(p.TermType),
            p.TermEndDate is { } end ? Date(end) : null);
        return new IlisOnDemandSnapshot(
            p.IlisParcelId,
            response.FetchedAt.ToDateTimeOffset(),
            parcel,
            [.. response.Certificates.Select(c => new IlisSnapshotCertificate(
                c.HasIlisCertificateId ? c.IlisCertificateId : null,
                c.CertificateNo,
                c.IssuedDate is { } issued ? Date(issued) : null,
                CertificateStatusOf(c.Status),
                c.HasReplacedByCertificateNo ? c.ReplacedByCertificateNo : null))],
            [.. response.LandUsers.Select(u => new IlisLandUserDetail(
                PartyKindOf(u.OwnerKind),
                u.FullName,
                u.HasNationalIdHash && !u.NationalIdHash.IsEmpty ? u.NationalIdHash.ToByteArray() : null,
                u.HasShareRatio ? decimal.Parse(u.ShareRatio, NumberStyles.Number, CultureInfo.InvariantCulture) : null))],
            [.. response.Restrictions.Select(r => new IlisSnapshotRestriction(
                r.DocumentNo,
                RestrictionTypeOf(r.RestrictionType),
                r.IssuingAuthority,
                r.EffectiveFrom is { } from ? Date(from) : throw new InvalidOperationException("Thiếu effective_from."),
                r.EffectiveTo is { } to ? Date(to) : null))]);
    }

    private static DateOnly Date(CommonV1.CalendarDate d) => new(d.Year, d.Month, d.Day);

    private static LandUseTermType TermType(CommonV1.LandUseTermType value) => value switch
    {
        CommonV1.LandUseTermType.Indefinite => LandUseTermType.Indefinite,
        CommonV1.LandUseTermType.FixedTerm => LandUseTermType.FixedTerm,
        _ => throw new InvalidOperationException("term_type không xác định."),
    };

    private static PartyKind PartyKindOf(CommonV1.PartyKind value) => value switch
    {
        CommonV1.PartyKind.Citizen => PartyKind.Citizen,
        CommonV1.PartyKind.Organization => PartyKind.Organization,
        _ => throw new InvalidOperationException("owner_kind không xác định."),
    };

    private static CertificateStatus CertificateStatusOf(LandParcelV1.CertificateStatus value) => value switch
    {
        LandParcelV1.CertificateStatus.Issued => CertificateStatus.Issued,
        LandParcelV1.CertificateStatus.Processing => CertificateStatus.Processing,
        LandParcelV1.CertificateStatus.NotIssued => CertificateStatus.NotIssued,
        LandParcelV1.CertificateStatus.Revoked => CertificateStatus.Revoked,
        LandParcelV1.CertificateStatus.Replaced => CertificateStatus.Replaced,
        _ => throw new InvalidOperationException("certificate.status không xác định."),
    };

    private static RestrictionType RestrictionTypeOf(LandParcelV1.RestrictionType value) => value switch
    {
        LandParcelV1.RestrictionType.Seizure => RestrictionType.Seizure,
        LandParcelV1.RestrictionType.Mortgage => RestrictionType.Mortgage,
        LandParcelV1.RestrictionType.PlanningRecovery => RestrictionType.PlanningRecovery,
        LandParcelV1.RestrictionType.CourtOrder => RestrictionType.CourtOrder,
        LandParcelV1.RestrictionType.Other => RestrictionType.Other,
        _ => throw new InvalidOperationException("restriction_type không xác định."),
    };

    [LoggerMessage(Level = LogLevel.Warning, Message = "integration-gateway không trả ảnh dữ liệu iLIS (gRPC {StatusCode})")]
    private static partial void LogUnavailable(ILogger logger, StatusCode statusCode);

    [LoggerMessage(Level = LogLevel.Error, Message = "integration-gateway trả ảnh dữ liệu iLIS sai dạng")]
    private static partial void LogMalformed(ILogger logger);
}
