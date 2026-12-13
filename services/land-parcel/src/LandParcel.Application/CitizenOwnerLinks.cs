using Gddd.Errors;
using LandParcel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LandParcel.Application;

/// <summary>Tra tài khoản công dân theo băm số định danh (identity-service AccessService.ResolveCitizenByNationalId).</summary>
public interface ICitizenDirectory
{
    /// <summary>
    /// identity.citizen.id có national_id_hash = <paramref name="nationalIdHash"/>; không có (NOT_FOUND) thì null.
    /// identity-service không gọi được: ném <see cref="GdddException"/>.
    /// </summary>
    Task<Guid?> FindCitizenIdByNationalIdHashAsync(byte[] nationalIdHash, CancellationToken cancellationToken);
}

/// <summary>
/// Gắn parcel_owner.citizen_id theo docs/04 QT-P1a (đề xuất của tài liệu, task T2.C11). land-parcel-service là bên
/// duy nhất ghi cột này; không phát sự kiện riêng. Dòng đã có citizen_id khác với công dân khớp băm là dữ liệu lệch:
/// không ghi đè, ghi nhật ký kỹ thuật. Không ghi băm hay số định danh vào nhật ký.
/// </summary>
public sealed partial class CitizenOwnerLinker(ILandParcelDb db, ICitizenDirectory directory, ILogger<CitizenOwnerLinker> logger)
{
    /// <summary>
    /// QT-P1a (a): khi công dân gọi land-parcel-service, ghi <paramref name="citizenId"/> cho các dòng chủ sử dụng hiện
    /// hành là cá nhân, citizen_id rỗng, cùng băm. Lặp lại không đổi gì. Chạy dưới ngữ cảnh tài khoản dịch vụ: chính
    /// sách hàng p_parcel_owner_citizen chỉ cho công dân đọc dòng đã gắn với mình. Trả số dòng đã gắn.
    /// </summary>
    public async Task<int> LinkForCitizenAsync(Guid citizenId, byte[] nationalIdHash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(nationalIdHash);
        if (citizenId == Guid.Empty || nationalIdHash.Length != ParcelOwner.NationalIdHashLength)
        {
            return 0;
        }

        var current = db.ParcelOwners.IgnoreQueryFilters()
            .Where(o => o.ValidTo == null && o.OwnerKind == PartyKind.Citizen && o.NationalIdHash == nationalIdHash);
        var linked = await current.Where(o => o.CitizenId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.CitizenId, citizenId).SetProperty(o => o.Version, o => o.Version + 1), cancellationToken);
        var conflicting = await current.CountAsync(o => o.CitizenId != null && o.CitizenId != citizenId, cancellationToken);
        if (conflicting > 0)
        {
            LogConflict(logger, citizenId, conflicting);
        }

        return linked;
    }

    /// <summary>
    /// QT-P1a (b): đồng bộ iLIS vừa tạo các dòng chủ sử dụng <paramref name="addedOwners"/> (chưa lưu); dòng cần đối
    /// chiếu thì hỏi identity-service theo băm. Có công dân thì gắn; NOT_FOUND thì để rỗng chờ (a). identity-service không
    /// gọi được thì cũng để rỗng (không làm hỏng đồng bộ iLIS), (a) sẽ gắn khi công dân gọi. Trả số dòng đã gắn.
    /// </summary>
    public async Task<int> LinkNewOwnersAsync(IReadOnlyList<ParcelOwner> addedOwners, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(addedOwners);
        var linked = 0;
        foreach (var owner in addedOwners.Where(o => o.NeedsCitizenLink))
        {
            Guid? citizenId;
            try
            {
                citizenId = await directory.FindCitizenIdByNationalIdHashAsync(owner.NationalIdHash!, cancellationToken);
            }
            catch (GdddException ex)
            {
                LogDirectoryUnavailable(logger, owner.ParcelId, ex.Code);
                return linked;
            }

            if (citizenId is { } id && owner.LinkCitizen(id))
            {
                linked++;
            }
        }

        return linked;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Chủ sử dụng lệch: {Count} dòng hiện hành cùng băm số định danh với công dân {CitizenId} đã gắn công dân khác; không ghi đè (QT-P1a).")]
    private static partial void LogConflict(ILogger logger, Guid citizenId, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Không tra được công dân cho chủ sử dụng mới của thửa {ParcelId} ({Code}); để citizen_id rỗng, gắn khi công dân gọi (QT-P1a).")]
    private static partial void LogDirectoryUnavailable(ILogger logger, Guid parcelId, string code);
}
