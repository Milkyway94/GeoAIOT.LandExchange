using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Gddd.Document.V1;
using Gddd.Integrationgateway.V1;
using Gddd.Landparcel.V1;
using Gddd.Signing;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace LandParcel.IntegrationTests;

/// <summary>
/// Máy chủ gRPC giả lập chạy trong tiến trình (TestServer) cho document-service và integration-gateway: service
/// dùng đúng client gRPC thật (GrpcSignatureVerifier, GrpcReconcileRequestSink, GrpcIlisAvailabilitySource), chỉ
/// phía máy chủ là giả. Dữ liệu giả lập.
/// </summary>
public sealed class FakeGrpcServers : IAsyncDisposable
{
    private readonly WebApplication _app;

    private FakeGrpcServers(WebApplication app, GrpcChannel channel, FakeDocumentService documents, FakeIlisService ilis)
    {
        _app = app;
        Channel = channel;
        Documents = documents;
        Ilis = ilis;
    }

    public FakeDocumentService Documents { get; }

    public FakeIlisService Ilis { get; }

    public GrpcChannel Channel { get; }

    public static async Task<FakeGrpcServers> StartAsync()
    {
        var documents = new FakeDocumentService();
        var ilis = new FakeIlisService();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddGrpc();
        builder.Services.AddSingleton(documents);
        builder.Services.AddSingleton(ilis);
        var app = builder.Build();
        app.MapGrpcService<FakeDocumentService>();
        app.MapGrpcService<FakeIlisService>();
        await app.StartAsync();
        var server = app.GetTestServer();
        var channel = GrpcChannel.ForAddress(server.BaseAddress, new GrpcChannelOptions { HttpHandler = server.CreateHandler() });
        return new FakeGrpcServers(app, channel, documents, ilis);
    }

    public async ValueTask DisposeAsync()
    {
        Channel.Dispose();
        await _app.DisposeAsync();
    }
}

/// <summary>
/// Giả lập document-service VerifySignature như docs/09 mục 9.4a dòng "Ai băm": tự tuần tự hoá signed_object bằng
/// Gddd.Signing, băm và so với signed_digest (lệch thì digest_mismatch). signature_id "sig-invalid" không hợp lệ
/// (certificate_revoked); "sig-unavailable" trả UNAVAILABLE. Ghi lại yêu cầu đã nhận.
/// </summary>
public sealed class FakeDocumentService : DocumentService.DocumentServiceBase
{
    public ConcurrentDictionary<string, VerifySignatureRequest> Received { get; } = new(StringComparer.Ordinal);

    public override Task<VerifySignatureResponse> VerifySignature(VerifySignatureRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        Received[request.SignatureId] = request;
        switch (request.SignatureId)
        {
            case "sig-unavailable":
                throw new RpcException(new Status(StatusCode.Unavailable, "OCSP không phản hồi (giả lập)"));
            case "sig-invalid":
                return Task.FromResult(new VerifySignatureResponse { Valid = false, FailureReason = "certificate_revoked" });
        }

        if (request.SignedObject is not { } o)
        {
            return Task.FromResult(new VerifySignatureResponse { Valid = false, FailureReason = "signed_object_missing" });
        }

        var digest = new SignedAction(o.ActionCode, o.TargetType, o.TargetId, o.HasTargetVersion ? o.TargetVersion : null,
            JsonNode.Parse(o.BodyJson)!.AsObject()).Digest();
        return Task.FromResult(CryptographicOperations.FixedTimeEquals(digest, request.SignedDigest.Span)
            ? new VerifySignatureResponse { Valid = true, SignedAt = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow) }
            : new VerifySignatureResponse { Valid = false, FailureReason = "digest_mismatch" });
    }
}

/// <summary>Trạng thái đầu nối iLIS mà integration-gateway giả lập trả về.</summary>
public enum FakeIlisAvailabilityMode
{
    Available,
    Down,
    Unreachable,
}

/// <summary>
/// Giả lập integration-gateway IlisService: QueueReconcileRequest idempotent theo request_id (cùng băm, cùng công dân
/// thì created = false; khác thì ALREADY_EXISTS kèm IDEMPOTENCY_KEY_REUSED); certificate_no "CS-UNAVAILABLE" thì
/// UNAVAILABLE. GetIlisAvailability theo <see cref="AvailabilityMode"/>.
/// </summary>
public sealed class FakeIlisService : IlisService.IlisServiceBase
{
    public const string UnavailableCertificate = "CS-UNAVAILABLE (giả lập)";

