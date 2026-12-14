using System.Net;
using Gddd.Errors;
using Gddd.Outbox;

namespace Gddd.Document.Application;

/// <summary>Vai trò cán bộ (bảng identity.role, D-01).</summary>
public static class Roles
{
    /// <summary>Quản trị hệ thống: không xem nội dung hồ sơ (ràng buộc 9).</summary>
    public const string SystemAdmin = "system_admin";

    /// <summary>Cán bộ xác thực.</summary>
    public const string VerificationOfficer = "verification_officer";

    /// <summary>
    /// Vai trò được xem danh mục loại giấy tờ: docs/04 mục 3.15 ghi cột vai trò "admin, verif", chương 06
    /// không có mã quyền riêng cho danh mục này.
    /// CẦN CHỐT: T2.5-DOCTYPE-PERMISSION — gán mã quyền nào cho GET /admin/document-types. Người trả lời:
    /// contract-owner cùng Sở Nông nghiệp và Môi trường (bộ phận an toàn thông tin).
    /// </summary>
    public static IReadOnlyList<string> DocumentTypeReaders { get; } = [SystemAdmin, VerificationOfficer];
}

/// <summary>Loại người gọi.</summary>
public enum ActorKind
{
    /// <summary>Chưa xác định.</summary>
    None,

    /// <summary>Cán bộ (realm officers).</summary>
    Officer,

    /// <summary>Công dân (VNeID qua realm citizens).</summary>
    Citizen,

    /// <summary>Lời gọi gRPC nội bộ hoặc tiến trình nền.</summary>
    System,
}

/// <summary>
/// Người gọi của yêu cầu hiện hành, kèm vai trò đọc từ identity-service mỗi yêu cầu (docs/06 mục 5.3).
/// Kiểm quyền làm trong service, không trông vào gateway.
/// </summary>
public sealed class ActorContext
{
    /// <summary>Loại người gọi.</summary>
    public ActorKind Kind { get; private set; }

    /// <summary>officer.id hoặc citizen.id.</summary>
    public Guid? Id { get; private set; }

    /// <summary>Vai trò đang hiệu lực (cán bộ).</summary>
    public IReadOnlyList<string> Roles { get; private set; } = [];

    /// <summary>Mã quyền đang hiệu lực (cán bộ), đọc từ identity-service mỗi yêu cầu (AC-005).</summary>
    public IReadOnlySet<string> Permissions { get; private set; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Nhãn ghi nhật ký, không chứa dữ liệu cá nhân.</summary>
    public string Label { get; private set; } = "none";

    /// <summary>X-Request-Id.</summary>
    public string? RequestId { get; set; }

    /// <summary>Địa chỉ IP nguồn (CẦN CHỐT: EV-03, dữ liệu cá nhân trong sự kiện kiểm toán).</summary>
    public IPAddress? ClientIp { get; set; }

    /// <summary>Chuỗi trình duyệt.</summary>
    public string? UserAgent { get; set; }

    /// <summary>sid của phiên.</summary>
    public string? SessionId { get; set; }

    /// <summary>Vai trò đầu tiên, ghi actor_role_code.</summary>
    public string? PrimaryRole => Roles.Count > 0 ? Roles[0] : null;

    /// <summary>Công dân đang gọi; không phải công dân thì AUTH_REQUIRED.</summary>
    public Guid RequireCitizenId() =>
        Kind == ActorKind.Citizen && Id is { } id ? id : throw new GdddException(ErrorCodes.AuthRequired);

    /// <summary>Cán bộ có một trong các vai trò; không thì PERMISSION_DENIED.</summary>
    public void RequireAnyRole(IReadOnlyList<string> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        if (Kind != ActorKind.Officer || !Roles.Any(r => roles.Contains(r, StringComparer.Ordinal)))
        {
            throw new GdddException(ErrorCodes.PermissionDenied);
        }
    }

    /// <summary>Cán bộ có mã quyền <paramref name="permission"/>.</summary>
    public bool HasPermission(string permission) => Kind == ActorKind.Officer && Permissions.Contains(permission);

    /// <summary>Cán bộ đang gọi; không phải cán bộ thì AUTH_REQUIRED.</summary>
    public Guid RequireOfficerId() =>
        Kind == ActorKind.Officer && Id is { } id ? id : throw new GdddException(ErrorCodes.AuthRequired);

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

    /// <summary>Tác nhân của bản ghi kiểm toán.</summary>
    public EventActor ToEventActor() => Kind switch
    {
        ActorKind.Officer when Id is { } id => EventActor.Officer(id, DisplayLabel),
        ActorKind.Citizen when Id is { } id => EventActor.Citizen(id, Label),
        ActorKind.System => EventActor.System(Label),
        _ => EventActor.Unknown(),
    };

    /// <summary>Đặt người gọi là cán bộ.</summary>
    public void SetOfficer(Guid officerId, IEnumerable<string> roles, IEnumerable<string>? permissions = null)
    {
        EnsureUnset();
        Kind = ActorKind.Officer;
        Id = officerId;
        Roles = [.. roles.Order(StringComparer.Ordinal)];
        Permissions = new HashSet<string>(permissions ?? [], StringComparer.Ordinal);
        Label = "officer:" + officerId.ToString("D");
    }

    /// <summary>Đặt người gọi là công dân; nhãn chỉ là dạng đã che (QT-E3).</summary>
    public void SetCitizen(Guid citizenId)
    {
        EnsureUnset();
        Kind = ActorKind.Citizen;
        Id = citizenId;
        Label = "citizen:" + citizenId.ToString("D")[..8] + "…";
    }

    /// <summary>Đặt người gọi là tiến trình nội bộ.</summary>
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
