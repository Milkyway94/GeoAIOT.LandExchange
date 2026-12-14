using System.Text.Json.Nodes;
using Identity.Infrastructure;

namespace Identity.Integration.Tests;

/// <summary>Đọc UserSessionRepresentation của Keycloak thành phiên công dân: IP chỉ ở dạng che, bỏ phần tử thiếu trường.</summary>
public sealed class KeycloakCitizenSessionsTests
{
    [Fact]
    public void Parse_MasksIp_SkipsIncomplete_AndOrdersByLastAccess()
    {
        var raw = JsonNode.Parse("""
            [
              {"id": "cu", "ipAddress": "113.161.4.25", "start": 1700000000000, "lastAccess": 1700000100000},
              {"id": "moi", "ipAddress": "khong-phai-ip", "start": 1700000200000, "lastAccess": 1700000900000},
              {"ipAddress": "10.0.0.1", "start": 1700000000000},
              {"id": "thieu-start"}
            ]
            """)!.AsArray();

        var sessions = KeycloakCitizenSessions.Parse(raw);

        Assert.Equal(["moi", "cu"], sessions.Select(s => s.Sid));
        Assert.Null(sessions[0].ClientIpMasked);
        Assert.Equal("113.161.4.•••", sessions[1].ClientIpMasked);
        Assert.DoesNotContain(sessions, s => s.ClientIpMasked?.Contains("25", StringComparison.Ordinal) == true);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1700000100000), sessions[1].LastSeenAt);
    }
}
