using Gddd.Identity.V1;

namespace Gddd.DataScope;

/// <summary>Bản ghi có dữ liệu địa bàn (docs/06 mục 3.2: transaction_case, land_parcel, certificate, listing, parcel_restriction, escrow_deposit, complaint).</summary>
public interface IAdminUnitScoped
{
    /// <summary>Mã phường, xã của bản ghi; với hồ sơ là nơi có thửa đất (AC-001).</summary>
    string AdminUnitCode { get; }
}

/// <summary>
/// Bản ghi thuộc nội dung hồ sơ nghiệp vụ. Ngữ cảnh không có quyền xem nội dung (quản trị hệ thống,
/// ràng buộc 9, AC-010) không truy vấn được và không ghi được bản ghi loại này.
/// </summary>
public interface ICaseContent;

/// <summary>Loại ngữ cảnh truy vấn.</summary>
public enum DataScopeKind
{
    /// <summary>Không có ngữ cảnh hợp lệ: không thấy bản ghi nào (đóng mặc định).</summary>
    None,

    /// <summary>Cán bộ, phạm vi theo officer_data_scope.</summary>
    Officer,

    /// <summary>Tiến trình nền của sàn (service_account, docs/06 mục 1.3).</summary>
    ServiceAccount,
}

/// <summary>
/// Ngữ cảnh phạm vi dữ liệu của một yêu cầu. Bất biến; dựng từ kết quả
/// <c>AccessService.GetOfficerAccessContext</c> của identity-service mỗi yêu cầu (AC-005: đổi phạm vi
/// có hiệu lực ngay).
/// </summary>
public sealed record DataScopeContext
{
    /// <summary>Mã vai trò quản trị hệ thống (bảng identity.role).</summary>
    public const string SystemAdminRole = "system_admin";

    private DataScopeContext(DataScopeKind kind, bool isCityWide, string[] adminUnitCodes, bool canViewCaseContent, string label)
    {
        Kind = kind;
        IsCityWide = isCityWide;
        AdminUnitCodes = adminUnitCodes;
        CanViewCaseContent = canViewCaseContent;
        Label = label;
    }

    /// <summary>Ngữ cảnh rỗng: không thấy, không ghi được bản ghi có phạm vi.</summary>
    public static DataScopeContext None { get; } = new(DataScopeKind.None, false, [], false, "none");

    /// <summary>Loại ngữ cảnh.</summary>
    public DataScopeKind Kind { get; }

    /// <summary>Phạm vi toàn thành phố (scope_kind = city).</summary>
    public bool IsCityWide { get; }

    /// <summary>Mã phường, xã được phép (đã giải từ admin_unit và branch). Rỗng khi toàn thành phố.</summary>
    public IReadOnlyList<string> AdminUnitCodes { get; }

    /// <summary>Được xem nội dung hồ sơ nghiệp vụ. Luôn false với system_admin.</summary>
    public bool CanViewCaseContent { get; }

    /// <summary>Nhãn để ghi nhật ký (mã cán bộ hoặc tên tiến trình), không chứa dữ liệu cá nhân.</summary>
    public string Label { get; }

    /// <summary>Ngữ cảnh cán bộ.</summary>
    /// <param name="officerId">identity.officer.id.</param>
    /// <param name="roleCodes">Vai trò đang hiệu lực.</param>
    /// <param name="isCityWide">Có dòng scope_kind = city.</param>
    /// <param name="adminUnitCodes">Mã phường, xã được phép.</param>
    /// <param name="canViewCaseContent">Có vai trò với role.can_view_case_content = true.</param>
    public static DataScopeContext ForOfficer(
        Guid officerId,
        IEnumerable<string> roleCodes,
        bool isCityWide,
        IEnumerable<string> adminUnitCodes,
        bool canViewCaseContent)
    {
        ArgumentNullException.ThrowIfNull(roleCodes);
        ArgumentNullException.ThrowIfNull(adminUnitCodes);
        var roles = roleCodes.ToArray();

        // Ràng buộc 9, AC-010, AC-012: quản trị hệ thống không đọc nội dung hồ sơ, kể cả khi dữ liệu
        // vai trò bị gán sai. Không đọc nội dung thì cũng không có địa bàn nghiệp vụ.
        if (roles.Contains(SystemAdminRole, StringComparer.Ordinal))
        {
            return new DataScopeContext(DataScopeKind.Officer, false, [], false, "officer:" + officerId.ToString("D"));
        }

        var codes = adminUnitCodes
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        return new DataScopeContext(
            DataScopeKind.Officer,
            isCityWide,
            isCityWide ? [] : codes,
            canViewCaseContent,
            "officer:" + officerId.ToString("D"));
    }

    /// <summary>Dựng từ phản hồi <c>gddd.identity.v1.AccessService/GetOfficerAccessContext</c>.</summary>
    public static DataScopeContext FromAccessContext(GetOfficerAccessContextResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (response.AccountStatus != AccountStatus.Active || !Guid.TryParse(response.OfficerId, out var officerId))
        {
            return None;
        }

        return ForOfficer(
            officerId,
            response.Roles.Select(r => r.RoleCode),
            response.IsCityWide,
            response.EffectiveAdminUnitCodes,
            response.CanViewCaseContent);
    }

    /// <summary>
    /// Ngữ cảnh tiến trình nền (đối soát, đồng bộ iLIS, chuyển trạng thái theo thời hạn...). Tiến trình
    /// nền không có địa bàn; mỗi tiến trình một tên để nhật ký phân biệt với người (docs/06 mục 1.3).
    /// Không dùng ngữ cảnh này cho yêu cầu của người dùng.
    /// </summary>
    public static DataScopeContext ForServiceAccount(string processName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(processName);
        return new DataScopeContext(DataScopeKind.ServiceAccount, true, [], true, "service_account:" + processName);
    }

    /// <summary>Bản ghi thuộc địa bàn <paramref name="adminUnitCode"/> có nằm trong phạm vi không.</summary>
    public bool Covers(string? adminUnitCode) =>
        Kind != DataScopeKind.None
        && (IsCityWide || (adminUnitCode is not null && AdminUnitCodes.Contains(adminUnitCode, StringComparer.Ordinal)));
}

/// <summary>Giữ ngữ cảnh phạm vi của yêu cầu hiện hành (đăng ký Scoped).</summary>
public interface IDataScopeAccessor
{
    /// <summary>Ngữ cảnh hiện hành; mặc định <see cref="DataScopeContext.None"/>.</summary>
    DataScopeContext Current { get; }
}

/// <summary>Cài đặt mặc định: đặt một lần cho mỗi yêu cầu, sau khi gọi identity-service.</summary>
public sealed class DataScopeAccessor : IDataScopeAccessor
{
    private DataScopeContext? _current;

    /// <inheritdoc />
    public DataScopeContext Current => _current ?? DataScopeContext.None;

    /// <summary>Đặt ngữ cảnh; chỉ đặt được một lần trong một phạm vi DI để không đổi giữa chừng.</summary>
    public void Set(DataScopeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_current is not null)
        {
            throw new InvalidOperationException("Ngữ cảnh phạm vi dữ liệu đã đặt cho yêu cầu này.");
        }

        _current = context;
    }
}
