namespace LandParcel.Application;

/// <summary>
/// Trạng thái đầu nối iLIS theo integration-gateway (gRPC <c>IlisService.GetIlisAvailability</c>, docs/04 QT-P6),
/// cho <c>meta.ilis_available</c> và <c>meta.ilis_synced_at</c> của GET /me/parcels.
/// </summary>
/// <param name="Available">GetIlisAvailabilityResponse.available.</param>
/// <param name="LastSuccessAt">GetIlisAvailabilityResponse.last_success_at; null khi chưa có.</param>
public sealed record IlisAvailability(bool Available, DateTimeOffset? LastSuccessAt)
{
    /// <summary>
    /// Không gọi được integration-gateway: <c>ilis_available = false</c>, <c>ilis_synced_at = null</c> theo QT-P6.
    /// Không suy ra giá trị nào khác (không lấy mốc đồng bộ của bản sao thay cho đầu nối).
    /// </summary>
    public static IlisAvailability Unknown { get; } = new(false, null);
}

/// <summary>Nguồn trạng thái đầu nối iLIS. Không ném lỗi: không gọi được thì trả <see cref="IlisAvailability.Unknown"/>.</summary>
public interface IIlisAvailabilitySource
{
    /// <summary>Trạng thái hiện thời (có thể lấy từ đệm trong thời gian cấu hình).</summary>
    Task<IlisAvailability> GetAsync(CancellationToken cancellationToken);
}
