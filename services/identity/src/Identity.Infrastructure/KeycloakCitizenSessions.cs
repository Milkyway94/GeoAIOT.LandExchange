using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gddd.Errors;
using Identity.Application;
using Identity.Domain;
using Microsoft.Extensions.Options;

namespace Identity.Infrastructure;

/// <summary>
/// Đọc phiên của một công dân qua API quản trị realm công dân (GET admin/realms/{realm}/users/{id}/sessions), xác thực
/// bằng client credentials của client đọc phiên ở chính realm đó. Không lưu lại phiên (CC-155), không trả token, IP
/// chỉ ở dạng che.
/// </summary>
public sealed class KeycloakCitizenSessions(HttpClient http, IOptions<KeycloakOptions> options) : ICitizenSessions
{
    private KeycloakOptions O => options.Value;

    /// <inheritdoc />
    public async Task<IReadOnlyList<CitizenSessionInfo>> ListAsync(string keycloakUserId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keycloakUserId);
        if (O.BaseUrl is null || string.IsNullOrWhiteSpace(O.CitizenAdminClientId))
        {
            // Chưa cấu hình client đọc phiên realm công dân (mục "Cần sửa hợp đồng" của báo cáo T2.2d).
            throw new GdddException(ErrorCodes.IntegrationUnavailable);
        }

        try
        {
            var token = await AdminTokenAsync(O.BaseUrl, cancellationToken).ConfigureAwait(false);
            using var request = new HttpRequestMessage(
                HttpMethod.Get, new Uri(O.BaseUrl, $"admin/realms/{O.CitizenRealm}/users/{Uri.EscapeDataString(keycloakUserId)}/sessions"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return [];
            }

            response.EnsureSuccessStatusCode();
            var items = await response.Content.ReadFromJsonAsync<JsonArray>(cancellationToken).ConfigureAwait(false) ?? [];
            return Parse(items);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            throw new GdddException(ErrorCodes.IntegrationUnavailable, innerException: ex);
        }
    }

    /// <summary>Mảng UserSessionRepresentation; phần tử thiếu id hoặc start bị bỏ qua. Mới dùng nhất trước.</summary>
    internal static IReadOnlyList<CitizenSessionInfo> Parse(JsonArray sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        var result = new List<CitizenSessionInfo>();
        foreach (var session in sessions.OfType<JsonObject>())
        {
            var id = session["id"] is JsonValue idValue && idValue.TryGetValue<string>(out var text) ? text : null;
            if (string.IsNullOrEmpty(id) || session["start"] is not JsonValue start || !start.TryGetValue<long>(out var startMs))
            {
                continue;
            }

            DateTimeOffset? last = session["lastAccess"] is JsonValue l && l.TryGetValue<long>(out var lastMs) ? DateTimeOffset.FromUnixTimeMilliseconds(lastMs) : null;
            var ip = session["ipAddress"] is JsonValue v && v.TryGetValue<string>(out var raw) && IPAddress.TryParse(raw, out var parsed)
                ? Masking.IpAddress(parsed)
                : null;
            // UserSessionRepresentation không có user agent: không có device_label (luôn null ở API, task T2.C5).
            result.Add(new CitizenSessionInfo(id, ip, DateTimeOffset.FromUnixTimeMilliseconds(startMs), last));
        }

        return result.OrderByDescending(s => s.LastSeenAt ?? s.StartedAt).ToList();
    }

    private async Task<string> AdminTokenAsync(Uri baseUrl, CancellationToken cancellationToken)
    {
        using var form = new FormUrlEncodedContent(
        [
            new("grant_type", "client_credentials"),
            new("client_id", O.CitizenAdminClientId),
            new("client_secret", O.CitizenAdminClientSecret ?? string.Empty),
        ]);
        using var response = await http.PostAsync(new Uri(baseUrl, $"realms/{O.CitizenRealm}/protocol/openid-connect/token"), form, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return doc.RootElement.GetProperty("access_token").GetString() ?? throw new InvalidOperationException("Keycloak không trả access_token.");
    }
}
