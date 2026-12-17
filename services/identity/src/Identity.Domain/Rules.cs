using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Identity.Domain;

/// <summary>
/// Dạng che một phần để hiển thị (ADR-011, docs/03 mục quy ước <c>_masked</c>). Ký tự che là "•" theo ví dụ
/// của contracts/openapi/identity-service.openapi.yaml.
/// </summary>
public static class Masking
{
    /// <summary>Ký tự che.</summary>
    public const char Dot = '•';

    /// <summary>
    /// Số định danh theo mẫu chung của libs (Gddd.DataMasking, docs/09 mục 9.4): hiện 4 chữ số đầu và 3 chữ số cuối, ví dụ
    /// 0920•••••417.
    /// </summary>
    public static string NationalId(string value) => Gddd.DataMasking.Masking.NationalId(value);

    /// <summary>Số điện thoại: ví dụ 0939•••321 (Citizen.phone_masked trong OpenAPI).</summary>
    public static string Phone(string value) => KeepEnds(value, 4, 3);

    /// <summary>Thư điện tử: hiện 2 ký tự đầu và toàn bộ miền (personal_data_field_catalog).</summary>
    public static string Email(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        var at = value.IndexOf('@', StringComparison.Ordinal);
        if (at <= 0)
        {
            return new string(Dot, 3);
        }

        var local = value[..at];
        var shown = local.Length <= 2 ? local[..1] : local[..2];
        return shown + new string(Dot, 3) + value[at..];
    }

    /// <summary>Ngày sinh: chỉ hiện năm, ví dụ ••/••/1985.</summary>
    public static string DateOfBirth(DateOnly value) =>
        $"{Dot}{Dot}/{Dot}{Dot}/{value.Year.ToString("D4", System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>Mã số thuế: che cùng mẫu số định danh, 4 ký tự đầu và 3 ký tự cuối (docs/09 mục 9.4, task T4.C0).</summary>
    public static string TaxCode(string value) => Gddd.DataMasking.Masking.NationalId(value);

    /// <summary>
    /// Địa chỉ IP che tám bit cuối (officer_session.client_ip_masked): IPv4 thay byte cuối, IPv6 thay nhóm cuối.
    /// Không bao giờ trả IP dạng rõ (QT-SS6).
    /// </summary>
    public static string IpAddress(IPAddress? address)
    {
        if (address is null)
        {
            return "không xác định";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var text = address.ToString();
        var separator = address.AddressFamily == AddressFamily.InterNetwork ? '.' : ':';
        var last = text.LastIndexOf(separator);
        return last < 0 ? new string(Dot, 3) : text[..(last + 1)] + new string(Dot, 3);
    }

    private static string KeepEnds(string value, int head, int tail)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        var trimmed = value.Trim();
        if (trimmed.Length <= head + tail)
        {
            return new string(Dot, trimmed.Length);
        }

        return new StringBuilder()
            .Append(trimmed, 0, head)
            .Append(Dot, trimmed.Length - head - tail)
            .Append(trimmed, trimmed.Length - tail, tail)
            .ToString();
    }
}

/// <summary>Quy tắc gán vai trò.</summary>
public static class RoleRules
{
    /// <summary>
    /// AC-012: một người không được giữ đồng thời system_admin và bất kỳ vai trò nghiệp vụ nào. Kiểm ở
    /// identity-service khi gán, không trông vào Keycloak (docs/06 mục 5.3).
    /// </summary>
    public static bool HasConflict(IEnumerable<string> roleCodes)
    {
        ArgumentNullException.ThrowIfNull(roleCodes);
        var distinct = roleCodes.Distinct(StringComparer.Ordinal).ToList();
        return distinct.Contains(RoleCodes.SystemAdmin, StringComparer.Ordinal) && distinct.Count > 1;
    }
}

/// <summary>Kiểm địa chỉ IP thuộc dải CIDR (admin_ip_allowlist, docs/06 mục 5.6).</summary>
public static class IpRanges
{
    /// <summary>Địa chỉ thuộc một trong các dải. Dải sai cú pháp bị bỏ qua (không mở rộng quyền).</summary>
    public static bool Contains(IEnumerable<string> cidrs, IPAddress? address)
    {
        ArgumentNullException.ThrowIfNull(cidrs);
        if (address is null)
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        foreach (var cidr in cidrs)
        {
            if (IPNetwork.TryParse(cidr, out var network) && network.Contains(address))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>Chính sách thời gian của phiên cán bộ.</summary>
public sealed record SessionPolicy
{
    /// <summary>
    /// Phút không hoạt động trước khi hết phiên. Mặc định 30 theo QT-A16 (system_setting officer_session_idle_minutes
    /// nằm ở schema transaction, identity-service không đọc chéo; giá trị đặt bằng cấu hình service).
    /// </summary>
    public int IdleMinutes { get; init; } = 30;

    /// <summary>Thời hạn tuyệt đối của phiên: 8 giờ theo thời hạn refresh_token realm cán bộ (docs/04 mục 2.3).</summary>
    public int AbsoluteHours { get; init; } = 8;

    /// <summary>
    /// Thời hạn access_token realm cán bộ: 30 phút theo docs/04 mục 2.3. Dùng tính revoked_until của
    /// security.session_revoked (token cuối cùng của phiên hết hạn chậm nhất là hết phiên cộng thời hạn này).
    /// </summary>
    public int AccessTokenMinutes { get; init; } = 30;

    /// <summary>
    /// Thời điểm token cuối cùng của phiên chắc chắn đã hết hạn: hết hạn tuyệt đối của phiên (không sớm hơn
    /// <paramref name="now"/>) cộng thời hạn access_token. Sàn không giữ exp của từng token nên lấy cận trên.
    /// </summary>
    public DateTimeOffset RevokedUntil(DateTimeOffset sessionExpiresAt, DateTimeOffset now) =>
        (sessionExpiresAt > now ? sessionExpiresAt : now).AddMinutes(AccessTokenMinutes);

    /// <summary>
    /// Giờ hành chính để gắn nhãn cần xem xét (AC-036). CẦN CHỐT: T2.2-OFFICE-HOURS — tài liệu không nêu khung
    /// giờ; để trống thì không gắn nhãn theo giờ, chỉ theo IP lạ.
    /// </summary>
    public TimeOnly? OfficeStart { get; init; }

    /// <summary>Giờ kết thúc giờ hành chính. CẦN CHỐT: T2.2-OFFICE-HOURS.</summary>
    public TimeOnly? OfficeEnd { get; init; }

    /// <summary>Mốc giờ (Asia/Ho_Chi_Minh) nằm ngoài giờ hành chính đã cấu hình.</summary>
    public bool IsOutsideOfficeHours(DateTimeOffset localTime)
    {
        if (OfficeStart is null || OfficeEnd is null)
        {
            return false;
        }

        if (localTime.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            return true;
        }

        var time = TimeOnly.FromDateTime(localTime.DateTime);
        return time < OfficeStart.Value || time >= OfficeEnd.Value;
    }
}
