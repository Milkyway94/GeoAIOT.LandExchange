using LandParcel.Domain;

namespace LandParcel.Application;

/// <summary>Thay đổi trên chủ sử dụng của bản sao.</summary>
/// <param name="Changed">Có thay đổi.</param>
/// <param name="Added">Số chủ sử dụng mới.</param>
/// <param name="Closed">Số chủ sử dụng đóng hiệu lực.</param>
public sealed record OwnerChanges(bool Changed, int Added, int Closed)
{
    /// <summary>Không đổi.</summary>
    public static OwnerChanges None { get; } = new(false, 0, 0);

    /// <summary>Các dòng chủ sử dụng mới thêm (để gắn citizen_id theo docs/04 QT-P1a trước khi lưu).</summary>
    public IReadOnlyList<ParcelOwner> AddedOwners { get; init; } = [];
}

/// <summary>
/// Sao danh sách chủ sử dụng theo iLIS (đọc đầy đủ qua IlisService của integration-gateway) vào bản sao: chủ
/// mới thì thêm, chủ không còn trên iLIS thì đóng hiệu lực (không xoá, giữ lịch sử). Dùng chung cho ảnh dữ
/// liệu iLIS và cho quyết định "xác nhận theo hệ thống ngoài" của cán bộ (QT-I2).
/// </summary>
public static class OwnerReplica
{
    /// <summary>Áp <paramref name="details"/> vào chủ sử dụng đang hiệu lực của <paramref name="parcel"/> (đã nạp Owners).</summary>
    /// <param name="db">Cửa vào dữ liệu (thêm dòng parcel_owner).</param>
    /// <param name="parcel">Thửa.</param>
    /// <param name="details">Chủ sử dụng theo iLIS, theo thứ tự iLIS trả.</param>
    /// <param name="maskedFor">Số định danh đã che ứng với băm (có thể null).</param>
    /// <param name="today">Ngày hiệu lực (giờ Việt Nam).</param>
    /// <param name="syncedAt">Thời điểm đồng bộ.</param>
    public static OwnerChanges Apply(
        ILandParcelDb db,
        Parcel parcel,
        IReadOnlyList<IlisLandUserDetail> details,
        Func<byte[]?, string?> maskedFor,
        DateOnly today,
        DateTimeOffset syncedAt)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(parcel);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(maskedFor);
        var current = parcel.Owners.Where(o => o.IsCurrent).ToList();
        var byKey = current.GroupBy(KeyOf, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var keep = new HashSet<string>(StringComparer.Ordinal);
        var addedOwners = new List<ParcelOwner>();
        var closed = 0;
        for (var i = 0; i < details.Count; i++)
        {
            var d = details[i];
            var key = Key(d.OwnerKind, d.NationalIdHash, d.FullName);
            keep.Add(key);
            var masked = maskedFor(d.NationalIdHash);
            if (byKey.TryGetValue(key, out var existing))
            {
                existing.ApplyIlis(d.OwnerKind, d.ShareRatio, masked, syncedAt);
                continue;
            }

            // CẦN CHỐT: CC-144 (mã cũ T1.6b-OWNER-PRIMARY) — iLIS không có cờ chủ sử dụng chính; mặc định người
            // đầu danh sách.
            var owner = ParcelOwner.FromIlis(parcel.Id, d.OwnerKind, d.FullName, d.NationalIdHash, masked, d.ShareRatio, i == 0, today, syncedAt);
            db.ParcelOwners.Add(owner);
            addedOwners.Add(owner);
        }

        foreach (var (key, owner) in byKey)
        {
            if (!keep.Contains(key))
            {
                owner.Close(today, syncedAt);
                closed++;
            }
        }

        var added = addedOwners.Count;
        return new OwnerChanges(added > 0 || closed > 0 || current.Count != byKey.Count, added, closed) { AddedOwners = addedOwners };
    }

    private static string KeyOf(ParcelOwner o) => Key(o.OwnerKind, o.NationalIdHash, o.FullName);

    private static string Key(PartyKind kind, byte[]? hash, string fullName) =>
        hash is { Length: > 0 } ? "h:" + Convert.ToHexStringLower(hash) : $"n:{kind}:{fullName}";
}
