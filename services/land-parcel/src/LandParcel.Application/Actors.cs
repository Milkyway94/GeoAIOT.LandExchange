using Gddd.Errors;
using Gddd.Outbox;

namespace LandParcel.Application;

/// <summary>Mã quyền land-parcel-service dùng (docs/06 mục 2.2, 2.7, 2.6).</summary>
public static class Permissions
{
    /// <summary>Xem thửa đất và Giấy chứng nhận.</summary>
    public const string ParcelRead = "parcel.read";

    /// <summary>Xác nhận đơn vị hành chính cho địa chỉ cũ.</summary>
    public const string ParcelAdminUnitResolve = "parcel.admin_unit.resolve";

    /// <summary>Chạy đồng bộ iLIS thủ công, gồm đồng bộ lại một thửa (docs/06 mục 2.2).</summary>
    public const string ParcelSyncTrigger = "parcel.sync.trigger";

    /// <summary>Xem bản đồ chuyển đổi địa chỉ.</summary>
    public const string AdminUnitMappingRead = "admin_unit_mapping.read";

    /// <summary>Thêm, sửa một dòng ánh xạ địa chỉ.</summary>
    public const string AdminUnitMappingUpdate = "admin_unit_mapping.update";

    /// <summary>Nhập phiên bản danh mục hành chính mới.</summary>
    public const string ConfigAdminUnit = "config.admin_unit";

    /// <summary>Nhập bản đồ chuyển đổi theo lô.</summary>
    public const string AdminUnitMappingImport = "admin_unit_mapping.import";

    /// <summary>Ghi nhận văn bản ngăn chặn (docs/06 mục 2.2).</summary>
    public const string RestrictionCreate = "restriction.create";

    /// <summary>Xác nhận gỡ chặn (docs/06 mục 2.2).</summary>
    public const string RestrictionRelease = "restriction.release";
}

/// <summary>Loại người gọi.</summary>
public enum ActorKind
{
    /// <summary>Chưa xác định: không đọc, không ghi được gì.</summary>
    None,

    /// <summary>Cán bộ (Keycloak realm cán bộ).</summary>
    Officer,

    /// <summary>Công dân (VNeID qua Keycloak realm công dân).</summary>
    Citizen,

    /// <summary>Tra cứu công khai không đăng nhập.</summary>
    Public,

    /// <summary>Tiến trình nền hoặc lời gọi gRPC nội bộ.</summary>
    System,
}

/// <summary>
/// Người gọi của yêu cầu hiện hành, kèm mã quyền đọc từ identity-service ở mỗi yêu cầu (docs/06 mục 5.3:
/// quyền không đọc từ token). Kiểm quyền chi tiết làm trong service, không trông vào gateway.
/// </summary>
public sealed class ActorContext
{
    private HashSet<string> _permissions = new(StringComparer.Ordinal);

    /// <summary>Loại người gọi.</summary>
    public ActorKind Kind { get; private set; }

    /// <summary>identity.officer.id hoặc identity.citizen.id.</summary>
    public Guid? Id { get; private set; }

    /// <summary>Vai trò đang hiệu lực (cán bộ).</summary>
    public IReadOnlyList<string> Roles { get; private set; } = [];

    /// <summary>Nhãn ghi nhật ký, không chứa dữ liệu cá nhân.</summary>
    public string Label { get; private set; } = "none";

    /// <summary>X-Request-Id của yêu cầu (hoặc của sự kiện gốc với tiến trình nền).</summary>
    public string? RequestId { get; set; }

    /// <summary>Có mã quyền không.</summary>
    public bool Has(string permission) => _permissions.Contains(permission);

    /// <summary>Bắt buộc có mã quyền; thiếu thì PERMISSION_DENIED.</summary>
    public void Require(string permission)
    {
        if (Kind != ActorKind.Officer || !Has(permission))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }
    }

    /// <summary>Cán bộ đang gọi; ném lỗi nếu không phải cán bộ.</summary>
    public Guid RequireOfficerId() =>
        Kind == ActorKind.Officer && Id is { } id ? id : throw new GdddException(ErrorCodes.AuthRequired);

    /// <summary>Công dân đang gọi; ném lỗi nếu không phải công dân.</summary>
    public Guid RequireCitizenId() =>
        Kind == ActorKind.Citizen && Id is { } id ? id : throw new GdddException(ErrorCodes.AuthRequired);

    /// <summary>Họ tên cán bộ từ identity-service, chỉ dùng cho nhãn hiển thị; null khi chưa tra được.</summary>
    public string? OfficerFullName { get; private set; }

    /// <summary>Đặt họ tên cán bộ cho nhãn hiển thị (docs/04 QT-AA1).</summary>
    public void SetOfficerFullName(string? fullName) =>
        OfficerFullName = Kind == ActorKind.Officer && !string.IsNullOrWhiteSpace(fullName) ? fullName.Trim() : null;

    /// <summary>
    /// Nhãn hiển thị ghi vào actor_label (docs/04 QT-AA1, task T3.C1): cán bộ "&lt;họ tên&gt; (&lt;tên vai trò&gt;)", thiếu họ tên
    /// thì tên vai trò; loại khác giữ <see cref="Label"/>. Định danh nằm ở actor_officer_id.
    /// </summary>
    public string DisplayLabel => Kind == ActorKind.Officer ? ActorLabels.Officer(OfficerFullName, PrimaryRole) : Label;

    /// <summary>Tác nhân của sự kiện và bản ghi kiểm toán.</summary>
    public EventActor ToEventActor() => Kind switch
    {
        ActorKind.Officer when Id is { } id => EventActor.Officer(id, DisplayLabel),
        ActorKind.Citizen when Id is { } id => EventActor.Citizen(id, Label),
        ActorKind.System => EventActor.System(Label),
        _ => EventActor.Unknown(),
    };

    /// <summary>Vai trò đầu tiên để ghi actor_role_code.</summary>
    public string? PrimaryRole => Roles.Count > 0 ? Roles[0] : null;

    /// <summary>Đặt người gọi là cán bộ.</summary>
    public void SetOfficer(Guid officerId, IEnumerable<string> roles, IEnumerable<string> permissions)
    {
        EnsureUnset();
        Kind = ActorKind.Officer;
        Id = officerId;
        Roles = [.. roles.Order(StringComparer.Ordinal)];
        _permissions = new HashSet<string>(permissions, StringComparer.Ordinal);
        Label = "officer:" + officerId.ToString("D");
    }

    /// <summary>Đặt người gọi là công dân. Nhãn chỉ là dạng đã che (QT-E3).</summary>
    public void SetCitizen(Guid citizenId)
    {
        EnsureUnset();
        Kind = ActorKind.Citizen;
        Id = citizenId;
        Label = "citizen:" + citizenId.ToString("D")[..8] + "…";
    }

    /// <summary>Đặt người gọi là tra cứu công khai.</summary>
    public void SetPublic()
    {
        EnsureUnset();
        Kind = ActorKind.Public;
        Label = "public";
    }

    /// <summary>Đặt người gọi là tiến trình nền.</summary>
    public void SetSystem(string processName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(processName);
        EnsureUnset();
        Kind = ActorKind.System;
        Label = processName;
    }

    private void EnsureUnset()
    {
        if (Kind != ActorKind.None)
        {
            throw new InvalidOperationException("Người gọi đã đặt cho yêu cầu này.");
        }
    }
}
