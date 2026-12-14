using System.Text.Json.Nodes;
using Gddd.Outbox;
using LandParcel.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandParcel.Application;

/// <summary>
/// Phát parcel.trade_status_changed (docs/04 QT-R8, contracts/events v1) cho MỌI thửa có trade_status đổi
/// trong một lần SaveChanges, qua outbox cùng giao dịch. Gọi từ bộ chặn SaveChanges của DbContext nên không
/// phụ thuộc lệnh nào làm đổi (khoá do lệch iLIS, ghi nhận, sửa, gỡ văn bản ngăn chặn, ảnh dữ liệu iLIS, mở
/// khoá sau xử lý lỗi đồng bộ, SetParcelCaseHold).
/// </summary>
public static class TradeStatusEvents
{
    /// <summary>Tên sự kiện.</summary>
    public const string EventName = "parcel.trade_status_changed";

    /// <summary>Thêm sự kiện cho mỗi thửa đang theo dõi có trade_status khác giá trị gốc.</summary>
    /// <returns>Số sự kiện đã thêm.</returns>
    public static int EnqueueChanges(DbContext context, ActorContext actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(actor);
        context.ChangeTracker.DetectChanges();
        var changed = context.ChangeTracker.Entries<Parcel>()
            .Where(e => e.State == EntityState.Modified)
            .Select(e => (Parcel: e.Entity, From: e.Property(p => p.TradeStatus).OriginalValue))
            .Where(x => x.From != x.Parcel.TradeStatus)
            .ToList();
        foreach (var (parcel, from) in changed)
        {
            OutboxWriter.Enqueue(context, EventName, OutboxWriter.FormatAggregateId(parcel.Id), actor.ToEventActor(), actor.RequestId, now,
                new JsonObject
                {
                    ["parcel_id"] = parcel.Id.ToString("D"),
                    ["admin_unit_code"] = parcel.AdminUnitCode,
                    ["from_status"] = EnumText.Of(from),
                    ["to_status"] = EnumText.Of(parcel.TradeStatus),
                    ["trade_status_reason"] = string.IsNullOrWhiteSpace(parcel.TradeStatusReason) ? null : parcel.TradeStatusReason,
                });
        }

        return changed.Count;
    }
}
