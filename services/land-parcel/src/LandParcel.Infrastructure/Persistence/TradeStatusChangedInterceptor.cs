using LandParcel.Application;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace LandParcel.Infrastructure.Persistence;

/// <summary>
/// Trước mỗi SaveChanges của <see cref="LandParcelDbContext"/>: thêm parcel.trade_status_changed vào outbox cho
/// mọi thửa đổi trade_status (<see cref="TradeStatusEvents"/>), cùng giao dịch với thay đổi. Một thể hiện dùng
/// chung (không giữ trạng thái); người gọi và đồng hồ lấy từ chính DbContext của phạm vi.
/// </summary>
public sealed class TradeStatusChangedInterceptor : SaveChangesInterceptor
{
    /// <summary>Thể hiện dùng chung.</summary>
    public static TradeStatusChangedInterceptor Instance { get; } = new();

    /// <inheritdoc />
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Enqueue(eventData);
        return result;
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Enqueue(eventData);
        return ValueTask.FromResult(result);
    }

    private static void Enqueue(DbContextEventData eventData)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is LandParcelDbContext context)
        {
            TradeStatusEvents.EnqueueChanges(context, context.Actor, context.Clock.GetUtcNow());
        }
    }
}
