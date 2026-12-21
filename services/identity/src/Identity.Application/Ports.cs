using System.Net;
using System.Text.Json.Nodes;
using Gddd.Outbox;
using Identity.Domain;

namespace Identity.Application;

/// <summary>Người gọi và siêu dữ liệu yêu cầu, ghi vào nhật ký kiểm toán.</summary>
public sealed record RequestMeta(string? RequestId, IPAddress? ClientIp, string? UserAgent, string? SessionId);

/// <summary>Phạm vi lọc danh sách cán bộ ở tầng truy vấn (ràng buộc 10).</summary>
/// <param name="CityWide">Không lọc.</param>
/// <param name="BranchIds">Cán bộ thuộc các chi nhánh này (officer.registry_branch_id).</param>
/// <param name="AdminUnitCodes">Cán bộ có dòng phạm vi admin_unit thuộc các phường, xã này.</param>
public sealed record OfficerListScope(bool CityWide, IReadOnlyList<Guid> BranchIds, IReadOnlyList<string> AdminUnitCodes)
{
    /// <summary>Phạm vi từ ngữ cảnh phân quyền của người xem.</summary>
    public static OfficerListScope From(OfficerAccess access)
    {
        ArgumentNullException.ThrowIfNull(access);
        // Quản trị hệ thống: phạm vi toàn thành phố cho dữ liệu người dùng (docs/06 mục 3.1, QT-SS5).
        if (access.IsCityWide || access.RoleCodes.Contains(RoleCodes.SystemAdmin, StringComparer.Ordinal))
        {
            return new OfficerListScope(true, [], []);
        }

        var branches = access.ScopeBranchIds.ToList();
        if (access.RegistryBranchId is { } own && !branches.Contains(own))
        {
            branches.Add(own);
        }

        return new OfficerListScope(false, branches, access.EffectiveAdminUnitCodes);
    }
}

/// <summary>Một dòng danh sách cán bộ.</summary>
public sealed record OfficerSummary(Officer Officer, IReadOnlyList<string> RoleCodes);

/// <summary>Vai trò kèm mã quyền (GET /admin/roles).</summary>
public sealed record RoleWithPermissions(Role Role, IReadOnlyList<string> PermissionCodes);

/// <summary>Chi nhánh kèm địa bàn đang hiệu lực.</summary>
public sealed record BranchWithCoverage(RegistryBranch Branch, IReadOnlyList<string> AdminUnitCodes);

/// <summary>
/// Truy cập schema identity. Hiện thực ở Identity.Infrastructure bằng EF Core; mọi thay đổi và bản ghi kiểm
/// toán trong một lần <see cref="SaveChangesAsync"/> nằm trong cùng giao dịch (AC-053).
/// </summary>
public interface IIdentityStore
{
    /// <summary>Cán bộ theo id (được theo dõi thay đổi).</summary>
    Task<Officer?> FindOfficerAsync(Guid officerId, CancellationToken cancellationToken);

    /// <summary>Cán bộ theo external_id (claim sub realm cán bộ, nguồn keycloak, AC-063).</summary>
    Task<Officer?> FindOfficerByExternalIdAsync(string externalId, CancellationToken cancellationToken);

    /// <summary>Có cán bộ trùng username hoặc email.</summary>
    Task<bool> OfficerExistsAsync(string username, string email, CancellationToken cancellationToken);

    /// <summary>Dữ liệu dựng ngữ cảnh phân quyền.</summary>
    Task<AccessData> LoadAccessDataAsync(Guid officerId, CancellationToken cancellationToken);

    /// <summary>Mã quyền có trong bảng permission.</summary>
    Task<bool> PermissionExistsAsync(string permissionCode, CancellationToken cancellationToken);

    /// <summary>Mã vai trò có trong bảng role.</summary>
    Task<IReadOnlyList<string>> ExistingRoleCodesAsync(CancellationToken cancellationToken);

    /// <summary>Chi nhánh tồn tại.</summary>
    Task<bool> BranchExistsAsync(Guid branchId, CancellationToken cancellationToken);

