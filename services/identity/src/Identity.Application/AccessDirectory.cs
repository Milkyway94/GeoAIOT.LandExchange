using System.Text.RegularExpressions;
using Gddd.Errors;
using Identity.Domain;

namespace Identity.Application;

/// <summary>Kết quả kiểm uỷ quyền (AccessService.CheckDelegation).</summary>
public sealed record DelegationDecision(bool Allowed, Guid? DelegationId, DateOnly? ValidTo);

/// <summary>
/// Năm RPC thêm ở task T2.C3 của AccessService: người nhận phân công, họ tên cán bộ, uỷ quyền công dân, tra công dân
/// theo số định danh, chi nhánh phụ trách phường, xã. Đọc CSDL mỗi lần gọi (AC-005), điều kiện nằm trong câu truy vấn.
/// </summary>
public sealed partial class AccessDirectoryService(IDirectoryQueries queries, IPiiProtector pii, OfficerAccessService access)
{
    /// <summary>Số id tối đa mỗi lời gọi BatchGetOfficerNames (proto).</summary>
    public const int MaxBatchOfficerIds = 200;

    /// <summary>Giá trị delegation.scope_actions được kiểm (proto CheckDelegationRequest.action).</summary>
    public static readonly IReadOnlySet<string> DelegableActions = new HashSet<string>(StringComparer.Ordinal) { "submit_case", "upload_document", "pay_fee" };

    /// <summary>Hành động không bao giờ uỷ quyền được (chk_delegation_no_sign, QT-ID6).</summary>
    public const string SignContractAction = "sign_contract";

