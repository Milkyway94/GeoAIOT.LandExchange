using System.Globalization;
using Gddd.Errors;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.Extensions.Options;
using Transaction.Application;
using Transaction.Domain;
using Bc = Gddd.Blockchain.V1;
using Cm = Gddd.Common.V1;
using Doc = Gddd.Document.V1;
using Idn = Gddd.Identity.V1;
using Lp = Gddd.Landparcel.V1;
using Pr = Gddd.Pricing.V1;

namespace Transaction.Infrastructure.Integration;

/// <summary>Địa chỉ gRPC của các service khác và thời hạn mỗi lời gọi.</summary>
public sealed class ServiceEndpointsOptions
{
    /// <summary>Mục cấu hình.</summary>
    public const string SectionName = "Services";

    /// <summary>land-parcel-service.</summary>
    public Uri? LandParcel { get; set; }

    /// <summary>pricing-service.</summary>
    public Uri? Pricing { get; set; }

    /// <summary>document-service.</summary>
    public Uri? Document { get; set; }

    /// <summary>blockchain-service.</summary>
    public Uri? Blockchain { get; set; }

    /// <summary>identity-service.</summary>
    public Uri? Identity { get; set; }

    /// <summary>integration-gateway (Cổng thanh toán, Kho bạc, Thuế, công chứng; task T3.C1).</summary>
    public Uri? IntegrationGateway { get; set; }

    /// <summary>Thời hạn (deadline) mỗi lời gọi.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(5);
}

/// <summary>Đổi enum proto (PascalCase sinh từ TÊN_ENUM) sang enum miền và chuỗi snake_case của Postgres.</summary>
public static class ProtoEnums
{
    /// <summary>Chuỗi snake_case; UNSPECIFIED thành chuỗi rỗng.</summary>
    public static string Text<TProto>(TProto value)
        where TProto : struct, System.Enum
    {
        var name = value.ToString();
        return name == "Unspecified" ? string.Empty : EnumText.ToSnake(name);
    }

    /// <summary>Enum miền cùng tên.</summary>
    public static TDomain To<TProto, TDomain>(TProto value)
        where TProto : struct, System.Enum
        where TDomain : struct, System.Enum =>
        System.Enum.Parse<TDomain>(value.ToString());

    /// <summary>Enum proto cùng tên.</summary>
    public static TProto From<TDomain, TProto>(TDomain value)
        where TDomain : struct, System.Enum
        where TProto : struct, System.Enum =>
        System.Enum.Parse<TProto>(value.ToString());

    /// <summary>CalendarDate sang DateOnly.</summary>
    public static DateOnly? Date(Cm.CalendarDate? d) => d is null || d.Year == 0 ? null : new DateOnly(d.Year, d.Month, d.Day);

    /// <summary>DateOnly sang CalendarDate.</summary>
    public static Cm.CalendarDate Date(DateOnly d) => new() { Year = d.Year, Month = d.Month, Day = d.Day };

    /// <summary>Số thập phân dạng chuỗi.</summary>
    public static decimal? Dec(string? s) => decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>Timestamp sang DateTimeOffset.</summary>
    public static DateTimeOffset? Time(Timestamp? t) => t?.ToDateTimeOffset();
}

/// <summary>Gọi gRPC có thời hạn; lỗi đọc theo contracts/proto/LOI.md.</summary>
internal static class GrpcCall
{
    public static async Task<T> RunAsync<T>(Func<CallOptions, AsyncUnaryCall<T>> call, TimeSpan timeout, CancellationToken cancellationToken, bool notFoundAsNull = false)
        where T : class
    {
        try
        {
            return await call(new CallOptions(deadline: DateTime.UtcNow.Add(timeout), cancellationToken: cancellationToken));
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, innerException: ex);
        }
        catch (RpcException ex) when (notFoundAsNull && ex.StatusCode == StatusCode.NotFound)
        {
            return null!;
        }
        catch (RpcException ex)
        {
            throw GrpcErrors.FromRpcException(ex);
        }
    }
}