    /// <summary>Dải IP đang hiệu lực của admin_ip_allowlist.</summary>
    Task<IReadOnlyList<string>> ActiveIpAllowlistAsync(DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Cán bộ <paramref name="officerId"/> thuộc phạm vi (lọc ở tầng truy vấn).</summary>
    Task<bool> IsOfficerInScopeAsync(Guid officerId, OfficerListScope scope, CancellationToken cancellationToken);

    /// <summary>Thêm cán bộ.</summary>
    void AddOfficer(Officer officer);

    /// <summary>Dòng officer_role chưa kết thúc (được theo dõi).</summary>
    Task<IReadOnlyList<OfficerRole>> OpenRolesAsync(Guid officerId, CancellationToken cancellationToken);

    /// <summary>Thêm gán vai trò.</summary>
    void AddOfficerRole(OfficerRole role);

    /// <summary>Dòng officer_data_scope chưa kết thúc (được theo dõi).</summary>
    Task<IReadOnlyList<OfficerDataScope>> OpenScopesAsync(Guid officerId, CancellationToken cancellationToken);

    /// <summary>Thêm phạm vi.</summary>
    void AddDataScope(OfficerDataScope scope);

    /// <summary>Xoá một dòng phạm vi (GRANT DELETE trong V002).</summary>
    void RemoveDataScope(OfficerDataScope scope);

    /// <summary>Hình thức giao dịch được giao (được theo dõi).</summary>
    Task<IReadOnlyList<OfficerAssignedCaseType>> AssignedCaseTypesAsync(Guid officerId, CancellationToken cancellationToken);

    /// <summary>Thêm hình thức được giao.</summary>
    void AddAssignedCaseType(OfficerAssignedCaseType row);

    /// <summary>Bỏ hình thức được giao.</summary>
    void RemoveAssignedCaseType(OfficerAssignedCaseType row);

    /// <summary>Phiên theo sid (được theo dõi).</summary>
    Task<OfficerSession?> FindSessionAsync(string sid, CancellationToken cancellationToken);

    /// <summary>Phiên đang mở của cán bộ, mới nhất trước (được theo dõi).</summary>
    Task<IReadOnlyList<OfficerSession>> OpenSessionsAsync(Guid officerId, CancellationToken cancellationToken);

    /// <summary>Đã từng có phiên từ dải IP đã che này.</summary>
    Task<bool> HasSeenIpAsync(Guid officerId, string clientIpMasked, CancellationToken cancellationToken);

    /// <summary>Thêm phiên.</summary>
    void AddSession(OfficerSession session);

    /// <summary>Yếu tố thứ hai đang active (được theo dõi).</summary>
    Task<IReadOnlyList<OfficerSecondFactor>> ActiveSecondFactorsAsync(Guid officerId, CancellationToken cancellationToken);

    /// <summary>Thêm dòng yếu tố thứ hai.</summary>
    void AddSecondFactor(OfficerSecondFactor factor);

    /// <summary>Công dân theo id.</summary>
    Task<Citizen?> FindCitizenAsync(Guid citizenId, CancellationToken cancellationToken);

    /// <summary>Công dân theo vneid_subject_id.</summary>
    Task<Citizen?> FindCitizenByVneidAsync(string vneidSubjectId, CancellationToken cancellationToken);

    /// <summary>Thêm công dân.</summary>
    void AddCitizen(Citizen citizen);

    /// <summary>Công dân theo national_id_hash (băm có muối; không trả số rõ).</summary>
    Task<Citizen?> FindCitizenByNationalIdHashAsync(byte[] nationalIdHash, CancellationToken cancellationToken);

    /// <summary>Uỷ quyền theo id (được theo dõi thay đổi).</summary>
    Task<Delegation?> FindDelegationAsync(Guid delegationId, CancellationToken cancellationToken);

    /// <summary>Thêm uỷ quyền.</summary>
    void AddDelegation(Delegation delegation);

    /// <summary>Danh sách uỷ quyền công dân đã cấp và đã nhận, mới nhất trước (kèm tên/số che bên kia).</summary>
    Task<(IReadOnlyList<DelegationListRow> Items, int Total)> ListDelegationsAsync(
        Guid citizenId, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Chuyển các uỷ quyền còn hiệu lực đã quá valid_to sang expired (AC-042).</summary>
    Task ExpireDelegationsAsync(DateOnly today, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Tổ chức theo id.</summary>
    Task<Organization?> FindOrganizationAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Đồng ý của công dân, mới nhất trước (được theo dõi).</summary>
    Task<IReadOnlyList<Consent>> ConsentsAsync(Guid citizenId, CancellationToken cancellationToken);

    /// <summary>Thêm đồng ý.</summary>
    void AddConsent(Consent consent);

    /// <summary>Vai trò kèm mã quyền.</summary>
    Task<IReadOnlyList<RoleWithPermissions>> ListRolesAsync(CancellationToken cancellationToken);

    /// <summary>Chi nhánh kèm địa bàn đang hiệu lực.</summary>
    Task<(IReadOnlyList<BranchWithCoverage> Items, int Total)> ListBranchesAsync(DateOnly today, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Chi nhánh theo id.</summary>
    Task<RegistryBranch?> FindBranchAsync(Guid branchId, CancellationToken cancellationToken);

    /// <summary>Đợt rà soát quyền theo id (được theo dõi thay đổi).</summary>
    Task<AccessReview?> FindAccessReviewAsync(Guid reviewId, CancellationToken cancellationToken);

    /// <summary>Thêm đợt rà soát quyền (access_review).</summary>
    void AddAccessReview(AccessReview review);

    /// <summary>Ghi bản ghi kiểm toán vào outbox, cùng giao dịch với thay đổi (Gddd.Outbox.AuditRecorder).</summary>
    Guid RecordAudit(
        AuditEntry entry, EventActor actor, string? requestId, DateTimeOffset occurredAt, IReadOnlySet<LedgerRecordType>? additionalImmediateTypes = null);

    /// <summary>Ghi một sự kiện khác vào outbox (ví dụ security.alert_raised).</summary>
    void Enqueue(string eventName, string aggregateId, EventActor actor, string? requestId, DateTimeOffset occurredAt, JsonObject payload);

    /// <summary>Lưu mọi thay đổi trong một giao dịch. Xung đột phiên bản trả CONFLICT_STALE_VERSION.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Mã hoá mức cột và băm có muối (ADR-011): pgcrypto pgp_sym_encrypt với khoá ngoài cơ sở dữ liệu; băm
/// sha256(giá trị || pepper) dùng chung với land-parcel-service và integration-gateway.
/// </summary>
public interface IPiiProtector
{
    /// <summary>Băm số định danh (cùng công thức với integration-gateway reconcile.HashNationalID).</summary>
    byte[] HashNationalId(string nationalId);

    /// <summary>Băm giá trị liên hệ (điện thoại, thư điện tử) để tra cứu.</summary>
    byte[] HashContact(string value);

    /// <summary>Mã hoá.</summary>
    Task<byte[]> EncryptAsync(string plain, CancellationToken cancellationToken);

    /// <summary>Giải mã.</summary>
    Task<string> DecryptAsync(byte[] cipher, CancellationToken cancellationToken);
}

/// <summary>Bộ token do realm Keycloak trả.</summary>
public sealed record TokenSet(string AccessToken, string RefreshToken, int ExpiresIn, string? IdToken);

/// <summary>Lỗi khi Keycloak từ chối mã hoặc token.</summary>
public sealed class TokenRejectedException : Exception
{
    /// <summary>Tạo lỗi.</summary>
    public TokenRejectedException()
    {
    }

    /// <summary>Tạo lỗi.</summary>
    public TokenRejectedException(string message)
        : base(message)
    {
    }

    /// <summary>Tạo lỗi.</summary>
    public TokenRejectedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Realm Keycloak.</summary>
public enum Realm
{
    /// <summary>Realm công dân (citizens), VNeID là IdP môi giới duy nhất (D-08).</summary>
    Citizens,

    /// <summary>Realm cán bộ (officers).</summary>
    Officers,
}

/// <summary>Điểm token và đăng xuất của Keycloak (luồng OIDC).</summary>
public interface IKeycloakTokens
{
    /// <summary>Địa chỉ uỷ quyền của realm công dân kèm PKCE S256 và kc_idp_hint trỏ VNeID.</summary>
    Uri BuildCitizenAuthorizeUrl(Uri redirectUri, string state, string codeChallenge);

    /// <summary>Đổi code (realm công dân) lấy token.</summary>
    Task<TokenSet> ExchangeCitizenCodeAsync(string code, string codeVerifier, Uri redirectUri, CancellationToken cancellationToken);

    /// <summary>Làm mới token ở realm đã cấp.</summary>
    Task<TokenSet> RefreshAsync(Realm realm, string refreshToken, CancellationToken cancellationToken);

    /// <summary>Kết thúc phiên ở realm bằng refresh_token (điểm logout OIDC).</summary>
    Task LogoutAsync(Realm realm, string refreshToken, CancellationToken cancellationToken);
}

/// <summary>Kết quả tạo người dùng trong realm cán bộ.</summary>
public sealed record KeycloakUserCreated(string ExternalId, string TemporaryPassword, DateTimeOffset? TemporaryPasswordExpiresAt);

/// <summary>
/// API quản trị của Keycloak, realm cán bộ. Chỉ identity-service giữ thông tin client gọi API này (KC-04).
/// </summary>
public interface IKeycloakAdmin
{
    /// <summary>Tạo người dùng kèm mật khẩu tạm và hành động bắt buộc đổi mật khẩu, cấu hình OTP (AC-065, AC-069).</summary>
    Task<KeycloakUserCreated> CreateUserAsync(string username, string email, string fullName, CancellationToken cancellationToken);

    /// <summary>Bật hoặc vô hiệu người dùng (không xoá, AC-072).</summary>
    Task SetEnabledAsync(string externalId, bool enabled, CancellationToken cancellationToken);

    /// <summary>Đồng bộ realm role theo officer_role (KC-02).</summary>
    Task SetRealmRolesAsync(string externalId, IReadOnlyCollection<string> roleCodes, CancellationToken cancellationToken);

    /// <summary>Đặt mật khẩu tạm kèm buộc đổi; trả mật khẩu tạm và hạn dùng. Không lưu ở sàn (QT-AU23).</summary>
    Task<(string Password, DateTimeOffset? ExpiresAt)> ResetPasswordAsync(string externalId, CancellationToken cancellationToken);

    /// <summary>Xoá credential yếu tố thứ hai và đặt hành động bắt buộc đăng ký lại; trả số credential đã xoá.</summary>
    Task<int> RemoveSecondFactorsAsync(string externalId, CancellationToken cancellationToken);

    /// <summary>Đăng xuất mọi phiên Keycloak của người dùng.</summary>
    Task LogoutUserAsync(string externalId, CancellationToken cancellationToken);

    /// <summary>Xoá một phiên Keycloak theo sid.</summary>
    Task DeleteSessionAsync(string sid, CancellationToken cancellationToken);
}

/// <summary>Lưu state và code_verifier của luồng VNeID giữa hai bước.</summary>
public interface IAuthStateStore
{
    /// <summary>Lưu.</summary>
    Task SaveAsync(string state, AuthState value, TimeSpan ttl, CancellationToken cancellationToken);

    /// <summary>Lấy và xoá (dùng một lần).</summary>
    Task<AuthState?> TakeAsync(string state, CancellationToken cancellationToken);
}

/// <summary>Trạng thái luồng đăng nhập VNeID.</summary>
public sealed record AuthState(string CodeVerifier, string CodeChallenge, Uri RedirectUri);

/// <summary>Tra tên phường, xã (land-parcel-service qua gRPC).</summary>
public interface IAdminUnitDirectory
{
    /// <summary>Tên đơn vị; null khi không tra được.</summary>
    Task<string?> FindNameAsync(string adminUnitCode, CancellationToken cancellationToken);
}
