using System.Text.Json.Nodes;
using Gddd.Document.V1;
using Gddd.Errors;
using Gddd.Integrationgateway.V1;
using Gddd.Landparcel.V1;
using Gddd.Signing;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using LandParcel.Application;
using LandParcel.Application.Commands;
using LandParcel.Infrastructure.Integration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LandParcel.UnitTests;

/// <summary>
/// Client gRPC của land-parcel (document-service VerifySignature, integration-gateway QueueReconcileRequest và
/// GetIlisAvailability) chạy trên <see cref="FakeCallInvoker"/>: kiểm thông điệp gửi đi và cách đổi mã lỗi gRPC
/// sang mã lỗi REST (docs/04 QT-R7, QT-P5, QT-P6). Dữ liệu giả lập.
/// </summary>
public sealed class GrpcClientTests
{
    private static readonly Guid RequestId = Guid.Parse("0195f000-0000-7000-8000-00000000e001");
    private static readonly Guid CitizenId = Guid.Parse("0195f000-0000-7000-8000-00000000e002");
    private static readonly byte[] Hash = new byte[32];
    private static readonly ReconcileRequestInput Input = new("CS 1 (giả lập)", null, "12", "92TA", null);

    private static GrpcReconcileRequestSink Sink(FakeCallInvoker invoker) =>
        new(new IlisService.IlisServiceClient(invoker), Options.Create(new IntegrationGatewayOptions()), NullLogger<GrpcReconcileRequestSink>.Instance);

    private static QueueReconcileRequestResponse Queued(bool created, SyncErrorStatus status = SyncErrorStatus.Open, Guid? requestId = null) => new()
    {
        SyncErrorId = Guid.CreateVersion7().ToString("D"),
        RequestId = (requestId ?? RequestId).ToString("D"),
        Status = status,
        Created = created,
    };

    [Fact]
    public async Task Verifier_sends_signed_object_and_digest_and_returns_invalid_without_throwing()
    {
        var invoker = new FakeCallInvoker();
        invoker.On<VerifySignatureRequest, VerifySignatureResponse>("VerifySignature",
            _ => new VerifySignatureResponse { Valid = false, FailureReason = "digest_mismatch" });
        var verifier = new GrpcSignatureVerifier(new DocumentService.DocumentServiceClient(invoker), Options.Create(new DocumentOptions()));
        var signed = SignedActionDigest.Create("restriction.release", "parcel_restriction", "r-1", "\"2\"", new JsonObject
        {
            ["release_note"] = "x",
            ["signature"] = new JsonObject { ["signature_id"] = "S" },
        });

        var result = await verifier.VerifyAsync("S", "C", CitizenId, signed, TestContext.Current.CancellationToken);

        Assert.False(result.Valid);
        Assert.Equal("digest_mismatch", result.FailureReason);
        var sent = Assert.IsType<VerifySignatureRequest>(Assert.Single(invoker.Requests));
        Assert.Equal(signed.Digest, sent.SignedDigest.ToByteArray());
        Assert.Equal("2", sent.SignedObject.TargetVersion);
        Assert.Equal("{\"release_note\":\"x\"}", sent.SignedObject.BodyJson);

        // Bên nhận tuần tự hoá lại signed_object phải ra đúng signed_digest (docs/09 mục 9.4a, "Ai băm").
        var o = sent.SignedObject;
        Assert.Equal(sent.SignedDigest.ToByteArray(),
            new SignedAction(o.ActionCode, o.TargetType, o.TargetId, o.TargetVersion, JsonNode.Parse(o.BodyJson)!.AsObject()).Digest());
    }

    [Fact]
    public void Verifier_omits_target_version_when_signed_action_has_none()
    {
        var signed = SignedActionDigest.Create("restriction.lift", "land_parcel", "p-1", null, null);
        var request = GrpcSignatureVerifier.BuildRequest("S", "C", CitizenId, signed);
        Assert.False(request.SignedObject.HasTargetVersion);
        Assert.Equal("{}", request.SignedObject.BodyJson);
    }

    [Theory]
    [InlineData(StatusCode.Unavailable)]
    [InlineData(StatusCode.DeadlineExceeded)]
    [InlineData(StatusCode.Unimplemented)]
    public async Task Verifier_that_cannot_check_is_integration_unavailable(StatusCode code)
    {
        var invoker = new FakeCallInvoker();
        invoker.On<VerifySignatureRequest, VerifySignatureResponse>("VerifySignature", _ => throw new RpcException(new Status(code, "giả lập")));
        var verifier = new GrpcSignatureVerifier(new DocumentService.DocumentServiceClient(invoker), Options.Create(new DocumentOptions()));
        var signed = SignedActionDigest.Create("restriction.release", "parcel_restriction", "r-1", "1", null);

        var ex = await Assert.ThrowsAsync<GdddException>(() => verifier.VerifyAsync("S", "C", CitizenId, signed, TestContext.Current.CancellationToken));
        Assert.Equal(ErrorCodes.IntegrationUnavailable, ex.Code);
    }

