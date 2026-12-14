namespace LandParcel.Domain;

/// <summary>
/// land_parcel.parcel_open_case (docs/03 mục 4.6, db/land_parcel/migrations/V014__parcel_open_case.sql; task T4.C0,
/// đề xuất của tài liệu): bản chiếu các hồ sơ đang mở của thửa, nguồn của MyParcel.open_case (docs/04 QT-P7). Ghi khi
/// nhận SetParcelCaseHold có case_id, case_code, case_ended; chỉ thêm hoặc xoá, không sửa. Chỉ có khoá và mã hồ sơ,
/// không có trạng thái, các bên hay dữ liệu cá nhân. Xoá dòng là xoá bản chiếu, không phải xoá dữ liệu nghiệp vụ.
/// </summary>
public sealed class ParcelOpenCase
{
    private ParcelOpenCase()
    {
        CaseCode = string.Empty;
    }

    /// <summary>parcel_id (phần khoá chính).</summary>
    public Guid ParcelId { get; private set; }

    /// <summary>case_id: shared.transaction_case.id, không khoá ngoại (phần khoá chính).</summary>
    public Guid CaseId { get; private set; }

    /// <summary>case_code: transaction_case.case_code lúc mở hồ sơ.</summary>
    public string CaseCode { get; private set; }

    /// <summary>held_at: thời điểm nhận lời gọi mở.</summary>
    public DateTimeOffset HeldAt { get; private set; }

    /// <summary>Dòng mới; <paramref name="caseCode"/> bỏ khoảng trắng hai đầu (chk_poc_case_code).</summary>
    public static ParcelOpenCase Open(Guid parcelId, Guid caseId, string caseCode, DateTimeOffset heldAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(caseCode);
        return new ParcelOpenCase { ParcelId = parcelId, CaseId = caseId, CaseCode = caseCode.Trim(), HeldAt = heldAt };
    }
}