/// <summary>IParcelDirectory qua gddd.landparcel.v1.LandParcelService.</summary>
public sealed class GrpcParcelDirectory(Lp.LandParcelService.LandParcelServiceClient client, IOptions<ServiceEndpointsOptions> options, TimeProvider time) : IParcelDirectory
{
    private TimeSpan Timeout => options.Value.Timeout;

    /// <inheritdoc />
    public async Task<ParcelInfo?> GetParcelAsync(Guid parcelId, CancellationToken cancellationToken)
    {
        var r = await GrpcCall.RunAsync(o => client.GetParcelAsync(new Lp.GetParcelRequest { ParcelId = parcelId.ToString("D") }, o), Timeout, cancellationToken, true);
        return r?.Parcel is null ? null : Map(r.Parcel, r.Certificates);
    }

    /// <inheritdoc />
    public async Task<ParcelInfo?> GetParcelByCodeAsync(string parcelCode, CancellationToken cancellationToken)
    {
        var r = await GrpcCall.RunAsync(o => client.GetParcelByCodeAsync(new Lp.GetParcelByCodeRequest { ParcelCode = parcelCode }, o), Timeout, cancellationToken, true);
        return r?.Parcel is null ? null : Map(r.Parcel, r.Certificates);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RestrictionInfo>> ListActiveRestrictionsAsync(Guid parcelId, CancellationToken cancellationToken)
    {
        var r = await GrpcCall.RunAsync(o => client.ListActiveRestrictionsAsync(new Lp.ListActiveRestrictionsRequest { ParcelId = parcelId.ToString("D") }, o), Timeout, cancellationToken);
        return [.. r.Restrictions.Select(x => new RestrictionInfo(
            Guid.Parse(x.Id), x.DocumentNo, ProtoEnums.Text(x.RestrictionType), x.IssuingAuthority,
            ProtoEnums.Date(x.IssuedDate), ProtoEnums.Date(x.EffectiveFrom) ?? DateOnly.MinValue, ProtoEnums.Date(x.EffectiveTo),
            ProtoEnums.Text(x.Status), ProtoEnums.Text(x.Impact), ProtoEnums.Dec(x.HasAffectedAreaM2 ? x.AffectedAreaM2 : null),
            [.. x.AffectsCondition.Where(c => c != Cm.VerificationConditionCode.Unspecified).Select(ProtoEnums.To<Cm.VerificationConditionCode, VerificationConditionCode>)],
            ProtoEnums.Text(x.Source), ProtoEnums.Time(x.LastCheckedAt)))];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OwnerInfo>> ListOwnersAsync(Guid parcelId, CancellationToken cancellationToken)
    {
        var r = await GrpcCall.RunAsync(o => client.ListParcelOwnersAsync(new Lp.ListParcelOwnersRequest { ParcelId = parcelId.ToString("D") }, o), Timeout, cancellationToken);
        var today = DateOnly.FromDateTime(Gddd.Time.VietnamTime.ToDisplay(time.GetUtcNow()).DateTime);
        return [.. r.Owners.Select(x => new OwnerInfo(
            Guid.Parse(x.Id), ProtoEnums.Text(x.OwnerKind), x.FullName,
            x.HasNationalIdHash ? x.NationalIdHash.ToByteArray() : null,
            x.HasNationalIdMasked ? x.NationalIdMasked : null,
            x.HasCitizenId && Guid.TryParse(x.CitizenId, out var cid) ? cid : null,
            x.HasOrganizationId && Guid.TryParse(x.OrganizationId, out var oid) ? oid : null,
            x.IsPrimary,
            ProtoEnums.Date(x.ValidTo) is not { } to || to >= today))];
    }

    /// <inheritdoc />
    public async Task<AdminUnitInfo?> GetAdminUnitAsync(string code, CancellationToken cancellationToken)
    {
        var r = await GrpcCall.RunAsync(o => client.GetAdminUnitAsync(new Lp.GetAdminUnitRequest { Code = code }, o), Timeout, cancellationToken, true);
        var u = r?.AdminUnit;
        return u is null ? null : new AdminUnitInfo(u.Code, u.Name, u.HasShortCode ? u.ShortCode : null, ProtoEnums.Text(u.Level), u.HasLegacyProvinceCode ? u.LegacyProvinceCode : null);
    }

    private static ParcelInfo Map(Lp.Parcel p, IEnumerable<Lp.Certificate> certificates) => new(
        Guid.Parse(p.Id), p.ParcelCode, p.MapSheetNo, p.ParcelNo, p.AdminUnitCode, p.HasAddressText ? p.AddressText : null,
        p.LandTypeCode, ProtoEnums.Dec(p.AreaM2) ?? 0m,
        ProtoEnums.To<Cm.LandUseTermType, LandUseTermType>(p.TermType), ProtoEnums.Date(p.TermEndDate),
        ProtoEnums.To<Lp.ParcelTradeStatus, ParcelTradeStatus>(p.TradeStatus),
        ProtoEnums.To<Lp.ParcelSyncStatus, ParcelSyncStatus>(p.SyncStatus),
        p.IsDigitized,
        [.. certificates.Select(c => new CertificateInfo(
            Guid.Parse(c.Id), c.CertificateNo, ProtoEnums.Text(c.Status), ProtoEnums.Date(c.IssuedDate),
            c.HasIssuedBy ? c.IssuedBy : null,
            c.HasIssuedAddressText ? c.IssuedAddressText : null,
            c.HasIssuedAdminUnitCode ? c.IssuedAdminUnitCode : null,
            c.HasAreaM2 ? ProtoEnums.Dec(c.AreaM2) : null))],
        // QT-CD2 (task T4.C0): address_resolution_status bắt buộc trong OfficerCaseParcelDetail.
        p.AddressResolutionStatus,
        p.HasLegacyAddressText ? p.LegacyAddressText : null,
        p.HasLegacyAdminUnitCode ? p.LegacyAdminUnitCode : null,
        p.HasTradeStatusReason ? p.TradeStatusReason : null,
        p.Version);
}

/// <summary>IReferencePriceSource qua gddd.pricing.v1.PricingService.</summary>
public sealed class GrpcReferencePriceSource(Pr.PricingService.PricingServiceClient client, IOptions<ServiceEndpointsOptions> options) : IReferencePriceSource
{
    /// <inheritdoc />
    public async Task<ReferencePrice> GetAsync(Guid parcelId, DateOnly effectiveOn, long? declaredPriceVnd, CancellationToken cancellationToken)
    {
        var request = new Pr.GetParcelReferencePriceRequest { ParcelId = parcelId.ToString("D"), EffectiveOn = ProtoEnums.Date(effectiveOn) };
        if (declaredPriceVnd is { } d)
        {
            request.DeclaredPriceVnd = d;
        }

        var r = await GrpcCall.RunAsync(o => client.GetParcelReferencePriceAsync(request, o), options.Value.Timeout, cancellationToken);
        return new ReferencePrice(Guid.Parse(r.PeriodId), r.ReferencePriceVnd, r.HasPriceDeviationPct ? ProtoEnums.Dec(r.PriceDeviationPct) : null);
    }
}

/// <summary>IDocumentDirectory qua gddd.document.v1.DocumentService.</summary>
public sealed class GrpcDocumentDirectory(Doc.DocumentService.DocumentServiceClient client, IOptions<ServiceEndpointsOptions> options) : IDocumentDirectory
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<CaseDocumentInfo>> ListCaseDocumentsAsync(Guid caseId, CancellationToken cancellationToken)
    {
        var r = await GrpcCall.RunAsync(o => client.ListCaseDocumentsAsync(new Doc.ListCaseDocumentsRequest { CaseId = caseId.ToString("D") }, o), options.Value.Timeout, cancellationToken);
        return [.. r.Documents.Select(d => new CaseDocumentInfo(
            Guid.Parse(d.Id), d.DocumentTypeCode, d.FileName, d.VersionNo, d.SizeBytes, d.MimeType,
            ProtoEnums.Text(d.SignatureStatus), ProtoEnums.Text(d.ReviewStatus), d.HasReviewNote ? d.ReviewNote : null,
            ProtoEnums.Time(d.UploadedAt) ?? DateTimeOffset.MinValue, d.Version,
            ProtoEnums.Time(d.DestroyedAt)))];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DocumentTypeInfo>> ListDocumentTypesAsync(CaseType caseType, CancellationToken cancellationToken)
    {
        var r = await GrpcCall.RunAsync(o => client.ListDocumentTypesAsync(
            new Doc.ListDocumentTypesRequest { CaseType = ProtoEnums.From<CaseType, Cm.CaseType>(caseType) }, o), options.Value.Timeout, cancellationToken);
        return [.. r.DocumentTypes.Select(t => new DocumentTypeInfo(t.Code, t.Name, t.IsRequired))];
    }

    /// <inheritdoc />
    public async Task<DocumentDownloadInfo?> GetDownloadUrlAsync(Guid caseId, string storageKey, CancellationToken cancellationToken)
    {
        var r = await GrpcCall.RunAsync(o => client.GetDownloadUrlAsync(
            new Doc.GetDownloadUrlRequest { CaseId = caseId.ToString("D"), StorageKey = storageKey }, o), options.Value.Timeout, cancellationToken, notFoundAsNull: true);
        if (r is null)
        {
            return null;
        }

        // Phản hồi thiếu đường tải hoặc hạn: coi như document-service không phản hồi đúng, không trả đường tải giả.
        if (string.IsNullOrEmpty(r.DownloadUrl) || r.ExpiresAt is null)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable);
        }

        return new DocumentDownloadInfo(r.DownloadUrl, r.ExpiresAt.ToDateTimeOffset(), string.IsNullOrEmpty(r.FileName) ? null : r.FileName, r.SignedAt?.ToDateTimeOffset());
    }
}

