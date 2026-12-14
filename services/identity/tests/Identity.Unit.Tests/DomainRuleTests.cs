using System.Net;
using Identity.Application;
using Identity.Domain;

namespace Identity.Unit.Tests;

/// <summary>Quy tắc thuần của Domain: che dữ liệu, xung đột vai trò, dải IP, phiên, tài khoản.</summary>
public sealed class DomainRuleTests
{
    [Theory]
    [InlineData("092085000417", "0920•••••417")]
    [InlineData("0939123321", "0939•••321")]
    [InlineData("123", "•••")]
    public void Masking_KeepsHeadAndTail(string value, string expected)
    {
        var masked = value.Length == 10 ? Masking.Phone(value) : Masking.NationalId(value);
        Assert.Equal(expected, masked);
    }

    [Fact]
    public void SessionPolicy_RevokedUntil_IsSessionExpiryPlusAccessTokenLifetime()
    {
        var policy = new SessionPolicy { AccessTokenMinutes = 30 };
        var now = new DateTimeOffset(2026, 12, 13, 1, 0, 0, TimeSpan.Zero);
        Assert.Equal(now.AddHours(8).AddMinutes(30), policy.RevokedUntil(now.AddHours(8), now));
        // Phiên đã quá hạn tuyệt đối: tính từ lúc thu hồi.
        Assert.Equal(now.AddMinutes(30), policy.RevokedUntil(now.AddHours(-1), now));
    }

    [Fact]
    public void Masking_Email_ShowsTwoCharsAndDomain() => Assert.Equal("ng•••@example.test", Masking.Email("nguyen@example.test"));

    [Fact]
    public void Masking_DateOfBirth_ShowsOnlyYear() => Assert.Equal("••/••/1985", Masking.DateOfBirth(new DateOnly(1985, 3, 14)));

    [Theory]
    [InlineData("10.80.12.34", "10.80.12.•••")]
    [InlineData("::ffff:10.80.12.34", "10.80.12.•••")]
    [InlineData("2001:db8::1", "2001:db8::•••")]
    public void Masking_IpAddress_NeverReturnsClearAddress(string ip, string expected) =>
        Assert.Equal(expected, Masking.IpAddress(IPAddress.Parse(ip)));

    [Theory]
    [InlineData(new[] { "system_admin" }, false)]
    [InlineData(new[] { "unit_leader", "verification_officer" }, false)]
    [InlineData(new[] { "system_admin", "unit_leader" }, true)]
    [InlineData(new[] { "system_admin", "system_admin" }, false)]
    public void RoleRules_SystemAdminCannotHoldBusinessRole(string[] roles, bool conflict) =>
        Assert.Equal(conflict, RoleRules.HasConflict(roles));

    [Theory]
    [InlineData("10.80.12.34", true)]
    [InlineData("::ffff:10.80.12.34", true)]
    [InlineData("10.81.0.1", false)]
    public void IpRanges_ChecksCidr(string ip, bool inside) =>
        Assert.Equal(inside, IpRanges.Contains(["10.80.0.0/16", "khong-hop-le"], IPAddress.Parse(ip)));

    [Theory]
    [InlineData("level_2", IdentityLevel.Level2)]
    [InlineData("level_1", IdentityLevel.Level1)]
    public void EnumText_RoundTripsPostgresLabels(string text, IdentityLevel value)
    {
        Assert.Equal(text, EnumText.Of(value));
        Assert.True(EnumText.TryParse<IdentityLevel>(text, out var parsed));
        Assert.Equal(value, parsed);
    }

    [Fact]
    public void EnumText_MatchesSessionEndReasonLabels()
    {
        Assert.Equal("revoked_by_other", EnumText.Of(OfficerSessionEndReason.RevokedByOther));
        Assert.Equal("ip_out_of_range", EnumText.Of(OfficerSessionEndReason.IpOutOfRange));
        Assert.False(EnumText.TryParse<CaseType>("district", out _));
    }

    [Fact]
    public void Session_RevokedByOther_RequiresActorAndReason()
    {
        var session = NewSession();
        Assert.Throws<ArgumentException>(() => session.End(OfficerSessionEndReason.RevokedByOther, DateTimeOffset.UtcNow, Guid.NewGuid(), "  "));
        Assert.True(session.IsOpen);
        Assert.True(session.End(OfficerSessionEndReason.RevokedByOther, DateTimeOffset.UtcNow, Guid.NewGuid(), "Mất máy tính"));
        Assert.False(session.End(OfficerSessionEndReason.Logout, DateTimeOffset.UtcNow));
        Assert.Equal(OfficerSessionEndReason.RevokedByOther, session.EndReason);
    }

    [Fact]
    public void Officer_LockAndUnlock_FollowAllowedTransitions()
    {
        var officer = new Officer { AccountStatus = AccountStatus.Active };
        Assert.True(officer.Lock());
        Assert.False(officer.Lock());
        Assert.True(officer.Unlock());
        officer.AccountStatus = AccountStatus.Revoked;
        Assert.False(officer.Unlock());
        Assert.False(officer.Lock());
    }

    [Fact]
    public void SessionPolicy_WithoutOfficeHours_NeverFlagsByTime()
    {
        var saturday = new DateTimeOffset(2026, 12, 12, 23, 0, 0, TimeSpan.FromHours(7));
        Assert.False(new SessionPolicy().IsOutsideOfficeHours(saturday));
        var configured = new SessionPolicy { OfficeStart = new TimeOnly(7, 0), OfficeEnd = new TimeOnly(17, 0) };
        Assert.True(configured.IsOutsideOfficeHours(saturday));
    }

    [Fact]
    public void Pkce_S256_IsBase64UrlOfSha256()
    {
        // Giá trị mong đợi tính độc lập bằng Python: base64url(sha256(verifier)) bỏ dấu '='.
        Assert.Equal("3clbrs3VKot9LtCiyjRKRQzs0lWPP3Dzbi7tZ5VkRDk", CitizenService.Challenge("dBjftJeZ4CVP-mJ92K9ZisArGHuVWFw0vNzoMpN5HOs"));
    }

    private static OfficerSession NewSession()
    {
        var now = DateTimeOffset.UtcNow;
        return new OfficerSession { Sid = "s1", OfficerId = Guid.NewGuid(), StartedAt = now, LastSeenAt = now, IdleExpiresAt = now.AddMinutes(30), ExpiresAt = now.AddHours(8) };
    }
}
