using System.Collections.Concurrent;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Transaction.Application;
using Ig = Gddd.Integrationgateway.V1;

namespace Transaction.Integration.Tests;

/// <summary>
/// integration-gateway giả: một máy chủ gRPC thật trong tiến trình (TestServer) phục vụ PaymentGatewayService,
/// TreasuryService, NotaryService, TaxService của contracts/proto. Service dùng client gRPC thật trỏ vào đây, nên kiểm thử
/// đi qua đúng ánh xạ thông điệp. DỮ LIỆU GIẢ LẬP.
/// </summary>
public sealed class FakeIntegrationGateway : IAsyncDisposable
{
    private WebApplication? _app;
    private GrpcChannel? _channel;

    /// <summary>Yêu cầu tạo phiên thanh toán đã nhận.</summary>
    public ConcurrentQueue<Ig.CreatePaymentRequestRequest> PaymentRequests { get; } = new();

    /// <summary>Bút toán sao kê giả lập.</summary>
    public ConcurrentBag<TreasuryStatementLine> Lines { get; } = [];

    /// <summary>Mục e_treasury_ref đã xếp, theo treasury_reconciliation_id.</summary>
    public ConcurrentDictionary<string, Ig.QueueTreasuryRefMismatchRequest> Queued { get; } = new();

    /// <summary>Mục e_treasury_ref đã đóng.</summary>
    public ConcurrentDictionary<string, Ig.CloseTreasuryRefMismatchRequest> Closed { get; } = new();

    /// <summary>Hồ sơ công chứng đã nhận, theo dossier_ref.</summary>
    public ConcurrentDictionary<string, Ig.SubmitNotaryDossierRequest> Dossiers { get; } = new();

    /// <summary>case_id (trường 8) đã nhận kèm tờ khai, theo declaration_ref.</summary>
    public ConcurrentDictionary<string, string> TaxCaseIds { get; } = new();

    /// <summary>Tờ khai thuế đã nhận, theo declaration_ref.</summary>
    public ConcurrentDictionary<string, Ig.SubmitTaxDeclarationRequest> Declarations { get; } = new();

    /// <summary>case_code mà tổ chức công chứng giả từ chối có chủ đích (FAILED_PRECONDITION, business; LOI.md mục 7).</summary>
    public ConcurrentDictionary<string, bool> NotaryRefuses { get; } = new();

