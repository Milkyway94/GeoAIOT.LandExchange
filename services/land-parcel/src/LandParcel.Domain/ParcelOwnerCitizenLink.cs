namespace LandParcel.Domain;

/// <summary>Chủ sử dụng: liên kết tài khoản công dân (docs/04 QT-P1a, task T2.C11).</summary>
public sealed partial class ParcelOwner
{
    /// <summary>Độ dài băm số định danh (SHA-256, national_id_hash).</summary>
    public const int NationalIdHashLength = 32;

    /// <summary>
    /// Dòng cần đối chiếu tài khoản công dân: chủ sử dụng hiện hành, là cá nhân, có băm số định danh, chưa gắn
    /// citizen_id (QT-P1a).
    /// </summary>
    public bool NeedsCitizenLink =>
        IsCurrent && OwnerKind == PartyKind.Citizen && CitizenId is null && NationalIdHash is { Length: NationalIdHashLength };

    /// <summary>
    /// Gắn citizen_id. Chỉ ghi khi đang rỗng: dòng đã có citizen_id khác là dữ liệu lệch, không ghi đè (QT-P1a).
    /// Trả true khi đã ghi.
    /// </summary>
    public bool LinkCitizen(Guid citizenId)
    {
        if (citizenId == Guid.Empty)
        {
            throw new ArgumentException("Mã công dân rỗng.", nameof(citizenId));
        }

        if (CitizenId is not null)
        {
            return false;
        }

        CitizenId = citizenId;
        Version++;
        return true;
    }
}