    [Fact]
    public async Task Reconcile_sink_returns_status_only_when_gateway_confirms()
    {
        var invoker = new FakeCallInvoker();
        invoker.On<QueueReconcileRequestRequest, QueueReconcileRequestResponse>("QueueReconcileRequest", _ => Queued(created: true));

        var result = await Sink(invoker).EnqueueAsync(RequestId, CitizenId, Input, Hash, TestContext.Current.CancellationToken);

        Assert.Equal(new ReconcileQueueResult("open", Replayed: false), result);
        var sent = Assert.IsType<QueueReconcileRequestRequest>(Assert.Single(invoker.Requests));
        Assert.Equal(RequestId.ToString("D"), sent.RequestId);
        Assert.Equal(CitizenId.ToString("D"), sent.CitizenId);
        Assert.Equal(32, sent.PayloadSha256.Length);
        Assert.Equal("CS 1 (giả lập)", sent.CertificateNo);
        Assert.False(sent.HasMapSheetNo);
        Assert.Equal("12", sent.ParcelNo);
        Assert.Equal("92TA", sent.AdminUnitCode);
        Assert.False(sent.HasNote);
    }

    [Theory]
    [InlineData(SyncErrorStatus.Investigating, "investigating")]
    [InlineData(SyncErrorStatus.Resolved, "resolved")]
    [InlineData(SyncErrorStatus.Ignored, "ignored")]
    public async Task Reconcile_sink_replay_returns_current_status(SyncErrorStatus status, string expected)
    {
        var invoker = new FakeCallInvoker();
        invoker.On<QueueReconcileRequestRequest, QueueReconcileRequestResponse>("QueueReconcileRequest", _ => Queued(created: false, status));

        var result = await Sink(invoker).EnqueueAsync(RequestId, CitizenId, Input, Hash, TestContext.Current.CancellationToken);

        Assert.Equal(new ReconcileQueueResult(expected, Replayed: true), result);
    }

    [Theory]
    [InlineData(StatusCode.AlreadyExists, ErrorCodes.IdempotencyKeyReused)]
    [InlineData(StatusCode.Unavailable, ErrorCodes.IntegrationUnavailable)]
    [InlineData(StatusCode.DeadlineExceeded, ErrorCodes.IntegrationUnavailable)]
    [InlineData(StatusCode.Internal, ErrorCodes.IntegrationUnavailable)]
    [InlineData(StatusCode.InvalidArgument, ErrorCodes.ValidationFailed)]
    public async Task Reconcile_sink_maps_grpc_errors(StatusCode code, string expected)
    {
        var invoker = new FakeCallInvoker();
        invoker.On<QueueReconcileRequestRequest, QueueReconcileRequestResponse>("QueueReconcileRequest", _ => throw new RpcException(new Status(code, "giả lập")));

        var ex = await Assert.ThrowsAsync<GdddException>(() => Sink(invoker).EnqueueAsync(RequestId, CitizenId, Input, Hash, TestContext.Current.CancellationToken));
        Assert.Equal(expected, ex.Code);
    }

    [Fact]
    public async Task Reconcile_sink_rejects_unconfirmed_response()
    {
        var mismatched = new FakeCallInvoker();
        mismatched.On<QueueReconcileRequestRequest, QueueReconcileRequestResponse>("QueueReconcileRequest", _ => Queued(true, requestId: Guid.CreateVersion7()));
        var unspecified = new FakeCallInvoker();
        unspecified.On<QueueReconcileRequestRequest, QueueReconcileRequestResponse>("QueueReconcileRequest", _ => Queued(true, SyncErrorStatus.Unspecified));

        foreach (var invoker in new[] { mismatched, unspecified })
        {
            var ex = await Assert.ThrowsAsync<GdddException>(() => Sink(invoker).EnqueueAsync(RequestId, CitizenId, Input, Hash, TestContext.Current.CancellationToken));
            Assert.Equal(ErrorCodes.IntegrationUnavailable, ex.Code);
        }
    }

    [Fact]
    public async Task Reconcile_sink_requires_32_byte_hash()
    {
        var invoker = new FakeCallInvoker();
        await Assert.ThrowsAsync<ArgumentException>(() => Sink(invoker).EnqueueAsync(RequestId, CitizenId, Input, new byte[31], TestContext.Current.CancellationToken));
        Assert.Empty(invoker.Requests);
    }