    public ConcurrentDictionary<Guid, QueueReconcileRequestRequest> Received { get; } = new();

    /// <summary>ilis_parcel_id mà GetIlisParcelSnapshot trả UNAVAILABLE (INTEGRATION_UNAVAILABLE, giả lập iLIS không phản hồi).</summary>
    public const string UnavailableIlisParcel = "GL-ILIS-UNAVAILABLE";

    /// <summary>Ảnh dữ liệu GetIlisParcelSnapshot theo ilis_parcel_id; vắng thì NOT_FOUND (dữ liệu giả lập).</summary>
    public ConcurrentDictionary<string, GetIlisParcelSnapshotResponse> Snapshots { get; } = new(StringComparer.Ordinal);

    /// <summary>Số lần GetIlisParcelSnapshot theo ilis_parcel_id.</summary>
    public ConcurrentDictionary<string, int> SnapshotCalls { get; } = new(StringComparer.Ordinal);

    public override Task<GetIlisParcelSnapshotResponse> GetIlisParcelSnapshot(GetIlisParcelSnapshotRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        var key = request.ParcelKeyCase == GetIlisParcelSnapshotRequest.ParcelKeyOneofCase.IlisParcelId
            ? request.IlisParcelId
            : $"{request.Location.AdminUnitCode}/{request.Location.MapSheetNo}/{request.Location.ParcelNo}";
        SnapshotCalls.AddOrUpdate(key, 1, (_, n) => n + 1);
        if (key == UnavailableIlisParcel)
        {
            throw Gddd.Errors.GrpcErrors.ToRpcException(new Gddd.Errors.GdddException(Gddd.Errors.ErrorCodes.IntegrationUnavailable));
        }

        return Snapshots.TryGetValue(key, out var snapshot)
            ? Task.FromResult(snapshot)
            : throw new RpcException(new Status(StatusCode.NotFound, "iLIS không có thửa (giả lập)"));
    }

    public FakeIlisAvailabilityMode AvailabilityMode { get; set; } = FakeIlisAvailabilityMode.Available;

    public DateTimeOffset LastSuccessAt { get; set; } = new(2026, 12, 1, 3, 0, 0, TimeSpan.Zero);

    public override Task<QueueReconcileRequestResponse> QueueReconcileRequest(QueueReconcileRequestRequest request, ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.CertificateNo == UnavailableCertificate)
        {
            throw new RpcException(new Status(StatusCode.Unavailable, "CSDL không phản hồi (giả lập)"));
        }

        var id = Guid.Parse(request.RequestId);
        var existing = Received.GetOrAdd(id, request);
        if (!ReferenceEquals(existing, request)
            && (existing.PayloadSha256 != request.PayloadSha256 || existing.CitizenId != request.CitizenId))
        {
            throw new RpcException(new Status(StatusCode.AlreadyExists, "IDEMPOTENCY_KEY_REUSED"));
        }

        return Task.FromResult(new QueueReconcileRequestResponse
        {
            SyncErrorId = Guid.CreateVersion7().ToString("D"),
            RequestId = request.RequestId,
            Status = SyncErrorStatus.Open,
            Created = ReferenceEquals(existing, request),
        });
    }

    public override Task<GetIlisAvailabilityResponse> GetIlisAvailability(GetIlisAvailabilityRequest request, ServerCallContext context)
    {
        return AvailabilityMode switch
        {
            FakeIlisAvailabilityMode.Unreachable => throw new RpcException(new Status(StatusCode.Unavailable, "gateway không phản hồi (giả lập)")),
            FakeIlisAvailabilityMode.Down => Task.FromResult(new GetIlisAvailabilityResponse { Available = false, LastSuccessAt = Timestamp.FromDateTimeOffset(LastSuccessAt) }),
            _ => Task.FromResult(new GetIlisAvailabilityResponse { Available = true, LastSuccessAt = Timestamp.FromDateTimeOffset(LastSuccessAt) }),
        };
    }
}
