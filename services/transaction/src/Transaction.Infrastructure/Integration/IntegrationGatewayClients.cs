using Gddd.Errors;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.Extensions.Options;
using Transaction.Application;
using Transaction.Domain;
using Cm = Gddd.Common.V1;
using Ig = Gddd.Integrationgateway.V1;
using Tx = Gddd.Transaction.V1;

namespace Transaction.Infrastructure.Integration;

/// <summary>
/// IPaymentGateway qua gddd.integrationgateway.v1.PaymentGatewayService (task T3.C1). Không gọi thẳng Cổng thanh toán:
/// mọi lời gọi ra ngoài đi qua integration-gateway (giả lập ở infra/mocks khi phát triển).
/// </summary>
public sealed class GrpcPaymentGateway(Ig.PaymentGatewayService.PaymentGatewayServiceClient client, IOptions<ServiceEndpointsOptions> options) : IPaymentGateway
{
    /// <inheritdoc />
    public async Task<GatewayPaymentSession> CreatePaymentAsync(GatewayPaymentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var message = new Ig.CreatePaymentRequestRequest
        {
            PaymentTransactionId = request.PaymentTransactionId.ToString("D"),
            OrderCode = request.OrderCode,
            CaseCode = request.CaseCode,
            AmountVnd = request.AmountVnd,
            TransferMemo = request.TransferMemo,
        };
        if (request.ExpiresAt is { } expires)
        {
            message.ExpiresAt = Timestamp.FromDateTimeOffset(expires);
        }

        if (request.ChannelName is { Length: > 0 } channel)
        {
            message.ChannelName = channel;
        }

        if (request.ReturnUrl is { Length: > 0 } url)
        {
            message.ReturnUrl = url;
        }

        var r = await IntegrationCall.RunAsync(o => client.CreatePaymentRequestAsync(message, o), options.Value.Timeout, cancellationToken);
        var p = r.PaymentRequest ?? throw new Gddd.Errors.GdddException(Gddd.Errors.ErrorCodes.IntegrationUnavailable);
        return new GatewayPaymentSession(p.RedirectUrl, null, p.HasProviderTxnRef ? p.ProviderTxnRef : null);
    }
}

/// <summary>ITreasuryStatementSource qua TreasuryService.ListStatementEntries (ngày giá trị giờ Việt Nam, hai đầu tính cả).</summary>
public sealed class GrpcTreasurySource(Ig.TreasuryService.TreasuryServiceClient client, IOptions<ServiceEndpointsOptions> options) : ITreasuryStatementSource
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<TreasuryStatementLine>> ListAsync(DateTimeOffset windowStart, DateTimeOffset windowEnd, CancellationToken cancellationToken)
    {
        var from = DateOnly.FromDateTime(Gddd.Time.VietnamTime.ToDisplay(windowStart).DateTime);
        var to = DateOnly.FromDateTime(Gddd.Time.VietnamTime.ToDisplay(windowEnd).DateTime);
        var r = await IntegrationCall.RunAsync(o => client.ListStatementEntriesAsync(new Ig.ListStatementEntriesRequest
        {
            ValueDateFrom = ProtoEnums.Date(from),
            ValueDateTo = ProtoEnums.Date(to),
        }, o), options.Value.Timeout, cancellationToken);
        return [.. r.Entries.Select(e => new TreasuryStatementLine(
            e.TreasuryRef, e.AccountNo, e.Direction, e.AmountVnd, e.Memo,
            ProtoEnums.Date(e.ValueDate) ?? from, e.OccurredAt?.ToDateTimeOffset() ?? windowEnd))];
    }
}

