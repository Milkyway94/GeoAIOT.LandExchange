using System.Text;
using Gddd.Errors;
using LandParcel.Domain;

namespace LandParcel.Application;

/// <summary>
/// Đối chiếu ảnh dữ liệu iLIS đọc theo yêu cầu với bản sao trước khi áp (POST /admin/parcels/{id}/resync). Cùng
/// nhóm phát hiện lệch như đồng bộ theo lô của integration-gateway (gói reconcile: e_addr_unresolved, e_area_diff,
/// e_mismatch_owner, e_cert_not_found; docs/05 mục 5.10), nhưng **chặt hơn**: thấy dấu hiệu lệch là không áp, vì áp
/// ảnh có lệch là tự hoà giải (ràng buộc 3, docs/05 mục 5.11 nguyên tắc 1–2). Lớp này chỉ phát hiện, không chọn bên
/// đúng, không ghi gì; đưa lệch vào hàng đợi lỗi là việc của integration-gateway (bên duy nhất ghi sync_error_queue).
/// </summary>
public static class ParcelResyncGate
{
    /// <summary>
    /// Các dấu hiệu lệch (trường, vấn đề); rỗng thì áp được.
    /// CẦN CHỐT: LP-RESYNC-AREA-TOLERANCE — integration-gateway nhận lệch diện tích dưới ngưỡng cấu hình (0,5%, CC-64)
    /// và còn so diện tích thửa với diện tích trên Giấy chứng nhận iLIS (trường này không có trong
    /// GetIlisParcelSnapshotResponse). Ở đây không có hai dữ liệu đó nên mọi khác biệt so với area_m2_cadastral của
    /// bản sao đều coi là dấu hiệu lệch (chặt hơn, không bao giờ áp thứ gateway sẽ đưa vào hàng đợi).
    /// </summary>
    /// <param name="parcel">Bản sao đã nạp Owners, Certificates.</param>
    /// <param name="snapshot">Ảnh dữ liệu iLIS.</param>
    /// <param name="isKnownLandType">Mã loại đất có trong danh mục không.</param>
    public static IReadOnlyList<ErrorDetail> Check(Parcel parcel, IlisOnDemandSnapshot snapshot, Func<string, bool> isKnownLandType)
    {
        ArgumentNullException.ThrowIfNull(parcel);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(isKnownLandType);
        var issues = new List<ErrorDetail>();
        var s = snapshot.Parcel;

        if (parcel.IlisParcelId is not null && !string.Equals(parcel.IlisParcelId, snapshot.IlisParcelId, StringComparison.Ordinal))
        {
            issues.Add(new ErrorDetail("ilis_parcel_id", "differs_from_replica"));
        }

        if (s.AdminUnitCode is null)
        {
            issues.Add(new ErrorDetail("admin_unit_code", "unresolved_on_ilis"));
        }
        else if (!string.Equals(s.AdminUnitCode, parcel.AdminUnitCode, StringComparison.Ordinal))
        {
            issues.Add(new ErrorDetail("admin_unit_code", "differs_from_replica"));
        }

        if (s.AreaM2 <= 0)
        {
            issues.Add(new ErrorDetail("area_m2", "must_be_positive"));
        }
        else if (parcel.AreaM2Cadastral is { } cadastral && cadastral != decimal.Round(s.AreaM2, 2))
        {
            issues.Add(new ErrorDetail("area_m2_cadastral", "differs_from_ilis"));
        }

        if (!isKnownLandType(s.LandTypeCode))
        {
            issues.Add(new ErrorDetail("land_type_code", "unknown_value"));
        }

        if (s.TermType == LandUseTermType.FixedTerm && s.TermEndDate is null)
        {
            issues.Add(new ErrorDetail("term_end_date", "required_for_fixed_term"));
        }

        if (OwnersDiffer(parcel.Owners.Where(o => o.IsCurrent).ToList(), snapshot.LandUsers))
        {
            issues.Add(new ErrorDetail("owners", "differs_from_ilis"));
        }

        if (IssuedCertificateMissing(parcel.Certificates, snapshot.Certificates))
        {
            issues.Add(new ErrorDetail("certificates", "missing_on_ilis"));
        }

        return issues;
    }

    /// <summary>
    /// Như reconcile.OwnerMismatch của integration-gateway: bản sao chưa có chủ thì không so; tập tên đã chuẩn hoá
    /// phải trùng, và khi cả hai phía có băm số định danh thì tập băm phải trùng.
    /// </summary>
    public static bool OwnersDiffer(IReadOnlyCollection<ParcelOwner> current, IReadOnlyList<IlisLandUserDetail> users)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(users);
        if (current.Count == 0)
        {
            return false;
        }

        var platformNames = current.Select(o => NormalizeName(o.FullName)).Order(StringComparer.Ordinal);
        var ilisNames = users.Select(u => NormalizeName(u.FullName)).Order(StringComparer.Ordinal);
        if (!platformNames.SequenceEqual(ilisNames, StringComparer.Ordinal))
        {
            return true;
        }

        var platformHashes = current.Where(o => o.NationalIdHash is { Length: > 0 }).Select(o => Convert.ToHexStringLower(o.NationalIdHash!))
            .Order(StringComparer.Ordinal).ToList();
        var ilisHashes = users.Where(u => u.NationalIdHash is { Length: > 0 }).Select(u => Convert.ToHexStringLower(u.NationalIdHash!))
            .Order(StringComparer.Ordinal).ToList();
        return platformHashes.Count > 0 && ilisHashes.Count > 0 && !platformHashes.SequenceEqual(ilisHashes, StringComparer.Ordinal);
    }

    /// <summary>
    /// Tên để so: NFC, gộp khoảng trắng, chữ thường (như reconcile.NormalizeName). Khác dấu thanh vẫn là khác tên.
    /// Không chuẩn hoá NFC được (chế độ InvariantGlobalization) thì so nguyên dạng: chặt hơn, không nới.
    /// </summary>
    public static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        string composed;
        try
        {
            composed = name.Normalize(NormalizationForm.FormC);
        }
        catch (PlatformNotSupportedException)
        {
            composed = name;
        }

        return string.Join(' ', composed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
    }

    /// <summary>Giấy chứng nhận issued trên bản sao mà ảnh dữ liệu không có (theo mã iLIS hoặc số giấy).</summary>
    private static bool IssuedCertificateMissing(IEnumerable<Certificate> replica, IReadOnlyList<IlisSnapshotCertificate> ilis) =>
        replica.Where(c => c.Status == CertificateStatus.Issued).Any(c => !ilis.Any(i =>
            (c.IlisCertificateId is not null && string.Equals(i.IlisCertificateId, c.IlisCertificateId, StringComparison.Ordinal))
            || string.Equals(i.CertificateNo, c.CertificateNo, StringComparison.Ordinal)));
}