/// <summary>IAnchorStatusSource qua gddd.blockchain.v1.AnchorService. Không gọi được thì null (hiển thị "đang chờ ghi mốc").</summary>
public sealed class GrpcAnchorStatusSource(Bc.AnchorService.AnchorServiceClient client, IOptions<ServiceEndpointsOptions> options) : IAnchorStatusSource
{
    /// <inheritdoc />
    public async Task<AnchorStatusInfo?> GetAsync(string ledgerRecordType, Guid recordId, CancellationToken cancellationToken)
    {
        if (!EnumText.TryParse<Gddd.Outbox.LedgerRecordType>(ledgerRecordType, out var type))
        {
            return null;
        }

        try
        {
            var key = new Bc.LedgerRecordKey { RecordType = ProtoEnums.From<Gddd.Outbox.LedgerRecordType, Bc.LedgerRecordType>(type), RecordId = recordId.ToString("D") };
            var r = await GrpcCall.RunAsync(o => client.GetRecordAnchorStatusAsync(new Bc.GetRecordAnchorStatusRequest { Record = key }, o), options.Value.Timeout, cancellationToken, true);
            var s = r?.Status;
            return s is null ? null : new AnchorStatusInfo(ProtoEnums.Text(s.PrimaryStatus), s.HasVerificationCode ? s.VerificationCode : null, ProtoEnums.Time(s.AnchoredAt))
            {
                Anchors = [.. s.Anchors.Select(Layer).OfType<AnchorLayerInfo>()],
            };
        }
        catch (GdddException)
        {
            return null;
        }
    }