/// <summary>ITreasuryMismatchRegistry qua TreasuryService.QueueTreasuryRefMismatch, CloseTreasuryRefMismatch (QT-F21).</summary>
public sealed class GrpcTreasuryMismatchRegistry(Ig.TreasuryService.TreasuryServiceClient client, IOptions<ServiceEndpointsOptions> options) : ITreasuryMismatchRegistry
{
    /// <inheritdoc />
    public async Task<bool> QueueAsync(TreasuryMismatch mismatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mismatch);
        var request = new Ig.QueueTreasuryRefMismatchRequest
        {
            TreasuryReconciliationId = mismatch.ReconciliationId.ToString("D"),
            TreasuryRef = mismatch.TreasuryRef,
            AmountVnd = mismatch.AmountVnd,
            Memo = mismatch.Memo ?? string.Empty,
            ValueDate = ProtoEnums.Date(mismatch.ValueDate),
            ReconciliationStatus = EnumText.Of(mismatch.Status),
        };
        if (mismatch.PaymentTransactionId is { } txn)
        {
            request.PaymentTransactionId = txn.ToString("D");
        }

        if (mismatch.CaseId is { } caseId)
        {
            request.CaseId = caseId.ToString("D");
        }

        if (mismatch.AdminUnitCode is { Length: > 0 } unit)
        {
            request.AdminUnitCode = unit;
        }

        var r = await IntegrationCall.RunAsync(o => client.QueueTreasuryRefMismatchAsync(request, o), options.Value.Timeout, cancellationToken);
        return r.Created;
    }

    /// <inheritdoc />
    public async Task<bool> CloseAsync(TreasuryMismatchResolution resolution, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolution);
        var r = await IntegrationCall.RunAsync(o => client.CloseTreasuryRefMismatchAsync(new Ig.CloseTreasuryRefMismatchRequest
        {
            TreasuryReconciliationId = resolution.ReconciliationId.ToString("D"),
            ResolutionAction = resolution.ResolutionAction,
            ResolvedByOfficerId = resolution.ResolvedByOfficerId.ToString("D"),
            ResolvedAt = Timestamp.FromDateTimeOffset(resolution.ResolvedAt),
            ResolutionNote = resolution.ResolutionNote,
            ResolutionAuditLogId = resolution.AuditLogId.ToString("D"),
        }, o), options.Value.Timeout, cancellationToken, notFoundAsNull: true);
        return r is not null;
    }
}

/// <summary>INotaryGateway qua NotaryService.SubmitNotaryDossier (bước 6, task T3.C1).</summary>
public sealed class GrpcNotaryGateway(Ig.NotaryService.NotaryServiceClient client, IOptions<ServiceEndpointsOptions> options) : INotaryGateway
{
    /// <summary>Giá trị restriction_recheck_result duy nhất integration-gateway nhận.</summary>
    public const string RecheckClear = "clear";

    /// <inheritdoc />
    public async Task<(string DossierId, string Status)> SubmitAsync(NotaryDossierRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var message = new Ig.SubmitNotaryDossierRequest
        {
            DossierRef = request.DossierRef,
            CaseCode = request.CaseCode,
            CaseType = ProtoEnums.From<CaseType, Cm.CaseType>(request.CaseType),
            ParcelRef = request.ParcelRef,
            PriceVnd = request.PriceVnd,
            Article55 = new Ig.NotaryArticle55Result
            {
                Clause1 = request.Article55.Clause1,
                Clause2 = request.Article55.Clause2,
                Clause3 = request.Article55.Clause3,
                Clause4 = request.Article55.Clause4,
                NotRestricted = request.Article55.NotRestricted,
            },
            RestrictionRecheckResult = RecheckClear,
            RestrictionRecheckAt = Timestamp.FromDateTimeOffset(request.RestrictionRecheckAt),
        };
        message.PartyRefs.AddRange(request.PartyRefs.Select(p => p.ToString("D")));
        var r = await IntegrationCall.RunAsync(o => client.SubmitNotaryDossierAsync(message, o), options.Value.Timeout, cancellationToken);
        return (r.Dossier?.DossierId ?? string.Empty, r.Dossier?.Status ?? string.Empty);
    }
}

