using Identity.Domain;

namespace Identity.Application;

/// <summary>Bộ lọc GET /admin/users (task T2.C3). Trường null là không lọc.</summary>
/// <param name="Query">q: tìm theo họ tên, tên đăng nhập, thư điện tử (không phân biệt hoa thường).</param>
/// <param name="Statuses">account_status.</param>
/// <param name="RoleCodes">role_code: có ít nhất một vai trò đang hiệu lực trong danh sách.</param>
/// <param name="RegistryBranchId">officer.registry_branch_id.</param>
/// <param name="AccessReviewOverdue">true: chỉ tài khoản active quá chu kỳ rà soát quyền (AC-034).</param>
public sealed record OfficerListFilter(
    string? Query,
    IReadOnlyList<AccountStatus>? Statuses,
    IReadOnlyList<string>? RoleCodes,
    Guid? RegistryBranchId,
    bool? AccessReviewOverdue)
{
    /// <summary>Không lọc.</summary>
    public static OfficerListFilter None { get; } = new(null, null, null, null, null);
}

/// <summary>
/// Số tổng hợp của màn Người dùng (OfficerListMeta): tính trên tập đã lọc theo phạm vi, q, role_code,
/// registry_branch_id; không theo account_status và access_review_overdue.
/// </summary>
public sealed record OfficerListStats(IReadOnlyDictionary<AccountStatus, int> StatusCounts, int AccessReviewOverdueCount);

/// <summary>Một trang danh sách cán bộ kèm số tổng hợp.</summary>
public sealed record OfficerListResult(IReadOnlyList<OfficerSummary> Items, int Total, OfficerListStats Stats);

/// <summary>Dòng delegation thoả điều kiện kiểm uỷ quyền.</summary>
public sealed record DelegationMatch(Guid DelegationId, DateOnly ValidTo);

/// <summary>Thông tin một uỷ quyền cho service nội bộ (AccessService.GetDelegation), kèm dữ liệu VNeID của người uỷ quyền.</summary>
/// <param name="Id">delegation.id.</param>
/// <param name="PrincipalCitizenId">citizen.id của người uỷ quyền.</param>
/// <param name="AgentCitizenId">citizen.id của người được uỷ quyền.</param>
/// <param name="ScopeActions">delegation.scope_actions.</param>
/// <param name="ScopeParcelId">delegation.scope_parcel_id; null là mọi thửa.</param>
/// <param name="Status">delegation.status snake_case.</param>
/// <param name="ValidFrom">valid_from.</param>
/// <param name="ValidTo">valid_to.</param>
/// <param name="PrincipalFullName">Họ tên người uỷ quyền (VNeID).</param>
/// <param name="PrincipalNationalIdHash">Băm số định danh người uỷ quyền (32 byte).</param>
/// <param name="PrincipalNationalIdMasked">Số định danh đã che của người uỷ quyền.</param>
public sealed record DelegationInfo(
    Guid Id, Guid PrincipalCitizenId, Guid AgentCitizenId, IReadOnlyList<string> ScopeActions, Guid? ScopeParcelId,
    string Status, DateOnly ValidFrom, DateOnly ValidTo, string PrincipalFullName, byte[] PrincipalNationalIdHash, string PrincipalNationalIdMasked);

/// <summary>Một đợt rà soát quyền kèm số tài khoản trong phạm vi và số đã rà soát.</summary>
public sealed record AccessReviewView(AccessReview Review, RegistryBranch? Branch, Officer? OpenedBy, int AccountCount, int ReviewedCount, Officer? ClosedBy = null);

/// <summary>Một phiên của công dân ở realm công dân của Keycloak (không có token, IP chỉ ở dạng che).</summary>
public sealed record CitizenSessionInfo(string Sid, string? ClientIpMasked, DateTimeOffset StartedAt, DateTimeOffset? LastSeenAt);