    /// <summary>LedgerAnchor sang AnchorLayerInfo (task T3.14 — V3 G-09). Mã lô không phải UUID thì bỏ lô đó, không dựng id giả.</summary>
    public static AnchorLayerInfo? Layer(Bc.LedgerAnchor a)
    {
        ArgumentNullException.ThrowIfNull(a);
        if (!Guid.TryParse(a.AnchorId, out var id) || !Guid.TryParse(a.AnchorGroupId, out var group))
        {
            return null;
        }

        return new AnchorLayerInfo(
            id,
            group,
            ProtoEnums.Text(a.AnchorMode),
            ProtoEnums.Text(a.Network),
            ProtoEnums.Text(a.AnchorRole),
            ProtoEnums.Text(a.Status),
            ProtoEnums.Text(a.CrossCheckStatus),
            a.MerkleRoot.IsEmpty ? null : Convert.ToHexStringLower(a.MerkleRoot.Span),
            a.EventCount,
            a.HasChainId ? a.ChainId : null,
            a.HasTxHash ? a.TxHash : null,
            a.HasBlockNumber ? a.BlockNumber : null,
            ProtoEnums.Time(a.SubmittedAt),
            ProtoEnums.Time(a.ConfirmedAt),
            a.RetryCount);
    }
}

/// <summary>IOfficerScopeChecker qua gddd.identity.v1.AccessService.CheckDataScope.</summary>
public sealed class GrpcOfficerScopeChecker(Idn.AccessService.AccessServiceClient client, IOptions<ServiceEndpointsOptions> options) : IOfficerScopeChecker
{
    /// <inheritdoc />
    public async Task<bool> IsAllowedAsync(Guid officerId, string permissionCode, string adminUnitCode, CaseType caseType, CancellationToken cancellationToken)
    {
        var r = await GrpcCall.RunAsync(o => client.CheckDataScopeAsync(new Idn.CheckDataScopeRequest
        {
            OfficerId = officerId.ToString("D"),
            PermissionCode = permissionCode,
            AdminUnitCode = adminUnitCode,
            CaseType = ProtoEnums.From<CaseType, Cm.CaseType>(caseType),
        }, o), options.Value.Timeout, cancellationToken, true);
        return r?.Allowed == true;
    }
}

