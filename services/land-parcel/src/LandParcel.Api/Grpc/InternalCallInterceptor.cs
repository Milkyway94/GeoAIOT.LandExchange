using Gddd.DataScope;
using Gddd.Errors;
using Grpc.Core;
using Grpc.Core.Interceptors;
using LandParcel.Application;

namespace LandParcel.Api.Grpc;

/// <summary>
/// Gắn ngữ cảnh cho lời gọi gRPC nội bộ và đổi <see cref="GdddException"/> sang RpcException theo
/// contracts/proto/LOI.md. CẦN CHỐT: T0.5-INTERNAL-AUTH — xác thực giữa service (mTLS, token dịch vụ) chưa
/// chốt; lời gọi nội bộ dùng phạm vi tài khoản dịch vụ "grpc-internal". Không mở cổng gRPC ra ngoài gateway.
/// </summary>
public sealed class InternalCallInterceptor : Interceptor
{
    /// <summary>Tên tiến trình trong nhật ký.</summary>
    public const string ProcessName = "grpc-internal";

    /// <inheritdoc />
    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request,
        ServerCallContext context,
        UnaryServerMethod<TRequest, TResponse> continuation)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(continuation);
        var services = context.GetHttpContext().RequestServices;
        services.GetRequiredService<DataScopeAccessor>().Set(DataScopeContext.ForServiceAccount(ProcessName));
        var actor = services.GetRequiredService<ActorContext>();
        actor.SetSystem(ProcessName);
        actor.RequestId = context.GetHttpContext().TraceIdentifier;
        try
        {
            return await continuation(request, context);
        }
        catch (GdddException ex)
        {
            throw GrpcErrors.ToRpcException(ex);
        }
        catch (Exception ex) when (ex is not RpcException && DatabaseErrors.TryTranslate(ex, out var translated))
        {
            throw GrpcErrors.ToRpcException(translated);
        }
    }
}