/// <summary>ITaxGateway qua TaxService.SubmitTaxDeclaration (bước 7, task T3.C1).</summary>
public sealed class GrpcTaxGateway(Ig.TaxService.TaxServiceClient client, IOptions<ServiceEndpointsOptions> options) : ITaxGateway
{
    /// <summary>Metadata mang mã hồ sơ cho SubmitTaxDeclaration (CẦN CHỐT: T3.1b-TAX-CASE-ID).</summary>
    public const string CaseIdHeader = "x-gddd-case-id";

    /// <inheritdoc />
    public async Task<(string DeclarationId, string Status)> SubmitAsync(TaxDeclarationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var message = new Ig.SubmitTaxDeclarationRequest
        {
            DeclarationRef = request.DeclarationRef.ToString("D"),
            CaseCode = request.CaseCode,
            CaseType = ProtoEnums.From<CaseType, Cm.CaseType>(request.CaseType),
            ParcelRef = request.ParcelRef,
            DeclaredPriceVnd = request.DeclaredPriceVnd,
            ReferencePriceVnd = request.ReferencePriceVnd,
        };
        message.Parties.AddRange(request.Parties.Select(p => new Ig.TaxPartyRef
        {
            Role = ProtoEnums.From<FeePayerRole, Tx.FeePayerRole>(p.Role),
            PartyRef = p.PartyId.ToString("D"),
        }));
        // CẦN CHỐT: T3.1b-TAX-CASE-ID — SubmitTaxDeclarationRequest chưa có case_id; integration-gateway đọc metadata
        // x-gddd-case-id (UUID hồ sơ). Bỏ khi proto có trường.
        var headers = new Metadata { { CaseIdHeader, request.CaseId.ToString("D") } };
        var r = await IntegrationCall.RunAsync(o => client.SubmitTaxDeclarationAsync(message, o.WithHeaders(headers)), options.Value.Timeout, cancellationToken);
        return (r.Declaration?.DeclarationId ?? string.Empty, r.Declaration?.Status ?? string.Empty);
    }
}

/// <summary>
/// Gọi bốn dịch vụ của integration-gateway theo contracts/proto/LOI.md mục 7: lỗi thường đọc như <see cref="GrpcCall"/>;
/// riêng đối tác từ chối có chủ đích (FAILED_PRECONDITION, ErrorInfo.metadata integration_error_class = business) gắn chi
/// tiết <see cref="IntegrationErrors.ClassField"/> = business và partner_reason để bên gọi không thử lại.
/// </summary>
internal static class IntegrationCall
{
    private const string StatusDetailsKey = "grpc-status-details-bin";

    public static async Task<T> RunAsync<T>(Func<CallOptions, AsyncUnaryCall<T>> call, TimeSpan timeout, CancellationToken cancellationToken, bool notFoundAsNull = false)
        where T : class
    {
        try
        {
            return await GrpcCall.RunAsync(call, timeout, cancellationToken, notFoundAsNull);
        }
        catch (GdddException ex) when (ex.InnerException is RpcException { StatusCode: StatusCode.FailedPrecondition } rpc
            && ErrorClass(rpc) is { Class: IntegrationErrors.Business } info)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable,
                details: [new ErrorDetail(IntegrationErrors.ClassField, IntegrationErrors.Business), new ErrorDetail(IntegrationErrors.PartnerReasonField, info.PartnerReason ?? "unknown")],
                innerException: rpc);
        }
    }

    private static (string? Class, string? PartnerReason)? ErrorClass(RpcException rpc)
    {
        if (rpc.Trailers.GetValueBytes(StatusDetailsKey) is not { } bytes)
        {
            return null;
        }

        try
        {
            var info = Google.Rpc.Status.Parser.ParseFrom(bytes).Details
                .Where(a => a.Is(Google.Rpc.ErrorInfo.Descriptor))
                .Select(a => a.Unpack<Google.Rpc.ErrorInfo>())
                .FirstOrDefault();
            return info is null
                ? null
                : (info.Metadata.TryGetValue("integration_error_class", out var c) ? c : null,
                   info.Metadata.TryGetValue("partner_reason", out var p) ? p : null);
        }
        catch (Google.Protobuf.InvalidProtocolBufferException)
        {
            return null;
        }
    }
}
