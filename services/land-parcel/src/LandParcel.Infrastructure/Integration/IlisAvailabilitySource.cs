using Gddd.Integrationgateway.V1;
using Grpc.Core;
using LandParcel.Application;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LandParcel.Infrastructure.Integration;

/// <summary>
/// Đệm kết quả <c>GetIlisAvailability</c> dùng chung cho cả tiến trình ("bên gọi giữ đệm kết quả trong thời gian cấu
/// hình", contracts/openapi land-parcel-service, ParcelListMeta). Thời gian đệm:
/// <see cref="IntegrationGatewayOptions.AvailabilityCacheDuration"/>; 0 thì không đệm.
/// </summary>
public sealed class IlisAvailabilityCache(TimeProvider timeProvider)
{
    private Entry? _entry;

    /// <summary>Giá trị còn hạn, nếu có.</summary>
    public IlisAvailability? TryGet()
    {
        var entry = Volatile.Read(ref _entry);
        return entry is not null && timeProvider.GetUtcNow() < entry.ExpiresAt ? entry.Value : null;
    }

    /// <summary>Ghi giá trị với hạn <paramref name="duration"/>.</summary>
    public void Set(IlisAvailability value, TimeSpan duration)
    {
        if (duration > TimeSpan.Zero)
        {
            Volatile.Write(ref _entry, new Entry(value, timeProvider.GetUtcNow().Add(duration)));
        }
    }

    private sealed record Entry(IlisAvailability Value, DateTimeOffset ExpiresAt);
}

/// <summary>
/// Trạng thái đầu nối iLIS qua <c>gddd.integrationgateway.v1.IlisService/GetIlisAvailability</c> (docs/04 QT-P6):
/// <c>available</c> và <c>last_success_at</c> lấy nguyên từ gateway. Không gọi được (mọi lỗi gRPC trừ huỷ) thì
/// <see cref="IlisAvailability.Unknown"/> (false, null) theo QT-P6, không bịa giá trị. Kết quả, kể cả khi không gọi
/// được, được đệm để một gateway chậm không làm chậm mọi lần tải danh sách.
/// </summary>
public sealed partial class GrpcIlisAvailabilitySource(
    IlisService.IlisServiceClient client,
    IlisAvailabilityCache cache,
    IOptions<IntegrationGatewayOptions> options,
    ILogger<GrpcIlisAvailabilitySource> logger) : IIlisAvailabilitySource
{
    /// <inheritdoc />
    public async Task<IlisAvailability> GetAsync(CancellationToken cancellationToken)
    {
        if (cache.TryGet() is { } cached)
        {
            return cached;
        }

        IlisAvailability value;
        try
        {
            var response = await client.GetIlisAvailabilityAsync(
                new GetIlisAvailabilityRequest(),
                deadline: DateTime.UtcNow.Add(options.Value.AvailabilityCallTimeout),
                cancellationToken: cancellationToken);
            value = new IlisAvailability(response.Available, response.LastSuccessAt?.ToDateTimeOffset());
        }
        catch (RpcException ex) when (ex.StatusCode != StatusCode.Cancelled)
        {
            LogUnavailable(logger, ex.StatusCode);
            value = IlisAvailability.Unknown;
        }

        cache.Set(value, options.Value.AvailabilityCacheDuration);
        return value;
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Không đọc được trạng thái đầu nối iLIS từ integration-gateway (gRPC {StatusCode}); ilis_available = false")]
    private static partial void LogUnavailable(ILogger logger, StatusCode statusCode);
}