    /// <summary>Kênh gRPC tới máy chủ giả.</summary>
    public GrpcChannel Channel => _channel ?? throw new InvalidOperationException("Chưa khởi động integration-gateway giả.");

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddGrpc();
        builder.Services.AddSingleton(this);
        _app = builder.Build();
        _app.MapGrpcService<PaymentService>();
        _app.MapGrpcService<TreasuryService>();
        _app.MapGrpcService<NotaryService>();
        _app.MapGrpcService<TaxService>();
        await _app.StartAsync();
        var server = _app.GetTestServer();
        _channel = GrpcChannel.ForAddress(server.BaseAddress, new GrpcChannelOptions { HttpHandler = server.CreateHandler() });
    }

    /// <summary>Thêm bút toán ghi có vào tài khoản (DỮ LIỆU GIẢ LẬP).</summary>
    public TreasuryStatementLine Credit(string memo, long amount, string? treasuryRef = null)
    {
        var at = DateTimeOffset.UtcNow.AddMinutes(-5);
        var line = new TreasuryStatementLine(treasuryRef ?? "KB-GL-" + Guid.NewGuid().ToString("N")[..12], "GL-ACC", "credit", amount, memo, ValueDate(at), at);
        Lines.Add(line);
        return line;
    }

    /// <summary>Thêm bút toán ghi nợ (chi ra từ tài khoản tạm giữ).</summary>
    public TreasuryStatementLine Debit(string treasuryRef, long amount)
    {
        var at = DateTimeOffset.UtcNow.AddMinutes(-1);
        var line = new TreasuryStatementLine(treasuryRef, "GL-HOLD", "debit", amount, null, ValueDate(at), at);
        Lines.Add(line);
        return line;
    }

    public async ValueTask DisposeAsync()
    {
        _channel?.Dispose();
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }

    private static DateOnly ValueDate(DateTimeOffset at) => DateOnly.FromDateTime(Gddd.Time.VietnamTime.ToDisplay(at).DateTime);

    private static Gddd.Common.V1.CalendarDate Date(DateOnly d) => new() { Year = d.Year, Month = d.Month, Day = d.Day };

    private static DateOnly Date(Gddd.Common.V1.CalendarDate d) => new(d.Year, d.Month, d.Day);

    private static RpcException BusinessRejection(string partnerReason) =>
        new(new Status(StatusCode.FailedPrecondition, "INTEGRATION_UNAVAILABLE"), ErrorTrailers(StatusCode.FailedPrecondition, "INTEGRATION_UNAVAILABLE", partnerReason));

    // ErrorInfo theo contracts/proto/LOI.md (domain gddd-cantho) trong google.rpc.Status ở trailer grpc-status-details-bin.
    private static Metadata ErrorTrailers(StatusCode code, string reason, string? partnerReason)
    {
        var info = new Google.Rpc.ErrorInfo { Reason = reason, Domain = "gddd-cantho" };
        if (partnerReason is not null)
        {
            info.Metadata["integration_error_class"] = "business";
            info.Metadata["partner_reason"] = partnerReason;
        }

        var status = new Google.Rpc.Status { Code = (int)code, Message = reason };
        status.Details.Add(Any.Pack(info));
        return new Metadata { { "grpc-status-details-bin", Google.Protobuf.MessageExtensions.ToByteArray(status) } };
    }

    private sealed class PaymentService(FakeIntegrationGateway gateway) : Ig.PaymentGatewayService.PaymentGatewayServiceBase
    {
        public override Task<Ig.CreatePaymentRequestResponse> CreatePaymentRequest(Ig.CreatePaymentRequestRequest request, ServerCallContext context)
        {
            if (request.ExpiresAt is null)
            {
                // Như bộ chuyển đổi T3.1 của integration-gateway: yêu cầu không có hạn bị từ chối (payment_gateway_service.proto).
                throw new RpcException(new Status(StatusCode.InvalidArgument, "expires_at bắt buộc"));
            }

            gateway.PaymentRequests.Enqueue(request);
            var now = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow);
            return Task.FromResult(new Ig.CreatePaymentRequestResponse
            {
                PaymentRequest = new Ig.PaymentRequest
                {
                    PaymentRequestId = Guid.NewGuid().ToString("D"),
                    OrderCode = request.OrderCode,
                    AmountVnd = request.AmountVnd,
                    TransferMemo = request.TransferMemo,
                    Status = "created",
                    RedirectUrl = "https://thanhtoan.gia-lap.invalid/pay/" + Guid.Parse(request.PaymentTransactionId).ToString("N"),
                    ExpiresAt = request.ExpiresAt ?? now,
                    CreatedAt = now,
                },
            });
        }
    }

    private sealed class TreasuryService(FakeIntegrationGateway gateway) : Ig.TreasuryService.TreasuryServiceBase
    {
        public override Task<Ig.ListStatementEntriesResponse> ListStatementEntries(Ig.ListStatementEntriesRequest request, ServerCallContext context)
        {
            var from = Date(request.ValueDateFrom);
            var to = Date(request.ValueDateTo);
            var response = new Ig.ListStatementEntriesResponse { FetchedAt = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow) };
            response.Entries.AddRange(gateway.Lines.Where(l => l.ValueDate >= from && l.ValueDate <= to).Select(l => new Ig.TreasuryStatementEntry
            {
                TreasuryRef = l.TreasuryRef,
                AccountNo = l.AccountNo ?? string.Empty,
                Direction = l.Direction,
                AmountVnd = l.AmountVnd,
                Memo = l.Memo ?? string.Empty,
                ValueDate = Date(l.ValueDate),
                OccurredAt = Timestamp.FromDateTimeOffset(l.OccurredAt),
            }));
            return Task.FromResult(response);
        }

        public override Task<Ig.QueueTreasuryRefMismatchResponse> QueueTreasuryRefMismatch(Ig.QueueTreasuryRefMismatchRequest request, ServerCallContext context)
        {
            var created = gateway.Queued.TryAdd(request.TreasuryReconciliationId, request);
            return Task.FromResult(new Ig.QueueTreasuryRefMismatchResponse { SyncErrorId = "gl-" + request.TreasuryReconciliationId, Created = created });
        }

        public override Task<Ig.CloseTreasuryRefMismatchResponse> CloseTreasuryRefMismatch(Ig.CloseTreasuryRefMismatchRequest request, ServerCallContext context)
        {
            if (!gateway.Queued.ContainsKey(request.TreasuryReconciliationId))
            {
                throw new RpcException(new Status(StatusCode.NotFound, "chưa xếp hàng"));
            }

            gateway.Closed[request.TreasuryReconciliationId] = request;
            return Task.FromResult(new Ig.CloseTreasuryRefMismatchResponse { SyncErrorId = "gl-" + request.TreasuryReconciliationId });
        }
    }

    private sealed class NotaryService(FakeIntegrationGateway gateway) : Ig.NotaryService.NotaryServiceBase
    {
        public override Task<Ig.SubmitNotaryDossierResponse> SubmitNotaryDossier(Ig.SubmitNotaryDossierRequest request, ServerCallContext context)
        {
            if (gateway.NotaryRefuses.ContainsKey(request.CaseCode))
            {
                throw BusinessRejection("NOTARY_NOT_ACCEPTED_GIA_LAP");
            }

            if (gateway.Dossiers.TryGetValue(request.DossierRef, out var previous) && !previous.Equals(request))
            {
                throw new RpcException(new Status(StatusCode.AlreadyExists, "IDEMPOTENCY_KEY_REUSED"), ErrorTrailers(StatusCode.AlreadyExists, "IDEMPOTENCY_KEY_REUSED", null));
            }

            gateway.Dossiers[request.DossierRef] = request;
            return Task.FromResult(new Ig.SubmitNotaryDossierResponse
            {
                Dossier = new Ig.NotaryDossier
                {
                    DossierId = "CC-GL-" + request.DossierRef[..8],
                    DossierRef = request.DossierRef,
                    CaseCode = request.CaseCode,
                    Status = "received",
                    ReceivedAt = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow),
                },
            });
        }
    }

    private sealed class TaxService(FakeIntegrationGateway gateway) : Ig.TaxService.TaxServiceBase
    {
        public override Task<Ig.SubmitTaxDeclarationResponse> SubmitTaxDeclaration(Ig.SubmitTaxDeclarationRequest request, ServerCallContext context)
        {
            // tax_service.proto (task T3.C2): case_id là trường 8, bắt buộc; metadata x-gddd-case-id không còn dùng.
            var caseId = request.CaseId;
            if (!Guid.TryParse(caseId, out _) || context.RequestHeaders.GetValue("x-gddd-case-id") is not null)
            {
                throw new RpcException(new Status(StatusCode.InvalidArgument, "VALIDATION_FAILED"), ErrorTrailers(StatusCode.InvalidArgument, "VALIDATION_FAILED", null));
            }

            gateway.TaxCaseIds[request.DeclarationRef] = caseId;
            gateway.Declarations[request.DeclarationRef] = request;
            return Task.FromResult(new Ig.SubmitTaxDeclarationResponse
            {
                Declaration = new Ig.TaxDeclaration
                {
                    DeclarationId = "TK-GL-" + request.DeclarationRef[..8],
                    DeclarationRef = request.DeclarationRef,
                    CaseCode = request.CaseCode,
                    Status = "received",
                    ReceivedAt = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow),
                },
            });
        }
    }
}