/// <summary>Cán bộ tra theo claim sub kèm trạng thái phiên (AccessService.GetOfficerAccessContextByExternalId).</summary>
/// <param name="Access">Ngữ cảnh phân quyền hiện hành.</param>
/// <param name="SessionActive">Trạng thái phiên khi đã gửi sid; null khi không gửi sid.</param>
public sealed record OfficerAccessLookup(Idn.GetOfficerAccessContextResponse Access, bool? SessionActive);

/// <summary>Ngữ cảnh truy cập của cán bộ đọc ở mỗi yêu cầu (docs/06 mục 5.3), tra theo sub của token (CC-106).</summary>
public interface IOfficerAccessProvider
{
    /// <summary>GetOfficerAccessContextByExternalId; không có cán bộ thì null.</summary>
    Task<OfficerAccessLookup?> GetByExternalIdAsync(string externalId, string? sid, CancellationToken cancellationToken);

    /// <summary>GetOfficerAccessContext theo officer.id (lời gọi nội bộ); không có cán bộ thì null.</summary>
    Task<OfficerAccessLookup?> GetByOfficerIdAsync(Guid officerId, CancellationToken cancellationToken);
}

/// <summary>Gọi AccessService.GetOfficerAccessContextByExternalId.</summary>
public sealed class GrpcOfficerAccessProvider(Idn.AccessService.AccessServiceClient client, IOptions<ServiceEndpointsOptions> options) : IOfficerAccessProvider
{
    /// <inheritdoc />
    public async Task<OfficerAccessLookup?> GetByExternalIdAsync(string externalId, string? sid, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(externalId);
        var request = new Idn.GetOfficerAccessContextByExternalIdRequest { ExternalId = externalId };
        if (!string.IsNullOrEmpty(sid))
        {
            request.Sid = sid;
        }

        var r = await GrpcCall.RunAsync(o => client.GetOfficerAccessContextByExternalIdAsync(request, o), options.Value.Timeout, cancellationToken, true);
        return r?.AccessContext is null ? null : new OfficerAccessLookup(r.AccessContext, r.HasSessionActive ? r.SessionActive : null);
    }