    /// <summary>Thông tin một uỷ quyền theo id cho service nội bộ; không có: NOT_FOUND.</summary>
    public async Task<DelegationInfo> GetDelegationAsync(string? delegationId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(delegationId) || !Guid.TryParse(delegationId.Trim(), out var id) || id == Guid.Empty)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("delegation_id", "invalid_uuid")]);
        }

        return await queries.GetDelegationAsync(id, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
    }

    /// <summary>
    /// Cán bộ nhận được phân công: active, vai trò đang hiệu lực, phạm vi phủ phường, xã, hình thức được giao; không có
    /// system_admin (ràng buộc 9). Mã vai trò không có trong bảng role: VALIDATION_FAILED (INVALID_ARGUMENT).
    /// </summary>
    public async Task<IReadOnlyList<Officer>> ListForAssignmentAsync(string? roleCode, string? adminUnitCode, CaseType? caseType, CancellationToken cancellationToken)
    {
        var errors = new List<ErrorDetail>();
        if (string.IsNullOrWhiteSpace(roleCode))
        {
            errors.Add(new ErrorDetail("role_code", "required"));
        }

        if (string.IsNullOrWhiteSpace(adminUnitCode))
        {
            errors.Add(new ErrorDetail("admin_unit_code", "required"));
        }

        ThrowIfAny(errors);
        if (!await queries.RoleExistsAsync(roleCode!.Trim(), cancellationToken).ConfigureAwait(false))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("role_code", "unknown_role")]);
        }

        if (roleCode.Trim() == RoleCodes.SystemAdmin)
        {
            // Quản trị hệ thống không nhận hồ sơ (ràng buộc 9).
            return [];
        }

        return await queries.OfficersForAssignmentAsync(roleCode.Trim(), adminUnitCode!.Trim(), caseType, access.Today, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Cán bộ có vai trò <paramref name="roleCode"/> và phạm vi toàn thành phố: người nhận thông báo của sự kiện không gắn
    /// phường, xã (task T4.C2 phần E; CẦN CHỐT: T4.11-PRIVACY-CITYWIDE). Rỗng hoặc system_admin (ràng buộc 9), mã vai trò
    /// không có: VALIDATION_FAILED (INVALID_ARGUMENT). Không có ai: danh sách rỗng.
    /// </summary>
    public async Task<IReadOnlyList<Officer>> ListCityWideByRoleAsync(string? roleCode, CancellationToken cancellationToken)
    {
        var role = roleCode?.Trim();
        if (string.IsNullOrEmpty(role))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("role_code", "required")]);
        }

        if (role == RoleCodes.SystemAdmin)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("role_code", "not_allowed")]);
        }

        if (!await queries.RoleExistsAsync(role, cancellationToken).ConfigureAwait(false))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("role_code", "unknown_role")]);
        }

        return await queries.CityWideOfficersByRoleAsync(role, access.Today, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Họ tên và đơn vị của nhiều cán bộ; id không có thì vắng mặt. Quá 200 id hoặc id sai: VALIDATION_FAILED.</summary>
    public async Task<IReadOnlyList<Officer>> BatchNamesAsync(IReadOnlyList<string> officerIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(officerIds);
        if (officerIds.Count > MaxBatchOfficerIds)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("officer_ids", "max_items")]);
        }

        var ids = new List<Guid>(officerIds.Count);
        foreach (var raw in officerIds)
        {
            ids.Add(Guid.TryParse(raw, out var id) ? id : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("officer_ids", "invalid_uuid")]));
        }

        return await queries.OfficersByIdsAsync(ids, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Uỷ quyền đang hiệu lực của người uỷ quyền cho người được uỷ quyền với hành động <paramref name="action"/>.
    /// sign_contract không bao giờ được phép (allowed = false). Hành động khác ngoài ba giá trị: VALIDATION_FAILED.
    /// </summary>
    public async Task<DelegationDecision> CheckDelegationAsync(
        string? principalCitizenId, string? agentCitizenId, string? action, string? parcelId, DateOnly? onDate, CancellationToken cancellationToken)
    {
        var errors = new List<ErrorDetail>();
        var principal = ParseUuid(errors, "principal_citizen_id", principalCitizenId);
        var agent = ParseUuid(errors, "agent_citizen_id", agentCitizenId);
        Guid? parcel = null;
        if (!string.IsNullOrEmpty(parcelId))
        {
            parcel = ParseUuid(errors, "parcel_id", parcelId);
        }

        var act = action?.Trim() ?? string.Empty;
        if (act != SignContractAction && !DelegableActions.Contains(act))
        {
            errors.Add(new ErrorDetail("action", "invalid"));
        }

        ThrowIfAny(errors);
        if (act == SignContractAction || principal == agent)
        {
            return new DelegationDecision(false, null, null);
        }

        var match = await queries.FindActiveDelegationAsync(principal, agent, act, parcel, onDate ?? access.Today, cancellationToken).ConfigureAwait(false);
        return match is null ? new DelegationDecision(false, null, null) : new DelegationDecision(true, match.DelegationId, match.ValidTo);
    }

    /// <summary>Độ dài băm số định danh (SHA-256, citizen.national_id_hash; proto ResolveCitizenByNationalIdRequest).</summary>
    public const int NationalIdHashLength = 32;

    /// <summary>
    /// Công dân đã có tài khoản theo số định danh (so national_id_hash, ADR-011). Không gọi VNeID. Số định danh không ghi
    /// vào nhật ký hay chi tiết lỗi. Không có: NOT_FOUND.
    /// </summary>
    public Task<Citizen> ResolveCitizenByNationalIdAsync(string? nationalId, CancellationToken cancellationToken) =>
        ResolveCitizenByNationalIdAsync(nationalId, null, cancellationToken);

    /// <summary>
    /// Công dân theo đúng một khoá: số định danh dạng rõ (chuỗi rỗng là vắng mặt) hoặc băm national_id_hash đúng 32 byte
    /// (task T2.C11, docs/04 QT-P1a: land-parcel-service chỉ có băm từ đồng bộ iLIS). Cả hai hoặc không có:
    /// VALIDATION_FAILED. Không có công dân: NOT_FOUND.
    /// </summary>
    public async Task<Citizen> ResolveCitizenByNationalIdAsync(string? nationalId, byte[]? nationalIdHash, CancellationToken cancellationToken)
    {
        var hasPlain = !string.IsNullOrEmpty(nationalId);
        var hasHash = nationalIdHash is not null;
        if (hasPlain && hasHash)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("national_id_hash", "conflicts_with_national_id")]);
        }

        byte[] hash;
        if (hasHash)
        {
            hash = nationalIdHash!.Length == NationalIdHashLength
                ? nationalIdHash
                : throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("national_id_hash", "invalid")]);
        }
        else if (hasPlain && NationalIdPattern().IsMatch(nationalId!))
        {
            hash = pii.HashNationalId(nationalId!);
        }
        else
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("national_id", hasPlain ? "invalid" : "required")]);
        }

        return await queries.FindCitizenByNationalIdHashAsync(hash, cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
    }

    /// <summary>Chi nhánh đang phụ trách phường, xã; chưa gán: NOT_FOUND.</summary>
    public async Task<RegistryBranch> ResolveRegistryBranchAsync(string? adminUnitCode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(adminUnitCode))
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: [new ErrorDetail("admin_unit_code", "required")]);
        }

        return await queries.CurrentBranchForUnitAsync(adminUnitCode.Trim(), cancellationToken).ConfigureAwait(false)
            ?? throw new GdddException(ErrorCodes.NotFound);
    }

    private static Guid ParseUuid(List<ErrorDetail> errors, string field, string? value)
    {
        if (Guid.TryParse(value, out var id))
        {
            return id;
        }

        errors.Add(new ErrorDetail(field, "invalid_uuid"));
        return Guid.Empty;
    }

    private static void ThrowIfAny(List<ErrorDetail> errors)
    {
        if (errors.Count > 0)
        {
            throw new GdddException(ErrorCodes.ValidationFailed, details: errors);
        }
    }

    [GeneratedRegex("^[0-9]{12}$", RegexOptions.CultureInvariant)]
    private static partial Regex NationalIdPattern();
}
