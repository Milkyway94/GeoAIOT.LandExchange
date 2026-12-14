using Microsoft.Extensions.Logging;

namespace Identity.Application;

/// <summary>
/// Gọi API quản trị Keycloak sau khi sàn đã ghi thay đổi (nguồn chuẩn là cơ sở dữ liệu của sàn, KC-02, KC-03).
/// Keycloak lỗi thì ghi nhật ký kỹ thuật, không đảo ngược thay đổi ở sàn: sàn vẫn chặn ở chặng 1 vì đọc trạng
/// thái tài khoản và phiên từ cơ sở dữ liệu ở mỗi yêu cầu; tác vụ đối soát định kỳ (KC-02) xử lý phần lệch.
/// </summary>
public sealed partial class KeycloakSync(IKeycloakAdmin admin, ILogger<KeycloakSync> logger)
{
    /// <summary>API quản trị.</summary>
    public IKeycloakAdmin Admin => admin;

    /// <summary>Chạy một lời gọi; trả false khi lỗi (đã ghi nhật ký).</summary>
    public async Task<bool> RunAsync(Func<IKeycloakAdmin, Task> call, string operation)
    {
        ArgumentNullException.ThrowIfNull(call);
        try
        {
            await call(admin).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or TokenRejectedException)
        {
            LogFailed(logger, ex, operation);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Gọi API quản trị Keycloak lỗi ({Operation}); thay đổi ở sàn vẫn giữ, chờ đối soát")]
    private static partial void LogFailed(ILogger logger, Exception exception, string operation);
}