    /// <inheritdoc />
    public async Task<OfficerAccessLookup?> GetByOfficerIdAsync(Guid officerId, CancellationToken cancellationToken)
    {
        var r = await GrpcCall.RunAsync(
            o => client.GetOfficerAccessContextAsync(new Idn.GetOfficerAccessContextRequest { OfficerId = officerId.ToString("D") }, o),
            options.Value.Timeout, cancellationToken, true);
        return r is null || string.IsNullOrEmpty(r.OfficerId) ? null : new OfficerAccessLookup(r, null);
    }
}

/// <summary>Công dân tra theo claim vneid_subject_id (AccessService.ResolveCitizenBySubject).</summary>
/// <param name="CitizenId">identity.citizen.id.</param>
/// <param name="IsActive">account_status = active.</param>
/// <param name="RepresentedOrganizationId">citizen.represented_organization_id (docs/06 AC-060, task T2.C11).</param>
/// <param name="NationalIdHash">citizen.national_id_hash (băm có muối, 32 byte) để gắn bên giao dịch theo docs/04 QT-C19; không ghi nhật ký.</param>
/// <param name="FullName">citizen.full_name từ dữ liệu VNeID (proto trường 5, T3.C3); không ghi nhật ký.</param>
/// <param name="NationalIdMasked">citizen.national_id_masked (proto trường 6, T3.C3).</param>
public sealed record CitizenLookup(Guid CitizenId, bool IsActive, Guid? RepresentedOrganizationId = null, byte[]? NationalIdHash = null,
    string? FullName = null, string? NationalIdMasked = null);

/// <summary>Gọi AccessService.GetDelegation / CheckDelegation (uỷ quyền công dân).</summary>
public sealed class GrpcDelegationDirectory(Idn.AccessService.AccessServiceClient client, IOptions<ServiceEndpointsOptions> options) : IDelegationDirectory
{
    /// <inheritdoc />
    public async Task<DelegationDetails?> GetAsync(Guid delegationId, CancellationToken cancellationToken)
    {
        var r = await GrpcCall.RunAsync(
            o => client.GetDelegationAsync(new Idn.GetDelegationRequest { DelegationId = delegationId.ToString("D") }, o),
            options.Value.Timeout, cancellationToken, true);
        if (r is null || !Guid.TryParse(r.Id, out var id) || !Guid.TryParse(r.PrincipalCitizenId, out var principal)
            || !Guid.TryParse(r.AgentCitizenId, out var agent))
        {
            return null;
        }

        return new DelegationDetails(
            id, principal, agent,
            [.. r.ScopeActions],
            r.HasScopeParcelId && Guid.TryParse(r.ScopeParcelId, out var parcel) ? parcel : null,
            r.Status,
            ProtoEnums.Date(r.ValidFrom) ?? DateOnly.MinValue,
            ProtoEnums.Date(r.ValidTo) ?? DateOnly.MinValue,
            r.PrincipalFullName,
            r.PrincipalNationalIdHash.ToByteArray(),
            r.PrincipalNationalIdMasked);
    }

    /// <inheritdoc />
    public async Task<DelegationCheck> CheckAsync(
        Guid principalCitizenId, Guid agentCitizenId, string action, Guid? parcelId, CancellationToken cancellationToken)
    {
        var request = new Idn.CheckDelegationRequest
        {
            PrincipalCitizenId = principalCitizenId.ToString("D"),
            AgentCitizenId = agentCitizenId.ToString("D"),
            Action = action,
        };
        if (parcelId is { } parcel)
        {
            request.ParcelId = parcel.ToString("D");
        }

        var r = await GrpcCall.RunAsync(
            o => client.CheckDelegationAsync(request, o), options.Value.Timeout, cancellationToken);
        return new DelegationCheck(
            r.Allowed,
            r.HasDelegationId && Guid.TryParse(r.DelegationId, out var id) ? id : null);
    }
}

/// <summary>Tra công dân theo định danh VNeID (CC-106).</summary>
public interface ICitizenDirectory
{
    /// <summary>ResolveCitizenBySubject; không có công dân thì null.</summary>
    Task<CitizenLookup?> ResolveAsync(string vneidSubjectId, CancellationToken cancellationToken);
}

