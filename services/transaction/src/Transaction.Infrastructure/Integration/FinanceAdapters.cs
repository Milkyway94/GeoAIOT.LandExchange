using Gddd.Errors;
using Transaction.Application;

namespace Transaction.Infrastructure.Integration;

/// <summary>
/// Cổng thanh toán Dịch vụ công quốc gia qua integration-gateway. CHỜ HỢP ĐỒNG: contracts/proto/gddd/integrationgateway chỉ
/// có IlisService, chưa có dịch vụ thanh toán (báo cáo T3.2, mục "Cần sửa hợp đồng"). Không gọi thẳng hệ thống ngoài: trả
/// INTEGRATION_NOT_CONNECTED (503) tới khi có RPC.
/// </summary>
public sealed class PendingContractPaymentGateway : IPaymentGateway
{
    /// <inheritdoc />
    public Task<GatewayPaymentSession> CreatePaymentAsync(GatewayPaymentRequest request, CancellationToken cancellationToken) =>
        throw new GdddException(ErrorCodes.IntegrationNotConnected, details: [new ErrorDetail("payment_gateway", "contract_pending")]);
}

/// <summary>Sao kê Kho bạc qua integration-gateway. CHỜ HỢP ĐỒNG như <see cref="PendingContractPaymentGateway"/>.</summary>
public sealed class PendingContractTreasurySource : ITreasuryStatementSource
{
    /// <inheritdoc />
    public Task<IReadOnlyList<TreasuryStatementLine>> ListAsync(DateTimeOffset windowStart, DateTimeOffset windowEnd, CancellationToken cancellationToken) =>
        throw new GdddException(ErrorCodes.IntegrationNotConnected, details: [new ErrorDetail("treasury", "contract_pending")]);
}
