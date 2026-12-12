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

    /// <summary>
    /// Công dân đăng nhập bằng VNeID. Không có địa bàn: lớp 1 không thấy bản ghi có phạm vi qua bộ lọc
    /// mặc định; truy vấn của công dân phải tự lọc theo chủ sở hữu (IgnoreQueryFilters kèm điều kiện tường
    /// minh), lớp 2 giới hạn theo hồ sơ mình lập hoặc mình là một bên (docs/06 RLS-04).
    /// </summary>
    Citizen,

    /// <summary>
    /// Đường công khai không đăng nhập (AC-004). Phiên cơ sở dữ liệu chuyển sang vai trò
    /// <c>gddd_public_read</c>, chỉ đọc được hai view công khai (docs/06 RLS-05).
    /// </summary>
    Public,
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

    private DataScopeContext(
        DataScopeKind kind,
        Guid? actorId,
        string[] roleCodes,
        bool isCityWide,
        string[] adminUnitCodes,
        bool canViewCaseContent,
        string label)
    {
        Kind = kind;
        ActorId = actorId;
        RoleCodes = roleCodes;
        IsCityWide = isCityWide;
        AdminUnitCodes = adminUnitCodes;
        CanViewCaseContent = canViewCaseContent;
        Label = label;
    }

    /// <summary>Ngữ cảnh rỗng: không thấy, không ghi được bản ghi có phạm vi.</summary>
    public static DataScopeContext None { get; } = new(DataScopeKind.None, null, [], false, [], false, "none");

    /// <summary>Ngữ cảnh đường công khai không đăng nhập (AC-004).</summary>
    public static DataScopeContext Public { get; } = new(DataScopeKind.Public, null, [], false, [], false, "public");

    /// <summary>Loại ngữ cảnh.</summary>
    public DataScopeKind Kind { get; }

    /// <summary>identity.officer.id hoặc identity.citizen.id; null với tiến trình nền, công khai, rỗng.</summary>
    public Guid? ActorId { get; }

    /// <summary>Mã vai trò đang hiệu lực của cán bộ (bảng identity.role), sắp xếp, không trùng. Rỗng với loại khác.</summary>
    public IReadOnlyList<string> RoleCodes { get; }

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
        var roles = roleCodes
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        var label = "officer:" + officerId.ToString("D");

        // Ràng buộc 9, AC-010, AC-012: quản trị hệ thống không đọc nội dung hồ sơ, kể cả khi dữ liệu
        // vai trò bị gán sai. Không đọc nội dung thì cũng không có địa bàn nghiệp vụ. Vai trò vẫn giữ
        // nguyên để lớp 2 nhận ra system_admin (RLS-02).
        if (roles.Contains(SystemAdminRole, StringComparer.Ordinal))
        {
            return new DataScopeContext(DataScopeKind.Officer, officerId, roles, false, [], false, label);
        }

        var codes = adminUnitCodes
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        return new DataScopeContext(
            DataScopeKind.Officer,
            officerId,
            roles,
            isCityWide,
            isCityWide ? [] : codes,
            canViewCaseContent,
            label);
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
        return new DataScopeContext(DataScopeKind.ServiceAccount, null, [], true, [], true, "service_account:" + processName);
    }

    /// <summary>
    /// Ngữ cảnh công dân (identity.citizen.id, đã xác thực qua VNeID). Không có địa bàn, không có quyền
    /// xem nội dung hồ sơ theo nghĩa của cán bộ; phần được thấy do lớp 2 quyết theo chủ sở hữu (RLS-04).
    /// </summary>
    public static DataScopeContext ForCitizen(Guid citizenId)
    {
        if (citizenId == Guid.Empty)
        {
            throw new ArgumentException("Mã công dân rỗng.", nameof(citizenId));
        }

        return new DataScopeContext(DataScopeKind.Citizen, citizenId, [], false, [], false, "citizen:" + citizenId.ToString("D"));
    }

    /// <summary>Bản ghi thuộc địa bàn <paramref name="adminUnitCode"/> có nằm trong phạm vi không.</summary>
    public bool Covers(string? adminUnitCode) =>
        Kind is DataScopeKind.Officer or DataScopeKind.ServiceAccount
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