/// <summary>Gọi AccessService.ResolveCitizenBySubject.</summary>
public sealed class GrpcCitizenDirectory(Idn.AccessService.AccessServiceClient client, IOptions<ServiceEndpointsOptions> options) : ICitizenDirectory
{
    /// <inheritdoc />
    public async Task<CitizenLookup?> ResolveAsync(string vneidSubjectId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vneidSubjectId);
        var r = await GrpcCall.RunAsync(
            o => client.ResolveCitizenBySubjectAsync(new Idn.ResolveCitizenBySubjectRequest { VneidSubjectId = vneidSubjectId }, o),
            options.Value.Timeout, cancellationToken, true);
        if (r is null || !Guid.TryParse(r.CitizenId, out var id))
        {
            return null;
        }

        Guid? organization = r.HasRepresentedOrganizationId && Guid.TryParse(r.RepresentedOrganizationId, out var org) ? org : null;
        var hash = r.HasNationalIdHash && r.NationalIdHash.Length == 32 ? r.NationalIdHash.ToByteArray() : null;
        // T3.C3 (docs/04 QT-C2a): họ tên và số định danh đã che từ dữ liệu VNeID identity đã lưu.
        var fullName = r.HasFullName && !string.IsNullOrWhiteSpace(r.FullName) ? r.FullName.Trim() : null;
        var masked = r.HasNationalIdMasked && !string.IsNullOrWhiteSpace(r.NationalIdMasked) ? r.NationalIdMasked.Trim() : null;
        return new CitizenLookup(id, r.AccountStatus == Idn.AccountStatus.Active, organization, hash, fullName, masked);
    }
}

/// <summary>IParcelCaseHold qua gddd.landparcel.v1.LandParcelService.SetParcelCaseHold (QT-R8).</summary>
public sealed class GrpcParcelCaseHold(Lp.LandParcelService.LandParcelServiceClient client, IOptions<ServiceEndpointsOptions> options) : IParcelCaseHold
{
    /// <inheritdoc />
    public async Task<ParcelTradeStatus?> SetAsync(ParcelCaseHoldRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var message = new Lp.SetParcelCaseHoldRequest { ParcelId = request.ParcelId.ToString("D"), HasOpenCase = request.HasOpenCase };
        if (request.CaseId is { } id)
        {
            message.CaseId = id.ToString("D");
        }

        // Task T4.C0: case_code (trade_status_reason) và case_ended (bản chiếu parcel_open_case, QT-P7).
        if (!string.IsNullOrWhiteSpace(request.CaseCode))
        {
            message.CaseCode = request.CaseCode;
        }

        if (request.CaseEnded is { } ended)
        {
            message.CaseEnded = ended;
        }

        var r = await GrpcCall.RunAsync(o => client.SetParcelCaseHoldAsync(message, o), options.Value.Timeout, cancellationToken);
        return r.TradeStatus == Lp.ParcelTradeStatus.Unspecified ? null : ProtoEnums.To<Lp.ParcelTradeStatus, ParcelTradeStatus>(r.TradeStatus);
    }
}