/// <summary>
/// Truy vấn đọc của schema identity cho danh sách, số tổng hợp và AccessService. Mọi điều kiện phạm vi nằm trong câu
/// truy vấn (ràng buộc 10), không lọc sau khi đọc.
/// </summary>
public interface IDirectoryQueries
{
    /// <summary>Một trang cán bộ trong phạm vi, đã lọc, kèm số tổng hợp.</summary>
    Task<OfficerListResult> ListOfficersAsync(
        OfficerListScope scope, OfficerListFilter filter, DateOnly today, DateOnly reviewCutoff, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>
    /// Cán bộ ACTIVE (chưa quá account_valid_to), có vai trò <paramref name="roleCode"/> đang hiệu lực, không có vai trò
    /// system_admin đang hiệu lực, có phạm vi dữ liệu đang hiệu lực phủ <paramref name="adminUnitCode"/>, và nếu có
    /// <paramref name="caseType"/> thì được giao hình thức đó. Xếp theo full_name.
    /// </summary>
    Task<IReadOnlyList<Officer>> OfficersForAssignmentAsync(string roleCode, string adminUnitCode, CaseType? caseType, DateOnly today, CancellationToken cancellationToken);

    /// <summary>
    /// Cán bộ ACTIVE (chưa quá account_valid_to), có vai trò <paramref name="roleCode"/> đang hiệu lực, không có vai trò
    /// system_admin đang hiệu lực, có phạm vi dữ liệu toàn thành phố (scope_kind = city, valid_to trống). Xếp theo full_name
    /// (AccessService.ListCityWideOfficersByRole, task T4.C2 phần E).
    /// </summary>
    Task<IReadOnlyList<Officer>> CityWideOfficersByRoleAsync(string roleCode, DateOnly today, CancellationToken cancellationToken);

    /// <summary>Cán bộ theo danh sách id; id không có thì vắng mặt.</summary>
    Task<IReadOnlyList<Officer>> OfficersByIdsAsync(IReadOnlyCollection<Guid> officerIds, CancellationToken cancellationToken);

    /// <summary>Có mã vai trò trong bảng role.</summary>
    Task<bool> RoleExistsAsync(string roleCode, CancellationToken cancellationToken);

    /// <summary>
    /// Dòng delegation đang hiệu lực (status active, valid_from &lt;= ngày tra &lt; valid_to) của người uỷ quyền cho
    /// người được uỷ quyền, chứa <paramref name="action"/> trong scope_actions, scope_parcel_id trống hoặc bằng
    /// <paramref name="parcelId"/> khi có. Nhiều dòng thì lấy dòng hết hạn muộn nhất.
    /// </summary>
    Task<DelegationMatch?> FindActiveDelegationAsync(
        Guid principalCitizenId, Guid agentCitizenId, string action, Guid? parcelId, DateOnly onDate, CancellationToken cancellationToken);

    /// <summary>Công dân theo national_id_hash.</summary>
    Task<Citizen?> FindCitizenByNationalIdHashAsync(byte[] nationalIdHash, CancellationToken cancellationToken);

    /// <summary>Một uỷ quyền theo id (AccessService.GetDelegation); null khi không có.</summary>
    Task<DelegationInfo?> GetDelegationAsync(Guid delegationId, CancellationToken cancellationToken);

    /// <summary>Chi nhánh đang phụ trách phường, xã (registry_branch_coverage có valid_to trống).</summary>
    Task<RegistryBranch?> CurrentBranchForUnitAsync(string adminUnitCode, CancellationToken cancellationToken);

    /// <summary>Số tài khoản active đang giữ từng vai trò (vai trò đang hiệu lực).</summary>
    Task<IReadOnlyDictionary<string, int>> ActiveOfficerCountByRoleAsync(DateOnly today, CancellationToken cancellationToken);

    /// <summary>Các đợt rà soát quyền người xem thấy được, mới nhất trước.</summary>
    Task<(IReadOnlyList<AccessReviewView> Items, int Total)> ListAccessReviewsAsync(
        OfficerListScope scope, string? status, DateOnly today, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Đã có đợt đang mở cho phạm vi này (uq_access_review_open).</summary>
    Task<bool> HasOpenAccessReviewAsync(string scopeKind, Guid? registryBranchId, CancellationToken cancellationToken);

    /// <summary>Số tài khoản và số đã rà soát của một đợt.</summary>
    Task<AccessReviewView> DescribeAccessReviewAsync(AccessReview review, DateOnly today, CancellationToken cancellationToken);

    /// <summary>
    /// Cán bộ <paramref name="officerId"/> thuộc phạm vi đợt (đợt toàn thành phố: mọi cán bộ; đợt chi nhánh: cán bộ của
    /// chi nhánh hoặc có phạm vi trong địa bàn chi nhánh), cùng cách đếm account_count.
    /// </summary>
    Task<bool> IsOfficerInAccessReviewAsync(AccessReview review, Guid officerId, DateOnly today, CancellationToken cancellationToken);

    /// <summary>Có dòng personal_data_field_catalog mã <paramref name="code"/> với shown_to_subject = true.</summary>
    Task<bool> IsSubjectVisibleDataFieldAsync(string code, CancellationToken cancellationToken);
}

/// <summary>
/// Phiên đăng nhập của công dân, đọc qua API quản trị của realm công dân (sàn không có bảng phiên công dân, CC-155).
/// Keycloak không phản hồi hoặc chưa cấu hình: ném <see cref="Gddd.Errors.GdddException"/> INTEGRATION_UNAVAILABLE.
/// </summary>
public interface ICitizenSessions
{
    /// <summary>Phiên đang mở của người dùng Keycloak <paramref name="keycloakUserId"/> (claim sub).</summary>
    Task<IReadOnlyList<CitizenSessionInfo>> ListAsync(string keycloakUserId, CancellationToken cancellationToken);
}