    [Fact]
    public async Task Availability_is_taken_from_gateway_and_cached_for_configured_duration()
    {
        var at = new DateTimeOffset(2026, 12, 10, 1, 2, 3, TimeSpan.Zero);
        var invoker = new FakeCallInvoker();
        invoker.On<GetIlisAvailabilityRequest, GetIlisAvailabilityResponse>("GetIlisAvailability",
            _ => new GetIlisAvailabilityResponse { Available = true, LastSuccessAt = Timestamp.FromDateTimeOffset(at) });
        var time = new ManualTimeProvider(at);
        var source = Availability(invoker, time, TimeSpan.FromSeconds(30));

        Assert.Equal(new IlisAvailability(true, at), await source.GetAsync(TestContext.Current.CancellationToken));
        time.Advance(TimeSpan.FromSeconds(29));
        Assert.Equal(new IlisAvailability(true, at), await source.GetAsync(TestContext.Current.CancellationToken));
        Assert.Single(invoker.Requests);
        time.Advance(TimeSpan.FromSeconds(2));
        await source.GetAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, invoker.Requests.Count);
    }

    [Fact]
    public async Task Availability_without_last_success_is_null()
    {
        var invoker = new FakeCallInvoker();
        invoker.On<GetIlisAvailabilityRequest, GetIlisAvailabilityResponse>("GetIlisAvailability", _ => new GetIlisAvailabilityResponse { Available = false });
        var source = Availability(invoker, new ManualTimeProvider(DateTimeOffset.UnixEpoch), TimeSpan.Zero);

        Assert.Equal(new IlisAvailability(false, null), await source.GetAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(StatusCode.Unavailable)]
    [InlineData(StatusCode.DeadlineExceeded)]
    [InlineData(StatusCode.Unimplemented)]
    public async Task Unreachable_gateway_gives_false_and_null(StatusCode code)
    {
        var invoker = new FakeCallInvoker();
        invoker.On<GetIlisAvailabilityRequest, GetIlisAvailabilityResponse>("GetIlisAvailability", _ => throw new RpcException(new Status(code, "giả lập")));
        var source = Availability(invoker, new ManualTimeProvider(DateTimeOffset.UnixEpoch), TimeSpan.Zero);

        Assert.Same(IlisAvailability.Unknown, await source.GetAsync(TestContext.Current.CancellationToken));
        Assert.Equal(new IlisAvailability(false, null), IlisAvailability.Unknown);
    }

    private static GrpcIlisAvailabilitySource Availability(FakeCallInvoker invoker, TimeProvider time, TimeSpan cache) =>
        new(new IlisService.IlisServiceClient(invoker), new IlisAvailabilityCache(time),
            Options.Create(new IntegrationGatewayOptions { AvailabilityCacheDuration = cache }), NullLogger<GrpcIlisAvailabilitySource>.Instance);
}

/// <summary>Đồng hồ chỉnh tay cho kiểm thử đệm.</summary>
internal sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now = _now.Add(by);
}

/// <summary>
/// CallInvoker giả: mỗi phương thức unary trả theo hàm đăng ký, hàm ném <see cref="RpcException"/> thì lời gọi lỗi
/// như qua mạng. Ghi lại yêu cầu đã gửi.
/// </summary>
internal sealed class FakeCallInvoker : CallInvoker
{
    private readonly Dictionary<string, Func<object, object>> _handlers = new(StringComparer.Ordinal);

    public List<object> Requests { get; } = [];

    public void On<TRequest, TResponse>(string method, Func<TRequest, TResponse> handler)
        where TResponse : class =>
        _handlers[method] = r => handler((TRequest)r);

    public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(
        Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request)
    {
        Requests.Add(request);
        Task<TResponse> response;
        try
        {
            response = _handlers.TryGetValue(method.Name, out var handler)
                ? Task.FromResult((TResponse)handler(request))
                : throw new RpcException(new Status(StatusCode.Unimplemented, method.Name));
        }
        catch (RpcException ex)
        {
            response = Task.FromException<TResponse>(ex);
        }

        return new AsyncUnaryCall<TResponse>(response, Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { });
    }

    public override TResponse BlockingUnaryCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request) =>
        throw new NotSupportedException();

    public override AsyncServerStreamingCall<TResponse> AsyncServerStreamingCall<TRequest, TResponse>(
        Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request) => throw new NotSupportedException();

    public override AsyncClientStreamingCall<TRequest, TResponse> AsyncClientStreamingCall<TRequest, TResponse>(
        Method<TRequest, TResponse> method, string? host, CallOptions options) => throw new NotSupportedException();

    public override AsyncDuplexStreamingCall<TRequest, TResponse> AsyncDuplexStreamingCall<TRequest, TResponse>(
        Method<TRequest, TResponse> method, string? host, CallOptions options) => throw new NotSupportedException();
}