/// <summary>IOfficerDirectory qua gddd.identity.v1.AccessService (ListOfficersForAssignment, ResolveRegistryBranch; task T2.C3).</summary>
public sealed class GrpcOfficerDirectory(Idn.AccessService.AccessServiceClient client, IOptions<ServiceEndpointsOptions> options) : IOfficerDirectory
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<OfficerNameInfo>> ListForAssignmentAsync(string roleCode, string adminUnitCode, CaseType caseType, CancellationToken cancellationToken)
    {
        var r = await GrpcCall.RunAsync(o => client.ListOfficersForAssignmentAsync(new Idn.ListOfficersForAssignmentRequest
        {
            RoleCode = roleCode,
            AdminUnitCode = adminUnitCode,
            CaseType = ProtoEnums.From<CaseType, Cm.CaseType>(caseType),
        }, o), options.Value.Timeout, cancellationToken);
        return [.. r.Officers
            .Where(x => Guid.TryParse(x.OfficerId, out _))
            .Select(x => new OfficerNameInfo(
                Guid.Parse(x.OfficerId), x.FullName, x.UnitName,
                x.HasRegistryBranchId && Guid.TryParse(x.RegistryBranchId, out var b) ? b : null))];
    }

    /// <inheritdoc />
    public async Task<RegistryBranchInfo?> ResolveRegistryBranchAsync(string adminUnitCode, CancellationToken cancellationToken)
    {
        var r = await GrpcCall.RunAsync(
            o => client.ResolveRegistryBranchAsync(new Idn.ResolveRegistryBranchRequest { AdminUnitCode = adminUnitCode }, o),
            options.Value.Timeout, cancellationToken, true);
        return r is null || !Guid.TryParse(r.RegistryBranchId, out var id)
            ? null
            : new RegistryBranchInfo(id, r.BranchCode, r.Name, r.HasAddress ? r.Address : null, r.HasPhone ? r.Phone : null);
    }
    /// <inheritdoc />
    public async Task<string?> GetOfficerNameAsync(Guid officerId, CancellationToken cancellationToken)
    {
        var names = await GetOfficerNamesAsync([officerId], cancellationToken);
        return names.GetValueOrDefault(officerId);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, string>> GetOfficerNamesAsync(IReadOnlyCollection<Guid> officerIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(officerIds);
        var result = new Dictionary<Guid, string>();
        foreach (var chunk in officerIds.Distinct().Chunk(200))
        {
            var request = new Idn.BatchGetOfficerNamesRequest();
            request.OfficerIds.AddRange(chunk.Select(id => id.ToString("D")));
            var r = await GrpcCall.RunAsync(o => client.BatchGetOfficerNamesAsync(request, o), options.Value.Timeout, cancellationToken);
            foreach (var officer in r.Officers)
            {
                if (Guid.TryParse(officer.OfficerId, out var id) && !string.IsNullOrWhiteSpace(officer.FullName))
                {
                    result[id] = officer.FullName;
                }
            }
        }

        return result;
    }
}

/// <summary>
/// ILedgerStatusSource qua gddd.blockchain.v1.AnchorService.GetLedgerStatus (task T4.C2, docs/04 QT-AL8): cùng nguồn với
/// GET /admin/ledger/status. Không đọc được (UNAVAILABLE, DEADLINE_EXCEEDED, lỗi khác) hoặc không có lớp yêu cầu thì trả
/// null: điều kiện cutover không xác nhận được, nên đổi ledger_primary_network bị từ chối LEDGER_CUTOVER_NOT_READY (QT-S2a).
/// </summary>
public sealed class GrpcLedgerStatusSource(Bc.AnchorService.AnchorServiceClient client, IOptions<ServiceEndpointsOptions> options) : ILedgerStatusSource
{
    /// <inheritdoc />
    public async Task<LedgerLayerStatus?> GetAsync(string network, CancellationToken cancellationToken)
    {
        Bc.GetLedgerStatusResponse r;
        try
        {
            r = await GrpcCall.RunAsync(o => client.GetLedgerStatusAsync(new Bc.GetLedgerStatusRequest(), o), options.Value.Timeout, cancellationToken);
        }
        catch (GdddException)
        {
            return null;
        }

        return Map(r, network);
    }

    /// <summary>Chọn lớp <paramref name="network"/> trong phản hồi; UNSPECIFIED hoặc vắng thì null (không xác nhận được).</summary>
    public static LedgerLayerStatus? Map(Bc.GetLedgerStatusResponse response, string network)
    {
        ArgumentNullException.ThrowIfNull(response);
        var layer = response.Layers.FirstOrDefault(l => ProtoEnums.Text(l.Network) == network);
        if (layer is null || layer.Status == Bc.IntegrationStatus.Unspecified)
        {
            return null;
        }

        return new LedgerLayerStatus(network, ProtoEnums.Text(layer.Status), layer.PendingCount);
    }
}
